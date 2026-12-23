using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Rpg.AI;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Settings;

/// <summary>What the author model is given to write the people of the hero's introduction.</summary>
/// <param name="Taken">Names of the content the new people must not take (the adventures' NPCs, met later or never).</param>
/// <param name="Material">The setting, the start of the game and the hero, as text.</param>
public sealed record IntroductionRequest(string Hero, HeroOrigin Origin, WorldState World, IReadOnlyList<string> Taken, string Material, Language Language);

/// <summary>Someone of the hero's introduction: a parent, the one who summoned them.</summary>
/// <param name="Existing">Already in the world (a summoner the player named after someone of the setting): only their tie is new.</param>
public sealed record IntroductionPerson(string Name, string Tie, string Description, NpcAttitude Attitude, Location? Place, bool Alive, string? Secret, Npc? Existing = null);

/// <param name="Story">What happened before the game, as the hero knows it, in a sentence or two; null: nothing more.</param>
public sealed record Introduction(IReadOnlyList<IntroductionPerson> People, string? Story);

public sealed record IntroductionGeneration(Introduction? Introduction, int Attempts, IReadOnlyList<string> Errors);

/// <summary>
/// Writes the people the hero's introduction needs (<see cref="HeroOrigin"/>): the family of a native or a reincarnated hero, the
/// summoner of a summoned one. The author model (<see cref="ModelRole.Author"/>) answers JSON the engine checks; errors go back
/// to it up to <c>maxCorrections</c>. A transported hero knows nobody: nothing to write.
/// </summary>
public static class IntroductionGenerator
{
    public const int DefaultMaxCorrections = 1, MaxPeople = 4;

    /// <summary>The hero's introduction has people of its own.</summary>
    public static bool Needed(HeroOrigin? origin) => origin is { Kind: not HeroOriginKind.Transported };

    public static async Task<IntroductionGeneration> GenerateAsync(ILlmProvider author, IntroductionRequest request,
        int maxCorrections = DefaultMaxCorrections, CancellationToken cancellationToken = default)
    {
        var messages = new List<LlmMessage> { LlmMessage.System(Instructions(request)), LlmMessage.User(request.Material) };
        var schema = new LlmJsonSchema("introduction", JsonSerializer.SerializeToElement(Schema(request)));
        for (int attempt = 1; ; attempt++)
        {
            var response = await author.CompleteAsync(new LlmRequest([.. messages]) { JsonSchema = schema }, cancellationToken);
            var (introduction, errors) = Check(response.Content, request);
            if (introduction is not null || attempt > maxCorrections)
                return new IntroductionGeneration(introduction, attempt, errors);
            messages.Add(LlmMessage.Assistant(response.Content));
            messages.Add(LlmMessage.User(ContentAuthoring.Correction(request.Language, errors)));
        }
    }

    /// <summary>Reads and checks an answer: the introduction, or the errors for the model.</summary>
    public static (Introduction? Introduction, IReadOnlyList<string> Errors) Check(string answer, IntroductionRequest request)
    {
        var l = request.Language;
        AnswerJson? read;
        try
        {
            read = JsonSerializer.Deserialize<AnswerJson>(ContentAuthoring.ExtractJson(answer) ?? answer, JsonSerializerOptions.Web);
        }
        catch (JsonException ex)
        {
            return (null, [l.Pick("JSON illisible : ", "Unreadable JSON: ") + ex.Message]);
        }

        var written = (read?.People ?? []).OfType<PersonJson>().ToList();
        var errors = new List<string>();
        if (written.Count is 0 or > MaxPeople)
            errors.Add(l.Pick($"« people » : de 1 à {MaxPeople} personnes", $"\"people\": 1 to {MaxPeople} people"));
        var people = new List<IntroductionPerson>();
        foreach (var person in written)
        {
            if (Text(person.Name) is not { } name || Text(person.Tie) is not { } tie || Text(person.Description) is not { } description)
            {
                errors.Add(l.Pick("chaque personne a « name », « tie » et « description »", "each person has \"name\", \"tie\" and \"description\""));
                continue;
            }
            if (WorldState.SameName(name, request.Hero) || people.Any(p => WorldState.SameName(p.Name, name)))
            {
                errors.Add(l.Pick($"« {name} » est déjà le nom du personnage ou d'une autre personne : un nom chacun", $"\"{name}\" is already the character's name or another person's: one name each"));
                continue;
            }
            // Someone of the setting may have summoned the hero; nobody of the setting becomes a parent of theirs.
            var existing = request.World.FindNpc(name);
            var summoned = request.Origin.Kind == HeroOriginKind.Summoned;
            if (existing is not null ? !summoned || existing.Companion : request.Taken.Any(t => WorldState.SameName(t, name)))
            {
                errors.Add(l.Pick($"« {name} » est déjà quelqu'un d'autre dans ce monde : choisis un autre nom", $"\"{name}\" is already someone else in this world: choose another name"));
                continue;
            }
            Location? place = null;
            if (Text(person.Place) is { } where && (place = request.World.FindLocation(where)) is null)
            {
                errors.Add(l.Pick($"lieu inconnu « {where} » : le nom exact d'un lieu de la liste, ou \"\"", $"unknown place \"{where}\": the exact name of a listed place, or \"\""));
                continue;
            }
            var attitude = Enum.GetValues<NpcAttitude>().Cast<NpcAttitude?>()
                .FirstOrDefault(a => WorldState.SameName(WorldActions.Label(a!.Value)[l], person.Attitude ?? "")) ?? NpcAttitude.Friendly;
            people.Add(new IntroductionPerson(existing?.Name ?? name, tie.TrimEnd('.'), description, attitude, place, person.Alive ?? true, Text(person.Secret), existing));
        }
        return errors.Count == 0 ? (new Introduction(people, Text(read?.Story)), []) : (null, errors);
    }

    private static string? Text(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private sealed record AnswerJson(IReadOnlyList<PersonJson?>? People, string? Story);

    private sealed record PersonJson(string? Name, string? Tie, string? Description, string? Attitude, string? Place, bool? Alive, string? Secret);

    private static JsonNode Schema(IntroductionRequest request)
    {
        static JsonObject Text() => new() { ["type"] = "string" };
        static JsonObject OneOf(IEnumerable<string> values) =>
            new() { ["type"] = "string", ["enum"] = new JsonArray([.. values.Distinct().Select(v => (JsonNode)JsonValue.Create(v))]) };
        static JsonObject Object(JsonObject properties) => new()
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = new JsonArray([.. properties.Select(p => (JsonNode)JsonValue.Create(p.Key))]),
            ["additionalProperties"] = false,
        };
        return Object(new JsonObject
        {
            ["people"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = Object(new JsonObject
                {
                    ["name"] = Text(),
                    ["tie"] = Text(),
                    ["description"] = Text(),
                    ["attitude"] = OneOf(Enum.GetValues<NpcAttitude>().Select(a => WorldActions.Label(a)[request.Language])),
                    ["place"] = OneOf(["", .. request.World.Locations.Select(p => p.Name)]),
                    ["alive"] = new JsonObject { ["type"] = "boolean" },
                    ["secret"] = Text(),
                }),
            },
            ["story"] = Text(),
        });
    }

    public static string Instructions(IntroductionRequest request)
    {
        var l = request.Language;
        var (hero, origin) = (request.Hero, request.Origin);
        var who = origin.Kind == HeroOriginKind.Summoned
            ? l.Pick(
                $"{hero} vient de notre monde moderne : quelqu'un l'a invoqué. Qui et pourquoi, selon le joueur : « {origin.Detail} ». Écris la ou les personnes de cette invocation, 1 ou 2 (celle qui l'a accomplie, et celle qui l'a voulue si c'est une autre), fidèles à ces mots ; un nom donné par le joueur est gardé tel quel. Si c'est quelqu'un qui existe déjà dans ce monde, reprends son nom exact. Elles étaient là à l'arrivée : leur lieu est celui du début de la partie, sauf si les mots du joueur disent autre chose.",
                $"{hero} comes from our modern world: someone summoned them. Who and why, in the player's words: \"{origin.Detail}\". Write the person or people of that summoning, 1 or 2 (the one who performed it, and the one who wanted it if someone else), true to those words; a name given by the player is kept as is. If it is someone who already exists in this world, use their exact name. They were there at the arrival: their place is where the game begins, unless the player's words say otherwise.")
            : l.Pick(
                $"{hero} est né et a grandi dans ce monde. Écris sa famille proche : ses deux parents (vivants ou morts), et au plus deux autres proches (frère, sœur, aïeul) s'ils apportent quelque chose. Même peuple que {hero}, et le métier des parents que dit sa fiche.",
                $"{hero} was born and grew up in this world. Write their close family: both parents (alive or dead), and at most two other relatives (brother, sister, grandparent) if they bring something. Same people as {hero}, and the parents' trade its sheet gives.")
                + (origin.Kind == HeroOriginKind.Reincarnated ? l.Pick(
                    $" {hero} garde la mémoire d'une vie d'avant, dans notre monde moderne : sa famille l'ignore (rien dans les fiches ne le dit, sauf peut-être dans « secret » : ce qu'un proche a remarqué d'étrange).",
                    $" {hero} remembers a former life, in our modern world: their family does not know (nothing in the records says so, except perhaps in \"secret\": what a relative noticed as odd).") : "");
        return l.Pick(
            $"""
            Tu prépares le début d'une partie de jeu de rôle en solo : tu écris les personnes de l'introduction du personnage, pour que le maître du jeu les retrouve tout au long de la campagne.

            {who}

            Règles :
            - Réponds par un unique objet JSON, selon le schéma. Tous les textes en français.
            - « name » : un nom propre dans le ton du monde, que personne n'y porte déjà. « tie » : leur lien avec {hero}, en quelques mots (« sa mère », « la prêtresse qui l'a invoqué »).
            - « description » : une ou deux phrases que le personnage connaît (apparence, caractère, métier). « attitude » : envers {hero}.
            - « place » : le nom exact d'un lieu de la liste où cette personne vit ou se trouve ; "" si aucun ne convient. N'invente pas de lieu.
            - « alive » : false pour une personne morte. « secret » : pour le maître du jeu seul, ce que {hero} ignore d'elle ; "" le plus souvent.
            - « story » : une ou deux phrases sur ce qui s'est passé avant la partie et que {hero} sait (son enfance, l'invocation), sans rien décider de ses sentiments ni de ses choix.
            - Reste modeste et fidèle au monde : ni lignée cachée, ni pouvoir, ni richesse, ni objet donné ; ne contredis ni ne révèle l'intrigue des aventures.
            """,
            $"""
            You prepare the start of a solo roleplaying game: you write the people of the character's introduction, so that the game master finds them again all along the campaign.

            {who}

            Rules:
            - Answer with a single JSON object, following the schema. Every text in English.
            - "name": a proper name in the tone of the world, that nobody there already has. "tie": their tie to {hero}, in a few words ("their mother", "the priestess who summoned them").
            - "description": one or two sentences the character knows (looks, temper, trade). "attitude": towards {hero}.
            - "place": the exact name of a listed place where this person lives or is; "" when none fits. Do not invent a place.
            - "alive": false for a dead person. "secret": for the game master only, what {hero} does not know about them; "" most of the time.
            - "story": one or two sentences on what happened before the game and that {hero} knows (their childhood, the summoning), deciding nothing of their feelings or choices.
            - Stay modest and true to the world: no hidden lineage, power, wealth or item given; neither contradict nor reveal the plot of the adventures.
            """);
    }

    /// <summary>The setting, the player's wishes, the start of the game, the places and names of the world, the hero.</summary>
    public static string Describe(GameSession session, IPlayerCharacter hero, Adventures.Adventure? adventure)
    {
        var l = session.Language;
        var world = session.World;
        var sb = new StringBuilder();
        if (GmPrompts.DescribeSetting(session) is { Length: > 0 } setting)
            sb.AppendLine(setting);
        if (SessionZero.Section(session, l, hero.Name) is { Length: > 0 } wishes)
            sb.AppendLine(wishes);
        sb.AppendLine(l.Pick("## Début de la partie", "## Start of the game"));
        if (session.Premise is { } premise)
            sb.AppendLine(l.Pick("Voulu par le joueur : ", "Wanted by the player: ") + premise);
        if (adventure is not null)
            sb.AppendLine(l.Pick($"Première aventure : {adventure.Title[l]}. {adventure.Hook[l]}", $"First adventure: {adventure.Title[l]}. {adventure.Hook[l]}"));
        if (world.CurrentLocation is { } here)
            sb.AppendLine(l.Pick($"Lieu : {here.Name} — {here.Description}", $"Place: {here.Name} — {here.Description}"));
        if (world.Locations.Count > 0)
            sb.AppendLine(l.Pick("Lieux du monde : ", "Places of the world: ")
                + string.Join(" ; ", world.Locations.Select(p => world.LocationById(p.ParentId) is { } parent ? $"{p.Name} ({parent.Name})" : p.Name)));
        if (world.Npcs.Count > 0)
            sb.AppendLine(l.Pick("Personnes qui existent déjà : ", "People who already exist: ") + string.Join(" ; ", world.Npcs.Select(n => n.Name)));
        sb.AppendLine().AppendLine(l.Pick($"## Le personnage : {hero.Name}", $"## The character: {hero.Name}"));
        sb.AppendLine(hero.Describe()[l]);
        return sb.ToString().TrimEnd();
    }
}
