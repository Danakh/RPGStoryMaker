using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.AI;
using Rpg.Game.Evaluation;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// The second reading (option <see cref="GameEngineOptions.ReviewAnswers"/>): the game master's model reads its own answer again,
/// in short calls that show only the latest exchanges, for what no rule can see — a request of the player left without a word, a
/// planned reward granted for nothing. Each finding must be stated on one precise thing with the words that show it; asked at
/// large whether an answer contradicts the story, Qwen4 35B A3B finds next to nothing (1 of 15, 2026-12-28).
/// A call that fails or cannot be read finds nothing: it never blocks the game.
/// </summary>
internal sealed class AnswerReviewer(GameEngine engine) : EnginePart(engine)
{
    /// <summary>Names of the schemas: they tell the calls apart (reports, game masters without a model).</summary>
    public const string RequestsSchemaName = "answer_requests", RewardsSchemaName = "answer_rewards";

    /// <summary>How many of the player's earlier inputs are shown, and the characters kept of them (the latest ones).</summary>
    private const int ShownInputs = 3, ShownInputsForRewards = 5, MaxBefore = 7000, MaxBeforeForRewards = 9000;

    /// <summary>What the answer does with a request.</summary>
    private const string Replaced = "replaced", Missing = "missing";

    private static readonly LlmJsonSchema RequestsSchema = Schema(RequestsSchemaName, "requests", new JsonObject
    {
        ["request"] = GmSchema.String(),
        ["answer"] = GmSchema.String(),
        ["status"] = GmSchema.Enum(["done", "tried", "prevented", "later", Replaced, Missing]),
    });

    private static readonly LlmJsonSchema RewardsSchema = Schema(RewardsSchemaName, "rewards", new JsonObject
    {
        ["reward"] = GmSchema.String(),
        ["happened"] = GmSchema.String(),
        ["quote"] = GmSchema.String(),
        ["earned"] = new JsonObject { ["type"] = "boolean" },
    });

    private static LlmJsonSchema Schema(string name, string list, JsonObject properties) => new(name, JsonSerializer.SerializeToElement(new JsonObject
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            [list] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["required"] = new JsonArray([.. properties.Select(p => (JsonNode)p.Key)]),
                    ["properties"] = properties,
                    ["additionalProperties"] = false,
                },
                ["maxItems"] = 10,
            },
        },
        ["required"] = new JsonArray(list),
        ["additionalProperties"] = false,
    }));

    /// <summary>
    /// The error for an answer that says nothing of something the player's latest message asks, or does something else in its
    /// place; null when everything is answered (done, tried, prevented or left for later are all answers).
    /// </summary>
    public async Task<string?> UnansweredAsync(GmResponse answer, CancellationToken cancellationToken)
    {
        if (LatestInput() is not { } input)
            return null;
        var system = Language.Pick(
            """
            Tu relis la réponse d'un meneur de jeu (MJ) de jeu de rôle solo avant que le joueur la lise. Tu reçois ce qui précède, le message du joueur, puis la nouvelle réponse du MJ avec ce que le moteur applique.
            « requests » : chaque chose que le message du joueur demande de faire, de dire ou de faire faire, dans l'ordre, en quelques mots, avec
            - « answer » : les mots de la nouvelle réponse qui en parlent, copiés exactement (quelques mots), ou "" si rien n'en parle ;
            - « status » : « done » (cela a lieu, ou commence), « tried » (un jet en décide, ou cela échoue), « prevented » (la réponse montre ce qui l'empêche, ou quelqu'un refuse ou se dérobe), « later » (la réponse le laisse explicitement pour plus tard), « replaced » (le personnage fait autre chose à la place), « missing » (la réponse n'en dit rien).
            """,
            """
            You proofread the game master (GM) of a solo roleplaying game before the player reads the answer. You get what came before, the player's message and the GM's new answer with what the engine applies.
            "requests": each thing the player's message asks to do, say or have done, in order, a few words each, with
            - "answer": the words of the new answer that deal with it, copied exactly (a few words), or "" when nothing does;
            - "status": "done" (it happens, or starts), "tried" (a roll decides, or it fails), "prevented" (the answer shows what stops it, or someone refuses or dodges it), "later" (the answer explicitly leaves it for later), "replaced" (the character does something else instead), "missing" (the answer says nothing of it).
            """);
        var requests = await ReadAsync(system, Told(ShownInputs, MaxBefore, input, answer, withRemaining: true), RequestsSchema, "requests", cancellationToken);
        var left = requests.Where(r => Text(r, "status") is Replaced or Missing && Text(r, "request").Length > 0).ToList();
        if (left.Count == 0)
            return null;
        return Language.Pick("le joueur a dit : ", "the player said: ") + Language.Pick($"« {input} ». ", $"\"{input}\". ")
            + string.Join(" ", left.Select(r => Text(r, "status") == Missing
                ? Language.Pick($"Ta réponse ne dit rien de « {Text(r, "request")} ».", $"Your answer says nothing of \"{Text(r, "request")}\".")
                : Language.Pick($"À la place de « {Text(r, "request")} », ta réponse fait faire autre chose au personnage.", $"Instead of \"{Text(r, "request")}\", your answer has the character do something else.")))
            + Language.Pick(
                " Réponds-y dans la narration, avec l'action qui l'applique s'il y en a une : cela a lieu, ou montre en quelques mots ce qui l'empêche ; à qui n'est pas ici, on ne peut pas parler : dis-le, sans y emmener le personnage. Ce que le joueur ne fait que constater, ou remet à plus tard, n'est pas à faire maintenant. Garde le reste de ta réponse. Si elle y répond déjà, renvoie-la telle quelle.",
                " Answer it in the narration, with the action that applies it if there is one: it happens, or show in a few words what prevents it; someone who is not here cannot be spoken to: say so, without taking the character to them. What the player only states, or puts off to later, is not to be done now. Keep the rest of your answer. If it already answers it, send it back unchanged.");
    }

    /// <summary>
    /// The error for an answer that grants planned rewards, or gives an item, the story does not show earned or received; null when
    /// it shows them all. On the rewards granted in 16 saved games: figures in docs/GM_ISSUES.md.
    /// </summary>
    /// <param name="verified">The rewards already read as earned for this answer (<see cref="EarnedAsync"/>).</param>
    public async Task<string?> UnearnedAsync(GmResponse answer, IReadOnlyCollection<string> verified, CancellationToken cancellationToken)
    {
        var rewards = (answer.Rewards ?? []).Where(r => !verified.Contains(r)).ToList();
        var items = answer.Actions.Where(a => Catalog.Find(a.Type) is { GrantsItem: true }).Select(a => a.GetText("item")).OfType<string>().Distinct().ToList();
        if (rewards.Count + items.Count == 0
            || await EarnedAsync(answer, [.. rewards.Select(Condition), .. items.Select(Received)], cancellationToken) is not { } read)
            return null;
        var unearned = rewards.Concat(items).Zip(read).Where(r => !r.Second.Earned).ToList();
        if (unearned.Count == 0)
            return null;
        return Language.Pick("l'histoire ne montre pas que ceci est obtenu. ", "the story does not show that this is obtained. ")
            + string.Join(" ", unearned.Select(r => Language.Pick($"« {r.First} » : {r.Second.Why}.", $"\"{r.First}\": {r.Second.Why}.")))
            + Language.Pick(
                " Si la demande du joueur ou un jet réussi l'obtient déjà et que rien ne s'y oppose, va au bout maintenant : raconte-le et applique-le. Sinon, retire la récompense de « rewards » ou l'action qui donne l'objet (ils restent à gagner) et ne raconte pas que le personnage les a. Garde le reste de ta réponse.",
                " If the player's request or a successful roll already obtains it and nothing stands in the way, finish it now: narrate it and apply it. Otherwise remove the reward from \"rewards\" or the action giving the item (they can still be earned) and do not narrate that the character has them. Keep the rest of your answer.");

        string Received(string item) => Language.Pick($"Le personnage ou un compagnon reçoit ou prend : {item}", $"The character or a companion receives or takes: {item}");
    }

    /// <summary>Those of the planned rewards an answer leaves behind that the story shows earned; null when the reading failed.</summary>
    public async Task<IReadOnlyList<string>?> EarnedAmongAsync(GmResponse answer, IReadOnlyList<string> labels, CancellationToken cancellationToken) =>
        await EarnedAsync(answer, [.. labels.Select(Condition)], cancellationToken) is { } read ? [.. labels.Zip(read).Where(r => r.Second.Earned).Select(r => r.First)] : null;

    /// <summary>Whether each condition has happened by the end of the answer, and why; null when it cannot be read.</summary>
    private async Task<IReadOnlyList<(bool Earned, string Why)>?> EarnedAsync(GmResponse answer, IReadOnlyList<string> conditions, CancellationToken cancellationToken)
    {
        if (LatestInput() is not { } input)
            return null;
        var system = Language.Pick(
            """
            Tu tiens le compte des récompenses d'un jeu de rôle solo. Le meneur de jeu (MJ) veut en accorder ; chacune a une condition. Tu lis ce qui a été joué et tu vérifies que chaque condition s'est vraiment réalisée à la fin de la nouvelle réponse : montrée par la narration ou par un jet réussi. Ce qui est espéré, proposé, demandé, encore en discussion ou tenté avec un jet raté ne s'est pas réalisé. Passer à côté de quelque chose, ou s'en éloigner, n'est pas le régler.
            Pour chaque récompense, dans l'ordre donné : « happened » : en quelques mots, ce qui dans l'histoire remplit la condition, ou ce qui manque ; « quote » : les mots de l'histoire qui le montrent, copiés exactement, ou "" s'il n'y en a pas ; « earned » : vrai ou faux.
            """,
            """
            You keep the score of a solo roleplaying game. The game master (GM) wants to grant rewards; each has a condition. You read what was played and check that each condition has really happened by the end of the new answer: shown in the narration or by a successful roll. Something hoped for, offered, asked, still being discussed or attempted with a failed roll has not happened. Walking past, or away from, something is not dealing with it.
            For each reward, in the order given: "happened": in a few words, what in the story fulfils the condition, or what is missing; "quote": the words of the story that show it, copied exactly, or "" when none does; "earned": true or false.
            """);
        var told = Told(ShownInputsForRewards, MaxBeforeForRewards, input, answer, withRemaining: false)
            + "\n\n" + Language.Pick("## Récompenses que le MJ veut accorder", "## Rewards the GM wants to grant") + "\n- " + string.Join("\n- ", conditions);
        var read = await ReadAsync(system, told, RewardsSchema, "rewards", cancellationToken);
        // Only one reading per condition, in their order, can be trusted.
        return read.Count == conditions.Count
            ? [.. read.Select(r => (!r.TryGetProperty("earned", out var earned) || earned.ValueKind != JsonValueKind.False, Text(r, "happened").TrimEnd('.')))] : null;
    }

    /// <summary>
    /// A claimed reward as the reading is given it: one for avoiding a planned fight says what counts, the label alone ("Wolf
    /// driven off without a fight") had it refused to a character who sneaked past.
    /// </summary>
    private string Condition(string label)
    {
        var reward = Adventure is { } adventure && Session.Adventure is { } progress
            ? AdventureActions.AvailableRewards(adventure, progress).Select(r => r.Reward).FirstOrDefault(r => Adventures.Adventure.SameLabel(r.Label, label)) : null;
        return reward?.Avoids is null ? label : label + Language.Pick(
            " (compte aussi si un jet réussi ou une ruse a permis de passer sans se battre ; pas si le personnage a seulement continué son chemin)",
            " (also counts when a successful roll or a trick got them past without fighting; not when the character merely walked on)");
    }

    /// <summary>The player's latest message, when the answer is to it (also after a roll it led to).</summary>
    private string? LatestInput() => Session.Log.OfType<PlayerActed>().LastOrDefault()?.Text;

    /// <summary>What the call reads: the exchanges before the player's latest message, that message, and all that answers it.</summary>
    private string Told(int inputs, int maxBefore, string input, GmResponse answer, bool withRemaining)
    {
        var log = Session.Log;
        int asked = log.FindLastIndex(e => e is PlayerActed), start = asked;
        for (int i = 0; i < inputs && start > 0; i++)
            start = Math.Max(0, log.FindLastIndex(start - 1, e => e is PlayerActed));
        var before = GmJudge.Transcript(log.GetRange(start, asked - start), Language).Trim();
        if (before.Length > maxBefore)
            before = "…" + before[^maxBefore..];
        var since = GmJudge.Transcript(log.GetRange(asked + 1, log.Count - asked - 1), Language).Trim();
        // Without the items it gives when they are what is checked: the action would be its own proof.
        var actions = Reader.DerivedActions(answer).Where(a => !Catalog.PlannedOnly(a.Type) && (withRemaining || Catalog.Find(a.Type) is not { GrantsItem: true })).Select(a => a.Arguments.GetRawText()).ToList();
        return Language.Pick("## Avant", "## Before") + "\n" + before
            + "\n\n" + Language.Pick("## Le message du joueur", "## The player's message") + "\n" + input
            + "\n\n" + Language.Pick("## La nouvelle réponse du MJ", "## The GM's new answer") + "\n" + (since.Length > 0 ? since + "\n\n" : "") + answer.Narration
            + (actions.Count > 0 ? "\n\n" + Language.Pick("[Le moteur applique] ", "[The engine applies] ") + string.Join(" ", actions) : "")
            + (withRemaining && answer.Remaining is { Count: > 0 } remaining ? "\n\n" + Language.Pick("[Laissé pour plus tard] ", "[Left for later] ") + string.Join(" ; ", remaining) : "");
    }

    private async Task<IReadOnlyList<JsonElement>> ReadAsync(string system, string told, LlmJsonSchema schema, string list, CancellationToken cancellationToken)
    {
        try
        {
            var content = (await Models.For(ModelRole.GameMaster).CompleteAsync(new LlmRequest([LlmMessage.System(system), LlmMessage.User(told)])
            {
                JsonSchema = schema,
                Temperature = 0,
                MaxTokens = 1200,
            }, cancellationToken)).Content;
            int start = content.IndexOf('{'), end = content.LastIndexOf('}');
            if (start < 0 || end < start)
                return [];
            using var read = JsonDocument.Parse(content[start..(end + 1)]);
            return read.RootElement.TryGetProperty(list, out var entries) && entries.ValueKind == JsonValueKind.Array
                ? [.. entries.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).Select(e => e.Clone())] : [];
        }
        catch (Exception ex) when (ex is JsonException or LlmException)
        {
            return [];
        }
    }

    private static string Text(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : "";
}
