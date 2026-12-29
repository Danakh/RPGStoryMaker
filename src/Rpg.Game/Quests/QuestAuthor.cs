using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Quests;

/// <param name="Id">Id of the quest to write.</param>
/// <param name="Setting">The world as played (<see cref="PlayedWorld"/>).</param>
/// <param name="Material">The setting, the hero, the world and the story as they stand (<see cref="QuestRewriter.Describe"/>).</param>
/// <param name="Party">Names of the party's members: none of them is someone of the quest.</param>
/// <param name="Known">Titles of the quests offered or already met: the new one is another.</param>
/// <param name="Busy">People of the quests on offer: whoever gave two of them would be taken for the other one's giver.</param>
/// <param name="Here">Id of the place where the character is.</param>
public sealed record QuestAuthorRequest(string Id, ResolvedSetting Setting, WorldState World, string Material, IReadOnlyList<string> Party, IReadOnlyList<string> Known, IReadOnlyList<string> Busy,
    string Here, IReadOnlyList<int> Levels, ulong Seed, Language Language);

/// <param name="Quest">The quest; null: none, for the reasons in <paramref name="Errors"/>.</param>
/// <param name="Errors">What was sent back to the model; without a quest, why there is none.</param>
public sealed record TailoredWriting(QuestBrief? Brief, Adventure? Quest, int Attempts, IReadOnlyList<string> Errors);

/// <summary>
/// The author model (<see cref="ModelRole.Author"/>) writes a quest for one game, in two calls: a short brief from what was said and
/// the world, offered to the player; then, once accepted, the whole (<see cref="QuestPlan"/>). Both are checked, their errors sent
/// back to the model; <see cref="TailoredQuest"/> makes the adventure, whose figures and offer are the engine's.
/// </summary>
public static class QuestAuthor
{
    public const int DefaultMaxCorrections = 2;

    private const int LongestTitle = 80, LongestBriefText = 1000, LongestPlanText = 2000;

    /// <summary>What an attempt, a foe or a way of the final choice is called: "a few words", where Qwen4 writes a sentence or two. 160 had a whole quest written again for 37 too many (2026-12-29).</summary>
    private const int LongestPlanLabel = 400;

    public static Task<TailoredWriting> BriefAsync(ILlmProvider author, QuestAuthorRequest request, IGameRules rules,
        int maxCorrections = DefaultMaxCorrections, CancellationToken cancellationToken = default) =>
        AskAsync(author, BriefInstructions(request.Language), BriefMaterial(request), "quest_brief", BriefSchema(), answer => CheckBrief(answer, request, rules),
            request.Language, maxCorrections, cancellationToken);

    public static Task<TailoredWriting> WholeAsync(ILlmProvider author, QuestAuthorRequest request, QuestBrief brief, IGameRules rules,
        int maxCorrections = DefaultMaxCorrections, CancellationToken cancellationToken = default) =>
        AskAsync(author, PlanInstructions(request.Language), PlanMaterial(request, brief, rules.Quests!.Tailored!), "quest", PlanSchema(rules.Quests!.Tailored!, request.Language, brief.Levels),
            answer => CheckPlan(answer, request, brief, rules), request.Language, maxCorrections, cancellationToken);

    private static async Task<TailoredWriting> AskAsync(ILlmProvider author, string instructions, string material, string name, JsonObject format,
        Func<string, (QuestBrief? Brief, Adventure? Quest, IReadOnlyList<string> Errors)> check, Language l, int maxCorrections, CancellationToken cancellationToken)
    {
        var messages = new List<LlmMessage> { LlmMessage.System(instructions), LlmMessage.User(material) };
        var schema = new LlmJsonSchema(name, JsonSerializer.SerializeToElement(format));
        IReadOnlyList<string> sentBack = [];
        for (int attempt = 1; ; attempt++)
        {
            var response = await author.CompleteAsync(new LlmRequest([.. messages]) { JsonSchema = schema }, cancellationToken);
            var (brief, quest, errors) = check(response.Content);
            if (quest is not null)
                return new TailoredWriting(brief, quest, attempt, sentBack);
            if (attempt > maxCorrections)
                return new TailoredWriting(null, null, attempt, errors);
            sentBack = [.. sentBack, .. errors];
            // Only the last answer and its errors: the ones before it are corrected already.
            messages.RemoveRange(2, messages.Count - 2);
            messages.Add(LlmMessage.Assistant(response.Content));
            messages.Add(LlmMessage.User(l.Pick(
                $"Le moteur du jeu a refusé cette quête. Corrige ces erreurs et renvoie l'objet JSON complet :\n- {string.Join("\n- ", errors)}",
                $"The game engine rejected this quest. Fix these errors and send the complete JSON object again:\n- {string.Join("\n- ", errors)}")));
        }
    }

    // ───── The brief ─────

    /// <summary>Reads a brief: with the quest it gives as it stands (<see cref="TailoredQuest.Outline"/>), or the errors for the model.</summary>
    public static (QuestBrief? Brief, Adventure? Quest, IReadOnlyList<string> Errors) CheckBrief(string answer, QuestAuthorRequest request, IGameRules rules)
    {
        var l = request.Language;
        if (Read<BriefJson>(answer, l) is var (read, unreadable) && read is null)
            return (null, null, unreadable);
        var errors = new List<string>();
        var texts = new Texts(l, errors);
        var title = texts.Take("title", read.Title, LongestTitle);
        var giver = texts.Take("giver.name", read.Giver?.Name, LongestTitle);
        var look = texts.Take("giver.description", read.Giver?.Description, LongestBriefText);
        var objective = texts.Take("objective", read.Objective, LongestBriefText);
        var summary = texts.Take("summary", read.Summary, LongestBriefText);
        var place = texts.Take("place.name", read.Place?.Name, LongestTitle);
        var placeLook = texts.Take("place.description", read.Place?.Description, LongestBriefText);
        var truth = texts.Take("truth", read.Truth, LongestBriefText);
        if (errors.Count > 0)
            return (null, null, errors);

        if (request.Known.Any(k => WorldState.SameName(k, title)))
            errors.Add(l.Pick($"title : la quête « {title} » existe déjà, écris-en une autre", $"title: the quest \"{title}\" already exists, write another one"));
        if (!summary.Contains(giver, StringComparison.OrdinalIgnoreCase))
            errors.Add(l.Pick($"summary : nomme la personne qui demande, « {giver} »", $"summary: name who asks, \"{giver}\""));
        if (request.Party.Any(p => WorldState.SameName(p, giver)))
            errors.Add(l.Pick($"giver : {giver} est dans le groupe du joueur, choisis quelqu'un d'autre", $"giver: {giver} is in the player's party, choose someone else"));
        if (request.Busy.Any(b => WorldState.SameName(b, giver)))
            errors.Add(l.Pick($"giver : {giver} a déjà sa part dans une autre quête, choisis quelqu'un d'autre", $"giver: {giver} already has a part in another quest, choose someone else"));
        var here = request.World.LocationById(request.Here);
        var (giverId, giverPlace) = ((string?)null, request.Here);
        if (request.World.FindNpc(giver) is { } known)
        {
            if (known.Status != NpcStatus.Alive || known.Companion)
                errors.Add(l.Pick($"giver : {known.Name} ne peut pas demander cela (mort, disparu ou compagnon du joueur)", $"giver: {known.Name} cannot ask for it (dead, gone or the player's companion)"));
            else if (!known.Following && request.World.LocationById(known.LocationId) is { } at)
            {
                if (at.Id != request.Here && (QuestFiller.SettlementOf(request.World, at) is not { } home || home.Id != QuestFiller.SettlementOf(request.World, here)?.Id))
                    errors.Add(l.Pick($"giver : {known.Name} est ailleurs ({at.Name}) ; quelqu'un d'ici, ou une personne nouvelle", $"giver: {known.Name} is elsewhere ({at.Name}); someone from here, or a new person"));
                giverPlace = at.Id;
            }
            (giver, giverId) = (known.Name, known.SourceId is { } source && request.Setting.FindNpc(source) is not null ? source : null);
            if (!summary.Contains(giver, StringComparison.OrdinalIgnoreCase) && errors.Count == 0)
                errors.Add(l.Pick($"summary : nomme la personne qui demande par son nom entier, « {giver} »", $"summary: name who asks by their whole name, \"{giver}\""));
        }
        if (errors.Count > 0)
            return (null, null, errors);

        var brief = new QuestBrief(title, giver, look, giverId, giverPlace, objective, summary, place, placeLook, truth, request.Here, request.Levels, request.Seed);
        var (quest, invalid) = Make(request, brief, TailoredQuest.Outline(brief, l), rules);
        return quest is null ? (null, null, invalid) : (brief, quest, []);
    }

    private static (Adventure? Quest, IReadOnlyList<string> Errors) Make(QuestAuthorRequest request, QuestBrief brief, QuestPlan plan, IGameRules rules)
    {
        try
        {
            return TailoredQuest.Make(request.Id, brief, plan, rules, request.Setting, request.World) is { } quest ? (quest, [])
                : (null, [request.Language.Pick("aucune quête pour ce groupe ici", "no quest for this party here")]);
        }
        catch (InvalidDataException ex)
        {
            return (null, [ex.Message]);
        }
    }

    private sealed record BriefJson(string? Title, PersonJson? Giver, string? Objective, string? Summary, PlaceJson? Place, string? Truth);

    private sealed record PersonJson(string? Name, string? Description);

    private sealed record PlaceJson(string? Name, string? Description);

    private static JsonObject BriefSchema() => Object(new()
    {
        ["title"] = String(),
        ["giver"] = Object(new() { ["name"] = String(), ["description"] = String() }),
        ["place"] = Object(new() { ["name"] = String(), ["description"] = String() }),
        ["truth"] = String(),
        ["objective"] = String(),
        ["summary"] = String(),
    });

    private static string BriefMaterial(QuestAuthorRequest request)
    {
        var l = request.Language;
        var sb = new StringBuilder(request.Material).AppendLine().AppendLine();
        sb.AppendLine(l.Pick($"Le personnage est à : {request.World.LocationById(request.Here)?.Name}.", $"The character is at: {request.World.LocationById(request.Here)?.Name}."));
        if (request.Known.Count > 0)
            sb.AppendLine(l.Pick($"Quêtes déjà proposées ou jouées, aucune ne convient : {string.Join(" ; ", request.Known)}.", $"Quests already offered or played, none suits: {string.Join("; ", request.Known)}."));
        if (request.Busy.Count > 0)
            sb.AppendLine(l.Pick($"Personnes déjà prises par ces quêtes, à ne pas choisir : {string.Join(", ", request.Busy)}.", $"People already taken by those quests, not to be chosen: {string.Join(", ", request.Busy)}."));
        return sb.Append(l.Pick("Écris le résumé de la quête que le joueur cherche.", "Write the brief of the quest the player is looking for.")).ToString();
    }

    public static string BriefInstructions(Language l) => l.Pick(
        """
        Tu prépares une quête pour une partie de jeu de rôle en solo. Le joueur poursuit quelque chose qu'aucune quête prête n'offre : lis les derniers échanges, trouve ce qu'il cherche (une piste, une rumeur, un souhait) et écris le résumé d'une quête qui y répond. Elle lui sera proposée ; si elle est acceptée, tu l'écriras en entier.

        Réponds par un unique objet JSON, tout en français :
        - "title" : court et propre à cette quête.
        - "giver" : la personne qui demande et paiera. Quelqu'un déjà rencontré ici si cela convient (son nom exact), sinon une personne nouvelle avec un nom propre. "description" : métier, allure, façon de parler, en une phrase.
        - "place" : le lieu de l'objectif, un seul. Un lieu connu (son nom exact) ou un lieu nouveau, proche. "description" : ce qu'on y voit.
        - "truth" : pour le maître du jeu seulement. Ce qui se passe vraiment, qui en est la cause et pourquoi, et la surprise que le joueur découvrira. En deux ou trois phrases.
        - "objective" : une phrase, une chose précise à faire ou à rapporter, dont on sait sans hésiter si elle est faite. Rien de la vérité cachée.
        - "summary" : ce qui est annoncé, en deux phrases, à la troisième personne : qui demande (son nom), quoi, où. Rien de la vérité cachée.

        Règles :
        - Une petite histoire, jouable en une soirée : un problème, une cause, une fin. Pas de menace pour le monde.
        - Pars de ce qui a été dit et du monde décrit ; ne contredis rien de ce qui est établi, et n'accuse d'aucun méfait une personne du monde.
        - Aucun chiffre et aucune somme : le moteur du jeu fixe la récompense et l'ajoute. Écris les nombres en lettres.
        - Le personnage n'a encore rien accepté. Son passé et sa famille sont au joueur : ne révèle rien sur eux qui n'ait été dit ; une trace ou un témoin suffit.
        """,
        """
        You prepare a quest for a solo roleplaying game. The player is after something no ready quest offers: read the latest exchanges, find what they are looking for (a lead, a rumor, a wish) and write the brief of a quest that answers it. It will be offered to them; if they accept, you will write it in full.

        Answer with a single JSON object, all in English:
        - "title": short, and this quest's own.
        - "giver": who asks and will pay. Someone already met here if it fits (their exact name), else a new person with a proper name. "description": trade, looks, way of speaking, in one sentence.
        - "place": where the objective is, a single place. A known one (its exact name) or a new one, nearby. "description": what is seen there.
        - "truth": for the game master only. What is really going on, who is behind it and why, and the surprise the player will find out. In two or three sentences.
        - "objective": one sentence, one precise thing to do or bring back, which is plainly done or not. Nothing of the hidden truth.
        - "summary": what is announced, in two sentences, in the third person: who asks (their name), what, where. Nothing of the hidden truth.

        Rules:
        - A small story, played in one evening: one problem, one cause, one ending. No threat to the world.
        - Start from what was said and from the world described; contradict nothing that is established, and accuse no one of the world of any wrong.
        - No figure and no sum: the game engine sets the reward and adds it. Write numbers in words.
        - The character has accepted nothing yet. Their past and family are the player's: reveal nothing of them that was not said; a trace or a witness is enough.
        """);

    // ───── The whole quest ─────

    /// <summary>Reads the whole of an accepted quest: the adventure, or the errors for the model.</summary>
    public static (QuestBrief? Brief, Adventure? Quest, IReadOnlyList<string> Errors) CheckPlan(string answer, QuestAuthorRequest request, QuestBrief brief, IGameRules rules)
    {
        var l = request.Language;
        if (Read<QuestPlan>(answer, l) is var (read, unreadable) && read is null)
            return (null, null, unreadable);
        var tailored = rules.Quests!.Tailored!;
        var errors = new List<string>();
        var texts = new Texts(l, errors);
        // What a provider without a strict schema leaves out reads as null.
        var people = (read.People ?? []).OfType<PlanPerson>().Where(p => !WorldState.SameName(p.Name ?? "", brief.Giver) && !request.Party.Any(m => WorldState.SameName(m, p.Name ?? ""))).Index()
            .Select(p => new PlanPerson(texts.Take($"people[{p.Index}].name", p.Item.Name, LongestTitle), texts.Take($"people[{p.Index}].description", p.Item.Description, LongestPlanText),
                p.Item.Attitude ?? "", texts.TakeAny($"people[{p.Index}].secret", p.Item.Secret, LongestPlanText)))
            .DistinctBy(p => TextKeys.Normalize(p.Name)).ToList();
        var opening = new PlanOpening(texts.Take("opening.title", read.Opening?.Title, LongestTitle), Goal("opening.goal", read.Opening?.Goal, TailoredQuest.Outline(brief, l).Opening.Goal),
            texts.Take("opening.notes", read.Opening?.Notes, LongestPlanText), Checks("opening", read.Opening?.Checks));
        var scenes = (read.Scenes ?? []).OfType<PlanScene>().Index().Select(s => Scene($"scenes[{s.Index}]", s.Item)).ToList();
        var question = texts.TakeAny("ending.question", read.Ending?.Question, LongestPlanText);
        var ending = new PlanEnding(texts.Take("ending.title", read.Ending?.Title, LongestTitle), texts.Take("ending.notes", read.Ending?.Notes, LongestPlanText), question,
            question.Length == 0 ? "" : texts.Take("ending.one", read.Ending?.One, LongestPlanLabel), question.Length == 0 ? "" : texts.Take("ending.two", read.Ending?.Two, LongestPlanLabel));
        var plan = new QuestPlan(texts.Take("hook", read.Hook, LongestPlanText), texts.Take("background", read.Background, LongestPlanText), people, opening, scenes, ending);

        if (scenes.Count is < TailoredQuest.LeastScenes or > TailoredQuest.MostScenes)
            errors.Add(l.Pick($"scenes : {scenes.Count}, il en faut de {TailoredQuest.LeastScenes} à {TailoredQuest.MostScenes}", $"scenes: {scenes.Count}, there must be {TailoredQuest.LeastScenes} to {TailoredQuest.MostScenes}"));
        // Nearly the name announced ("The Cottage Below the Lighthouse", without "Empty"): writing it all again would take minutes.
        if (!scenes.Any(s => s.Place == brief.Place)
            && scenes.FindLastIndex(s => TailoredQuest.PlaceNamed(request.Setting, s.Place) is null && Likeness.SameReason(s.Place, brief.Place)) is >= 0 and var near)
        {
            var meant = scenes[near].Place;
            for (int i = 0; i < scenes.Count; i++)
                if (WorldState.SameName(scenes[i].Place, meant))
                    scenes[i] = scenes[i] with { Place = brief.Place };
        }
        if (!scenes.Any(s => s.Place == brief.Place))
            errors.Add(l.Pick($"scenes : une scène au moins se passe au lieu annoncé, « {brief.Place} » (nom exact)", $"scenes: one scene at least happens at the place announced, \"{brief.Place}\" (exact name)"));
        if (question.Length > 0 && WorldState.SameName(ending.One, ending.Two))
            errors.Add(l.Pick("ending : « one » et « two » sont deux choix différents", "ending: \"one\" and \"two\" are two different choices"));
        if (scenes.Select(s => s.Fight?.Who).OfType<string>().GroupBy(TextKeys.Normalize).Any(g => g.Count() > 1))
            errors.Add(l.Pick("scenes : deux combats ont le même « who », donne-leur des noms différents", "scenes: two fights have the same \"who\", give them different names"));
        if (errors.Count > 0)
            return (null, null, errors);
        var (quest, invalid) = Make(request, brief, plan, rules);
        return (brief, quest, invalid);

        // Left empty, it is not worth writing the quest again: the notes say what the scene is for.
        string Goal(string at, string? goal, string otherwise) => texts.TakeAny(at, goal, LongestPlanText) is { Length: > 0 } given ? given : TailoredQuest.Clean(otherwise);

        PlanScene Scene(string at, PlanScene scene)
        {
            var place = texts.Take($"{at}.place", scene.Place, LongestTitle);
            // "The Halle aux Armes" for "The Halle aux Armes of Roquefère": the same place, under the name announced.
            if (TextKeys.Normalize(place) is { Length: > 0 } said && TextKeys.Normalize(brief.Place) is var announced && (announced.Contains(said) || said.Contains(announced)))
                place = brief.Place;
            bool known = WorldState.SameName(place, brief.Place) || TailoredQuest.PlaceNamed(request.Setting, place) is not null;
            var fight = scene.Fight;
            if (fight is not null && (string.IsNullOrWhiteSpace(fight.Foe) || fight.Foe.Trim() == TailoredQuest.Nobody))
                fight = null;
            if (fight is not null)
            {
                foreach (var (field, foe) in new[] { ("foe", fight.Foe), ("followers", fight.Followers) })
                    if (!string.IsNullOrWhiteSpace(foe) && foe.Trim() != TailoredQuest.Nobody && TailoredQuest.FoeNamed(tailored.Foes(brief.Levels), foe) is null)
                        errors.Add(l.Pick($"{at}.fight.{field} : « {foe} » n'est pas dans la liste des adversaires", $"{at}.fight.{field}: \"{foe}\" is not in the list of foes"));
                fight = new PlanFight(texts.Take($"{at}.fight.who", fight.Who, LongestPlanLabel).TrimEnd('.', ' '), people.Any(p => WorldState.SameName(p.Name, fight.Leader ?? "")) ? fight.Leader! : "",
                    fight.Foe, fight.Followers ?? "", texts.Take($"{at}.fight.avoid", fight.Avoid, LongestPlanText));
            }
            return new PlanScene(texts.Take($"{at}.title", scene.Title, LongestTitle), Goal($"{at}.goal", scene.Goal, scene.Title ?? ""), place,
                known ? texts.TakeAny($"{at}.placeDescription", scene.PlaceDescription, LongestPlanText) : texts.Take($"{at}.placeDescription", scene.PlaceDescription, LongestPlanText),
                texts.Take($"{at}.notes", scene.Notes, LongestPlanText), 
                // An extra the list of people does not have ("a lookout") is in the notes, and not worth writing the quest again.
                [.. (scene.People ?? []).Where(n => !request.Party.Any(p => WorldState.SameName(p, n)))],
                Checks(at, scene.Checks), texts.TakeAny($"{at}.clue", scene.Clue, LongestPlanText), fight);
        }

        IReadOnlyList<PlanCheck> Checks(string scene, IReadOnlyList<PlanCheck>? checks) => [.. (checks ?? []).OfType<PlanCheck>().Index().Select(c =>
        {
            var at = $"{scene}.checks[{c.Index}]";
            if (!tailored.Skills.Any(s => Languages.All.Any(x => WorldState.SameName(s[x], c.Item.Skill ?? ""))))
                errors.Add(l.Pick($"{at}.skill : « {c.Item.Skill} » n'est pas dans la liste", $"{at}.skill: \"{c.Item.Skill}\" is not in the list"));
            if (TailoredQuest.Difficulty(c.Item.Difficulty ?? "") is null)
                errors.Add(l.Pick($"{at}.difficulty : easy, medium ou hard", $"{at}.difficulty: easy, medium or hard"));
            return c.Item with
            {
                Action = texts.Take($"{at}.action", c.Item.Action, LongestPlanLabel),
                Success = texts.Take($"{at}.success", c.Item.Success, LongestPlanText),
                Failure = texts.Take($"{at}.failure", c.Item.Failure, LongestPlanText),
            };
        })];
    }

    private static JsonObject PlanSchema(ITailoredQuestRules rules, Language l, IReadOnlyList<int> levels)
    {
        var foes = rules.Foes(levels).Select(f => f.Name[l]).Prepend(TailoredQuest.Nobody).Distinct().ToList();
        JsonObject Checks() => Array(Object(new()
        {
            ["action"] = String(),
            ["skill"] = Enum(rules.Skills.Select(s => s[l])),
            ["difficulty"] = Enum(System.Enum.GetNames<QuestDifficulty>().Select(d => d.ToLowerInvariant())),
            ["success"] = String(),
            ["failure"] = String(),
            ["avoidsFight"] = new JsonObject { ["type"] = "boolean" },
        }));
        return Object(new()
        {
            ["background"] = String(),
            ["people"] = Array(Object(new() { ["name"] = String(), ["description"] = String(), ["attitude"] = Enum(["friendly", "indifferent", "hostile"]), ["secret"] = String() })),
            ["hook"] = String(),
            ["opening"] = Object(new() { ["title"] = String(), ["goal"] = String(), ["notes"] = String(), ["checks"] = Checks() }),
            ["scenes"] = Array(Object(new()
            {
                ["title"] = String(),
                ["goal"] = String(),
                ["place"] = String(),
                ["placeDescription"] = String(),
                ["notes"] = String(),
                ["people"] = Array(String()),
                ["checks"] = Checks(),
                ["clue"] = String(),
                ["fight"] = Object(new() { ["who"] = String(), ["foe"] = Enum(foes), ["followers"] = Enum(foes), ["leader"] = String(), ["avoid"] = String() }),
            })),
            ["ending"] = Object(new() { ["title"] = String(), ["notes"] = String(), ["question"] = String(), ["one"] = String(), ["two"] = String() }),
        });
    }

    private static string PlanMaterial(QuestAuthorRequest request, QuestBrief brief, ITailoredQuestRules rules)
    {
        var l = request.Language;
        return $"{request.Material}\n\n" + l.Pick(
            $"""
            ## La quête acceptée, à écrire en entier
            Titre : {brief.Title}
            Demandée et payée par : {brief.Giver} ({brief.GiverDescription}), à « {request.World.LocationById(brief.GiverPlace)?.Name} »
            Annoncé au joueur : {brief.Summary}
            Objectif : {brief.Objective}
            Lieu de l'objectif : « {brief.Place} », {brief.PlaceDescription}
            Vérité cachée : {brief.Truth}

            Compétences ("skill") : {string.Join(", ", rules.Skills.Select(s => s[l]))}.
            Adversaires ("foe", "followers"), par nature :
            {FoesByKind()}
            """,
            $"""
            ## The accepted quest, to be written in full
            Title: {brief.Title}
            Asked for and paid by: {brief.Giver} ({brief.GiverDescription}), at "{request.World.LocationById(brief.GiverPlace)?.Name}"
            Told to the player: {brief.Summary}
            Objective: {brief.Objective}
            Place of the objective: "{brief.Place}", {brief.PlaceDescription}
            Hidden truth: {brief.Truth}

            Skills ("skill"): {string.Join(", ", rules.Skills.Select(s => s[l]))}.
            Foes ("foe", "followers"), by kind:
            {FoesByKind()}
            """);

        string FoesByKind() => string.Join("\n", rules.Foes(brief.Levels).GroupBy(f => f.Kind[l]).Select(g => l.Pick($"- {g.Key} : ", $"- {g.Key}: ") + string.Join(", ", g.Select(f => f.Name[l]))));
    }

    public static string PlanInstructions(Language l) => l.Pick(
        """
        Tu écris une quête d'une partie de jeu de rôle en solo. Le joueur vient d'en accepter le résumé, donné plus bas ; écris-la en entier, sans rien changer à ce qui lui a été annoncé. Un maître du jeu la jouera d'après tes textes.

        Réponds par un unique objet JSON, tout en français (sauf les valeurs imposées) :
        - "background" : pour le maître du jeu, la vérité complète : qui a fait quoi, pourquoi, et ce qui arrivera si personne n'agit.
        - "people" : une à quatre personnes de la quête, en plus de celle qui paie. Un nom propre, une "description" (métier, allure, façon de parler), une "attitude", un "secret" (ce que la personne sait ou cache, et ce qui la fait parler).
        - "hook" : la situation au moment où le joueur accepte.
        - "opening" : la première scène, avec la personne qui paie, là où elle est. Ce qu'elle raconte, et par où commencer.
        - "scenes" : deux à quatre scènes, dans l'ordre, chacune menant à la suivante. Une au moins se passe au lieu de l'objectif (son nom exact), où il est atteint au plus tard dans la dernière.
          - "goal" : ce que le personnage doit y apprendre ou y faire. "place" : un seul lieu, son nom ; "placeDescription" : ce qu'on y voit.
          - "notes" : des consignes pour le maître du jeu, pas un récit : ce qui s'y trouve, comment les gens réagissent, deux façons de réussir, et ce qui mène à la scène suivante même après un échec.
          - "people" : les noms des personnes présentes. "clue" : ce qu'on y découvre à coup sûr, ou "".
          - "checks" : une à trois tentatives probables. "action" en quelques mots, "success" et "failure" : ce qui est appris ou ce qui arrive, court. "avoidsFight" : vrai quand réussir règle la scène sans combattre.
          - "fight" : dans une scène ou deux au plus ; ailleurs "foe" et "followers" valent "-", le reste "", et les "notes" n'annoncent aucun homme armé prêt à se battre. "who" : comment le joueur les appellerait, en quelques mots ; "foe" : le meneur, pris dans la liste, de la même nature que "who" (des gens ne sont jamais des bêtes) ; "followers" : ceux qui le suivent, de même, ou "-" ; "leader" : le nom de la personne de "people" qui les mène, ou "" ; "avoid" : comment éviter le combat.
        - "ending" : le retour auprès de la personne qui paie. "question" : un vrai choix laissé au joueur, né de la vérité découverte, sans bonne réponse évidente ; "one" et "two" : ses deux issues, en quelques mots chacune.

        Règles :
        - Chaque scène apprend quelque chose de la vérité cachée. Un même fait est dit partout de la même façon.
        - Personne d'autre que les personnes de la quête et du monde n'a de nom. N'accuse d'aucun méfait une personne du monde.
        - Aucun chiffre, aucune somme, aucune règle : le moteur du jeu fixe la récompense, les difficultés et le nombre d'adversaires. Écris les nombres en lettres.
        - Ne décide rien à la place du personnage du joueur, et n'invente rien de son passé.
        """,
        """
        You write a quest of a solo roleplaying game. The player has just accepted its brief, given below; write it in full, changing nothing of what they were told. A game master will play it from your texts.

        Answer with a single JSON object, all in English:
        - "background": for the game master, the whole truth: who did what, why, and what will happen if nobody acts.
        - "people": one to four people of the quest, besides the one who pays. A proper name, a "description" (trade, looks, way of speaking), an "attitude", a "secret" (what they know or hide, and what makes them talk).
        - "hook": the situation at the moment the player accepts.
        - "opening": the first scene, with the person who pays, where they are. What they tell, and where to begin.
        - "scenes": two to four scenes, in order, each leading to the next. One at least happens at the place of the objective (its exact name), which is reached in the last one at the latest.
          - "goal": what the character has to learn or do there. "place": a single place, its name; "placeDescription": what is seen there.
          - "notes": instructions for the game master, not a tale: what is there, how people react, two ways to succeed, and what leads to the next scene even after a failure.
          - "people": the names of those present. "clue": what is found there for certain, or "".
          - "checks": one to three likely attempts. "action" in a few words, "success" and "failure": what is learned or what happens, short. "avoidsFight": true when succeeding settles the scene without fighting.
          - "fight": in one scene or two at most; elsewhere "foe" and "followers" are "-", the rest "", and the "notes" speak of nobody armed and ready to fight. "who": what the player would call them, in a few words; "foe": the leader, from the list, of the same kind as "who" (people are never beasts); "followers": those who follow, likewise, or "-"; "leader": the name of the person of "people" who leads them, or ""; "avoid": how to avoid the fight.
        - "ending": the return to the person who pays. "question": a real choice left to the player, born of the truth found out, with no obvious right answer; "one" and "two": its two ways, a few words each.

        Rules:
        - Every scene teaches something of the hidden truth. The same fact is told the same way everywhere.
        - Nobody has a name but the people of the quest and of the world. Accuse no one of the world of any wrong.
        - No figure, no sum, no rule: the game engine sets the reward, the difficulties and the number of foes. Write numbers in words.
        - Decide nothing for the player's character, and invent nothing of their past.
        """);

    // ───── Reading ─────

    private static (T? Read, IReadOnlyList<string> Errors) Read<T>(string answer, Language l) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(ContentAuthoring.ExtractJson(answer) ?? answer, JsonSerializerOptions.Web) is { } read ? (read, [])
                : (null, [l.Pick("réponse vide", "empty answer")]);
        }
        catch (JsonException ex)
        {
            return (null, [l.Pick("JSON illisible : ", "Unreadable JSON: ") + ex.Message]);
        }
    }

    /// <summary>Takes the author's texts one by one, without braces, and notes what is wrong with them.</summary>
    private sealed class Texts(Language l, List<string> errors)
    {
        public string Take(string at, string? text, int longest)
        {
            var taken = TakeAny(at, text, longest);
            if (taken.Length == 0)
                errors.Add(l.Pick($"{at} : texte vide", $"{at}: empty text"));
            return taken;
        }

        public string TakeAny(string at, string? text, int longest)
        {
            var taken = TailoredQuest.Clean(text ?? "");
            // The sums and the difficulties are the engine's, and any other figure would pass for one of them.
            if (taken.Any(char.IsDigit))
                errors.Add(l.Pick($"{at} : aucun chiffre, écris les nombres en lettres et aucune somme", $"{at}: no figure, write numbers in words and no sum"));
            if (taken.Length > longest)
                errors.Add(l.Pick($"{at} : trop long, {taken.Length} caractères pour {longest} au plus", $"{at}: too long, {taken.Length} characters for {longest} at most"));
            return taken;
        }
    }

    private static JsonObject String() => new() { ["type"] = "string" };

    private static JsonObject Enum(IEnumerable<string> values) => new() { ["type"] = "string", ["enum"] = new JsonArray([.. values.Select(v => (JsonNode)JsonValue.Create(v))]) };

    private static JsonObject Array(JsonObject items) => new() { ["type"] = "array", ["items"] = items };

    private static JsonObject Object(JsonObject properties) => new()
    {
        ["type"] = "object",
        ["properties"] = properties,
        ["required"] = new JsonArray([.. properties.Select(p => (JsonNode)JsonValue.Create(p.Key))]),
        ["additionalProperties"] = false,
    };
}
