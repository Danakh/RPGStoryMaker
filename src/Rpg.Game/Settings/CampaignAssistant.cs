using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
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

    /// <summary>Characters the settled events may take in the prompt of the step after them; past it, only their first step keeps its text.</summary>
    private const int EventsBudget = 12_000;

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
            if (ContentAuthoring.ReadWritten(json, CampaignSteps.TypeOf(step)) is not { } part)
                return new(draft, ["Empty content."]);
            if (author == StepAuthor.Model)
                part = SetRight(part);
            written = draft.With(new DraftStep(step, author, JsonSerializer.Serialize(part, CampaignSteps.TypeOf(step), Adventures.Adventure.PlayerJsonOptions)));
            problems = CampaignSteps.Problems(written, step, rules, library);
        }
        catch (JsonException ex)
        {
            return new(draft, [ContentAuthoring.Invalid(ex)]);
        }
        return problems.Count > 0 ? new(draft, problems) : new(written, []);
    }

    /// <summary>
    /// What a small model gets wrong corrected or not, and has only one right reading (Qwen4, 2026-12-31): set right rather than sent back, an attempt
    /// taking it minutes. Only the final goal's epilogue is told; whoever joins or follows is there; an event of the first companion's step in which
    /// someone joins is of purpose "companion"; an effect that adds nothing is none; a brief's id is made a slug.
    /// </summary>
    private static object SetRight(object part)
    {
        return part switch
        {
            GoalsPart goals => goals with { Goals = [.. goals.Goals.Select(g => g.Final ? g : g with { Epilogue = null })] },
            CompanionsPart { Events: { } events } companions => companions with
            {
                Events = [.. events.Select(WithWhoeverComes).Select(e => e.Steps.SelectMany(s => s.Outcomes).Any(o => o.Joins is not null) ? e with { Purpose = EventPurpose.Companion } : e)],
            },
            EventsPart events => events with { Events = [.. events.Events.Select(WithWhoeverComes)] },
            QuestsPart quests => quests with { Briefs = [.. quests.Briefs.Select(Counting).Select(WithSlugs)], Frames = quests.Frames is { } frames ? [.. frames.Select(Counting)] : null },
            _ => part,
        };

        static GenericQuestRule Counting(GenericQuestRule rule) => rule with { OnSuccess = Real(rule.OnSuccess), OnFailure = Real(rule.OnFailure) };

        static GenericQuestRule WithSlugs(GenericQuestRule rule) => rule with
        {
            Brief = rule.Brief is { } brief ? brief with { Id = Slug(brief.Id) } : null,
            When = [.. rule.When.Select(c => c.Quest is { } quest ? c with { Quest = Slug(quest) } : c)],
        };

        static string Slug(string id) => string.Join('-', id.Split([' ', '-', '_'], StringSplitOptions.RemoveEmptyEntries).Select(TextKeys.Normalize).Where(w => w.Length > 0));

        static IReadOnlyList<WorldEffect> Real(IReadOnlyList<WorldEffect> effects) => [.. effects.Where(e => e.Add != 0 || e.Hub is not null)];

        static SettingEvent WithWhoeverComes(SettingEvent e) => e with
        {
            Steps = [.. e.Steps.Select(s => s with
            {
                Npcs = [.. s.Npcs.Concat(s.Outcomes.SelectMany(o => new[] { o.Joins, o.Follows }).OfType<string>()).Distinct()],
                Outcomes = [.. s.Outcomes.Select(o => o with { Effects = o.Effects is { } effects ? Real(effects) : null, Generic = o.Generic is { } generic ? Counting(generic) : null })],
            })],
        };
    }

    /// <summary>The author model writes a step; its errors are sent back to it.</summary>
    /// <param name="wish">What the player asks for, or the idea they picked; null: the model is free.</param>
    public static async Task<StepResult> GenerateAsync(ILlmProvider model, CampaignDraft draft, CampaignStep step, string? wish, IGameRules rules, SettingLibrary library,
        bool useSchema = true, int maxCorrections = ContentGenerator.DefaultMaxCorrections, CancellationToken cancellationToken = default)
    {
        CheckOrder(draft, step);
        var prompt = Prompt(draft, step, wish, rules, library);
        IReadOnlyList<LlmMessage> messages = [LlmMessage.User(prompt)];
        IReadOnlyList<string> errors = [];
        // The answer of which only what changes is asked for; null: the whole step is.
        string? kept = null;
        var schema = useSchema ? new LlmJsonSchema($"campaign_{step.ToString().ToLowerInvariant()}", JsonSerializer.SerializeToElement(Schema(step, rules))) : null;
        for (int attempt = 1; ; attempt++)
        {
            var response = await model.CompleteAsync(new LlmRequest(messages) { JsonSchema = schema }, cancellationToken);
            // Cut short, there is nothing to correct in it: sending it back would leave even less room.
            if (response.FinishReason == "length")
            {
                if (attempt > maxCorrections)
                    return new(draft, ["The answer was cut short: the model has no room left for it (its context, or the length of its answers)."], attempt);
                messages = [LlmMessage.User(prompt + "\n" + CutShort(draft.Written, errors))];
                kept = null;
                continue;
            }
            var answer = kept is null ? response.Content : Merged(kept, response.Content);
            var result = Write(draft, step, answer, rules, library, StepAuthor.Model) with { Attempts = attempt };
            if (result.Accepted || attempt > maxCorrections)
                return result;
            // The last answer only: with the world and the campaign, a local model's context holds no more.
            errors = result.Errors;
            // Eight quests take Qwen4 five minutes, and one slip in them had it write all eight again (2026-12-31): once, only what changes.
            kept = attempt == 1 && step >= CampaignStep.Events && Parsed(answer) is not null ? answer : null;
            messages = [LlmMessage.User(prompt), LlmMessage.Assistant(answer),
                LlmMessage.User(kept is null ? ContentAuthoring.Correction(draft.Written, errors) : PartialCorrection(draft.Written, errors))];
        }
    }

    private static string PartialCorrection(Language l, IReadOnlyList<string> errors) => l.Pick(
        "Le moteur du jeu garde ce fichier, sauf ces erreurs :\n- ", "The game engine keeps this file, except for these errors:\n- ") + string.Join("\n- ", errors) + l.Pick(
        "\n\nN'écris pas le fichier une seconde fois : renvoie un petit objet JSON avec les mêmes listes, où ne figurent que le ou les éléments à changer (un seul suffit souvent), chacun complet et sous le même id. Ce qui n'y est pas reste tel quel ; une liste où rien ne change est vide : []. Un seul bloc ```json.",
        "\n\nDo not write the file a second time: send back a small JSON object with the same lists, holding only the one or few elements to change (a single one is often enough), each one complete and under the same id. What is not in it stays as it is; a list where nothing changes is empty: []. A single ```json block.");

    private static JsonObject? Parsed(string answer)
    {
        try
        {
            return ContentAuthoring.ExtractJson(answer) is { } json
                ? JsonNode.Parse(json, documentOptions: new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) as JsonObject : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The answer <paramref name="kept"/> with what <paramref name="changes"/> writes again, by id, or adds. Changes that cannot be read stand alone, for their error to be told.</summary>
    private static string Merged(string kept, string changes)
    {
        if (Parsed(kept) is not { } whole || Parsed(changes) is not { } changed)
            return changes;
        foreach (var (name, value) in changed.ToList())
        {
            if (whole[name] is not JsonArray list || value is not JsonArray items)
            {
                if (value is not null)
                    whole[name] = value.DeepClone();
                continue;
            }
            foreach (var item in items.OfType<JsonNode>())
            {
                int at = Key(item) is { } key ? list.ToList().FindIndex(other => Key(other) == key) : -1;
                if (at >= 0)
                    list[at] = item.DeepClone();
                else
                    list.Add(item.DeepClone());
            }
        }
        return whole.ToJsonString(ContentAuthoring.Compact);

        static string? Key(JsonNode? item) => item is JsonObject obj && (obj["id"] ?? (obj["brief"] as JsonObject)?["id"] ?? obj["quest"] ?? obj["frame"]) is JsonValue id
            ? TextKeys.Normalize(id.ToString()) : null;
    }

    private static string CutShort(Language l, IReadOnlyList<string> errors) =>
        l.Pick("Ta réponse précédente a été coupée, faute de place : écris moins d'éléments, et des textes plus courts.", "Your last answer was cut short for lack of room: write fewer elements, and shorter texts.")
        + (errors.Count == 0 ? "" : l.Pick(" Erreurs à ne pas refaire :\n- ", " Errors not to make again:\n- ") + string.Join("\n- ", errors));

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
        if (step >= CampaignStep.Companions && rules.CampaignGuide[l] is { Length: > 0 } guide)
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
        var world = ContentAuthoring.ToLanguage(ContentAuthoring.WithoutMaps(ContentAuthoring.Serialize(library.FindWorld(draft.World))), l);
        // Its places are written with the concept: the other steps only name them.
        if (step > CampaignStep.Concept)
            foreach (var entity in new[] { "locations", "npcs" }.SelectMany(list => world[list] as System.Text.Json.Nodes.JsonArray ?? []).OfType<System.Text.Json.Nodes.JsonObject>())
                foreach (var unused in new[] { "mapPosition", "light", "terrain", "items", "shop" })
                    entity.Remove(unused);
        ContentAuthoring.AppendJson(sb, world, indented: false);
        var before = draft with { Steps = [.. draft.Steps.Where(s => s.Step < step)] };
        if (before.Steps.Count > 0)
        {
            sb.AppendLine().AppendLine(l.Pick("## La campagne jusqu'ici (décidée : appuie-toi dessus, par ses ids, sans la réécrire)", "## The campaign so far (settled: build on it, by its ids, without writing it again)"));
            foreach (var written in before.Steps)
                sb.AppendLine($"### {CampaignSteps.Name(written.Step)[l]}").AppendLine(Settled(written, step).ToJsonString(ContentAuthoring.Compact));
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
        if (step >= CampaignStep.Events && rules.Quests is { } quests)
            sb.AppendLine().AppendLine(l.Pick("## Quêtes génériques (\"frame\")", "## Generic quests (\"frame\")")).AppendLine(string.Join(", ", quests.Frames.Select(f => f.Id)));
        sb.AppendLine().AppendLine($"## {l.Pick("L'étape", "The step")}: {CampaignSteps.Name(step)[l]}").AppendLine(Instructions(step, l));
        // Known before the quests are written: said at once rather than after a refusal.
        if (step == CampaignStep.Quests && CampaignSteps.Assemble(before, rules, library) is { } soFar && CampaignCoherence.Problems(soFar) is { Count: > 0 } open)
            sb.AppendLine(l.Pick("Ce qui manque encore à la campagne, et que ces quêtes doivent apporter :", "What the campaign still lacks, and these quests must bring:")).AppendLine("- " + string.Join("\n- ", open));
        sb.AppendLine().AppendLine(l.Pick("## Ce que veut le joueur", "## What the player wants"))
            .AppendLine(string.IsNullOrWhiteSpace(wish) ? l.Pick("Libre : surprends-le, dans l'esprit de ce qui précède.", "Free: surprise them, in the spirit of what comes before.") : wish.Trim());
        return sb.ToString();
    }

    /// <summary>
    /// A step already written, as the prompt of <paramref name="next"/> shows it: without what is left at its default, and, for the quests, the events
    /// without what only the engine reads. Qwen4's eight events took 40,000 characters, and its quests had no room left (2026-12-31).
    /// </summary>
    private static JsonNode Settled(DraftStep written, CampaignStep next)
    {
        var node = JsonNode.Parse(written.Json)!;
        Trim(node);
        if (next != CampaignStep.Quests || node["events"] is not JsonArray events)
            return node;
        var steps = events.OfType<JsonObject>().Select(e => e["steps"] as JsonArray ?? []).ToList();
        foreach (var entry in events.OfType<JsonObject>())
            foreach (var unused in new[] { "maxLevel", "repeatDays" })
                entry.Remove(unused);
        foreach (var step in steps.SelectMany(s => s).OfType<JsonObject>())
        {
            step.Remove("moments");
            step.Remove("adventures");
            foreach (var outcome in (step["outcomes"] as JsonArray ?? []).OfType<JsonObject>())
                outcome.Remove("input");
        }
        if (events.ToJsonString(ContentAuthoring.Compact).Length > EventsBudget)
            foreach (var later in steps.SelectMany(s => s.Skip(1)).OfType<JsonObject>())
                later.Remove("text");
        return node;

        static void Trim(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject obj:
                    foreach (var (key, value) in obj.ToList())
                    {
                        Trim(value);
                        if (value is null or JsonArray { Count: 0 } || value is JsonValue && (key, value.ToJsonString()) is ("done", "true") or ("failed" or "due" or "hidden" or "final" or "atOnce", "false") or ("weight" or "minLevel", "1"))
                            obj.Remove(key);
                    }
                    break;
                case JsonArray array:
                    foreach (var item in array)
                        Trim(item);
                    break;
            }
        }
    }

    private static string Instructions(CampaignStep step, Language l) => step switch
    {
        CampaignStep.Concept => l.Pick(
            """
            Le sujet de la campagne en quelques phrases. "summary" est lu par le joueur : aucune révélation. "background" est la vérité cachée. "hub" : la ville où le héros revient entre deux aventures (un lieu "settlement" du monde, ou nouveau dans "locations") ; "guild" : le lieu de cette ville où l'on prend les quêtes ; "start" : "hub" ou un lieu dedans ; "life" : pour le MJ, ce qu'on y fait entre deux aventures. Chaque lieu nommé par son id existe déjà dans le monde, ou est écrit en entier dans "locations" (une ville nouvelle : elle, puis son auberge et le lieu des quêtes, dont elle est le "parent").
            """,
            """
            What the campaign is about, in a few sentences. "summary" is read by the player: it gives nothing away. "background" is the hidden truth. "hub": the town the hero comes back to between two adventures (a "settlement" of the world, or a new one in "locations"); "guild": the place of that town where quests are taken; "start": "hub" or a place inside it; "life": for the GM, what there is to do there between two adventures. Every place named by its id already exists in the world, or is written in full in "locations" (a new town: the town, then its inn and the place of its quests, whose "parent" it is).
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
            1 à 3 étapes, puis un seul but "final": true, lointain, avec son "epilogue" pour le MJ. "when" lit les notoriétés, les réputations, les étapes des menaces, le niveau, les autres buts. Si une menace peut aller au bout, dis dans un "setbacks" ce qu'elle coûte au but final (plus difficile avec "require", ou perdu) : il doit rester possible sauf si la campagne veut vraiment qu'on puisse le perdre. "title" et "summary" sont lus par le joueur dès le début de la partie : dis ce qu'il cherche (« découvrir à qui profitent les disparitions »), jamais ce qu'il trouvera, ni un coupable ni un lieu secret. Un but qui ne peut pas s'annoncer ainsi est "hidden": true. "quest" ne cite qu'une aventure choisie au concept ; sans elle, "when" suffit : les quêtes de la campagne viendront plus tard et feront monter ces notoriétés.
            """,
            """
            1 to 3 milestones, then a single "final": true goal, a distant one, with its "epilogue" for the GM. "when" reads the standings, the reputations, the steps of the threats, the level, the other goals. If a threat can reach its end, say in "setbacks" what it costs the final goal (harder with "require", or lost): it must stay possible unless the campaign really means it can be lost. "title" and "summary" are read by the player from the very start of the game: say what they are looking for ("find out who profits from the vanishings"), never what they will find, neither a culprit nor a secret place. A goal that cannot be announced so is "hidden": true. "quest" only names an adventure picked with the concept; without one, "when" is enough: the campaign's quests come later and will raise those standings.
            """),
        CampaignStep.Companions => l.Pick(
            """
            "firstCompanion" : par défaut { "from": "events" } avec 1 à 3 événements "purpose": "companion" et leurs PNJ ("npcs", avec "recruit") ; ou { "from": "start", "npc": … } ; ou { "from": "nobody" }. Chaque rencontre touche à l'enjeu de la campagne. Ces événements commencent en "town" ou en "quest".
            """,
            """
            "firstCompanion": by default { "from": "events" } with 1 to 3 events of "purpose": "companion" and their NPCs ("npcs", with "recruit"); or { "from": "start", "npc": … }; or { "from": "nobody" }. Each meeting touches on what the campaign is about. These events begin in "town" or during a "quest".
            """),
        CampaignStep.Events => l.Pick(
            """
            3 à 6 événements qui font se répondre ce qui précède. Un ou deux au moins imposent une quête : une issue avec "generic", qui a un "brief" et un "onFailure", et "imposed": { "days": 7 à 12 }. La personne qui demande est alors celle de l'étape, sous le même nom, et le "text" de l'événement dit la même chose que le résumé. Un événement qui revient ("repeatDays") prend à la place un "frame" générique, avec un "background" propre à la campagne. Pas encore les quêtes que la ville propose : c'est l'étape suivante.
            """,
            """
            3 to 6 events that make what comes before answer one another. At least one or two impose a quest: an outcome with "generic", which has a "brief" and an "onFailure", and "imposed": { "days": 7 to 12 }. Whoever asks is then someone of the step, under the same name, and the event's "text" says the same thing as the brief. An event that comes back ("repeatDays") takes a generic "frame" instead, with a "background" of this campaign. Not yet the quests the town offers: that is the next step.
            """) + "\n" + BriefFormat(l),
        _ => l.Pick(
            """
            Les quêtes que la ville propose, celles où se joue la campagne. "briefs" : 5 à 8 quêtes propres à la campagne, chacune { "brief", "when" facultatif, "onSuccess", "onFailure" facultatif }, dans l'ordre où elles seront affichées (quatre à la fois au plus). Chacune touche à l'enjeu : elle sert ou gêne une faction, et sa vérité cachée apprend au joueur une part de celle de la campagne, les premières peu, les dernières presque tout. Trois au moins n'ont pas de "when" ; les autres suivent une quête réussie ({ "quest": id du résumé }), une notoriété, une étape de menace. Une personne différente demande chacune, et deux quêtes de suite ne se ressemblent pas (un vol, une disparition, une négociation, un lieu à explorer).
            "frames" : 2 à 4 quêtes génériques qui reviennent, avec leur "background" et leurs effets, sans "brief". "questRules" : seulement pour les aventures choisies au concept.
            Vérifie que chaque notoriété a une source ("onSuccess" d'une quête, "effects" d'un événement) et une conséquence ("when", "pursuits"), et que ce que demande le but final peut toujours être gagné, au besoin par les quêtes de "frames".
            """,
            """
            The quests the town offers, those the campaign is played in. "briefs": 5 to 8 quests of the campaign's own, each one { "brief", optional "when", "onSuccess", optional "onFailure" }, in the order they will be posted (four at a time at most). Each one touches on what the campaign is about: it serves or hinders a faction, and its hidden truth teaches the player a part of the campaign's, the first ones little, the last ones nearly all. At least three have no "when"; the others follow a quest completed ({ "quest": the brief's id }), a standing, a step of a threat. A different person asks for each, and no two in a row are alike (a theft, a disappearance, a negotiation, a place to explore).
            "frames": 2 to 4 generic quests that come back, with their "background" and effects, without a "brief". "questRules": only for the adventures picked with the concept.
            Check that each standing has a source (a quest's "onSuccess", an event's "effects") and a consequence ("when", "pursuits"), and that what the final goal asks for can always be earned, if need be through the quests of "frames".
            """) + "\n" + BriefFormat(l),
    };

    /// <summary>How a quest of the campaign's own is written (<see cref="Quests.CampaignBrief"/>).</summary>
    private static string BriefFormat(Language l) => l.Pick(
        """
        Un "brief" est le résumé d'une quête, jamais une aventure entière : elle sera écrite d'après lui quand le joueur la prendra.
        - "id" ; "title" : court et propre à cette quête.
        - "giver" : la personne qui demande et paiera. Quelqu'un du monde ou de la campagne (son nom exact), dans la ville de préférence, ou une personne nouvelle avec un nom propre. "description" : métier, allure, façon de parler, en une phrase.
        - "place" : le lieu de l'objectif, un seul, à portée de la ville : un lieu connu (son nom exact) ou nouveau. "description" : ce qu'on y voit.
        - "truth" : pour le MJ seulement. Ce qui se passe vraiment, qui en est la cause et pourquoi, et la surprise que le joueur découvrira. En deux ou trois phrases.
        - "objective" : une phrase, ce qu'il y a de précis à faire ou à rapporter, dont on sait sans hésiter si c'est fait. Rien de la vérité cachée.
        - "summary" : ce qui est annoncé au joueur, en deux phrases, à la troisième personne : qui demande (son nom), quoi, où. Rien de la vérité cachée.
        Une petite histoire, jouable en une soirée : un problème, une cause, une fin. Dans ces textes, aucun chiffre et aucune somme : le moteur fixe la récompense et l'ajoute ; écris les nombres en lettres.
        """,
        """
        A "brief" sums up a quest, never a whole adventure: it will be written from it once the player takes it.
        - "id"; "title": short, and this quest's own.
        - "giver": who asks and will pay. Someone of the world or the campaign (their exact name), in the town if possible, or a new person with a proper name. "description": trade, looks, way of speaking, in one sentence.
        - "place": where the objective is, a single place, within reach of the town: a known one (its exact name) or a new one. "description": what is seen there.
        - "truth": for the GM only. What is really going on, who is behind it and why, and the surprise the player will find out. In two or three sentences.
        - "objective": one sentence, what precisely is to be done or brought back, which is plainly done or not. Nothing of the hidden truth.
        - "summary": what is announced to the player, in two sentences, in the third person: who asks (their name), what, where. Nothing of the hidden truth.
        A small story, played in one evening: one problem, one cause, one ending. In these texts, no figure and no sum: the engine sets the reward and adds it; write numbers in words.
        """);
}
