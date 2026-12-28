using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.AI;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// What the player attempts in their message, sorted by kind (<see cref="GmIntent"/>) by the game master's model in a short call
/// of its own (option <see cref="GameEngineOptions.ReadIntents"/>), for the nets that look for what an answer forgot. Never asked
/// inside the GM's answer: with one more field there, Qwen4 35B A3B lost a third of a point at the bench (2026-12-27).
/// </summary>
internal sealed class IntentReader(GameEngine engine) : EnginePart(engine)
{
    /// <summary>The name of the answer's schema: it tells the call apart (reports, game masters without a model).</summary>
    public const string SchemaName = "player_intents";

    /// <summary>The latest input read, with its intents: the calls after a roll look at the same input again.</summary>
    private (string Input, IReadOnlyList<GmIntent>? Intents)? _latest;

    /// <summary>The value of "order" when the intent tells a companion to do nothing.</summary>
    private const string NoOrder = "none";

    /// <summary>
    /// The answer's schema: a text and a kind for each intent; when companions go along, who does it and, for words said to a
    /// companion, the kind of what they are told to do.
    /// </summary>
    /// <param name="members">The names of the party's members, the player's character first.</param>
    public static LlmJsonSchema Schema(IReadOnlyList<string> members)
    {
        var properties = new JsonObject();
        if (members.Count > 1)
            properties["by"] = GmSchema.Enum(members);
        properties["text"] = GmSchema.String();
        properties["kind"] = GmSchema.Enum(GmIntent.Kinds.Select(k => k.Kind));
        if (members.Count > 1)
            properties["order"] = GmSchema.Enum([NoOrder, .. GmIntent.Kinds.Select(k => k.Kind)]);
        return new LlmJsonSchema(SchemaName, JsonSerializer.SerializeToElement(new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["intents"] = new JsonObject
                {
                    ["type"] = "array",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["required"] = new JsonArray([.. properties.Select(p => (JsonNode)p.Key)]),
                        ["properties"] = properties,
                        ["additionalProperties"] = false,
                    },
                    ["minItems"] = 1,
                    ["maxItems"] = 4,
                },
            },
            ["required"] = new JsonArray("intents"),
            ["additionalProperties"] = false,
        }));
    }

    /// <summary>The instructions of the call: the kinds and what they mean, and who may act when companions go along.</summary>
    /// <param name="members">The names of the party's members, the player's character first.</param>
    public static string Instructions(Language l, IReadOnlyList<string> members)
    {
        var text = l.Pick(
            "Tu lis le message d'un joueur de jeu de rôle solo. « intents » : une entrée par chose que tente son personnage maintenant, dans l'ordre. « text » : en quelques mots, en gardant les noms (objet, sort, lieu, personne). « kind » : ce que fait le personnage, pas les mots employés.",
            "You read the message of a player of a solo roleplaying game. \"intents\": one entry per thing their character attempts now, in order. \"text\": in a few words, keeping the names (object, spell, place, person). \"kind\": what the character does, not the words used.") + "\n";
        if (members.Count > 1)
        {
            var (hero, first, others) = (members[0], members[1], string.Join(", ", members.Skip(1)));
            text += l.Pick(
                $"« by » : qui le fait. Le joueur joue {hero} ; avec {hero} : {others}. Un ordre donné à l'un d'eux (« {first}, ouvre la porte ») est une entrée faite par lui ; lui poser une question ou lui demander son avis, c'est « talk », fait par {hero}.",
                $"\"by\": who does it. The player plays {hero}; with {hero}: {others}. An order given to one of them (\"{first}, open the door\") is an entry done by them; asking them a question or their opinion is \"talk\", done by {hero}.") + "\n";
            // Qwen4 35B A3B takes most orders for talk, whatever "by" is told to be (trials of 2026-12-27 and 28): it is asked what the talk orders.
            text += l.Pick(
                $"« order » : pour un « talk » où {hero} dit à l'un d'eux de faire quelque chose maintenant (« je demande à {first} d'ouvrir la porte »), ce que ce compagnon doit faire, parmi les mêmes sortes. « {NoOrder} » pour tout le reste : une question, un avis, une chose déjà faite, quelqu'un d'autre qu'eux.",
                $"\"order\": for a \"talk\" in which {hero} tells one of them to do something now (\"I ask {first} to open the door\"), what that companion is to do, among the same kinds. \"{NoOrder}\" for all the rest: a question, an opinion, something already done, someone other than them.") + "\n";
        }
        return text + string.Join("\n", GmIntent.Kinds.Select(k => $"- {k.Kind}: {k.Meaning[l]}"));
    }

    /// <summary>
    /// The kinds of what <paramref name="playerInput"/> attempts; null when they are not known (option off, a model that failed
    /// or answered something else): the nets that look for them then stay quiet. Never blocks the game.
    /// </summary>
    public async Task<IReadOnlyList<GmIntent>?> ReadAsync(string playerInput, CancellationToken cancellationToken)
    {
        if (!Options.ReadIntents)
            return null;
        IReadOnlyList<GmIntent>? intents = null;
        IReadOnlyList<string> members = [Character.Name, .. Party.Living.Where(m => !m.IsHero).Select(m => m.Name)];
        try
        {
            intents = Parse((await Models.For(ModelRole.GameMaster).CompleteAsync(new LlmRequest([LlmMessage.System(Instructions(Language, members)), LlmMessage.User(playerInput)])
            {
                JsonSchema = Schema(members),
                Temperature = 0,
                MaxTokens = 260,
            }, cancellationToken)).Content, members);
        }
        catch (LlmException)
        {
        }
        _latest = (playerInput, intents);
        return intents;
    }

    /// <summary>The intents of the player's latest input when they were read, without asking again; else null.</summary>
    public IReadOnlyList<GmIntent>? OfLatestInput() =>
        _latest is { } latest && Scene.Transcript.LastOrDefault(e => e.Role == TranscriptRole.Player)?.Content == latest.Input ? latest.Intents : null;

    /// <summary>
    /// An order given to a companion is what they do: the talk becomes a deed of its kind, done by the companion its text names
    /// first. Naming none ("asks Hobb to light a torch"), it stays talk.
    /// </summary>
    private static GmIntent Ordered(GmIntent talk, string kind, IReadOnlyList<string> members)
    {
        if (talk.Kind != GmIntent.Talk)
            return talk;
        var words = TextKeys.Words(talk.Text).ToList();
        var companion = members.Skip(1).Select(m => (Name: m, At: TextKeys.Words(m).FirstOrDefault() is { } first ? words.IndexOf(first) : -1))
            .Where(m => m.At >= 0).OrderBy(m => m.At).Select(m => m.Name).FirstOrDefault();
        return companion is null ? talk : talk with { Kind = kind, By = companion };
    }

    /// <summary>The intents of an answer; null when it cannot be read, or holds an entry without a text or a known kind.</summary>
    /// <param name="members">The names of the party's members, the player's character first: who may act.</param>
    public static IReadOnlyList<GmIntent>? Parse(string content, IReadOnlyList<string> members)
    {
        int start = content.IndexOf('{'), end = content.LastIndexOf('}');
        if (start < 0 || end < start)
            return null;
        try
        {
            using var answer = JsonDocument.Parse(content[start..(end + 1)]);
            var intents = answer.RootElement.GetProperty("intents").EnumerateArray()
                .Select(i => new GmIntent(i.GetProperty("text").GetString()?.Trim() ?? "", i.GetProperty("kind").GetString() ?? "",
                    i.TryGetProperty("by", out var by) && by.GetString() is { } name ? members.Skip(1).FirstOrDefault(m => WorldState.SameName(m, name)) : null) is var intent
                    && i.TryGetProperty("order", out var order) && order.GetString() is { } told and not NoOrder ? Ordered(intent, told, members) : intent).ToList();
            return intents.Count > 0 && intents.All(i => i.Text.Length > 0 && GmIntent.Kinds.Any(k => k.Kind == i.Kind)) ? intents : null;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }
}
