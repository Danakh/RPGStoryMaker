using System.Text;
using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.Settings;

/// <summary>An idea for a step, for the player to choose from: it gives nothing away.</summary>
public sealed record StepIdea(string Title, string Pitch);

/// <summary>A step written or refused.</summary>
/// <param name="Draft">The draft with the step; unchanged when it was refused.</param>
/// <param name="Errors">Why it was refused; empty when it is in the draft.</param>
/// <param name="Attempts">Model calls made; 0 for a step the player wrote.</param>
public sealed record StepResult(CampaignDraft Draft, IReadOnlyList<string> Errors, int Attempts = 0)
{
    public bool Accepted => Errors.Count == 0;
}

/// <summary>
/// An open campaign written in short steps (<see cref="CampaignStep"/>): for each one the player picks an idea of the author model, writes it
/// themselves, or leaves it to the model. A step is checked against the ones before it, and only that step is asked for again.
/// </summary>
public static class CampaignAssistant
{
    public const int IdeasOffered = 3;

    private sealed record IdeaList(IReadOnlyList<StepIdea> Ideas);

    /// <summary>A step the player wrote, as JSON.</summary>
    public static StepResult Write(CampaignDraft draft, CampaignStep step, string text, IGameRules rules, SettingLibrary library, StepAuthor author = StepAuthor.Player)
    {
        CheckOrder(draft, step);
        if (ContentAuthoring.ExtractJson(text) is not { } json)
            return new(draft, ["No JSON object found: answer with a single ```json block."]);
        CampaignDraft written;
        IReadOnlyList<string> problems;
        try
        {
            if (JsonSerializer.Deserialize(json, CampaignSteps.TypeOf(step), ContentAuthoring.ImportJsonOptions) is not { } part)
                return new(draft, ["Empty content."]);
            written = draft.With(new DraftStep(step, author, JsonSerializer.Serialize(part, CampaignSteps.TypeOf(step), Adventures.Adventure.PlayerJsonOptions)));
            problems = CampaignSteps.Problems(written, step, rules, library);
        }
        catch (JsonException ex)
        {
            return new(draft, [$"Invalid JSON: {ex.Message}"]);
        }
        return problems.Count > 0 ? new(draft, problems) : new(written, []);
    }

    /// <summary>The author model writes a step; its errors are sent back to it.</summary>
    /// <param name="wish">What the player asks for, or the idea they picked; null: the model is free.</param>
    public static async Task<StepResult> GenerateAsync(ILlmProvider model, CampaignDraft draft, CampaignStep step, string? wish, IGameRules rules, SettingLibrary library,
        bool useSchema = true, int maxCorrections = ContentGenerator.DefaultMaxCorrections, CancellationToken cancellationToken = default)
    {
        CheckOrder(draft, step);
        var messages = new List<LlmMessage> { LlmMessage.User(Prompt(draft, step, wish, rules, library)) };
        var schema = useSchema ? new LlmJsonSchema($"campaign_{step.ToString().ToLowerInvariant()}", JsonSerializer.SerializeToElement(Schema(step, rules))) : null;
        for (int attempt = 1; ; attempt++)
        {
            var response = await model.CompleteAsync(new LlmRequest([.. messages]) { JsonSchema = schema }, cancellationToken);
            var result = Write(draft, step, response.Content, rules, library, StepAuthor.Model) with { Attempts = attempt };
            if (result.Accepted || attempt > maxCorrections)
                return result;
            messages.Add(LlmMessage.Assistant(response.Content));
            messages.Add(LlmMessage.User(ContentAuthoring.Correction(draft.Written, result.Errors)));
        }
    }

    /// <summary>A few ideas for a step. An answer that cannot be read gives none.</summary>
    public static async Task<IReadOnlyList<StepIdea>> IdeasAsync(ILlmProvider model, CampaignDraft draft, CampaignStep step, string? wish, IGameRules rules, SettingLibrary library,
        CancellationToken cancellationToken = default)
    {
        CheckOrder(draft, step);
        var l = draft.Written;
        var sb = new StringBuilder(Context(draft, step, wish, rules, library));
        sb.AppendLine().AppendLine(l.Pick(
            $$"""
            ## Ta réponse
            N'écris pas encore cette étape : propose {{IdeasOffered}} idées très différentes entre lesquelles le joueur choisira. C'est lui qui jouera la campagne : chaque idée donne envie sans rien révéler de ce qu'il doit découvrir (ni secret, ni traître, ni retournement).
            Réponds uniquement par un objet JSON : { "ideas": [{ "title": quelques mots, "pitch": une ou deux phrases }] }.
            """,
            $$"""
            ## Your answer
            Do not write this step yet: suggest {{IdeasOffered}} very different ideas for the player to choose from. They will play the campaign: each idea is enticing and gives away nothing they are to discover (no secret, no traitor, no twist).
            Answer only with a JSON object: { "ideas": [{ "title": a few words, "pitch": one or two sentences }] }.
            """));
        var response = await model.CompleteAsync(new LlmRequest([LlmMessage.User(sb.ToString())])
        {
            JsonSchema = new LlmJsonSchema("campaign_ideas", JsonSerializer.SerializeToElement(ContentAuthoring.SchemaOf(typeof(IdeaList), null))),
        }, cancellationToken);
        try
        {
            return ContentAuthoring.ExtractJson(response.Content) is { } json && JsonSerializer.Deserialize<IdeaList>(json, Adventures.Adventure.PlayerJsonOptions) is { Ideas: { } ideas }
                ? [.. ideas.Where(i => !string.IsNullOrWhiteSpace(i?.Pitch)).Take(IdeasOffered)] : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>The finished campaign, checked like any content; saved by the caller (<see cref="ContentAuthoring.Save"/>).</summary>
    /// <exception cref="LocalizedException">A step is missing or no longer agrees with the ones before it.</exception>
    public static ContentImport Finish(CampaignDraft draft, IGameRules rules, SettingLibrary library)
    {
        if ((draft.Next ?? CampaignSteps.All.Where(s => CampaignSteps.Problems(draft, s, rules, library).Count > 0).Select(s => (CampaignStep?)s).FirstOrDefault()) is { } left)
            throw new LocalizedException($"Étape à écrire ou à reprendre : {CampaignSteps.Name(left).French}.", $"Step to write or go over again: {CampaignSteps.Name(left).English}.");
        var campaign = CampaignSteps.Assemble(draft, rules, library)!;
        return ContentAuthoring.Import(ContentKind.Campaign, JsonSerializer.Serialize(campaign, Adventures.Adventure.PlayerJsonOptions), draft.Written, rules, library);
    }

    public static System.Text.Json.Nodes.JsonNode Schema(CampaignStep step, IGameRules rules) => ContentAuthoring.WithoutMaps(ContentAuthoring.SchemaOf(CampaignSteps.TypeOf(step), rules));

    /// <summary>A step only refers to the ones before it.</summary>
    private static void CheckOrder(CampaignDraft draft, CampaignStep step)
    {
        if (draft.Next is { } next && next < step)
            throw new LocalizedException($"Écrivez d'abord l'étape « {CampaignSteps.Name(next).French} ».", $"Write the step \"{CampaignSteps.Name(next).English}\" first.");
    }

    public static string Prompt(CampaignDraft draft, CampaignStep step, string? wish, IGameRules rules, SettingLibrary library)
    {
        var l = draft.Written;
        var sb = new StringBuilder(Context(draft, step, wish, rules, library));
        sb.AppendLine().AppendLine(l.Pick("## Règles d'écriture", "## Writing rules")).AppendLine(ContentAuthoring.Rules(ContentKind.Campaign, l));
        sb.AppendLine().AppendLine(l.Pick("## Les champs d'une campagne (n'écris que ceux du schéma de cette étape)", "## The fields of a campaign (write only those of this step's schema)"))
            .AppendLine(ContentAuthoring.Description(ContentKind.Campaign, l));
        // Recruits and creatures are the system's; the other steps have no use for its guide.
        if (step >= CampaignStep.Companions && rules.AuthoringGuide[l] is { Length: > 0 } guide)
            sb.AppendLine().AppendLine(l.Pick("## Système de règles", "## Rule system")).AppendLine(guide.TrimEnd());
        sb.AppendLine().AppendLine(l.Pick("## Format de cette étape (schéma JSON)", "## Format of this step (JSON schema)"));
        ContentAuthoring.AppendJson(sb, Schema(step, rules), indented: false);
        sb.AppendLine().AppendLine(l.Pick("Réponds uniquement par l'objet JSON de cette étape, dans un seul bloc ```json, sans \"language\".",
            "Answer only with this step's JSON object, in a single ```json block, without \"language\"."));
        return sb.ToString();
    }

    /// <summary>What the model must know for any answer about a step: the game, the world, the campaign so far, the step, the player's wish.</summary>
    private static string Context(CampaignDraft draft, CampaignStep step, string? wish, IGameRules rules, SettingLibrary library)
    {
        var l = draft.Written;
        var sb = new StringBuilder();
        sb.AppendLine(l.Pick(
            $"Tu écris, étape par étape, une campagne ouverte pour un jeu de rôle en solo : un moteur de règles ({rules.Name[l]}) arbitre tout ce qui est mécanique et une IA joue le maître du jeu (MJ) en s'appuyant sur ce contenu. Le héros vit dans une ville, choisit ses quêtes et marche vers un but lointain, dans un monde qui bouge sans lui et réagit à ce qu'il fait. Tout doit se répondre : une histoire cohérente vaut mieux que beaucoup d'éléments.",
            $"You write, step by step, an open campaign for a solo roleplaying game: a rules engine ({rules.Name[l]}) arbitrates everything mechanical and an AI plays the game master (GM) relying on this content. The hero lives in a town, chooses their quests and walks toward a distant goal, in a world that moves without them and answers what they do. Everything must tie together: a coherent story is worth more than many elements."));
        sb.AppendLine().AppendLine(l.Pick("## Le monde", "## The world"));
        ContentAuthoring.AppendJson(sb, ContentAuthoring.ToLanguage(ContentAuthoring.WithoutMaps(ContentAuthoring.Serialize(library.FindWorld(draft.World))), l), indented: false);
        var before = draft with { Steps = [.. draft.Steps.Where(s => s.Step < step)] };
        if (before.Steps.Count > 0)
        {
            sb.AppendLine().AppendLine(l.Pick("## La campagne jusqu'ici (décidée : appuie-toi dessus, par ses ids, sans la réécrire)", "## The campaign so far (settled: build on it, by its ids, without writing it again)"));
            foreach (var written in before.Steps)
                sb.AppendLine($"### {CampaignSteps.Name(written.Step)[l]}").AppendLine(written.Json);
        }
        if (step == CampaignStep.Concept)
        {
            var adventures = library.Adventures.Where(a => a.Supports(l) && (a.World is null || a.World == draft.World)).ToList();
            sb.AppendLine().AppendLine(l.Pick("## Aventures existantes (\"quests\" facultatif : celles que la ville peut proposer ; n'en prends que si elles servent la campagne)",
                "## Existing adventures (optional \"quests\": those the town may offer; take some only if they serve the campaign)"));
            foreach (var adventure in adventures)
                sb.AppendLine($"- {adventure.Id}: {adventure.Title[l]} ({adventure.Level}) — {adventure.Summary[l]}");
            if (rules.Quests is null)
                sb.AppendLine(l.Pick("Ce système n'a pas de quêtes génériques : il faut au moins une de ces aventures.", "This system has no generic quests: at least one of these adventures is needed."));
        }
        if (step == CampaignStep.Events && rules.Quests is { } quests)
            sb.AppendLine().AppendLine(l.Pick("## Quêtes génériques (\"frame\")", "## Generic quests (\"frame\")")).AppendLine(string.Join(", ", quests.Frames.Select(f => f.Id)));
        sb.AppendLine().AppendLine($"## {l.Pick("L'étape", "The step")}: {CampaignSteps.Name(step)[l]}").AppendLine(Instructions(step, l));
        sb.AppendLine().AppendLine(l.Pick("## Ce que veut le joueur", "## What the player wants"))
            .AppendLine(string.IsNullOrWhiteSpace(wish) ? l.Pick("Libre : surprends-le, dans l'esprit de ce qui précède.", "Free: surprise them, in the spirit of what comes before.") : wish.Trim());
        return sb.ToString();
    }

    private static string Instructions(CampaignStep step, Language l) => step switch
    {
        CampaignStep.Concept => l.Pick(
            """
            Le sujet de la campagne en quelques phrases. "summary" est lu par le joueur : aucune révélation. "background" est la vérité cachée. "hub" : la ville où le héros revient entre deux aventures (un lieu "settlement" du monde, ou nouveau dans "locations") ; "guild" : le lieu de cette ville où l'on prend les quêtes ; "start" : "hub" ou un lieu dedans ; "life" : pour le MJ, ce qu'on y fait entre deux aventures.
            """,
            """
            What the campaign is about, in a few sentences. "summary" is read by the player: it gives nothing away. "background" is the hidden truth. "hub": the town the hero comes back to between two adventures (a "settlement" of the world, or a new one in "locations"); "guild": the place of that town where quests are taken; "start": "hub" or a place inside it; "life": for the GM, what there is to do there between two adventures.
            """),
        CampaignStep.Powers => l.Pick(
            """
            2 à 4 factions qui se disputent l'enjeu du concept, une au moins avec un "threat" de 3 à 5 étapes : ce qui arrive si le héros ne fait rien. Une campagne dure environ 15 jours de jeu et 50 jets ratés : "days" de 3 à 6, "failures" de 15 à 25. Donne un "rumor" aux étapes qu'on peut remarquer : le joueur n'apprend une menace que par là. Pas encore de "drivenBy" ni de "until" sur une notoriété ou un but : ils n'existent pas.
            """,
            """
            2 to 4 factions fighting over what the concept is about, at least one with a "threat" of 3 to 5 steps: what happens if the hero does nothing. A campaign lasts about 15 days of game time and 50 failed rolls: "days" from 3 to 6, "failures" from 15 to 25. Give a "rumor" to the steps people may notice: that is the only way the player learns of a threat. No "drivenBy" nor "until" on a standing or a goal yet: they do not exist.
            """),
        CampaignStep.Standings => l.Pick(
            """
            1 à 3 notoriétés : ce que le monde dit du héros. Chacune sera montée par des quêtes ou des événements (environ +1 par aventure, une douzaine d'aventures en tout) et devra avoir une conséquence : ne garde que celles qui changeront quelque chose. 3 ou 4 niveaux, le premier à 0, le dernier à 13 au plus. "pursuits" facultatif : une faction dont la menace avance d'autant plus vite que la notoriété est haute.
            """,
            """
            1 to 3 standings: what the world says of the hero. Each one will be raised by quests or events (about +1 per adventure, a dozen adventures in all) and must have a consequence: keep only those that will change something. 3 or 4 levels, the first at 0, the last at 13 at most. Optional "pursuits": a faction whose threat runs the faster the higher the standing.
            """),
        CampaignStep.Goals => l.Pick(
            """
            1 à 3 étapes, puis un seul but "final": true, lointain, avec son "epilogue" pour le MJ. "when" lit les notoriétés, les réputations, les étapes des menaces, le niveau, les autres buts. Si une menace peut aller au bout, dis dans un "setbacks" ce qu'elle coûte au but final (plus difficile avec "require", ou perdu) : il doit rester possible sauf si la campagne veut vraiment qu'on puisse le perdre.
            """,
            """
            1 to 3 milestones, then a single "final": true goal, a distant one, with its "epilogue" for the GM. "when" reads the standings, the reputations, the steps of the threats, the level, the other goals. If a threat can reach its end, say in "setbacks" what it costs the final goal (harder with "require", or lost): it must stay possible unless the campaign really means it can be lost.
            """),
        CampaignStep.Companions => l.Pick(
            """
            "firstCompanion" : par défaut { "from": "events" } avec 1 à 3 événements "purpose": "companion" et leurs PNJ ("npcs", avec "recruit") ; ou { "from": "start", "npc": … } ; ou { "from": "nobody" }. Chaque rencontre touche à l'enjeu de la campagne. Ces événements commencent en "town" ou en "quest".
            """,
            """
            "firstCompanion": by default { "from": "events" } with 1 to 3 events of "purpose": "companion" and their NPCs ("npcs", with "recruit"); or { "from": "start", "npc": … }; or { "from": "nobody" }. Each meeting touches on what the campaign is about. These events begin in "town" or during a "quest".
            """),
        _ => l.Pick(
            """
            3 à 6 événements qui font se répondre ce qui précède, et des quêtes en bref : jamais une aventure entière, le moteur l'écrira quand elle sera prise. Un ou deux événements au moins imposent une quête ("generic" avec un "background" propre à la campagne, "imposed": { "days": 7 à 12 } et un "onFailure"). "frames" : 4 à 6 quêtes génériques affichées en ville, avec leur "background" et leurs effets. Vérifie que chaque notoriété a une source ("onSuccess" d'une quête, "effects" d'un événement) et une conséquence ("when", "pursuits"), et que ce que demande le but final peut toujours être gagné par les quêtes de "frames".
            """,
            """
            3 to 6 events that make what comes before answer one another, and quests in brief: never a whole adventure, the engine writes it once it is taken. At least one or two events impose a quest ("generic" with a "background" of this campaign, "imposed": { "days": 7 to 12 } and an "onFailure"). "frames": 4 to 6 generic quests posted in town, with their "background" and effects. Check that each standing has a source (a quest's "onSuccess", an event's "effects") and a consequence ("when", "pursuits"), and that what the final goal asks for can always be earned through the quests of "frames".
            """),
    };
}
