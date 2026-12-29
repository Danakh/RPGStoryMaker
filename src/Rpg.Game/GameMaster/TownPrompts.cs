using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.GameMaster;

/// <summary>
/// What the GM is told in the town of an open-world campaign (<see cref="Settings.OpenWorldDefinition"/>), between two
/// adventures: the slice-of-life scene, what the player may take next, the way out of town.
/// </summary>
public static class TownPrompts
{
    /// <summary>Value of the "scene" field while the character stays in town.</summary>
    public static LocalizedText StayLabel { get; } = new("(rester en ville)", "(stay in town)");

    /// <summary>Value of the "scene" field when the hero refuses what an event asks of them.</summary>
    public static LocalizedText RefuseLabel(Adventure adventure) => LocalizedText.Create(l => l.Pick($"(refuser : {adventure.Title[l]})", $"(refuse: {adventure.Title[l]})"));

    /// <summary>How the "scene" field refuses it, and what refusing means.</summary>
    public static string RefusalReminder(TownChoice asked, Language l) => l.Pick(
        $"Si le joueur refuse clairement « {asked.Adventure.Title[l]} », « scene » = « {RefuseLabel(asked.Adventure)[l]} »{(asked.Imposed ? " : le moteur en applique le prix" : "")}.",
        $"If the player plainly refuses \"{asked.Adventure.Title[l]}\", \"scene\" = \"{RefuseLabel(asked.Adventure)[l]}\"{(asked.Imposed ? ": the engine applies its price" : "")}.");

    /// <summary>The GM opened <paramref name="quest"/> in the journal without starting it (<see cref="Engine.TownDirector.QuestNotTaken"/>, <see cref="Engine.QuestDirector.NotTaken"/>).</summary>
    /// <param name="stay">Value of the "scene" field while nothing is taken.</param>
    public static string TakenOrNot(Adventure quest, LocalizedText stay, Language l) => l.Pick(
        $"tu inscris « {quest.Title[l]} » au journal, mais « scene » reste « {stay[l]} » : la quête ne commence pas. Si le joueur vient de l'accepter, renvoie ta réponse avec « scene » = « {quest.Title[l]} ». S'il hésite, se renseigne ou fait autre chose, garde « scene » et retire cette action update_quest : le moteur ouvrira la quête quand il l'aura prise.",
        $"you write \"{quest.Title[l]}\" in the journal, but \"scene\" stays \"{stay[l]}\": the quest does not start. If the player has just accepted it, send your answer again with \"scene\" = \"{quest.Title[l]}\". If they hesitate, ask about it or do something else, keep \"scene\" and remove that update_quest action: the engine will open the quest once they have taken it.");

    /// <summary>One adventure the player may take next, for the GM: its title, its kind, its level, its pitch.</summary>
    public static string Choice(Adventure adventure, int? floor, Language l, Challenge? challenge = null, bool asked = false, bool imposed = false, long? due = null, bool goal = false)
    {
        var fit = challenge is { } c ? l.Pick($", {c.Name()[l]} pour le groupe", $", {c.Name()[l]} for the party") : "";
        var kind = imposed ? l.Pick("quête imposée au personnage, qu'il ne peut refuser sans conséquences", "a quest forced on the character, who cannot refuse it without consequences")
            : goal ? l.Pick("un but de la campagne, dont l'échec serait définitif", "a goal of the campaign, whose failure would be final")
            : asked ? l.Pick("l'aide promise à quelqu'un", "help someone asked for") : l.Pick("quête de la guilde", "guild quest");
        if (due is { } deadline)
            kind += l.Pick($", au plus tard le jour {World.GameTime.Day(deadline)}", $", by day {World.GameTime.Day(deadline)}");
        return floor is { } number
            ? l.Pick($"« {adventure.Title[l]} » (le donjon, niveau {number} ; niveau conseillé {adventure.Level}{fit} : {adventure.Summary[l]})",
                $"\"{adventure.Title[l]}\" (the dungeon, floor {number}; recommended level {adventure.Level}{fit}: {adventure.Summary[l]})")
            : l.Pick($"« {adventure.Title[l]} » ({kind}, niveau conseillé {adventure.Level}{fit} : {adventure.Summary[l]})",
                $"\"{adventure.Title[l]}\" ({kind}, recommended level {adventure.Level}{fit}: {adventure.Summary[l]})");
    }

    /// <summary>
    /// Engine message opening the town scene: at the start of the game (<paramref name="first"/>) or once an adventure is over.
    /// </summary>
    /// <param name="choices">What may be taken next (<see cref="Choice"/>).</param>
    /// <param name="life">What the town offers (<see cref="Settings.OpenWorldDefinition.Life"/>), or null.</param>
    /// <param name="recovered">What the party recovered since the last adventure, or null.</param>
    /// <param name="failed">How the last adventure was failed, or null.</param>
    public static string Opening(Language l, string town, IReadOnlyList<string> choices, string? life, bool first, string? recovered = null, string? failed = null)
    {
        var list = choices.Count == 0 ? l.Pick("rien pour l'instant", "nothing for now") : string.Join(l.Pick(" ; ", "; "), choices);
        var start = first
            ? l.Pick($"La partie commence à {town}.", $"The game begins in {town}.")
            : l.Pick($"L'aventure précédente est terminée : le personnage est revenu à {town}, quelques jours ont passé.",
                $"The previous adventure is over: the character is back in {town}, a few days have passed.")
                + (failed is null ? "" : l.Pick($" {failed} Fais sentir cet échec dans l'accueil qu'on lui fait.", $" {failed} Let this failure be felt in how they are received."));
        return l.Pick(
            $"{GmPrompts.EngineTag(l)} {start}{(recovered is null ? "" : $" Il a récupéré : {recovered}.")} Scène de vie en ville, entre deux aventures{(life is null ? "" : $" : {life}")}\nCe que le joueur peut prendre ensuite : {list}.\nPrésente brièvement la ville et l'ambiance du jour, puis laisse le joueur libre : flâner, faire des achats, se reposer à l'auberge, parler aux gens, ou prendre une quête à la guilde, ou se rendre au donjon. N'invente ni quête ni donjon et ne commence rien toi-même. Termine en laissant la main au joueur.",
            $"{GmPrompts.EngineTag(l)} {start}{(recovered is null ? "" : $" They recovered: {recovered}.")} Slice-of-life scene in town, between two adventures{(life is null ? "" : $": {life}")}\nWhat the player may take next: {list}.\nPresent the town and the day's mood briefly, then leave the player free: stroll, shop, rest at the inn, talk to people, or take a quest at the guild, or set off to the dungeon. Invent no quest or dungeon and start nothing yourself. End by handing the turn to the player.");
    }

    /// <summary>Engine message ending the campaign: its final goal is reached or lost, and the character is back in <paramref name="town"/>.</summary>
    /// <param name="failed">How the adventure that decided of the goal was failed; null: it was not.</param>
    public static string Epilogue(Settings.CampaignGoal goal, bool reached, string town, Language l, string? failed = null)
    {
        var lost = failed is null ? "" : l.Pick($" {failed} Dis-le tel que c'est arrivé : personne n'a tenté ni subi ce que l'histoire n'a pas montré.",
            $" {failed} Tell it as it happened: nobody attempted or suffered what the story has not shown.");
        var how = goal.Epilogue is { } written && reached ? " " + written[l] : "";
        return reached
            ? l.Pick($"{GmPrompts.EngineTag(l)} Le personnage est à {town}. La campagne s'achève : son but, « {goal.Title[l]} », est atteint.{how}\nRaconte l'épilogue de la campagne : ce que devient le monde, ceux que le personnage a connus, ce qu'on dira de lui, en rappelant ses moments marquants. Ne décide pas de son avenir : la vie continue ensuite, et le joueur avec elle. Aucune nouvelle intrigue.",
                $"{GmPrompts.EngineTag(l)} The character is in {town}. The campaign comes to its end: its goal, \"{goal.Title[l]}\", is reached.{how}\nTell the epilogue of the campaign: what becomes of the world, of those the character knew, what will be said of them, recalling its striking moments. Do not decide their future: life then goes on, and the player with it. No new plot.")
            : l.Pick($"{GmPrompts.EngineTag(l)} Le personnage est à {town}. La campagne s'achève sur un échec : son but, « {goal.Title[l]} », est hors d'atteinte pour toujours.{lost}\nRaconte l'épilogue de la campagne : ce que cet échec coûte au monde et à ceux que le personnage a connus, ce qui a malgré tout été sauvé, en rappelant ses moments marquants. N'atténue pas l'échec et ne décide pas de son avenir : la vie continue ensuite, et le joueur avec elle. Aucune nouvelle intrigue.",
                $"{GmPrompts.EngineTag(l)} The character is in {town}. The campaign ends in failure: its goal, \"{goal.Title[l]}\", is out of reach forever.{lost}\nTell the epilogue of the campaign: what this failure costs the world and those the character knew, what was saved all the same, recalling its striking moments. Do not soften the failure nor decide their future: life then goes on, and the player with it. No new plot.");
    }

    /// <summary>Reminder while the character is in town: what is offered and how the "scene" field takes it.</summary>
    public static string Reminder(Language l, string town, IReadOnlyList<string> choices)
    {
        var list = choices.Count == 0 ? l.Pick("rien pour l'instant", "nothing for now") : string.Join(l.Pick(" ; ", "; "), choices);
        return l.Pick(
            $"Entre deux aventures, à {town} : scène de vie libre (achats aux prix des règles, repos, rumeurs, rencontres), sans PX. Proposé en ce moment : {list}. « scene » = « {StayLabel[l]} » tant que le joueur reste en ville ; le titre d'une quête dès que le joueur l'accepte, ou celui du donjon dès qu'il s'y rend : le moteur la commence alors. Aucune autre quête n'existe.",
            $"Between two adventures, in {town}: free slice of life (purchases at the rules' prices, rest, rumors, meetings), no XP. Offered right now: {list}. \"scene\" = \"{StayLabel[l]}\" while the player stays in town; the title of a quest as soon as the player accepts it, or the dungeon's as soon as they set off there: the engine then starts it. No other quest exists.");
    }

    /// <summary>The engine's suggestion in town once the board was looked at: taking <paramref name="adventure"/> (<see cref="Engine.TownDirector.SuggestBoard"/>).</summary>
    public static string Accept(Adventure adventure, int? floor, Language l) => floor is { } number
        ? l.Pick($"descendre au niveau {number} du donjon : « {adventure.Title[l]} »", $"go down to floor {number} of the dungeon: \"{adventure.Title[l]}\"")
        : l.Pick($"accepter la quête « {adventure.Title[l]} »", $"accept the quest \"{adventure.Title[l]}\"");

    /// <summary>The engine's suggestion in town while no adventure is in progress (<see cref="Engine.TownDirector.SuggestBoard"/>).</summary>
    public static LocalizedText LookAtBoard { get; } = new("consulter les quêtes affichées au tableau de la guilde", "look at the quests posted on the guild's board");

    /// <summary>Engine message once the player took <paramref name="adventure"/> in town: the GM presents its first scene.</summary>
    /// <param name="forced">It starts without the character having a say (<see cref="Settings.ImposedQuest.AtOnce"/>).</param>
    public static string Departure(Adventure adventure, int? floor, Language l, bool forced = false)
    {
        var first = adventure.Scenes[0];
        if (forced)
            return l.Pick(
                $"{GmPrompts.EngineTag(l)} Le personnage n'a pas le choix : « {adventure.Title[l]} » commence maintenant. Accroche : {adventure.Hook[l]}\nEnchaîne depuis l'instant présent, sans lui proposer d'y échapper ni décider de ce qu'il fait, puis présente la première scène « {first.Title[l]} » à partir de ses notes ({AdventureActions.Setup(first, l)}). Termine en laissant la main au joueur.",
                $"{GmPrompts.EngineTag(l)} The character has no choice: \"{adventure.Title[l]}\" begins now. Hook: {adventure.Hook[l]}\nGo on from the present moment, without offering a way out or deciding what they do, then present the first scene \"{first.Title[l]}\" from its notes ({AdventureActions.Setup(first, l)}). End by handing the turn to the player.");
        var what = floor is { } number
            ? l.Pick($"le joueur descend au niveau {number} du donjon : « {adventure.Title[l]} »", $"the player goes down to floor {number} of the dungeon: \"{adventure.Title[l]}\"")
            : l.Pick($"le joueur a pris la quête « {adventure.Title[l]} »", $"the player took the quest \"{adventure.Title[l]}\"");
        var pay = floor is null ? QuestPrompts.PaidLater(adventure, l) : "";
        return l.Pick(
            $"{GmPrompts.EngineTag(l)} Le personnage quitte la ville : {what}. Accroche : {adventure.Hook[l]}\nFais une courte transition (la quête acceptée, le trajet), sans rien décider à sa place, puis présente la première scène « {first.Title[l]} » à partir de ses notes ({AdventureActions.Setup(first, l)}).{pay} Termine en laissant la main au joueur.",
            $"{GmPrompts.EngineTag(l)} The character leaves town: {what}. Hook: {adventure.Hook[l]}\nMake a short transition (the quest accepted, the way there), without deciding anything for them, then present the first scene \"{first.Title[l]}\" from its notes ({AdventureActions.Setup(first, l)}).{pay} End by handing the turn to the player.");
    }
}
