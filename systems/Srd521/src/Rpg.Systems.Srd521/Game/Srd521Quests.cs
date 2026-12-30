using System.Text.Json.Nodes;
using Rpg.Core.Dice;
using Rpg.Game.Quests;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// The SRD's side of the generic quests (<c>Content/Quests/*.json</c>). Slots, for a party: <c>dc.easy</c>, <c>dc.medium</c>, <c>dc.hard</c>;
/// <c>bounty</c> and <c>side</c> (sums of money, as texts), <c>grants.bounty</c>, <c>grants.side</c>, <c>grants.small</c>, <c>grants.goal</c> and <c>grants.way</c> (the bounty's XP in two parts, without its money); and for each
/// fight <c>foes.X</c>, <c>leader.X</c> (the creature leading it), <c>fight.X</c> (its foes in words), <c>grants.avoid.X</c> (its XP).
/// </summary>
internal sealed class Srd521Quests(RulesCatalog catalog, IReadOnlyList<QuestFrame> frames) : IQuestRules, ITailoredQuestRules
{
    public IReadOnlyList<QuestFrame> Frames => frames;

    public IReadOnlyDictionary<string, JsonNode> Values(QuestFrame frame, IReadOnlyList<int> levels, IRandomSource random)
    {
        int level = Math.Clamp((int)Math.Round(levels.Average()), 1, 20);
        int low = ChallengeRatings.BudgetPerCharacter[level - 1].Low;
        int bounty = Bounty(level), side = Math.Max(5, bounty / 3 / 5 * 5);
        int way = Math.Max(1, low / 2 / 5);
        // The world's DCs stay the SRD's, a little higher where high-level characters go.
        int raised = (level - 1) / 4;
        var values = new Dictionary<string, JsonNode>(StringComparer.Ordinal)
        {
            ["dc.easy"] = 10 + raised,
            ["dc.medium"] = 12 + raised,
            ["dc.hard"] = 15 + raised,
            ["bounty"] = Money(bounty),
            ["side"] = Money(side),
            ["grants.bounty"] = new JsonArray(Experience(low / 2), Coins(bounty)),
            ["grants.side"] = new JsonArray(Coins(side)),
            ["grants.small"] = new JsonArray(Experience(low / 4)),
            ["grants.goal"] = new JsonArray(Experience(low / 2 - way)),
            ["grants.way"] = new JsonArray(Experience(way)),
        };
        foreach (var fight in frame.Fights)
        {
            var (leader, troop, count) = Foes(fight, levels, random);
            var foes = new JsonArray(Foe(leader, 1, fight.Distance, fight.Npc));
            if (troop is not null)
                foes.Add(Foe(troop, count, fight.Distance, null));
            values[$"foes.{fight.Id}"] = foes;
            values[$"leader.{fight.Id}"] = leader.Id;
            values[$"fight.{fight.Id}"] = Text(LocalizedText.Create(l => leader.Name[l] + (troop is null ? "" : $" + {count} × {troop.Name[l]}")));
            values[$"grants.avoid.{fight.Id}"] = new JsonArray(Experience(leader.Experience + count * (troop?.Experience ?? 0)));
        }
        return values;
    }

    public ITailoredQuestRules Tailored => this;

    public IReadOnlyList<LocalizedText> Skills { get; } = [.. Abilities.Skills.All.Select(s => RulesText.Name(s))];

    public bool FoesGiveExperience => true;

    public QuestCheck Check(LocalizedText skill, QuestDifficulty difficulty)
    {
        var dc = $"{{dc.{difficulty.ToString().ToLowerInvariant()}}}";
        return new(new($"{skill.French}, DD {dc}", $"{skill.English}, DC {dc}"),
            new JsonObject { ["type"] = Srd521GameRules.RequestCheck, ["test"] = skill.English, ["dc"] = dc, ["mode"] = "normal" });
    }

    private static readonly string[] Kinds = ["Humanoid", "Aberration", "Beast", "Celestial", "Construct", "Dragon", "Elemental", "Fey", "Fiend", "Giant", "Monstrosity", "Ooze", "Plant", "Undead"];

    /// <summary>The creatures of a moderate fight for the party: within its budget, and not so weak that they mean nothing to it.</summary>
    public IReadOnlyList<QuestFoe> Foes(IReadOnlyList<int> levels)
    {
        int budget = Budget("moderate", levels);
        decimal highest = Highest(levels);
        return [.. catalog.Monsters.Values.Where(m => m.Experience <= budget && m.Experience * 12 >= budget && ChallengeRatings.Value(m.ChallengeRating) <= highest)
            .OrderBy(m => m.Name.English, StringComparer.Ordinal).Select(m => new QuestFoe(m.Id, m.Name, Consumables.CreatureType(Kinds.FirstOrDefault(m.IsOfType) ?? "")))];
    }

    /// <summary>What a quest pays, in gold pieces: the shipped guild quests' sums (35 GP at level 2), then what the adventures of higher levels give.</summary>
    private static int Bounty(int level) => level switch { <= 4 => 5 + 15 * level, <= 10 => 40 * level, _ => 100 * level };

    /// <summary>Foes the party meets at most: numbers decide a fight more than XP say, above all against a character alone.</summary>
    internal static int MostFoes(int party) => party switch { 1 => 2, 2 => 3, 3 => 4, _ => 5 };

    private static int Budget(string strength, IReadOnlyList<int> levels)
    {
        int budget = levels.Select(l => ChallengeRatings.BudgetPerCharacter[Math.Clamp(l, 1, 20) - 1])
            .Sum(b => strength switch { "low" => b.Low, "moderate" => b.Moderate, "high" => b.High,
                _ => throw new InvalidDataException($"Unknown fight strength \"{strength}\" (low, moderate, high).") });
        // Spent whole on several foes, the SRD's budget is lost half the time (measured by GenericQuestFightsTests), more so alone,
        // with nobody to share the blows.
        return levels.Count == 1 ? budget * 2 / 3 : budget * 4 / 5;
    }

    /// <summary>Nobody whose Challenge Rating comes near the party's level: an assassin alone fits the XP of three level 8 characters, and kills them.</summary>
    private static decimal Highest(IReadOnlyList<int> levels) => Math.Max(0.5m, 0.75m * (decimal)levels.Average());

    /// <summary>
    /// A leader and those who follow, whose XP come near the budget of the fight's strength without exceeding it: one draw among the
    /// groups worth three quarters at least of the best one. The weakest leader alone when even it is too much.
    /// </summary>
    private (MonsterDefinition Leader, MonsterDefinition? Troop, int Count) Foes(QuestFight fight, IReadOnlyList<int> levels, IRandomSource random)
    {
        int budget = Budget(fight.Strength, levels);
        decimal highest = Highest(levels);
        bool Fits(MonsterDefinition monster) => ChallengeRatings.Value(monster.ChallengeRating) <= highest;
        var leaders = fight.Leaders!.Select(Creature).ToList();
        var troops = (fight.Troops ?? []).Select(Creature).Where(Fits).ToList();
        var groups = new List<(MonsterDefinition Leader, MonsterDefinition? Troop, int Count, int Worth)>();
        foreach (var leader in leaders.Where(m => m.Experience <= budget && Fits(m)))
        {
            groups.Add((leader, null, 0, leader.Experience));
            foreach (var troop in troops.Where(t => t.Experience <= leader.Experience))
                for (int count = 1; count < MostFoes(levels.Count) && leader.Experience + count * troop.Experience <= budget; count++)
                    groups.Add((leader, troop, count, leader.Experience + count * troop.Experience));
        }
        if (groups.Count == 0)
            return (leaders.MinBy(m => m.Experience)!, null, 0);
        int best = groups.Max(g => g.Worth);
        var near = groups.Where(g => g.Worth * 4 >= best * 3).ToList();
        // A gang when the frame gives one: its scene speaks of several foes.
        if (near.Any(g => g.Troop is not null))
            near.RemoveAll(g => g.Troop is null);
        var (chosen, followers, number, _) = near[random.NextInt(0, near.Count - 1)];
        return (chosen, followers, number);
    }

    private MonsterDefinition Creature(string id) => catalog.Monsters.TryGetValue(id, out var monster) ? monster
        : throw new InvalidDataException($"Unknown creature \"{id}\" in a quest frame.");

    private static JsonObject Foe(MonsterDefinition monster, int count, string? distance, string? npc)
    {
        var foe = new JsonObject { ["creature"] = monster.Id, ["count"] = count };
        if (distance is not null)
            foe["distance"] = distance;
        if (npc is not null)
            foe["npc"] = npc;
        return foe;
    }

    private static JsonObject Experience(int amount) => new() { ["type"] = "award_xp", ["amount"] = Math.Clamp(amount, 1, 10000) };

    private static JsonObject Coins(int gold) => new() { ["type"] = "give_money", ["amount"] = gold, ["currency"] = "gp" };

    private static JsonObject Money(int gold) => Text(new($"{gold} po", $"{gold} GP"));

    private static JsonObject Text(LocalizedText text) => new() { ["fr"] = text.French, ["en"] = text.English };
}
