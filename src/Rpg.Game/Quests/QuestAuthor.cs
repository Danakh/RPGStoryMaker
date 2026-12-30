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
/// <param name="Wish">The goal the player typed for their character, or what they want changed in <paramref name="Earlier"/>; for a quest someone gives, the player's last words; null: the latest exchanges say it.</param>
/// <param name="Earlier">The brief of their goal they read already.</param>
/// <param name="Told">What the GM just told the player: someone elsewhere whom it names may ask, since the story sends the player to them.</param>
public sealed record QuestAuthorRequest(string Id, ResolvedSetting Setting, WorldState World, string Material, IReadOnlyList<string> Party, IReadOnlyList<string> Known, IReadOnlyList<string> Busy,
    string Here, IReadOnlyList<int> Levels, ulong Seed, Language Language, string? Wish = null, QuestBrief? Earlier = null, string? Told = null);

/// <param name="Quest">The quest; null: none, for the reasons in <paramref name="Errors"/>.</param>
/// <param name="Personal">No quest because nobody would ask for it: what the player is after is a goal of their character's own (<see cref="QuestAuthor.GoalAsync"/>).</param>
/// <param name="Errors">What was sent back to the model; without a quest, why there is none.</param>
public sealed record TailoredWriting(QuestBrief? Brief, Adventure? Quest, int Attempts, IReadOnlyList<string> Errors, bool Personal = false);

/// <summary>
/// The author model (<see cref="ModelRole.Author"/>) writes a quest for one game, in two calls: a short brief from what was said and
/// the world, offered to the player; then, once accepted, the whole (<see cref="QuestPlan"/>). Both are checked, their errors sent
/// back to the model; <see cref="TailoredQuest"/> makes the adventure, whose figures and offer are the engine's. For a goal the
/// player sets their own character, the brief is another one (<see cref="GoalAsync"/>), which they confirm instead of accepting.
/// </summary>
public static class QuestAuthor
{
    public const int DefaultMaxCorrections = 2;

    private const int LongestTitle = 80, LongestBriefText = 1000, LongestPlanText = 3000;

    /// <summary>What an attempt, a foe or a way of the final choice is called: "a few words", where Qwen4 writes a sentence or two. 160 had a whole quest written again for 37 too many (2026-12-29).</summary>
    private const int LongestPlanLabel = 400;

    public static Task<TailoredWriting> BriefAsync(ILlmProvider author, QuestAuthorRequest request, IGameRules rules,
        int maxCorrections = DefaultMaxCorrections, CancellationToken cancellationToken = default) =>
        AskAsync(author, BriefInstructions(request.Language), BriefMaterial(request), "quest_brief", BriefSchema(), answer => CheckBrief(answer, request, rules),
            request.Language, maxCorrections, cancellationToken);

    /// <summary>The brief of a goal of the character's own, or that brief corrected.</summary>
    public static Task<TailoredWriting> GoalAsync(ILlmProvider author, QuestAuthorRequest request, IGameRules rules,
        int maxCorrections = DefaultMaxCorrections, CancellationToken cancellationToken = default) =>
        AskAsync(author, GoalInstructions(request.Language), GoalMaterial(request), "goal_brief", GoalSchema(), answer => CheckGoal(answer, request, rules),
            request.Language, maxCorrections, cancellationToken);

    public static Task<TailoredWriting> WholeAsync(ILlmProvider author, QuestAuthorRequest request, QuestBrief brief, IGameRules rules,
        int maxCorrections = DefaultMaxCorrections, CancellationToken cancellationToken = default) =>
        AskAsync(author, PlanInstructions(request.Language, brief.Goal is not null), PlanMaterial(request, brief, rules.Quests!.Tailored!), "quest", PlanSchema(rules.Quests!.Tailored!, request.Language, brief),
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
            // Neither a quest nor an error: it is a goal of the character's own.
            if (quest is not null || errors.Count == 0)
                return new TailoredWriting(brief, quest, attempt, sentBack, Personal: quest is null);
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

    /// <summary>Reads a brief: with the quest it gives as it stands (<see cref="TailoredQuest.Outline"/>), or the errors for the model; neither when the character wants it for themselves.</summary>
    public static (QuestBrief? Brief, Adventure? Quest, IReadOnlyList<string> Errors) CheckBrief(string answer, QuestAuthorRequest request, IGameRules rules)
    {
        var l = request.Language;
        if (Read<BriefJson>(answer, l) is var (read, unreadable) && read is null)
            return (null, null, unreadable);
        if (read.Whose?.Trim() == Character)
            return (null, null, []);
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
        var (giverId, giverPlace) = ((string?)null, request.Here);
        if (request.World.FindNpc(giver) is { } known)
        {
            if (known.Status != NpcStatus.Alive || known.Companion)
                errors.Add(l.Pick($"giver : {known.Name} ne peut pas demander cela (mort, disparu ou compagnon du joueur)", $"giver: {known.Name} cannot ask for it (dead, gone or the player's companion)"));
            else if (!known.Following && request.World.LocationById(known.LocationId) is { } at)
            {
                if (TooFar(request, known))
                    errors.Add(l.Pick($"giver : {known.Name} est ailleurs ({at.Name}) ; quelqu'un d'ici, ou une personne nouvelle", $"giver: {known.Name} is elsewhere ({at.Name}); someone from here, or a new person"));
                giverPlace = at.Id;
            }
            (giver, giverId) = (known.Name, known.SourceId is { } source && request.Setting.FindNpc(source) is not null ? source : null);
            if (!summary.Contains(giver, StringComparison.OrdinalIgnoreCase) && errors.Count == 0)
                errors.Add(l.Pick($"summary : nomme la personne qui demande par son nom entier, « {giver} »", $"summary: name who asks by their whole name, \"{giver}\""));
        }
        if (errors.Count > 0)
            return (null, null, errors);

        var brief = new QuestBrief(title, giver, look, giverId, giverPlace, objective, summary, place, placeLook, truth, request.Here, request.Levels, request.Seed, Wish: request.Wish);
        var (quest, invalid) = Make(request, brief, TailoredQuest.Outline(brief, l), rules);
        return quest is null ? (null, null, invalid) : (brief, quest, []);
    }

    /// <summary>Whether someone the world knows is elsewhere, in another settlement, without the story having just sent the player to them.</summary>
    private static bool TooFar(QuestAuthorRequest request, Npc person) =>
        !person.Following && request.World.LocationById(person.LocationId) is { } at && at.Id != request.Here
        && (QuestFiller.SettlementOf(request.World, at) is not { } home || home.Id != QuestFiller.SettlementOf(request.World, request.World.LocationById(request.Here))?.Id)
        && !TextKeys.Normalize(request.Told ?? "").Contains(TextKeys.Normalize(person.Name), StringComparison.Ordinal);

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

    /// <summary>The quest <paramref name="brief"/> alone gives, begun in the place it names; null when it no longer holds.</summary>
    public static Adventure? Outline(string id, QuestBrief brief, IGameRules rules, ResolvedSetting setting, WorldState world, Language l)
    {
        try
        {
            return TailoredQuest.Make(id, brief, TailoredQuest.Outline(brief, l), rules, setting, world);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>Values of "whose": someone would ask for the quest, or the character wants it for themselves.</summary>
    private const string Someone = "someone", Character = "character";

    private sealed record BriefJson(string? Whose, string? Title, PersonJson? Giver, string? Objective, string? Summary, PlaceJson? Place, string? Truth);

    private sealed record PersonJson(string? Name, string? Description);

    private sealed record PlaceJson(string? Name, string? Description);

    private static JsonObject BriefSchema() => Object(new()
    {
        ["whose"] = Enum([Someone, Character]),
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
        // Said before it answers: told so only afterwards, Qwen4 35B chose the same innkeeper of another town three times (2026-12-30).
        if (request.World.Npcs.Where(n => n is { Status: NpcStatus.Alive, Companion: false } && TooFar(request, n)).Select(n => n.Name).ToList() is { Count: > 0 } far)
            sb.AppendLine(l.Pick($"Personnes qui sont ailleurs, trop loin pour demander quoi que ce soit ici : {string.Join(", ", far)}.", $"People who are elsewhere, too far away to ask for anything here: {string.Join(", ", far)}."));
        // Quoted apart from the exchanges: Qwen4 35B wrote a parcel to deliver for a player who asked for a stolen heirloom to take back (2026-12-30).
        if (request.Wish is { } wish)
            sb.AppendLine(l.Pick($"Les derniers mots du joueur : « {wish} »\nS'ils disent quelle quête il cherche, écris celle-là : la même chose à faire, au même genre d'endroit, de la façon qu'il dit.",
                $"The player's last words: \"{wish}\"\nIf they say what quest they are looking for, write that one: the same thing to do, in the same kind of place, the way they say."));
        return sb.Append(l.Pick("Écris le résumé de la quête que le joueur cherche.", "Write the brief of the quest the player is looking for.")).ToString();
    }

    public static string BriefInstructions(Language l) => l.Pick(
        """
        Tu prépares une quête pour une partie de jeu de rôle en solo. Le joueur poursuit quelque chose qu'aucune quête prête n'offre : lis les derniers échanges, trouve ce qu'il cherche (une piste, une rumeur, un souhait) et écris le résumé d'une quête qui y répond. Elle lui sera proposée ; si elle est acceptée, tu l'écriras en entier.

        Réponds par un unique objet JSON, tout en français (sauf "whose") :
        - "whose" : "character" seulement si c'est le personnage qui veut cela pour lui-même, pour une raison à lui (retrouver un proche, une revanche, un rêve, un bien perdu) et que personne n'aurait à le lui demander ni à le payer ; laisse alors "" partout ailleurs. "someone" dans tous les autres cas : du travail, une rumeur, un mystère, un service ; et toujours quand il demande si quelqu'un cherche ou veut quelque chose.
        - "title" : court et propre à cette quête.
        - "giver" : la personne qui demande et paiera. Quelqu'un déjà rencontré ici si cela convient (son nom exact), sinon une personne nouvelle avec un nom propre. "description" : métier, allure, façon de parler, en une phrase.
        - "place" : le lieu de l'objectif, un seul (s'il y a plusieurs choses à faire ailleurs, celui de la plus importante). Un lieu connu (son nom exact) ou un lieu nouveau, proche. "description" : ce qu'on y voit.
        - "truth" : pour le maître du jeu seulement. Ce qui se passe vraiment, qui en est la cause et pourquoi, et la surprise que le joueur découvrira. En deux ou trois phrases.
        - "objective" : une phrase, ce qu'il y a de précis à faire ou à rapporter, dont on sait sans hésiter si c'est fait. Le plus souvent une seule chose ; deux à quatre choses du même ordre, chacune dans un lieu à elle, quand c'est ce que le joueur cherche (trois ingrédients, trois témoins) : nomme-les toutes, ne les réduis pas à une seule. S'il veut choisir sa façon de faire (par la ruse, par la force), dis le but et que la façon est à son choix. Rien de la vérité cachée.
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
        - "whose": "character" only if it is the character who wants it for themselves, for a reason of their own (finding someone close, a revenge, a dream, a lost belonging) and nobody would have to ask them for it nor pay for it; then leave "" everywhere else. "someone" in every other case: work, a rumor, a mystery, a favor; and always when they ask whether someone needs or wants something.
        - "title": short, and this quest's own.
        - "giver": who asks and will pay. Someone already met here if it fits (their exact name), else a new person with a proper name. "description": trade, looks, way of speaking, in one sentence.
        - "place": where the objective is, a single place (when there are several things to do elsewhere, that of the most important one). A known one (its exact name) or a new one, nearby. "description": what is seen there.
        - "truth": for the game master only. What is really going on, who is behind it and why, and the surprise the player will find out. In two or three sentences.
        - "objective": one sentence, what precisely is to be done or brought back, which is plainly done or not. Most often a single thing; two to four things of a kind, each in a place of its own, when that is what the player is after (three ingredients, three witnesses): name them all, do not cut them down to one. If they want to choose how to go about it (by cunning, by force), say the aim, and that the way is theirs to choose. Nothing of the hidden truth.
        - "summary": what is announced, in two sentences, in the third person: who asks (their name), what, where. Nothing of the hidden truth.

        Rules:
        - A small story, played in one evening: one problem, one cause, one ending. No threat to the world.
        - Start from what was said and from the world described; contradict nothing that is established, and accuse no one of the world of any wrong.
        - No figure and no sum: the game engine sets the reward and adds it. Write numbers in words.
        - The character has accepted nothing yet. Their past and family are the player's: reveal nothing of them that was not said; a trace or a witness is enough.
        """);

    // ───── The brief of a goal the player sets their own character ─────

    /// <summary>What a goal may take for granted at most: past that, it is the author's story and no longer the player's.</summary>
    private const int MostAssumed = 6;

    /// <summary>Reads the brief of a goal: with the quest it gives as it stands, or the errors for the model.</summary>
    private static (QuestBrief? Brief, Adventure? Quest, IReadOnlyList<string> Errors) CheckGoal(string answer, QuestAuthorRequest request, IGameRules rules)
    {
        var l = request.Language;
        if (Read<GoalJson>(answer, l) is var (read, unreadable) && read is null)
            return (null, null, unreadable);
        var errors = new List<string>();
        var texts = new Texts(l, errors);
        var wish = texts.Take("goal", read.Goal, LongestPlanLabel);
        var title = texts.Take("title", read.Title, LongestTitle);
        var objective = texts.Take("objective", read.Objective, LongestBriefText);
        var lead = texts.Take("lead", read.Lead, LongestBriefText);
        var assumes = (read.Assumes ?? []).Where(a => !string.IsNullOrWhiteSpace(a)).Index().Select(a => texts.Take($"assumes[{a.Index}]", a.Item, LongestPlanLabel)).Distinct().ToList();
        var place = texts.Take("place.name", read.Place?.Name, LongestTitle);
        var placeLook = texts.Take("place.description", read.Place?.Description, LongestBriefText);
        var truth = texts.Take("truth", read.Truth, LongestBriefText);
        if (assumes.Count > MostAssumed)
            errors.Add(l.Pick($"assumes : {assumes.Count} suppositions, {MostAssumed} au plus ; demande moins au passé du personnage", $"assumes: {assumes.Count} of them, {MostAssumed} at most; ask less of the character's past"));
        if (request.Known.Any(k => WorldState.SameName(k, title)))
            errors.Add(l.Pick($"title : la quête « {title} » existe déjà, trouve un autre titre", $"title: the quest \"{title}\" already exists, find another title"));
        if (errors.Count > 0)
            return (null, null, errors);
        var brief = new QuestBrief(title, "", "", null, request.Here, objective, $"{TailoredQuest.Sentence(objective)} {lead}", place, placeLook, truth, request.Here, request.Levels, request.Seed,
            new PersonalGoal(wish, lead, assumes, read.FirstStep == true));
        var (quest, invalid) = Make(request, brief, TailoredQuest.Outline(brief, l), rules);
        return quest is null ? (null, null, invalid) : (brief, quest, []);
    }

    private sealed record GoalJson(string? Goal, bool? FirstStep, string? Title, string? Objective, string? Lead, IReadOnlyList<string?>? Assumes, PlaceJson? Place, string? Truth);

    private static JsonObject GoalSchema() => Object(new()
    {
        ["goal"] = String(),
        ["firstStep"] = new JsonObject { ["type"] = "boolean" },
        ["place"] = Object(new() { ["name"] = String(), ["description"] = String() }),
        ["truth"] = String(),
        ["title"] = String(),
        ["objective"] = String(),
        ["lead"] = String(),
        // Last: it lists what the texts before it took for granted.
        ["assumes"] = Array(String()),
    });

    private static string GoalMaterial(QuestAuthorRequest request)
    {
        var l = request.Language;
        var sb = new StringBuilder(request.Material).AppendLine().AppendLine();
        sb.AppendLine(l.Pick($"Le personnage est à : {request.World.LocationById(request.Here)?.Name}.", $"The character is at: {request.World.LocationById(request.Here)?.Name}."));
        if (request.Known.Count > 0)
            sb.AppendLine(l.Pick($"Titres déjà pris : {string.Join(" ; ", request.Known)}.", $"Titles already taken: {string.Join("; ", request.Known)}."));
        if (request.Earlier is { Goal: { } goal } earlier)
        {
            sb.AppendLine().AppendLine(l.Pick("## Le résumé que le joueur a lu", "## The brief the player read"));
            sb.AppendLine(JsonSerializer.Serialize(new GoalJson(goal.Wish, goal.FirstStep, earlier.Title, earlier.Objective, goal.Lead, [.. goal.Assumes], new(earlier.Place, earlier.PlaceDescription), earlier.Truth), Readable));
            return sb.Append(request.Wish is { } change ? l.Pick($"Le joueur demande de le corriger : « {change} »\nRéécris-le en entier : change ce qu'il demande et ce qui en dépend, garde le reste. Ce qu'il vient de dire de son personnage est vrai : dis-le dans \"assumes\", dans ses mots, à la place de ce qu'il corrige.",
                $"The player asks to correct it: \"{change}\"\nWrite it all again: change what they ask and what depends on it, keep the rest. What they just said of their character is true: say it in \"assumes\", in their words, in place of what it corrects.") : "").ToString();
        }
        return sb.Append(request.Wish is { } wish ? l.Pick($"Le but que le joueur fixe à son personnage : « {wish} »\nÉcris-en le résumé.", $"The goal the player sets their character: \"{wish}\"\nWrite its brief.")
            : l.Pick("Le but du personnage est dans les derniers échanges, dans les mots du joueur. Écris-en le résumé.", "The character's goal is in the latest exchanges, in the player's words. Write its brief.")).ToString();
    }

    private static readonly JsonSerializerOptions Readable = new(JsonSerializerOptions.Web) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string GoalInstructions(Language l) => l.Pick(
        """
        Tu prépares une quête pour une partie de jeu de rôle en solo. C'est un but que le joueur fixe lui-même à son personnage : personne ne le lui demande, personne ne le paiera. Écris-en le résumé. Le joueur le lira, le corrigera s'il le veut, puis le confirmera ; tu écriras ensuite la quête en entier.

        Réponds par un unique objet JSON, tout en français :
        - "goal" : ce que veut le joueur, en quelques mots, à l'infinitif (« retrouver mon frère »).
        - "firstStep" : true si ce but est trop grand pour une soirée (devenir roi, venger un peuple) : la quête en est alors une première étape, qui en rapproche clairement le personnage lui-même (gagner l'appui des anciens du village), pas le but de quelqu'un d'autre, et vaut la peine d'être atteinte par elle-même. Sinon false : retrouver une personne ou un objet tient en une quête.
        - "place" : le lieu de l'objectif, un seul. Un lieu connu (son nom exact) ou un lieu nouveau, proche. "description" : ce qu'on y voit.
        - "truth" : pour le maître du jeu seulement, jamais montré au joueur. Ce qui se passe vraiment, qui en est la cause et pourquoi, et la surprise que le joueur découvrira. En deux ou trois phrases.
        - "title" : court et propre à cette quête. Il ne révèle rien non plus.
        - "objective" : une phrase, une chose précise à atteindre, dont on sait sans hésiter si elle est faite. Rien de la vérité cachée, ni ce que le personnage doit découvrir : s'il cherche quelqu'un ou quelque chose, l'objectif est de le trouver, sans dire où (« Retrouver Tam et savoir pourquoi il est parti », pas « Rejoindre Tam au vieux moulin »).
        - "lead" : la première piste, en une ou deux phrases : ce que le personnage vient d'apprendre ou possède déjà, et par où commencer. Elle part de l'endroit où il est. Rien de la vérité cachée.
        - "assumes" : tout ce que tes textes, "truth" comprise, tiennent pour vrai du personnage, de son passé ou de ses proches et que le joueur n'a pas dit : un nom, un lien, une date, un souvenir. Une phrase courte chacun, à la troisième personne. Le joueur les confirmera. Le moins possible ; [] s'il n'y en a pas. Quand la vérité cachée s'appuie sur un proche, dis ici ce qu'il est pour le personnage, pas ce qui lui est arrivé.

        Règles :
        - Une petite histoire, jouable en une soirée : un obstacle, une cause, une fin.
        - Le personnage et son passé sont au joueur. La vérité peut dire où se trouve un proche et pourquoi ; jamais qu'il est mort, ni qu'il a trahi le personnage, ni que le personnage n'est pas celui qu'il croit, sauf si le joueur l'a dit.
        - Pars de ce qui a été dit et du monde décrit ; ne contredis rien de ce qui est établi, et n'accuse d'aucun méfait une personne du monde.
        - Aucun chiffre, aucune somme, aucune récompense. Écris les nombres en lettres.
        """,
        """
        You prepare a quest for a solo roleplaying game. It is a goal the player sets their own character: nobody asks them for it, nobody will pay for it. Write its brief. The player will read it, correct it if they like, then confirm it; you will then write the quest in full.

        Answer with a single JSON object, all in English:
        - "goal": what the player wants, in a few words, starting with a verb ("find my brother").
        - "firstStep": true if this goal is too large for one evening (become king, avenge a people): the quest is then a first step that plainly brings the character themselves closer to it (win the support of the village's elders), not someone else's goal, and is worth reaching by itself. Otherwise false: finding a person or a thing fits in one quest.
        - "place": where the objective is, a single place. A known one (its exact name) or a new one, nearby. "description": what is seen there.
        - "truth": for the game master only, never shown to the player. What is really going on, who is behind it and why, and the surprise the player will find out. In two or three sentences.
        - "title": short, and this quest's own. It gives nothing away either.
        - "objective": one sentence, one precise thing to reach, which is plainly done or not. Nothing of the hidden truth, nor of what the character has to find out: when they look for someone or something, the objective is to find them, without saying where ("Find Tam and learn why he left", not "Reach Tam at the old mill").
        - "lead": the first lead, in one or two sentences: what the character has just learned or already has, and where to begin. It starts from where they are. Nothing of the hidden truth.
        - "assumes": all that your texts, "truth" included, take as true of the character, their past or those close to them, and that the player has not said: a name, a bond, a date, a memory. One short sentence each, in the third person. The player will confirm them. As few as possible; [] if there are none. When the hidden truth rests on someone close, say here what they are to the character, not what happened to them.

        Rules:
        - A small story, played in one evening: one obstacle, one cause, one ending.
        - The character and their past are the player's. The truth may say where someone close to them is and why; never that they are dead, nor that they betrayed the character, nor that the character is not who they think, unless the player said it.
        - Start from what was said and from the world described; contradict nothing that is established, and accuse no one of the world of any wrong.
        - No figure, no sum, no reward. Write numbers in words.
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
        var texts = new Texts(l, errors, spell: true);
        // What a provider without a strict schema leaves out reads as null.
        var people = (read.People ?? []).OfType<PlanPerson>().Where(p => (brief.Goal is not null || !WorldState.SameName(p.Name ?? "", brief.Giver)) && !request.Party.Any(m => WorldState.SameName(m, p.Name ?? ""))).Index()
            .Select(p => new PlanPerson(texts.Take($"people[{p.Index}].name", p.Item.Name, LongestTitle), texts.Take($"people[{p.Index}].description", p.Item.Description, LongestPlanText),
                p.Item.Attitude ?? "", texts.TakeAny($"people[{p.Index}].secret", p.Item.Secret, LongestPlanText)))
            .DistinctBy(p => TextKeys.Normalize(p.Name)).ToList();
        var outline = TailoredQuest.Outline(brief, l);
        var opening = new PlanOpening(Or("opening.title", read.Opening?.Title, outline.Opening.Title, LongestTitle), Or("opening.goal", read.Opening?.Goal, outline.Opening.Goal),
            Or("opening.notes", read.Opening?.Notes, outline.Opening.Notes), Checks("opening", read.Opening?.Checks), NotOfTheParty(read.Opening?.People));
        var scenes = (read.Scenes ?? []).OfType<PlanScene>().Index().Select(s => Scene($"scenes[{s.Index}]", s.Item)).ToList();
        // Going back to whoever pays is the ending: written as a scene too, it was played twice, or was one of the tasks (Qwen4, 2026-12-30).
        if (brief.Goal is null && scenes.Count > TailoredQuest.LeastScenes && scenes[^1] is { Fight: null } back && back.People.Any(p => WorldState.SameName(p, brief.Giver))
            && scenes.SkipLast(1).Any(s => s.Place == brief.Place))
            scenes.RemoveAt(scenes.Count - 1);
        var question = texts.TakeAny("ending.question", read.Ending?.Question, LongestPlanText);
        var ending = new PlanEnding(Or("ending.title", read.Ending?.Title, outline.Ending.Title, LongestTitle), Or("ending.notes", read.Ending?.Notes, outline.Ending.Notes), question,
            question.Length == 0 ? "" : texts.Take("ending.one", read.Ending?.One, LongestPlanLabel), question.Length == 0 ? "" : texts.Take("ending.two", read.Ending?.Two, LongestPlanLabel));
        var plan = new QuestPlan(Or("hook", read.Hook, outline.Hook), Or("background", read.Background, outline.Background), people, opening, scenes, ending,
            // Anything else is the order of the scenes: not worth writing the quest again.
            brief.Goal is null ? TailoredQuest.Courses.FirstOrDefault(c => string.Equals(c, read.Course?.Trim(), StringComparison.OrdinalIgnoreCase)) : null);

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
        if (plan.Course is TailoredQuest.AnyOrder or TailoredQuest.OneWay && scenes.GroupBy(s => TextKeys.Normalize(s.Task is { Length: > 0 } task ? task : s.Title)).Any(g => g.Count() > 1))
            errors.Add(l.Pick("scenes : deux scènes ont la même « task », dis pour chacune ce qu'il y a à y faire", "scenes: two scenes have the same \"task\", say for each what is to be done there"));
        if (errors.Count > 0)
            return (null, null, errors);
        var (quest, invalid) = Make(request, brief, plan, rules);
        return (brief, quest, invalid);

        // Left empty, it is not worth writing the quest again: what the brief says does instead (a quest in French was refused three times
        // for the notes of its two ends, and played without any of its scenes, 2026-12-30).
        string Or(string at, string? text, string otherwise, int longest = LongestPlanText) => texts.TakeAny(at, text, longest) is { Length: > 0 } given ? given : TailoredQuest.Clean(otherwise);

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
            return new PlanScene(texts.Take($"{at}.title", scene.Title, LongestTitle), Or($"{at}.goal", scene.Goal, scene.Title ?? ""), place,
                known ? texts.TakeAny($"{at}.placeDescription", scene.PlaceDescription, LongestPlanText) : texts.Take($"{at}.placeDescription", scene.PlaceDescription, LongestPlanText),
                texts.Take($"{at}.notes", scene.Notes, LongestPlanText), 
                // An extra the list of people does not have ("a lookout") is in the notes, and not worth writing the quest again.
                NotOfTheParty(scene.People),
                Checks(at, scene.Checks), texts.TakeAny($"{at}.clue", scene.Clue, LongestPlanText), fight, texts.TakeAny($"{at}.task", scene.Task, LongestPlanLabel));
        }

        IReadOnlyList<string> NotOfTheParty(IReadOnlyList<string>? names) => [.. (names ?? []).OfType<string>().Where(n => !request.Party.Any(p => WorldState.SameName(p, n)))];

        IReadOnlyList<PlanCheck> Checks(string scene, IReadOnlyList<PlanCheck>? checks) => [.. (checks ?? []).OfType<PlanCheck>()
            // Half written, a check is no loss: the GM asks for its own.
            .Where(c => !string.IsNullOrWhiteSpace(c.Action) && !string.IsNullOrWhiteSpace(c.Success) && !string.IsNullOrWhiteSpace(c.Failure)).Index().Select(c =>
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

    private static JsonObject PlanSchema(ITailoredQuestRules rules, Language l, QuestBrief brief)
    {
        var foes = rules.Foes(brief.Levels).Select(f => f.Name[l]).Prepend(TailoredQuest.Nobody).Distinct().ToList();
        JsonObject Checks() => Array(Object(new()
        {
            ["action"] = String(),
            ["skill"] = Enum(rules.Skills.Select(s => s[l])),
            ["difficulty"] = Enum(System.Enum.GetNames<QuestDifficulty>().Select(d => d.ToLowerInvariant())),
            ["success"] = String(),
            ["failure"] = String(),
            ["avoidsFight"] = new JsonObject { ["type"] = "boolean" },
        }));
        var opening = new JsonObject { ["title"] = String(), ["goal"] = String(), ["notes"] = String(), ["checks"] = Checks() };
        // The one who pays is there, else those the author says.
        if (brief.Goal is not null)
            opening.Insert(3, "people", Array(String()));
        var plan = new JsonObject
        {
            ["background"] = String(),
            ["people"] = Array(Object(new() { ["name"] = String(), ["description"] = String(), ["attitude"] = Enum(["friendly", "indifferent", "hostile"]), ["secret"] = String() })),
            ["hook"] = String(),
            ["opening"] = Object(opening),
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
        };
        // Said before the scenes are written: they are not told the same way.
        if (brief.Goal is null)
        {
            plan.Insert(1, "course", Enum(TailoredQuest.Courses));
            plan["scenes"]!["items"]!["properties"]!.AsObject().Insert(1, "task", String());
            plan["scenes"]!["items"]!["required"]!.AsArray().Insert(1, "task");
        }
        return Object(plan);
    }

    private static string PlanMaterial(QuestAuthorRequest request, QuestBrief brief, ITailoredQuestRules rules)
    {
        var l = request.Language;
        var at = request.World.LocationById(brief.GiverPlace)?.Name;
        return $"{request.Material}\n\n" + l.Pick(
            $"""
            {(brief.Goal is { } but ? $"""
            ## Le but confirmé par le joueur, à écrire en entier
            Titre : {brief.Title}
            Ce que veut le personnage : {but.Wish}{(but.FirstStep ? " (cette quête n'en est qu'une première étape)" : "")}
            Il est à : « {at} »
            Annoncé au joueur : {brief.Summary}
            Vrai du personnage, confirmé par le joueur : {(but.Assumes.Count == 0 ? "rien de plus" : string.Join(" ", but.Assumes.Select(TailoredQuest.Sentence)))}
            """ : $"""
            ## La quête acceptée, à écrire en entier
            Titre : {brief.Title}
            Demandée et payée par : {brief.Giver} ({brief.GiverDescription}), à « {at} »
            Annoncé au joueur : {brief.Summary}{(brief.Wish is { } dit ? $"\nCe que le joueur avait dit : « {dit} »" : "")}
            """)}
            Objectif : {brief.Objective}
            Lieu de l'objectif : « {brief.Place} », {brief.PlaceDescription}
            Vérité cachée : {brief.Truth}

            Compétences ("skill") : {string.Join(", ", rules.Skills.Select(s => s[l]))}.
            Adversaires ("foe", "followers"), par nature :
            {FoesByKind()}
            """,
            $"""
            {(brief.Goal is { } goal ? $"""
            ## The goal the player confirmed, to be written in full
            Title: {brief.Title}
            What the character wants: {goal.Wish}{(goal.FirstStep ? " (this quest is only a first step towards it)" : "")}
            They are at: "{at}"
            Told to the player: {brief.Summary}
            True of the character, confirmed by the player: {(goal.Assumes.Count == 0 ? "nothing more" : string.Join(" ", goal.Assumes.Select(TailoredQuest.Sentence)))}
            """ : $"""
            ## The accepted quest, to be written in full
            Title: {brief.Title}
            Asked for and paid by: {brief.Giver} ({brief.GiverDescription}), at "{at}"
            Told to the player: {brief.Summary}{(brief.Wish is { } said ? $"\nWhat the player had said: \"{said}\"" : "")}
            """)}
            Objective: {brief.Objective}
            Place of the objective: "{brief.Place}", {brief.PlaceDescription}
            Hidden truth: {brief.Truth}

            Skills ("skill"): {string.Join(", ", rules.Skills.Select(s => s[l]))}.
            Foes ("foe", "followers"), by kind:
            {FoesByKind()}
            """);

        string FoesByKind() => string.Join("\n", rules.Foes(brief.Levels).GroupBy(f => f.Kind[l]).Select(g => l.Pick($"- {g.Key} : ", $"- {g.Key}: ") + string.Join(", ", g.Select(f => f.Name[l]))));
    }

    /// <param name="personal">The quest answers a <see cref="PersonalGoal"/>: nobody gives it nor pays for it.</param>
    public static string PlanInstructions(Language l, bool personal = false) => l.Pick(
        $"""
        Tu écris une quête d'une partie de jeu de rôle en solo. {(personal ? "C'est un but que le joueur fixe lui-même à son personnage : personne ne le lui demande ni ne le paie. Il vient d'en confirmer" : "Le joueur vient d'en accepter")} le résumé, donné plus bas ; écris-la en entier, sans rien changer à ce qui lui a été annoncé. Un maître du jeu la jouera d'après tes textes.

        Réponds par un unique objet JSON, tout en français (sauf les valeurs imposées) :
        - "background" : pour le maître du jeu, la vérité complète : qui a fait quoi, pourquoi, et ce qui arrivera si personne n'agit.
        {(personal ? "" : """
        - "course" : comment les scènes s'enchaînent. "inOrder" : chacune mène à la suivante. "anyOrder" : l'objectif demande plusieurs choses (trois objets, trois témoins, trois lieux), le joueur les fait dans l'ordre qu'il veut, toutes. "oneWay" : chaque scène est une façon différente d'atteindre tout l'objectif (par la ruse, par la force, par quelqu'un qui aide), le joueur en choisit une et une seule suffit ; ce qu'il faut savoir pour choisir est dit dans "opening". Prends ce qui va à l'objectif et à ce que le joueur a dit vouloir : s'il veut choisir sa façon de faire, ou si le résumé la laisse ouverte, c'est "oneWay" ; s'il y a plusieurs choses à réunir, "anyOrder".

        """)}- "people" : une à quatre personnes de la quête{(personal ? "" : ", en plus de celle qui paie")}. Un nom propre, une "description" (métier, allure, façon de parler), une "attitude", un "secret" (ce que la personne sait ou cache, et ce qui la fait parler).
        - "hook" : la situation au moment où le {(personal ? "personnage se met en route" : "joueur accepte")}.
        - "opening" : la première scène, {(personal ? "là où est le personnage : la première piste, comment il la suit, à qui il peut parler, et par où commencer. \"people\" : les noms des personnes présentes, ou []." : "avec la personne qui paie, là où elle est. Ce qu'elle raconte, et par où commencer.")}
        - "scenes" : deux à quatre scènes, {(personal ? "dans l'ordre, chacune menant à la suivante" : "selon \"course\" ; hors de \"inOrder\", chacune se suffit à elle-même, dans un lieu à elle, et aucune ne suppose qu'une autre a été jouée")}. Une au moins se passe au lieu de l'objectif (son nom exact), où il est atteint au plus tard dans la dernière. Ce que demande l'objectif s'y trouve vraiment : jamais disparu, ni remplacé par une preuve ou un reste. Le chemin va de l'avant : une scène qui précède ne mène pas déjà à l'endroit où il est atteint, pour en repartir et y revenir.{(personal ? "" : " Le retour auprès de la personne qui paie n'en est pas une : c'est \"ending\".")}
        {(personal ? "" : """
          - "task" : ce qu'il y a à y faire, en quelques mots, tel que le joueur le lit dans son journal dès le début, sans rien révéler ; "" quand "course" vaut "inOrder".

        """)}  - "goal" : ce que le personnage doit y apprendre ou y faire. "place" : un seul lieu, son nom ; "placeDescription" : ce qu'on y voit.
          - "notes" : des consignes pour le maître du jeu, pas un récit : ce qui s'y trouve, comment les gens réagissent, deux façons de réussir, et ce qui mène à la scène suivante même après un échec (dans celle où l'objectif est atteint : comment l'atteindre quand même).
          - "people" : les noms des personnes présentes. "clue" : ce qu'on y découvre à coup sûr, ou "".
          - "checks" : une à trois tentatives probables. "action" en quelques mots, "success" et "failure" : ce qui est appris ou ce qui arrive, court. "avoidsFight" : vrai quand réussir règle la scène sans combattre.
          - "fight" : dans une scène ou deux au plus ; ailleurs "foe" et "followers" valent "-", le reste "", et les "notes" n'annoncent aucun homme armé prêt à se battre. "who" : comment le joueur les appellerait, en quelques mots ; "foe" : le meneur, pris dans la liste, de la même nature que "who" (des gens ne sont jamais des bêtes) ; "followers" : ceux qui le suivent, de même, ou "-" ; "leader" : le nom de la personne de "people" qui les mène, ou "" ; "avoid" : comment éviter le combat.
        - "ending" : {(personal ? "le but est atteint, à l'endroit de la dernière scène : ce que le personnage a devant lui, et ce que cela change" : "le retour auprès de la personne qui paie")}. "question" : un vrai choix laissé au joueur, né de la vérité découverte, sans bonne réponse évidente, sur ce qui vient après l'objectif, jamais sur la façon de l'atteindre ; "one" et "two" : ses deux issues, en quelques mots chacune.

        Règles :
        - Chaque scène apprend quelque chose de la vérité cachée. Un même fait est dit partout de la même façon.
        - Personne d'autre que les personnes de la quête et du monde n'a de nom. N'accuse d'aucun méfait une personne du monde.
        - Aucun chiffre, aucune somme, aucune règle : le moteur du jeu fixe la récompense, les difficultés et le nombre d'adversaires. Écris les nombres en lettres.
        - Ne décide rien à la place du personnage du joueur, et n'invente rien de son passé.{(personal ? " Ce que le joueur a confirmé est tout ce qu'on en sait. Un proche n'est ni mort ni traître, sauf si le résumé le dit." : "")}
        """,
        $"""
        You write a quest of a solo roleplaying game. {(personal ? "It is a goal the player sets their own character: nobody asks them for it nor pays for it. They have just confirmed" : "The player has just accepted")} its brief, given below; write it in full, changing nothing of what they were told. A game master will play it from your texts.

        Answer with a single JSON object, all in English:
        - "background": for the game master, the whole truth: who did what, why, and what will happen if nobody acts.
        {(personal ? "" : """
        - "course": how the scenes follow one another. "inOrder": each leads to the next. "anyOrder": the objective asks for several things (three objects, three witnesses, three places), the player does them in the order they like, all of them. "oneWay": each scene is a different way to reach the whole objective (by cunning, by force, through someone who helps), the player picks one and one is enough; what they need to know to pick is told in "opening". Take what suits the objective and what the player said they want: if they want to choose how to go about it, or the brief leaves the way open, it is "oneWay"; if there are several things to gather, "anyOrder".

        """)}- "people": one to four people of the quest{(personal ? "" : ", besides the one who pays")}. A proper name, a "description" (trade, looks, way of speaking), an "attitude", a "secret" (what they know or hide, and what makes them talk).
        - "hook": the situation at the moment the {(personal ? "character sets out" : "player accepts")}.
        - "opening": the first scene, {(personal ? "where the character is: the first lead, how they follow it, whom they can talk to, and where to begin. \"people\": the names of those present, or []." : "with the person who pays, where they are. What they tell, and where to begin.")}
        - "scenes": two to four scenes, {(personal ? "in order, each leading to the next" : "as \"course\" says; outside \"inOrder\", each stands by itself, in a place of its own, and none assumes that another was played")}. One at least happens at the place of the objective (its exact name), which is reached in the last one at the latest. What the objective asks for is really there: never gone, nor replaced by a proof or by what is left of it. The way goes forward: no earlier scene already leads to the very spot where it is reached, only to leave it and come back.{(personal ? "" : " Going back to whoever pays is not one of them: it is \"ending\".")}
        {(personal ? "" : """
          - "task": what is to be done there, in a few words, as the player reads it in their journal from the start, giving nothing away; "" when "course" is "inOrder".

        """)}  - "goal": what the character has to learn or do there. "place": a single place, its name; "placeDescription": what is seen there.
          - "notes": instructions for the game master, not a tale: what is there, how people react, two ways to succeed, and what leads to the next scene even after a failure (in the one where the objective is reached: how to reach it all the same).
          - "people": the names of those present. "clue": what is found there for certain, or "".
          - "checks": one to three likely attempts. "action" in a few words, "success" and "failure": what is learned or what happens, short. "avoidsFight": true when succeeding settles the scene without fighting.
          - "fight": in one scene or two at most; elsewhere "foe" and "followers" are "-", the rest "", and the "notes" speak of nobody armed and ready to fight. "who": what the player would call them, in a few words; "foe": the leader, from the list, of the same kind as "who" (people are never beasts); "followers": those who follow, likewise, or "-"; "leader": the name of the person of "people" who leads them, or ""; "avoid": how to avoid the fight.
        - "ending": {(personal ? "the goal is reached, where the last scene is: what the character has before them, and what it changes" : "the return to the person who pays")}. "question": a real choice left to the player, born of the truth found out, with no obvious right answer, about what comes after the objective, never about how to reach it; "one" and "two": its two ways, a few words each.

        Rules:
        - Every scene teaches something of the hidden truth. The same fact is told the same way everywhere.
        - Nobody has a name but the people of the quest and of the world. Accuse no one of the world of any wrong.
        - No figure, no sum, no rule: the game engine sets the reward, the difficulties and the number of foes. Write numbers in words.
        - Decide nothing for the player's character, and invent nothing of their past.{(personal ? " What the player confirmed is all that is known of it. Someone close to them is neither dead nor a traitor, unless the brief says so." : "")}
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
    /// <param name="spell">Numbers standing alone are written in words, as asked, rather than sent back: a "3 days ago" in the notes had a whole quest refused three times (2026-12-30).</param>
    private sealed class Texts(Language l, List<string> errors, bool spell = false)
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
            if (spell)
                taken = NumberWords.SpellOut(taken, l);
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
