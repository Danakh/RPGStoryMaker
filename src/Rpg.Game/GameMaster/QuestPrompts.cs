using Rpg.Game.Adventures;
using Rpg.Localization;

namespace Rpg.Game.GameMaster;

/// <summary>What the GM is told of the quests of a free game (<see cref="Engine.QuestDirector"/>): they exist before the GM speaks of them.</summary>
public static class QuestPrompts
{
    /// <summary>Value of the "scene" field while no quest is taken.</summary>
    public static LocalizedText FreeLabel { get; } = new("(partie libre)", "(free play)");

    /// <summary>What the automatic player says to be offered a quest.</summary>
    public static LocalizedText LookForWork { get; } = new("je demande aux gens d'ici s'il y a du travail pour moi", "I ask the people here whether there is work for me");

    public static LocalizedText Accept(Adventure quest)
    {
        var title = quest.Title;
        return LocalizedText.Create(l => l.Pick($"j'accepte la quête « {title[l]} »", $"I accept the quest \"{title[l]}\""));
    }

    /// <summary>The quests offered here, as briefs: what may be said of them, and how the "scene" field takes one.</summary>
    public static string Reminder(Language l, string settlement, IReadOnlyList<Adventure> quests)
    {
        var list = string.Join(l.Pick(" ; ", "; "), quests.Select(q => l.Pick($"« {q.Title[l]} » : {q.Summary[l]}", $"\"{q.Title[l]}\": {q.Summary[l]}")));
        return l.Pick(
            $"Partie libre, à {settlement}. Quêtes déjà écrites, à proposer ici : {list} Quand le joueur cherche du travail ou l'aventure, ou quand la scène s'y prête, fais-en proposer une par la personne nommée, avec ce lieu, cet objectif et cette récompense exacts, sans en jouer le début ; n'invente aucune autre quête. « scene » = « {FreeLabel[l]} » tant que le joueur n'a rien accepté ; le titre de la quête dès qu'il l'accepte : le moteur la commence alors et te donne la suite.",
            $"Free play, in {settlement}. Quests already written, to be offered here: {list} When the player looks for work or adventure, or when the scene lends itself to it, have the person named offer one, with this exact place, objective and reward, without playing its beginning; invent no other quest. \"scene\" = \"{FreeLabel[l]}\" while the player has accepted nothing; the quest's title as soon as they accept it: the engine then starts it and gives you what follows.");
    }

    /// <summary>
    /// For the message that starts an accepted quest: its reward is only promised. A giver "with the coins on the table" had the GM
    /// offer them at once (2026-12-27). Empty when the quest has a single scene.
    /// </summary>
    public static string PaidLater(Adventure quest, Language l) => quest.Scenes[0].IsFinal ? "" : l.Pick(
        " La récompense annoncée n'est que promise : elle se paie une fois l'objectif atteint, personne ne la remet ni ne la propose maintenant (sauf une avance prévue par les notes).",
        " The announced reward is only promised: it is paid once the objective is reached, nobody hands it over or offers it now (except an advance the notes plan).");

    /// <summary>Engine message once the player took a quest: the GM goes on from where the character is.</summary>
    /// <param name="quest">The quest, bound to the game's world.</param>
    public static string Departure(Adventure quest, Language l)
    {
        var first = quest.Scenes[0];
        return l.Pick(
            $"{GmPrompts.EngineTag(l)} Le joueur a accepté la quête « {quest.Title[l]} ». {quest.Hook[l]}\nEnchaîne depuis l'instant présent, sans répéter ce qui vient d'être dit ni rien décider à la place du personnage, et présente la première scène « {first.Title[l]} » à partir de ses notes ({AdventureActions.Setup(first, l)}).{PaidLater(quest, l)} Termine en laissant la main au joueur.",
            $"{GmPrompts.EngineTag(l)} The player accepted the quest \"{quest.Title[l]}\". {quest.Hook[l]}\nGo on from the present moment, without repeating what was just said or deciding anything for the character, and present the first scene \"{first.Title[l]}\" from its notes ({AdventureActions.Setup(first, l)}).{PaidLater(quest, l)} End by handing the turn to the player.");
    }

    /// <summary>Engine message once a quest is over: free play again.</summary>
    public static string Over(Adventure quest, Language l) => l.Pick(
        $"{GmPrompts.EngineTag(l)} La quête « {quest.Title[l]} » est terminée et payée ; la partie libre reprend là où est le personnage.",
        $"{GmPrompts.EngineTag(l)} The quest \"{quest.Title[l]}\" is over and paid; free play resumes where the character is.");
}
