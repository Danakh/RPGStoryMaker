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

    /// <summary>One adventure the player may take next, for the GM: its title, its kind, its level, its pitch.</summary>
    public static string Choice(Adventure adventure, int? floor, Language l, Challenge? challenge = null, bool asked = false)
    {
        var fit = challenge is { } c ? l.Pick($", {c.Name()[l]} pour le groupe", $", {c.Name()[l]} for the party") : "";
        return floor is { } number
            ? l.Pick($"« {adventure.Title[l]} » (le donjon, niveau {number} ; niveau conseillé {adventure.Level}{fit} : {adventure.Summary[l]})",
                $"\"{adventure.Title[l]}\" (the dungeon, floor {number}; recommended level {adventure.Level}{fit}: {adventure.Summary[l]})")
            : l.Pick($"« {adventure.Title[l]} » ({(asked ? "l'aide promise à quelqu'un" : "quête de la guilde")}, niveau conseillé {adventure.Level}{fit} : {adventure.Summary[l]})",
                $"\"{adventure.Title[l]}\" ({(asked ? "help someone asked for" : "guild quest")}, recommended level {adventure.Level}{fit}: {adventure.Summary[l]})");
    }

    /// <summary>
    /// Engine message opening the town scene: at the start of the game (<paramref name="first"/>) or once an adventure is over.
    /// </summary>
    /// <param name="choices">What may be taken next (<see cref="Choice"/>).</param>
    /// <param name="life">What the town offers (<see cref="Settings.OpenWorldDefinition.Life"/>), or null.</param>
    /// <param name="recovered">What the party recovered since the last adventure, or null.</param>
    public static string Opening(Language l, string town, IReadOnlyList<string> choices, string? life, bool first, string? recovered = null)
    {
        var list = choices.Count == 0 ? l.Pick("rien pour l'instant", "nothing for now") : string.Join(l.Pick(" ; ", "; "), choices);
        var start = first
            ? l.Pick($"La partie commence à {town}.", $"The game begins in {town}.")
            : l.Pick($"L'aventure précédente est terminée : le personnage est revenu à {town}, quelques jours ont passé.",
                $"The previous adventure is over: the character is back in {town}, a few days have passed.");
        return l.Pick(
            $"{GmPrompts.EngineTag(l)} {start}{(recovered is null ? "" : $" Il a récupéré : {recovered}.")} Scène de vie en ville, entre deux aventures{(life is null ? "" : $" : {life}")}\nCe que le joueur peut prendre ensuite : {list}.\nPrésente brièvement la ville et l'ambiance du jour, puis laisse le joueur libre : flâner, faire des achats, se reposer à l'auberge, parler aux gens, ou prendre une quête à la guilde, ou se rendre au donjon. N'invente ni quête ni donjon et ne commence rien toi-même. Termine en laissant la main au joueur.",
            $"{GmPrompts.EngineTag(l)} {start}{(recovered is null ? "" : $" They recovered: {recovered}.")} Slice-of-life scene in town, between two adventures{(life is null ? "" : $": {life}")}\nWhat the player may take next: {list}.\nPresent the town and the day's mood briefly, then leave the player free: stroll, shop, rest at the inn, talk to people, or take a quest at the guild, or set off to the dungeon. Invent no quest or dungeon and start nothing yourself. End by handing the turn to the player.");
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
    public static string Departure(Adventure adventure, int? floor, Language l)
    {
        var first = adventure.Scenes[0];
        var what = floor is { } number
            ? l.Pick($"le joueur descend au niveau {number} du donjon : « {adventure.Title[l]} »", $"the player goes down to floor {number} of the dungeon: \"{adventure.Title[l]}\"")
            : l.Pick($"le joueur a pris la quête « {adventure.Title[l]} »", $"the player took the quest \"{adventure.Title[l]}\"");
        return l.Pick(
            $"{GmPrompts.EngineTag(l)} Le personnage quitte la ville : {what}. Accroche : {adventure.Hook[l]}\nFais une courte transition (la quête acceptée, le trajet), sans rien décider à sa place, puis présente la première scène « {first.Title[l]} » à partir de ses notes ({AdventureActions.Setup(first, l)}). Termine en laissant la main au joueur.",
            $"{GmPrompts.EngineTag(l)} The character leaves town: {what}. Hook: {adventure.Hook[l]}\nMake a short transition (the quest accepted, the way there), without deciding anything for them, then present the first scene \"{first.Title[l]}\" from its notes ({AdventureActions.Setup(first, l)}). End by handing the turn to the player.");
    }
}
