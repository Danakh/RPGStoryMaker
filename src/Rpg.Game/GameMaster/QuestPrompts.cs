using Rpg.Game.Adventures;
using Rpg.Localization;

namespace Rpg.Game.GameMaster;

/// <summary>An accepted quest whose first scene happens where the character already is, or elsewhere in the same settlement.</summary>
/// <param name="Place">Where the character is.</param>
/// <param name="Present">The people of the first scene who are right there: the talk with them goes on.</param>
/// <param name="LastExchange">What was just said, which the new chapter's transcript does not hold; null when nothing was.</param>
public sealed record QuestStart(string Place, IReadOnlyList<string> Present, string? LastExchange);

/// <summary>What the GM is told of the quests of a free game (<see cref="Engine.QuestDirector"/>): they exist before the GM speaks of them.</summary>
public static class QuestPrompts
{
    /// <summary>Value of the "scene" field while no quest is taken.</summary>
    public static LocalizedText FreeLabel { get; } = new("(partie libre)", "(free play)");

    /// <summary>Value of the "scene" field that asks for a quest to be written (<see cref="Quests.QuestAuthor"/>).</summary>
    public static LocalizedText AskLabel { get; } = new("(quête à écrire)", "(quest to write)");

    /// <summary>What the automatic player says to be offered a quest.</summary>
    public static LocalizedText LookForWork { get; } = new("je demande aux gens d'ici s'il y a du travail pour moi", "I ask the people here whether there is work for me");

    public static LocalizedText Accept(Adventure quest)
    {
        var title = quest.Title;
        return LocalizedText.Create(l => l.Pick($"j'accepte la quête « {title[l]} »", $"I accept the quest \"{title[l]}\""));
    }

    /// <summary>
    /// The quests offered here, as briefs: what may be said of them, and how the "scene" field takes one. A frame's summary names who
    /// asks and what they pay, their description comes with it (a judge only named became a shopkeeper in the GM's mouth, 2026-12-29); a
    /// written quest says it in its hook.
    /// </summary>
    /// <param name="first">The one written for this player (<see cref="Quests.TailoredQuest"/>).</param>
    /// <param name="firstAt">Where whoever asks for it is, when it is another town.</param>
    public static string Reminder(Language l, string settlement, IReadOnlyList<Adventure> quests, Adventure? first = null, string? firstAt = null)
    {
        var list = string.Join(l.Pick(" ; ", "; "), quests.Select(q => (Title: q.Title[l], Brief: (q == first ? l.Pick($"(écrite pour ce que le joueur cherche, à proposer avant les autres{(firstAt is null ? "" : $" ; qui la demande est à « {firstAt} », pas ici")}) ", $"(written for what the player is after, to be offered before the others{(firstAt is null ? "" : $"; whoever asks for it is at \"{firstAt}\", not here")}) ") : "") + (Engine.QuestDirector.FrameOf(q.Id) is null ? $"{q.Summary[l]} {q.Hook[l]}" : q.Summary[l] + Giver(q, l))))
            .Select(q => l.Pick($"« {q.Title} » : {q.Brief}", $"\"{q.Title}\": {q.Brief}")));
        return l.Pick(
            $"Partie libre, à {settlement}. Quêtes déjà écrites, à proposer ici : {list} Quand le joueur cherche du travail ou l'aventure, ou quand la scène s'y prête, fais-en proposer une par la personne nommée, avec ce lieu, cet objectif et cette récompense exacts, sans en jouer le début ; n'invente aucune autre quête. « scene » = « {FreeLabel[l]} » tant que le joueur n'a rien accepté ; le titre de la quête dès qu'il l'accepte : le moteur la commence alors et te donne la suite.",
            $"Free play, in {settlement}. Quests already written, to be offered here: {list} When the player looks for work or adventure, or when the scene lends itself to it, have the person named offer one, with this exact place, objective and reward, without playing its beginning; invent no other quest. \"scene\" = \"{FreeLabel[l]}\" while the player has accepted nothing; the quest's title as soon as they accept it: the engine then starts it and gives you what follows.");
    }

    /// <summary>After <see cref="Reminder"/>: the player may be after something else.</summary>
    public static string OtherReminder(Language l) => l.Pick(
        $"Ce que le joueur poursuit passe d'abord : quand son dernier message parle d'un mystère, d'un lieu, d'une personne ou d'un but qui n'est celui d'aucune de ces quêtes, ne lui en propose aucune à la place, « scene » = « {AskLabel[l]} » : {AskHow(l)}",
        $"What the player is after comes first: when their latest message is about a mystery, a place, a person or an aim that belongs to none of these quests, offer none of them instead, \"scene\" = \"{AskLabel[l]}\": {AskHow(l)}");

    /// <summary>Free play where no quest is ready: away from any settlement, or in one that has none.</summary>
    public static string AskReminder(Language l) => l.Pick(
        $"Partie libre, sans quête prête ici. Quand le joueur cherche du travail ou l'aventure, ou suit une piste qui en promet, « scene » = « {AskLabel[l]} » : {AskHow(l)} Sinon « scene » = « {FreeLabel[l]} ».",
        $"Free play, with no quest ready here. When the player looks for work or adventure, or follows a lead that promises some, \"scene\" = \"{AskLabel[l]}\": {AskHow(l)} Otherwise \"scene\" = \"{FreeLabel[l]}\".");

    private static string AskHow(Language l) => l.Pick(
        "une quête s'écrit alors pour cela et t'est donnée aussitôt ; ne raconte que la réaction immédiate, une ou deux phrases, sans inventer cette quête ni personne qui la propose.",
        "a quest is then written for it and given to you at once; narrate only the immediate reaction, one or two sentences, without inventing that quest nor anyone offering it.");

    /// <summary>The GM opened in the journal a quest of its own (<see cref="Engine.QuestDirector.Unwritten"/>).</summary>
    /// <param name="offers">The quests offered here.</param>
    /// <param name="mayAsk">One may be written now.</param>
    public static string Unwritten(string title, IReadOnlyList<Adventure> offers, bool mayAsk, Language l)
    {
        var known = offers.Count == 0 ? "" : l.Pick(
            $" Si c'est l'une de celles-ci que le joueur vient d'accepter, « scene » = son titre : {string.Join(", ", offers.Select(o => $"« {o.Title[l]} »"))}.",
            $" If it is one of these that the player has just accepted, \"scene\" = its title: {string.Join(", ", offers.Select(o => $"\"{o.Title[l]}\""))}.");
        var ask = !mayAsk ? "" : l.Pick(
            $" Si le joueur est à la poursuite d'autre chose, « scene » = « {AskLabel[l]} » : {AskHow(l)}",
            $" If the player is after something else, \"scene\" = \"{AskLabel[l]}\": {AskHow(l)}");
        return l.Pick(
            $"tu ouvres au journal « {title} », qui n'est pas une quête écrite : retire cette action update_quest.{known}{ask} Sinon garde ce moment comme il est, un petit service ou une rencontre qui se règle ici, sans mission ni récompense promise.",
            $"you open \"{title}\" in the journal, which is not a written quest: remove that update_quest action.{known}{ask} Otherwise keep this moment as it is, a small favour or an encounter settled here, with no mission nor reward promised.");
    }

    /// <summary>Engine message once a quest was written for the player: the GM has it offered now.</summary>
    /// <param name="giverAt">Where whoever asks is, when it is another town, to which the story has just sent the player; null: they are here.</param>
    public static string OfferWritten(Adventure quest, string place, Language l, string? giverAt = null) => giverAt is not null ? l.Pick(
        $"{GmPrompts.EngineTag(l)} Quête écrite pour ce que le joueur cherche, « {quest.Title[l]} » : {quest.Summary[l]}{Giver(quest, l)}\nLe personnage est toujours à « {place} », au même moment ; la personne qui demande est à « {giverAt} », pas ici. Enchaîne sans répéter ce qui vient d'être dit : quelqu'un d'ici, ou une annonce, apprend au personnage qui demande quoi, où, et la récompense, exactement, et qu'il faut aller voir cette personne. Le joueur n'a rien accepté : « scene » = « {FreeLabel[l]} ». Termine en lui laissant la main.",
        $"{GmPrompts.EngineTag(l)} Quest written for what the player is after, \"{quest.Title[l]}\": {quest.Summary[l]}{Giver(quest, l)}\nThe character is still at \"{place}\", at the same moment; whoever asks is at \"{giverAt}\", not here. Go on without repeating what was just said: someone here, or a notice, tells the character exactly who asks for what, where, and the reward, and that this person is to be seen there. The player has accepted nothing: \"scene\" = \"{FreeLabel[l]}\". End by handing the turn to them.") : l.Pick(
        $"{GmPrompts.EngineTag(l)} Quête écrite pour ce que le joueur cherche, « {quest.Title[l]} » : {quest.Summary[l]}{Giver(quest, l)}\nLe personnage est toujours à « {place} », au même moment. Enchaîne sans répéter ce qui vient d'être dit : fais-la proposer maintenant par la personne nommée, qui est là ou arrive, avec ce lieu, cet objectif et cette récompense exacts, sans en jouer le début. Le joueur n'a rien accepté : « scene » = « {FreeLabel[l]} ». Termine en lui laissant la main.",
        $"{GmPrompts.EngineTag(l)} Quest written for what the player is after, \"{quest.Title[l]}\": {quest.Summary[l]}{Giver(quest, l)}\nThe character is still at \"{place}\", at the same moment. Go on without repeating what was just said: have it offered now by the person named, who is there or arrives, with this exact place, objective and reward, without playing its beginning. The player has accepted nothing: \"scene\" = \"{FreeLabel[l]}\". End by handing the turn to them.");

    /// <summary>The quest answers a goal the player set their character: nobody gave it.</summary>
    private static bool IsPersonal(Adventure quest) => Engine.QuestDirector.FrameOf(quest.Id) == Quests.TailoredQuest.GoalFrame;

    /// <summary>How the quest came to be the character's.</summary>
    private static string Taken(Adventure quest, Language l) => IsPersonal(quest) ? l.Pick(
        $"Le joueur a confirmé le but que son personnage se fixe lui-même, « {quest.Title[l]} » : personne ne le lui demande ni ne le paie, c'est lui qui part de sa propre initiative.",
        $"The player confirmed the goal their character sets themselves, \"{quest.Title[l]}\": nobody asks them for it nor pays for it, they set out on their own initiative.")
        : l.Pick($"Le joueur a accepté la quête « {quest.Title[l]} ».", $"The player accepted the quest \"{quest.Title[l]}\".");

    /// <summary>Who asks, the first person the summary names; empty for someone the game already knows.</summary>
    private static string Giver(Adventure quest, Language l) =>
        quest.Npcs.Select(n => (Npc: n, At: quest.Summary[l].IndexOf(n.Name[l], StringComparison.Ordinal))).Where(n => n.At >= 0).OrderBy(n => n.At).Select(n => n.Npc).FirstOrDefault() is { } giver
            ? l.Pick($" ({giver.Name[l]} : {giver.Description[l]})", $" ({giver.Name[l]}: {giver.Description[l]})") : "";

    /// <summary>
    /// For the message that starts an accepted quest: its reward is only promised. A giver "with the coins on the table" had the GM
    /// offer them at once (2026-12-27). Empty when the quest has a single scene, or pays nothing.
    /// </summary>
    public static string PaidLater(Adventure quest, Language l) => quest.Scenes[0].IsFinal || IsPersonal(quest) ? "" : l.Pick(
        " La récompense annoncée n'est que promise : elle se paie une fois l'objectif atteint, personne ne la remet ni ne la propose maintenant (sauf une avance prévue par les notes).",
        " The announced reward is only promised: it is paid once the objective is reached, nobody hands it over or offers it now (except an advance the notes plan).");

    /// <summary>Engine message once the player took a quest: the GM goes on from where the character is.</summary>
    /// <param name="quest">The quest, bound to the game's world.</param>
    public static string Departure(Adventure quest, Language l)
    {
        var first = quest.Scenes[0];
        return l.Pick(
            $"{GmPrompts.EngineTag(l)} {Taken(quest, l)} {quest.Hook[l]}\nEnchaîne depuis l'instant présent, sans répéter ce qui vient d'être dit ni rien décider à la place du personnage, et présente la première scène « {first.Title[l]} » à partir de ses notes ({AdventureActions.Setup(first, l)}).{PaidLater(quest, l)} Termine en laissant la main au joueur.",
            $"{GmPrompts.EngineTag(l)} {Taken(quest, l)} {quest.Hook[l]}\nGo on from the present moment, without repeating what was just said or deciding anything for the character, and present the first scene \"{first.Title[l]}\" from its notes ({AdventureActions.Setup(first, l)}).{PaidLater(quest, l)} End by handing the turn to the player.");
    }

    /// <summary>
    /// The same when the first scene happens here (<see cref="QuestStart"/>): told that the character left town, the GM had them walk
    /// away from the giver they were talking to and find the same person again a few steps further (2026-12-27).
    /// </summary>
    public static string DepartureHere(Adventure quest, QuestStart start, Language l)
    {
        var first = quest.Scenes[0];
        var people = string.Join(", ", start.Present);
        var last = start.LastExchange is { } said
            ? l.Pick($"\nDernier échange, que le joueur a déjà lu :\n{said}", $"\nLatest exchange, which the player already read:\n{said}") : "";
        var how = start.Present.Count > 0
            ? l.Pick($"La première scène « {first.Title[l]} » est la suite immédiate de cette conversation : le personnage est toujours à « {start.Place} », avec {people}, au même moment. Ni départ, ni trajet, ni retrouvailles, ni nouvelle présentation, ni change_location, ni create_npc pour {people}. Ce qui a déjà été dit est acquis : ne le fais pas répéter, apporte ce que les notes de la scène contiennent de nouveau.",
                $"The first scene \"{first.Title[l]}\" goes straight on from this conversation: the character is still at \"{start.Place}\", with {people}, at the same moment. No departure, no journey, no meeting again, no new introduction, no change_location, no create_npc for {people}. What was already said stands: do not have it repeated, bring what is new in the scene's notes.")
            : IsPersonal(quest) ? l.Pick($"Le personnage est toujours à « {start.Place} », au même moment. Enchaîne sans répéter ce qui a déjà été dit : amène la première piste, puis présente la scène « {first.Title[l]} » à partir de ses notes ({AdventureActions.Setup(first, l)}).",
                $"The character is still at \"{start.Place}\", at the same moment. Go on without repeating what was already said: bring in the first lead, then present the scene \"{first.Title[l]}\" from its notes ({AdventureActions.Setup(first, l)}).")
            : l.Pick($"Le personnage est toujours à « {start.Place} » et la première scène « {first.Title[l]} » se passe dans la même localité : il ne quitte pas les lieux. Enchaîne depuis l'instant présent, sans répéter ce qui a déjà été dit, mène-le en une phrase à qui l'attend, puis présente la scène à partir de ses notes ({AdventureActions.Setup(first, l)}).",
                $"The character is still at \"{start.Place}\" and the first scene \"{first.Title[l]}\" happens in the same settlement: they do not leave it. Go on from the present moment, without repeating what was already said, take them in one sentence to whoever awaits them, then present the scene from its notes ({AdventureActions.Setup(first, l)}).");
        return l.Pick(
            $"{GmPrompts.EngineTag(l)} {Taken(quest, l)} {quest.Hook[l]}{last}\n{how} Ne décide rien à la place du personnage.{PaidLater(quest, l)} Termine en laissant la main au joueur.",
            $"{GmPrompts.EngineTag(l)} {Taken(quest, l)} {quest.Hook[l]}{last}\n{how} Decide nothing for the character.{PaidLater(quest, l)} End by handing the turn to the player.");
    }

    /// <summary>Engine message once a quest, or the written adventure of the game (<paramref name="taken"/> false), is over: free play.</summary>
    public static string Over(Adventure quest, Language l, bool taken = true) => IsPersonal(quest) ? l.Pick(
        $"{GmPrompts.EngineTag(l)} La quête « {quest.Title[l]} », le but que le personnage s'était fixé, est terminée ; la partie libre reprend là où il est.",
        $"{GmPrompts.EngineTag(l)} The quest \"{quest.Title[l]}\", the goal the character had set themselves, is over; free play resumes where they are.") : !taken ? l.Pick(
        $"{GmPrompts.EngineTag(l)} L'aventure « {quest.Title[l]} » est terminée ; la partie devient libre, là où est le personnage.",
        $"{GmPrompts.EngineTag(l)} The adventure \"{quest.Title[l]}\" is over; the game becomes free play, where the character is.") : l.Pick(
        $"{GmPrompts.EngineTag(l)} La quête « {quest.Title[l]} » est terminée et payée ; la partie libre reprend là où est le personnage.",
        $"{GmPrompts.EngineTag(l)} The quest \"{quest.Title[l]}\" is over and paid; free play resumes where the character is.");
}
