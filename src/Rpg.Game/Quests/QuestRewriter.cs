using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Game.Quests;

/// <param name="Quest">The quest as the engine filled it, not bound to its world.</param>
/// <param name="Material">The setting, the hero, the world and the story as they stand (<see cref="QuestRewriter.Describe"/>).</param>
public sealed record QuestRewriteRequest(Adventure Quest, ResolvedSetting Setting, string Material, Language Language);

/// <param name="Quest">The quest with its new texts; null: the engine's stay.</param>
/// <param name="Changed">How many texts are new.</param>
/// <param name="Errors">What was sent back to the model; without a quest, why there is none.</param>
public sealed record QuestRewrite(Adventure? Quest, int Changed, int Attempts, IReadOnlyList<string> Errors);

/// <summary>
/// The author model (<see cref="ModelRole.Author"/>) fits the texts of a generic quest to the game: the town, the hero, what was
/// already said and done. It answers texts by id and nothing else, so it cannot touch the structure (scenes, checks, fights,
/// rewards) nor the brief the player accepted (title, summary, goal). The engine checks that each text keeps the names,
/// the figures and the action names of the one it replaces; errors go back to the model, which then sends only those texts again.
/// </summary>
public static partial class QuestRewriter
{
    public const int DefaultMaxCorrections = 1;

    /// <summary>A text may grow (a tie to the story takes words), but the GM reads them at every turn.</summary>
    private static int MaxLength(string text) => text.Length * 3 / 2 + 250;

    /// <summary>The texts the author may rewrite, by id, in <paramref name="l"/>.</summary>
    public static IReadOnlyDictionary<string, string> Texts(Adventure quest, Language l)
    {
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        Map(quest, (id, text) =>
        {
            texts[id] = text[l];
            return text;
        });
        return texts;
    }

    /// <summary>The quest with <paramref name="texts"/> in place of its own; the other language keeps the engine's.</summary>
    public static Adventure Apply(Adventure quest, IReadOnlyDictionary<string, string> texts, Language l) =>
        Map(quest, (id, text) => !texts.TryGetValue(id, out var written) ? text
            : quest.Language is not null ? LocalizedText.Invariant(written)
            : l == Language.French ? new LocalizedText(written, text.English) : new LocalizedText(text.French, written));

    private static Adventure Map(Adventure quest, Func<string, LocalizedText, LocalizedText> text) => quest with
    {
        Hook = text("hook", quest.Hook),
        Background = text("background", quest.Background),
        Npcs = [.. quest.Npcs.Select(n => n with
        {
            Description = text($"{n.Id}.description", n.Description),
            Secret = n.Secret is { } secret ? text($"{n.Id}.secret", secret) : null,
        })],
        Scenes = [.. quest.Scenes.Select(s => s with
        {
            Notes = text($"{s.Id}.notes", s.Notes),
            Location = s.Location is { } place ? place with { Description = text($"{s.Id}.place", place.Description) } : null,
            Checks = [.. s.Checks.Select((c, i) => c.Success is { } success ? c with { Success = text($"{s.Id}.success{i + 1}", success) } : c)],
            Clues = [.. s.Clues.Select((c, i) => text($"{s.Id}.clue{i + 1}", c))],
        })],
    };

    public static async Task<QuestRewrite> RewriteAsync(ILlmProvider author, QuestRewriteRequest request, IGameRules rules,
        int maxCorrections = DefaultMaxCorrections, CancellationToken cancellationToken = default)
    {
        var l = request.Language;
        var messages = new List<LlmMessage> { LlmMessage.System(Instructions(l)), LlmMessage.User(request.Material + "\n\n" + QuestSection(request, l)) };
        var schema = new LlmJsonSchema("quest_texts", JsonSerializer.SerializeToElement(Schema([.. Texts(request.Quest, l).Keys])));
        var kept = new Dictionary<string, string>(StringComparer.Ordinal);
        IReadOnlyList<string> sentBack = [];
        for (int attempt = 1; ; attempt++)
        {
            var response = await author.CompleteAsync(new LlmRequest([.. messages]) { JsonSchema = schema }, cancellationToken);
            var (texts, errors) = Check(response.Content, request);
            foreach (var (id, text) in texts)
                kept[id] = text;
            if (errors.Count == 0)
            {
                var quest = Apply(request.Quest, kept, l);
                errors = quest.Validate(rules, request.Setting);
                if (errors.Count == 0)
                    return new QuestRewrite(quest, kept.Count, attempt, sentBack);
            }
            if (attempt > maxCorrections)
                return new QuestRewrite(null, 0, attempt, errors);
            sentBack = errors;
            messages.Add(LlmMessage.Assistant(response.Content));
            messages.Add(LlmMessage.User(l.Pick(
                $"Le moteur du jeu a refusé ces textes ; les autres sont gardés. Renvoie seulement ceux-ci, corrigés, dans le même format JSON :\n- {string.Join("\n- ", errors)}",
                $"The game engine rejected these texts; the others are kept. Send only these again, corrected, in the same JSON format:\n- {string.Join("\n- ", errors)}")));
        }
    }

    /// <summary>Reads an answer: the texts that hold, and the errors of the others for the model.</summary>
    public static (IReadOnlyDictionary<string, string> Texts, IReadOnlyList<string> Errors) Check(string answer, QuestRewriteRequest request)
    {
        var l = request.Language;
        var good = new Dictionary<string, string>(StringComparer.Ordinal);
        AnswerJson? read;
        try
        {
            read = JsonSerializer.Deserialize<AnswerJson>(ContentAuthoring.ExtractJson(answer) ?? answer, JsonSerializerOptions.Web);
        }
        catch (JsonException ex)
        {
            return (good, [l.Pick("JSON illisible : ", "Unreadable JSON: ") + ex.Message]);
        }
        if (read?.Texts is not { Count: > 0 } written)
            return (good, [l.Pick("« texts » est vide : au moins « hook » et « background »", "\"texts\" is empty: at least \"hook\" and \"background\"")]);

        var originals = Texts(request.Quest, l);
        var (exact, people) = Names(request);
        var errors = new List<string>();
        foreach (var entry in written.OfType<TextJson>())
        {
            if (entry.Id is not { } id || !originals.TryGetValue(id, out var original))
            {
                errors.Add(l.Pick($"id inconnu « {entry.Id} »", $"unknown id \"{entry.Id}\""));
                continue;
            }
            var text = entry.Text?.Trim() ?? "";
            var found = new List<string>();
            if (text.Length == 0)
                found.Add(l.Pick("texte vide", "empty text"));
            else
            {
                var missing = exact.Where(n => original.Contains(n, StringComparison.Ordinal) && !text.Contains(n, StringComparison.OrdinalIgnoreCase))
                    .Concat(people.Where(n => original.Contains(n, StringComparison.Ordinal) && !Speaks(text, n)))
                    .Concat(ActionName().Matches(original).Select(m => m.Value).Where(a => !text.Contains(a, StringComparison.Ordinal)))
                    .Distinct().ToList();
                if (missing.Count > 0)
                    found.Add(l.Pick($"il manque {string.Join(", ", missing.Select(m => $"« {m} »"))}", $"{string.Join(", ", missing.Select(m => $"\"{m}\""))} missing"));
                var (before, after) = (Figures(original), Figures(text));
                if (before.Except(after).ToList() is { Count: > 0 } lost)
                    found.Add(l.Pick($"il manque les chiffres {string.Join(", ", lost)}", $"the figures {string.Join(", ", lost)} are missing"));
                if (after.Except(before).ToList() is { Count: > 0 } added)
                    found.Add(l.Pick($"chiffres ajoutés {string.Join(", ", added)} : aucune somme ni aucun DD nouveau (écris une durée en lettres)",
                        $"added figures {string.Join(", ", added)}: no new sum nor DC (write a duration in words)"));
                if (text.Length > MaxLength(original))
                    found.Add(l.Pick($"trop long : {text.Length} caractères, {MaxLength(original)} au plus", $"too long: {text.Length} characters, {MaxLength(original)} at most"));
            }
            if (found.Count == 0)
                good[id] = text;
            else
                errors.Add($"{id}{l.Pick(" : ", ": ")}{string.Join(" ; ", found)}");
        }
        return (good, errors);
    }

    /// <summary>What a text must go on naming: labels and places as they are written (the GM names them to the engine), people by name.</summary>
    private static (IReadOnlyList<string> Exact, IReadOnlyList<string> People) Names(QuestRewriteRequest request)
    {
        var (quest, l) = (request.Quest, request.Language);
        return ([.. quest.Scenes.SelectMany(s => s.PlannedRewards.Select(r => r.Label[l]).Concat(s.Encounters.Select(e => e.Label[l])))
                .Concat(quest.Scenes.Select(s => s.Location?.Name[l]).OfType<string>())
                .Concat(request.Setting.Locations.Select(p => p.Name[l])).Distinct()],
            [.. quest.Npcs.Select(n => n.Name[l]).Concat(request.Setting.Npcs.Select(n => n.Name[l])).Distinct()]);
    }

    /// <summary>The text names them, by their whole name or a part of it ("Lenoir" for "Casimir Lenoir").</summary>
    private static bool Speaks(string text, string name) => text.Contains(name, StringComparison.OrdinalIgnoreCase)
        || name.Split(' ', '-', '\'', '’').Any(part => part.Length >= 4 && Regex.IsMatch(text, $@"\b{Regex.Escape(part)}\b"));

    private static HashSet<string> Figures(string text) => [.. Figure().Matches(text).Select(m => m.Value)];

    [GeneratedRegex(@"\d+(?:[.,]\d+)?")]
    private static partial Regex Figure();

    /// <summary>GM actions named in a note (change_location, end_chapter…).</summary>
    [GeneratedRegex(@"\b[a-z]+(?:_[a-z]+)+\b")]
    private static partial Regex ActionName();

    private sealed record AnswerJson(IReadOnlyList<TextJson?>? Texts);

    private sealed record TextJson(string? Id, string? Text);

    private static JsonObject Schema(IReadOnlyList<string> ids) => Object(new JsonObject
    {
        ["texts"] = new JsonObject
        {
            ["type"] = "array",
            ["items"] = Object(new JsonObject
            {
                ["id"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. ids.Select(i => (JsonNode)JsonValue.Create(i))]) },
                ["text"] = new JsonObject { ["type"] = "string" },
            }),
        },
    });

    private static JsonObject Object(JsonObject properties) => new()
    {
        ["type"] = "object",
        ["properties"] = properties,
        ["required"] = new JsonArray([.. properties.Select(p => (JsonNode)JsonValue.Create(p.Key))]),
        ["additionalProperties"] = false,
    };

    public static string Instructions(Language l) => l.Pick(
        """
        Tu prépares une quête d'une partie de jeu de rôle en solo. Le joueur vient de l'accepter ; elle est déjà écrite, mais ses textes sont passe-partout. Réécris-les pour qu'elle semble née ici, dans cette partie : ce lieu et ses gens, la saison et l'heure, ce que le personnage a déjà fait, dit et promis, qui il est. Le maître du jeu la jouera ensuite d'après tes textes.

        Ce qui ne change pas :
        - L'intrigue : qui a fait quoi et pourquoi, ce que prouve chaque indice, comment éviter le combat, les deux issues du choix final et ce que chacune rapporte.
        - Le lieu de chaque scène, donné plus bas : la scène s'y passe et nulle part ailleurs, même si un texte parle d'un autre endroit.
        - Ce qui a été annoncé au joueur (titre, résumé, objectif), et les noms de personnes et de lieux de chaque texte : garde-les tels quels, comme les noms d'actions (change_location…) et de récompenses.
        - Le moment du paiement : une récompense annoncée est promise, et versée seulement quand un texte dit qu'elle est payée. Avant, l'argent ne change pas de mains : personne ne le pose sur la table, ne le tend ni ne l'avance.
        - Les nombres en chiffres (sommes, DD, effectifs) : tous gardés, aucun ajouté. Une durée s'écrit en lettres.

        Ce que tu peux faire :
        - Donner des causes et des détails concrets tirés de la partie : un événement déjà raconté qui explique le moment, une personne déjà rencontrée qui a vu quelque chose ou recommande le personnage, une réputation qui le précède, un détail du lieu.
        - Rendre les personnes de la quête plus vivantes : métier, habitudes, façon de parler, lien avec l'endroit.

        Règles :
        - Réponds par un unique objet JSON { "texts": [ { "id", "text" } ] }, tous les textes en français. Ne renvoie que les textes que tu changes, « hook » et « background » au moins ; les autres restent.
        - Deux ou trois liens justes avec la partie valent mieux que dix forcés. S'il s'est encore passé peu de chose, appuie-toi sur le lieu.
        - Ne contredis rien de ce qui est établi. N'invente aucun événement passé impliquant le personnage, ni ses sentiments. N'accuse d'aucun méfait une personne du monde et ne révèle aucun de ses secrets. Pas de nouvelle personne nommée.
        - Un même fait est dit dans plusieurs textes (vérité, secrets, indices, notes) : change-le partout ou nulle part.
        - « notes », « secret » et « background » s'adressent au maître du jeu : des consignes claires, pas un récit. À peu près la même longueur que l'original.
        """,
        """
        You prepare a quest of a solo roleplaying game. The player has just accepted it; it is already written, but its texts would fit anywhere. Rewrite them so that it seems born here, in this game: this place and its people, the season and the hour, what the character already did, said and promised, who they are. The game master then plays it from your texts.

        What does not change:
        - The plot: who did what and why, what each clue proves, how to avoid the fight, the two ways of the final choice and what each one pays.
        - The place of each scene, given below: the scene happens there and nowhere else, even if a text speaks of another spot.
        - What the player was told (title, summary, goal), and the names of people and places in each text: keep them as they are, like the names of actions (change_location…) and of rewards.
        - When the pay comes: an announced reward is promised, and handed over only where a text says it is paid. Until then no money changes hands: nobody lays it on the table, holds it out or advances it.
        - Numbers in figures (sums, DCs, headcounts): all kept, none added. Write a duration in words.

        What you may do:
        - Give concrete causes and details taken from the game: an event already told that explains why now, someone already met who saw something or vouches for the character, a reputation that goes before them, a detail of the place.
        - Make the people of the quest more alive: trade, habits, way of speaking, tie to the place.

        Rules:
        - Answer with a single JSON object { "texts": [ { "id", "text" } ] }, every text in English. Send only the texts you change, "hook" and "background" at least; the others stay.
        - Two or three fitting ties to the game are worth more than ten forced ones. If little has happened yet, rely on the place.
        - Contradict nothing that is established. Invent no past event involving the character, nor their feelings. Accuse no one of the world of any wrong, and reveal none of their secrets. No new named person.
        - The same fact is told in several texts (truth, secrets, clues, notes): change it everywhere or nowhere.
        - "notes", "secret" and "background" speak to the game master: clear instructions, not a tale. About the same length as the original.
        """);

    /// <summary>The setting, the player's wishes, the hero, the world around them, the story so far and the latest exchanges.</summary>
    /// <param name="quest">The quest accepted; null while none is.</param>
    /// <param name="recent">The latest exchanges, before the player left with the quest.</param>
    public static string Describe(GameSession session, IPlayerCharacter hero, Adventure? quest, IReadOnlyList<string> recent)
    {
        var l = session.Language;
        var sb = new StringBuilder();
        if (GmPrompts.DescribeSetting(session) is { Length: > 0 } setting)
            sb.AppendLine(setting);
        if (SessionZero.Section(session, l, hero.Name) is { Length: > 0 } wishes)
            sb.AppendLine(wishes);
        sb.AppendLine(l.Pick($"## Le personnage : {hero.Name}", $"## The character: {hero.Name}")).AppendLine(hero.Describe()[l]).AppendLine();
        sb.AppendLine(l.Pick("## Monde", "## World"));
        sb.AppendLine(l.Pick("Moment : ", "Time: ") + World.GameTime.Describe(session.Story.Time)[l] + ".");
        IReadOnlyList<string> context = [.. recent, .. quest is null ? Array.Empty<string>() : [quest.Summary[l], quest.Hook[l]]];
        sb.AppendLine(GmPrompts.DescribeWorld(session.World, l, session.Story.CurrentChapter.Number, context));
        if (GmPrompts.DescribeStory(session, l) is { Length: > 0 } story)
            sb.AppendLine(l.Pick("## L'histoire jusqu'ici", "## The story so far")).AppendLine(story);
        if (recent.Count > 0)
            sb.AppendLine(l.Pick("## Derniers échanges", "## Latest exchanges")).AppendLine(string.Join("\n", recent));
        return sb.ToString().TrimEnd();
    }

    /// <summary>The brief and the scenes' frame, which stay, then the texts to rewrite.</summary>
    private static string QuestSection(QuestRewriteRequest request, Language l)
    {
        var quest = request.Quest;
        var sb = new StringBuilder();
        sb.AppendLine(l.Pick("## La quête, ce qui reste tel quel", "## The quest, what stays as it is"));
        sb.AppendLine(l.Pick($"Titre : {quest.Title[l]}. Annoncé au joueur : {quest.Summary[l]}", $"Title: {quest.Title[l]}. Told to the player: {quest.Summary[l]}"));
        foreach (var npc in quest.Npcs)
            sb.AppendLine($"- {npc.Id}{l.Pick(" : ", ": ")}{npc.Name[l]}");
        foreach (var scene in quest.Scenes)
        {
            sb.AppendLine($"- {scene.Id}{l.Pick(" : ", ": ")}{l.Pick("« ", "\"")}{scene.Title[l]}{l.Pick(" »", "\"")}, {l.Pick("lieu", "place")}{l.Pick(" : ", ": ")}{PlaceOf(scene)}. {scene.Goal[l]}");
            for (int i = 0; i < scene.Checks.Count; i++)
                sb.AppendLine($"  - success{i + 1}{l.Pick(" : ", ": ")}{scene.Checks[i].Action[l]}");
        }
        sb.AppendLine().AppendLine(l.Pick("## Textes à réécrire, par id", "## Texts to rewrite, by id"));
        foreach (var (id, text) in Texts(quest, l))
            sb.AppendLine($"[{id}] {text}");
        return sb.ToString().TrimEnd();

        string PlaceOf(AdventureScene scene) => scene.Location?.Name[l] ?? (scene.Place is { } id ? request.Setting.FindLocation(id)?.Name[l] : null) ?? "-";
    }
}
