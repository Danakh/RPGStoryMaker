using System.Text.Json.Nodes;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Quests;

/// <summary>What a rule system brings to a quest written for one game (<see cref="TailoredQuest"/>): the closed lists its author picks from.</summary>
/// <remarks>
/// Its <see cref="IQuestRules.Values"/> have the slots <c>grants.bounty</c>, <c>grants.side</c> and, for a <see cref="PersonalGoal"/>,
/// <c>grants.goal</c> and <c>grants.way</c>: together the XP of the bounty, without money, the second for the way chosen in the end.
/// </remarks>
public interface ITailoredQuestRules
{
    /// <summary>What a check may test.</summary>
    IReadOnlyList<LocalizedText> Skills { get; }

    /// <summary>The planned check of one of the <see cref="Skills"/>; its text and its roll may use the slots of <see cref="IQuestRules.Values"/>.</summary>
    QuestCheck Check(LocalizedText skill, QuestDifficulty difficulty);

    /// <summary>The creatures a party of these levels may be set against.</summary>
    IReadOnlyList<QuestFoe> Foes(IReadOnlyList<int> levels);

    /// <summary>A fight won pays its own XP: only avoiding it needs a reward (slot <c>grants.avoid.X</c>); false: a reward pays it, won or avoided (<c>grants.fight.X</c>).</summary>
    bool FoesGiveExperience { get; }
}

public enum QuestDifficulty
{
    Easy,
    Medium,
    Hard,
}

public sealed record QuestCheck(LocalizedText Text, JsonObject Roll);

/// <param name="Kind">What sort of creature it is: the author reads the list by kind, a small model gave hired roughs the statistics of a vulture (Qwen4, 2026-12-29).</param>
public sealed record QuestFoe(string Id, LocalizedText Name, LocalizedText Kind);

/// <summary>
/// A quest as it is offered, written by the author model for one game when no other suits: what the player is told, and the truth
/// the GM learns once it is accepted. Kept in the save until then (<see cref="QuestState.Briefs"/>).
/// </summary>
/// <param name="GiverId">Id of the giver among the setting's people; null for anyone else.</param>
/// <param name="GiverPlace">Id of the place where the giver is.</param>
/// <param name="Place">Name of the place of the objective.</param>
/// <param name="Start">Id of the place where the quest was asked for.</param>
/// <param name="Levels">The party it is written for: the reward announced does not move.</param>
/// <param name="Wish">The player's last words when the quest was asked for, which it answers; null: unknown, or a <paramref name="Goal"/>.</param>
/// <param name="Goal">The goal the player set, which this quest answers: then nobody gives it (no <paramref name="Giver"/>) and it starts in <paramref name="GiverPlace"/> all the same; null: someone asks and pays.</param>
public sealed record QuestBrief(string Title, string Giver, string GiverDescription, string? GiverId, string GiverPlace, string Objective, string Summary,
    string Place, string PlaceDescription, string Truth, string Start, IReadOnlyList<int> Levels, ulong Seed, PersonalGoal? Goal = null, string? Wish = null);

/// <summary>The whole of a quest whose <see cref="QuestBrief"/> was accepted, as the author model writes it: no figure, no id, nothing of the rules but names of closed lists.</summary>
/// <param name="Course">How its scenes follow one another (<see cref="TailoredQuest.Courses"/>); null: in order.</param>
public sealed record QuestPlan(string Hook, string Background, IReadOnlyList<PlanPerson> People, PlanOpening Opening, IReadOnlyList<PlanScene> Scenes, PlanEnding Ending, string? Course = null);

public sealed record PlanPerson(string Name, string Description, string Attitude, string Secret);

/// <param name="People">Those present, for a goal of the player's own; elsewhere the giver is.</param>
public sealed record PlanOpening(string Title, string Goal, string Notes, IReadOnlyList<PlanCheck> Checks, IReadOnlyList<string>? People = null);

/// <param name="Task">What is to be done there, as the player reads it in their journal, when the scenes are not played in order; empty: its title.</param>
public sealed record PlanScene(string Title, string Goal, string Place, string PlaceDescription, string Notes, IReadOnlyList<string> People, IReadOnlyList<PlanCheck> Checks, string Clue, PlanFight? Fight,
    string? Task = null);

/// <param name="AvoidsFight">Its success settles the scene without the fight, its failure starts it.</param>
public sealed record PlanCheck(string Action, string Skill, string Difficulty, string Success, string Failure, bool AvoidsFight);

/// <param name="Who">The foes, as the player would call them.</param>
/// <param name="Leader">The one of <see cref="QuestPlan.People"/> who leads them, or empty.</param>
/// <param name="Foe">A creature of <see cref="ITailoredQuestRules.Foes"/>, or <see cref="TailoredQuest.Nobody"/>.</param>
/// <param name="Followers">Those who follow it, or nobody.</param>
public sealed record PlanFight(string Who, string Leader, string Foe, string Followers, string Avoid);

/// <param name="Question">The final choice put to the player; empty: none.</param>
public sealed record PlanEnding(string Title, string Notes, string Question, string One, string Two);

/// <summary>
/// Turns a <see cref="QuestBrief"/> and its <see cref="QuestPlan"/> into a <see cref="QuestFrame"/> made for one game, which
/// <see cref="QuestFiller"/> fills like any other: difficulties, foes, sums and checks are the engine's. What the player was
/// told (title, summary, goal, reward, giver) is written here from the brief, never read from the plan. A quest that answers a
/// <see cref="PersonalGoal"/> has no giver and no money: it starts where the character is and ends where the goal is reached, for the XP of any other.
/// </summary>
public static class TailoredQuest
{
    /// <summary>Frame of these quests, in their ids: never rename it (saves).</summary>
    public const string Frame = "tailored";

    /// <summary>Frame of those that answer a <see cref="PersonalGoal"/>: never rename it either.</summary>
    public const string GoalFrame = "goal";

    public const string Nobody = "-";

    public const int LeastScenes = 2, MostScenes = 4;

    /// <summary>The courses of a plan: its scenes one after the other, all of them in the order the player likes, or one of them, whichever they like.</summary>
    public const string InOrder = "inOrder", AnyOrder = "anyOrder", OneWay = "oneWay";

    /// <summary>Id of the only task of a quest played in order: never rename it (saves).</summary>
    private const string Objective = "objective";

    public static IReadOnlyList<string> Courses { get; } = [InOrder, AnyOrder, OneWay];

    /// <summary>The quest the brief alone gives: it carries the offer, and is played when the whole cannot be written.</summary>
    public static QuestPlan Outline(QuestBrief brief, Language l) => brief.Goal is { } goal ? new(brief.Summary, brief.Truth, [],
        new(l.Pick("La première piste", "The First Lead"), l.Pick("Suivre la première piste.", "Follow the first lead."), goal.Lead, []),
        [new(brief.Place, brief.Objective, brief.Place, brief.PlaceDescription, brief.Truth, [], [], "", null)],
        new(l.Pick("Au bout de la piste", "The End of the Trail"), l.Pick("Le personnage sait enfin ce qu'il en est.", "The character knows at last how things stand."), "", "", "")) : new(brief.Summary, brief.Truth, [],
        new(l.Pick($"La demande de {brief.Giver}", $"{brief.Giver}'s Request"), l.Pick("Savoir ce qui est demandé, et par où commencer.", "Learn what is asked, and where to begin."),
            l.Pick($"{brief.Giver} raconte ce qui se passe et indique le chemin de « {brief.Place} ».", $"{brief.Giver} tells what is going on and shows the way to \"{brief.Place}\"."), []),
        [new(brief.Place, brief.Objective, brief.Place, brief.PlaceDescription, brief.Truth, [], [], "", null)],
        new(l.Pick("Le compte rendu", "The Report"), l.Pick($"{brief.Giver} écoute le récit du personnage.", $"{brief.Giver} listens to the character's account."), "", "", ""));

    /// <summary>The quest, checked as any adventure; null when the party or the place no longer suits.</summary>
    /// <exception cref="InvalidDataException">The plan gives an invalid adventure.</exception>
    public static Adventures.Adventure? Make(string id, QuestBrief brief, QuestPlan plan, IGameRules rules, ResolvedSetting setting, WorldState world) =>
        QuestFiller.Fill(FrameOf(brief, plan, rules.Quests!.Tailored!, setting), rules, new QuestRequest(setting, world, brief.Start, brief.Levels, brief.Seed, id))?.Adventure;

    /// <summary>The place of the setting bearing this name, in either language.</summary>
    internal static SettingLocation? PlaceNamed(ResolvedSetting setting, string name) => setting.Locations.FirstOrDefault(p => Named(p.Name, name));

    private static bool Named(LocalizedText text, string name) => Languages.All.Any(l => WorldState.SameName(text[l], name));

    /// <summary>The foe of this name, or null for nobody.</summary>
    internal static QuestFoe? FoeNamed(IReadOnlyList<QuestFoe> foes, string? name) => string.IsNullOrWhiteSpace(name) ? null : foes.FirstOrDefault(f => Named(f.Name, name));

    private static QuestFrame FrameOf(QuestBrief brief, QuestPlan plan, ITailoredQuestRules rules, ResolvedSetting setting)
    {
        var foes = rules.Foes(brief.Levels);
        // Someone of the world taken into the quest stays who they are: only their secret is the quest's.
        SettingNpc? OfTheWorld(string name) => setting.Npcs.FirstOrDefault(n => Named(n.Name, name));
        var people = plan.People.Index().ToDictionary(p => TextKeys.Normalize(p.Item.Name), p => OfTheWorld(p.Item.Name)?.Id ?? $"quest-person-{p.Index + 1}");
        bool personal = brief.Goal is not null;
        // Outside the order of the plan, each scene is a task (AdventureTasks) and leads to every other: nobody has to come back in between.
        // A goal of the player's own ends where its last scene is: it keeps its order.
        bool free = !personal && plan.Course is AnyOrder or OneWay && plan.Scenes.Count > 1;
        var giver = brief.GiverId ?? "quest-giver";
        if (!personal)
            people[TextKeys.Normalize(brief.Giver)] = giver;
        var fights = new List<QuestFight>();
        var leaders = new Dictionary<string, string>();
        var described = new Dictionary<string, string> { [TextKeys.Normalize(brief.Place)] = brief.PlaceDescription };
        var giverPlace = setting.FindLocation(brief.GiverPlace)?.Name ?? LocalizedText.Invariant(brief.GiverPlace);

        var scenes = new JsonArray
        {
            Scene("start", plan.Opening.Title, plan.Opening.Goal, personal
                    ? Then(plan.Opening.Notes, "Ce but est celui du personnage : personne ne le lui confie ni ne le paie. Pas de combat ici.", "This goal is the character's own: nobody entrusts them with it nor pays for it. No fight here.")
                    : Then(plan.Opening.Notes, "La récompense, {bounty}, est fixée et se paie à la fin. Pas de combat ici.", "The reward, {bounty}, is set and paid at the end. No fight here."),
                new() { ["place"] = brief.GiverPlace, ["npcs"] = personal ? Present(plan.Opening.People ?? []) : new JsonArray(giver), ["checks"] = Checks(plan.Opening.Checks, null), ["exits"] = free ? Ways(-1) : Exit(0) }),
        };
        foreach (var (index, scene) in plan.Scenes.Index())
        {
            var fight = scene.Fight is { } planned && FoeNamed(foes, planned.Foe) is { } foe ? new { Plan = planned, Foe = foe } : null;
            var more = new JsonObject
            {
                ["npcs"] = Present(scene.People),
                ["checks"] = Checks(scene.Checks, fight?.Plan),
                ["exits"] = free ? Ways(index) : Exit(index + 1),
            };
            var rewards = new JsonArray();
            // In order, the objective itself is the only task, that of the last scene: the end stays closed until it is reached (Claude Haiku
            // went back to be paid with the brooch still in the peddler's coat, 2026-12-30).
            if (free || index == plan.Scenes.Count - 1)
            {
                more["task"] = free ? $"step{index + 1}" : Objective;
                rewards.Add(new JsonObject { ["label"] = Text(free ? TaskOf(scene) : ObjectiveOf()), ["grants"] = new JsonArray(), ["achieves"] = true });
            }
            Put(more, scene);
            if (scene.Clue.Trim().Length > 0)
                more["clues"] = new JsonArray(Text(scene.Clue));
            var notes = Then(scene.Notes, "Pas de combat ici.", "No fight here.");
            if (fight is { } set)
            {
                var id = $"step{index + 1}";
                var who = Clean(set.Plan.Who);
                var leader = set.Plan.Leader.Trim().Length > 0 ? Person(set.Plan.Leader) : null;
                // Someone leads one fight, and has the statistics of it; someone of the world has their own.
                if (leader is not null && (!personal && leader == giver || OfTheWorld(set.Plan.Leader) is not null || !leaders.TryAdd(leader, id)))
                    leader = null;
                fights.Add(new QuestFight(id, "moderate", [set.Foe.Id], FoeNamed(foes, set.Plan.Followers) is { } followers ? [followers.Id] : null, leader));
                notes = Then(scene.Notes, $"Pour éviter le combat : {Clean(set.Plan.Avoid)} Il éclate si on les provoque ou si une tentative échoue.",
                    $"To avoid the fight: {Clean(set.Plan.Avoid)} It breaks out if they are provoked or if an attempt fails.");
                more["encounters"] = new JsonArray(new JsonObject
                {
                    ["name"] = Text($"Combat : {who}", $"Fight: {who}"),
                    ["description"] = Text($"{who} ({{fight.{id}}}), si on les provoque ou si une tentative échoue.", $"{who} ({{fight.{id}}}), if provoked or if an attempt fails."),
                    ["foes"] = $"{{foes.{id}}}",
                });
                var reward = new JsonObject { ["label"] = Settled(who), ["grants"] = rules.FoesGiveExperience ? $"{{grants.avoid.{id}}}" : $"{{grants.fight.{id}}}" };
                if (rules.FoesGiveExperience)
                    reward["avoids"] = $"Fight: {who}";
                rewards.Add(reward);
            }
            if (rewards.Count > 0)
                more["plannedRewards"] = rewards;
            scenes.Add(Scene($"step{index + 1}", scene.Title, scene.Goal, notes, more));
        }

        var close = (Fr: "Termine sur un court épilogue puis end_chapter.", En: "End with a short epilogue then end_chapter.");
        var choice = Clean(plan.Ending.Question);
        var asked = (Fr: $" {choice} Le choix revient au joueur : pose-lui la question et mets les deux possibilités parmi tes suggestions, avant de conclure.",
            En: $" {choice} The choice is the player's: put the question to them and both ways among your suggestions, before concluding.");
        if (personal)
            EndWhereItIsReached();
        else
            EndWithTheGiver();

        var cast = new JsonArray();
        if (brief.GiverId is null && !personal)
            cast.Add(new JsonObject { ["id"] = giver, ["name"] = Text(brief.Giver), ["description"] = Text(brief.GiverDescription), ["attitude"] = "friendly" });
        foreach (var person in plan.People.Where(p => (personal || !WorldState.SameName(p.Name, brief.Giver)) && OfTheWorld(p.Name) is null))
        {
            var npc = new JsonObject
            {
                ["id"] = Person(person.Name), ["name"] = Text(person.Name), ["description"] = Text(person.Description),
                ["attitude"] = person.Attitude.Trim().ToLowerInvariant() switch { "friendly" => "friendly", "hostile" => "hostile", _ => "indifferent" },
            };
            if (person.Secret.Trim().Length > 0)
                npc["secret"] = Text(person.Secret);
            if (leaders.TryGetValue(Person(person.Name)!, out var led))
                npc["creature"] = $"{{leader.{led}}}";
            cast.Add(npc);
        }

        var written = new QuestFrame
        {
            Id = personal ? GoalFrame : Frame,
            Fights = fights,
            Adventure = new JsonObject
            {
                ["title"] = Text(brief.Title),
                ["summary"] = personal ? Text(brief.Summary) : Then(brief.Summary, "Récompense : {bounty}, payée une fois l'objectif atteint.", "Reward: {bounty}, paid once the objective is reached."),
                ["hook"] = Text(plan.Hook),
                ["background"] = Text(string.Join(" ", [Sentence(plan.Background), .. plan.People.Where(p => p.Secret.Trim().Length > 0 && OfTheWorld(p.Name) is not null).Select(p => Sentence($"{p.Name}: {p.Secret}")), .. (brief.Goal?.Assumes ?? []).Select(Sentence)])),
                ["quest"] = new JsonObject
                {
                    ["title"] = Text(brief.Title),
                    ["goal"] = personal ? Text(brief.Objective) : Then(brief.Objective, $"Puis revenir voir {brief.Giver}, qui paiera {{bounty}}.", $"Then return to {brief.Giver}, who will pay {{bounty}}."),
                },
                ["known"] = personal ? new JsonArray() : new JsonArray(giver),
                ["npcs"] = cast,
                ["scenes"] = scenes,
            },
        };
        written.Adventure["tasks"] = !free ? new JsonArray(new JsonObject { ["id"] = Objective, ["title"] = Text(ObjectiveOf()) }) : new JsonArray([.. plan.Scenes.Index().Select(s =>
            {
                var task = new JsonObject { ["id"] = $"step{s.Index + 1}", ["title"] = Text(TaskOf(s.Item)) };
                if (plan.Course == OneWay)
                    task["choice"] = "way";
                return (JsonNode)task;
            })]);
        return written;

        // The reward and the final choice are back with whoever asked.
        void EndWithTheGiver()
        {
            var rewards = new JsonArray(new JsonObject { ["label"] = Text("Objectif atteint, récompense versée", "Objective reached, reward paid"), ["grants"] = "{grants.bounty}" });
            var end = new JsonObject { ["place"] = brief.GiverPlace, ["npcs"] = new JsonArray(giver), ["plannedRewards"] = rewards };
            var pay = (Fr: $"Retour auprès de {brief.Giver} (change_location « {giverPlace.French} »), qui paie {{bounty}}.", En: $"Back with {brief.Giver} (change_location \"{giverPlace.English}\"), who pays {{bounty}}.");
            if (choice.Length > 0)
            {
                foreach (var way in new[] { plan.Ending.One, plan.Ending.Two })
                    rewards.Add(new JsonObject { ["label"] = Text(way), ["grants"] = "{grants.side}", ["choice"] = "side" });
                pay = (pay.Fr + asked.Fr, pay.En + asked.En);
                end["rewards"] = Text("Un seul des deux paiements de {side}, selon le choix du joueur.", "Only one of the two payments of {side}, depending on the player's choice.");
            }
            scenes.Add(Scene("end", plan.Ending.Title, Text("Rendre compte et toucher la récompense.", "Report and collect the reward."), Then(plan.Ending.Notes, $"{pay.Fr} {close.Fr}", $"{pay.En} {close.En}"), end));
        }

        // Nobody waits for the character: the goal is reached where the last scene is, and the XP are those a paid quest gives.
        void EndWhereItIsReached()
        {
            var last = plan.Scenes[^1];
            var reached = new JsonObject { ["label"] = Text("But atteint", "Goal reached"), ["grants"] = choice.Length > 0 ? "{grants.goal}" : new JsonArray("{grants.goal}", "{grants.way}") };
            var rewards = new JsonArray(reached);
            var end = new JsonObject { ["npcs"] = Present(last.People), ["plannedRewards"] = rewards };
            Put(end, last);
            var free = (Fr: "Le personnage est toujours là où le but est atteint. Personne ne lui a rien demandé : n'invente ni prime ni récompense.",
                En: "The character is still where the goal is reached. Nobody asked them for anything: make up no bounty nor reward.");
            if (choice.Length > 0)
            {
                foreach (var way in new[] { plan.Ending.One, plan.Ending.Two })
                    rewards.Add(new JsonObject { ["label"] = Text(way), ["grants"] = "{grants.way}", ["choice"] = "side" });
                free = (free.Fr + asked.Fr, free.En + asked.En);
                end["rewards"] = Text("Une seule des deux issues, selon le choix du joueur.", "Only one of the two ways, depending on the player's choice.");
            }
            var goal = choice.Length > 0 ? Text("Décider de la suite.", "Decide what comes of it.") : Text("Conclure.", "Conclude.");
            scenes.Add(Scene("end", plan.Ending.Title, goal, Then(plan.Ending.Notes, $"{free.Fr} {close.Fr}", $"{free.En} {close.En}"), end));
        }

        JsonArray Present(IReadOnlyList<string> names) => new([.. names.Select(Person).OfType<string>().Distinct().Select(p => (JsonNode)JsonValue.Create(p))]);

        // The scene's place: the world's, or one of its own.
        void Put(JsonObject into, PlanScene scene)
        {
            if (PlaceNamed(setting, scene.Place) is { } known)
            {
                into["place"] = known.Id;
                return;
            }
            // The same place in two scenes keeps the description it was first given.
            if (!described.TryGetValue(TextKeys.Normalize(scene.Place), out var look) || look.Length == 0)
                described[TextKeys.Normalize(scene.Place)] = look = scene.PlaceDescription;
            into["location"] = new JsonObject { ["name"] = Text(scene.Place), ["description"] = Text(look) };
        }

        string? Person(string name) => people.GetValueOrDefault(TextKeys.Normalize(name)) ?? OfTheWorld(name)?.Id;

        // Where people give no XP by themselves, the reward is for the fight as well as for avoiding it.
        JsonObject Settled(string who) => rules.FoesGiveExperience ? Text($"{who} : réglé sans combat", $"{who}: settled without a fight") : Text($"{who} : affaire réglée", $"{who}: settled");

        JsonArray Exit(int next)
        {
            var (fr, en) = next < plan.Scenes.Count
                ? ($"Ce que cette scène demande est fait ; la suite est à « {Clean(plan.Scenes[next].Place)} ».", $"What this scene asks is done; what follows is at \"{Clean(plan.Scenes[next].Place)}\".")
                : personal ? ("L'objectif est atteint.", "The objective is reached.")
                : ($"L'objectif est atteint, le personnage retourne voir {Clean(brief.Giver)}.", $"The objective is reached, the character goes back to {Clean(brief.Giver)}.");
            var exit = new JsonObject { ["scene"] = next < plan.Scenes.Count ? $"step{next + 1}" : "end", ["when"] = Text(fr, en) };
            if (next == plan.Scenes.Count)
                exit["needs"] = new JsonObject();
            return new JsonArray(exit);
        }

        string ObjectiveOf() => Clean(brief.Objective).TrimEnd('.');

        string TaskOf(PlanScene scene) => Clean(scene.Task ?? "") is { Length: > 0 } said ? said.TrimEnd('.') : Clean(scene.Title);

        // Every other scene, then the end once the engine counts what was asked as done.
        JsonArray Ways(int from)
        {
            var ways = new JsonArray([.. plan.Scenes.Index().Where(s => s.Index != from).Select(s => (JsonNode)new JsonObject
            {
                ["scene"] = $"step{s.Index + 1}",
                ["when"] = Text($"Le personnage part pour « {Clean(s.Item.Place)} » : {TaskOf(s.Item)}.", $"The character sets out for \"{Clean(s.Item.Place)}\": {TaskOf(s.Item)}."),
            })]);
            if (from >= 0)
                ways.Add(new JsonObject
                {
                    ["scene"] = "end", ["needs"] = new JsonObject(),
                    ["when"] = Text($"L'objectif est atteint, le personnage retourne voir {Clean(brief.Giver)}.", $"The objective is reached, the character goes back to {Clean(brief.Giver)}."),
                });
            return ways;
        }

        JsonArray Checks(IReadOnlyList<PlanCheck> checks, PlanFight? fight) => new([.. checks.Select(c =>
        {
            var check = rules.Check(rules.Skills.First(s => Named(s, c.Skill)), Difficulty(c.Difficulty)!.Value);
            var settled = fight is not null && c.AvoidsFight ? Settled(Clean(fight.Who)) : null;
            return (JsonNode)new JsonObject
            {
                ["action"] = Text(c.Action),
                ["check"] = Text(check.Text.French, check.Text.English),
                ["roll"] = check.Roll.DeepClone(),
                ["success"] = settled is null ? Text(c.Success)
                    : Text($"{Clean(c.Success)} (récompense « {settled["fr"]} » atteinte)", $"{Clean(c.Success)} (reward \"{settled["en"]}\" reached)"),
                ["failure"] = settled is null ? Text(c.Failure) : Then(c.Failure, "Le combat éclate.", "The fight breaks out."),
            };
        })]);
    }

    internal static QuestDifficulty? Difficulty(string name) => Enum.TryParse<QuestDifficulty>(name, ignoreCase: true, out var difficulty) && Enum.IsDefined(difficulty) ? difficulty : null;

    private static JsonObject Scene(string id, string title, string goal, JsonObject notes, JsonObject more) => Scene(id, title, Text(goal), notes, more);

    private static JsonObject Scene(string id, string title, JsonObject goal, JsonObject notes, JsonObject more)
    {
        more["id"] = id;
        more["title"] = Text(title);
        more["goal"] = goal;
        more["notes"] = notes;
        return more;
    }

    /// <summary>A text of the author, in the language of the game, then the engine's in both.</summary>
    private static JsonObject Then(string written, string fr, string en) => Text($"{Sentence(written)} {fr}", $"{Sentence(written)} {en}");

    internal static string Sentence(string text) => Clean(text) is { Length: > 0 } clean && !".!?…»\"".Contains(clean[^1]) ? clean + "." : Clean(text);

    private static JsonObject Text(string written) => Text(Clean(written), Clean(written));

    private static JsonObject Text(string fr, string en) => new() { ["fr"] = fr, ["en"] = en };

    /// <summary>The author has no slots to write: a brace of its own would be read as one.</summary>
    internal static string Clean(string text) => text.Replace("{", "").Replace("}", "").Trim();
}
