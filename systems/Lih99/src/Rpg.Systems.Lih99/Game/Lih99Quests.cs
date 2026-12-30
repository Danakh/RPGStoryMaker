using System.Text.Json.Nodes;
using Rpg.Core.Dice;
using Rpg.Game.Quests;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Lih99.Definitions;

namespace Rpg.Systems.Lih99.Game;

/// <summary>
/// LIH99's side of the generic quests (<c>Content/Quests/*.json</c>). Difficulties are the world's, written in the frames: they do not
/// follow the party. Slots, for a party: <c>bounty</c> and <c>side</c> (sums of money, as texts), <c>grants.bounty</c>, <c>grants.side</c>,
/// <c>grants.small</c>, <c>grants.goal</c> and <c>grants.way</c> (the bounty's XP in two parts, without its money); and for each fight <c>foes.X</c>, <c>leader.X</c> (the creature leading it), <c>fight.X</c> (its foes in words),
/// <c>grants.fight.X</c> (its XP, won or avoided: people give none by themselves). A fight's leaders and troops are jobs: outside
/// labyrinths a monster is of level 1 and hardly ever attacks, so what opposes the party is people.
/// </summary>
internal sealed class Lih99Quests(IReadOnlyList<QuestFrame> frames) : IQuestRules, ITailoredQuestRules
{
    public IReadOnlyList<QuestFrame> Frames => frames;

    public IReadOnlyDictionary<string, JsonNode> Values(QuestFrame frame, IReadOnlyList<int> levels, IRandomSource random)
    {
        int level = Math.Max(1, (int)Math.Round(levels.Average()));
        int bounty = SilverPerLevel * level, side = Math.Max(1, bounty / 3);
        int experience = ExperiencePerLevel * level * levels.Count, way = Math.Max(1, experience / 5);
        var values = new Dictionary<string, JsonNode>(StringComparer.Ordinal)
        {
            ["bounty"] = Money(bounty),
            ["side"] = Money(side),
            ["grants.bounty"] = new JsonArray(Experience(experience), Coins(bounty)),
            ["grants.side"] = new JsonArray(Coins(side)),
            ["grants.small"] = new JsonArray(Experience(experience / 2)),
            ["grants.goal"] = new JsonArray(Experience(experience - way)),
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
            values[$"fight.{fight.Id}"] = Text(LocalizedText.Create(l => $"{leader.Name[l]} {leader.Level}" + (troop is null ? "" : $" + {count} × {troop.Name[l]} {troop.Level}")));
            values[$"grants.fight.{fight.Id}"] = new JsonArray(Experience(experience));
        }
        return values;
    }

    public ITailoredQuestRules Tailored => this;

    /// <summary>The fields a quest may test, with the attribute the shipped content rolls them with.</summary>
    private static readonly IReadOnlyDictionary<string, string> AttributeOf = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["acrobatics"] = "Agility", ["ambush"] = "Agility", ["animals"] = "Spirit", ["care"] = "Spirit", ["commerce"] = "Spirit", ["contracts"] = "Intelligence",
        ["crafting"] = "Dexterity", ["endurance"] = "Vitality", ["etiquette"] = "Spirit", ["forcing"] = "Strength", ["intimidation"] = "Spirit", ["investigation"] = "Intelligence",
        ["judging-people"] = "Spirit", ["labyrinths"] = "Intelligence", ["law"] = "Intelligence", ["local-affairs"] = "Spirit", ["locks"] = "Dexterity", ["magic"] = "Intelligence",
        ["noticing"] = "Intelligence", ["orientation"] = "Intelligence", ["persuasion"] = "Spirit", ["plants"] = "Intelligence", ["religion"] = "Spirit", ["rumors"] = "Spirit",
        ["scholarship"] = "Intelligence", ["stealth"] = "Agility", ["swimming"] = "Agility", ["tracking"] = "Intelligence", ["traps"] = "Dexterity",
    };

    public IReadOnlyList<LocalizedText> Skills { get; } = [.. Catalog.Instance.Fields.Where(f => AttributeOf.ContainsKey(f.Id)).Select(f => f.Name)];

    /// <summary>People give none by themselves (<c>grants.fight.X</c>).</summary>
    public bool FoesGiveExperience => false;

    public QuestCheck Check(LocalizedText skill, QuestDifficulty difficulty)
    {
        var field = Catalog.Instance.Fields.First(f => f.Name == skill);
        var stat = Terms.Name(Terms.ParseStat(AttributeOf[field.Id])!.Value);
        var level = difficulty switch { QuestDifficulty.Easy => "Easy", QuestDifficulty.Hard => "Hard", _ => "Normal" };
        var named = Terms.Difficulties.First(d => d.Name.English == level).Name;
        return new(LocalizedText.Create(l => $"{stat[l]} ({field.Name[l].ToLowerInvariant()}), {named[l]}"),
            new JsonObject { ["type"] = GmActionNames.RequestCheck, ["attribute"] = AttributeOf[field.Id], ["field"] = field.Id, ["difficulty"] = level });
    }

    /// <summary>Outlaws only: anybody else is killed or robbed as a crime (RULES.md, 8).</summary>
    public IReadOnlyList<QuestFoe> Foes(IReadOnlyList<int> levels) => [new("outlaw", Catalog.Instance.Job("outlaw").Name, new("Personnes", "People"))];

    /// <summary>What a quest pays: a few days' work of danger, far below the price of a slave (RULES.md, 8.4).</summary>
    private const int SilverPerLevel = 10;

    /// <summary>For each member, XP being shared (the scale of the shipped adventures: 50 × the level of the task, for a party of two).</summary>
    private const int ExperiencePerLevel = 25;

    /// <summary>
    /// People fight as well as the party, and one more decides a fight: they are always fewer, and of a lower level the harder the fight is
    /// meant to be avoided (measured by GenericQuestTests).
    /// </summary>
    internal static (int Count, int Level) Size(string strength, IReadOnlyList<int> levels)
    {
        int count = levels.Count switch { 1 or 2 => 1, 3 => 2, _ => 3 };
        double share = strength switch
        {
            "low" => 0.4, "moderate" => 0.6, "high" => 0.8,
            _ => throw new InvalidDataException($"Unknown fight strength \"{strength}\" (low, moderate, high)."),
        };
        return (count, Math.Max(1, (int)Math.Floor(levels.Average() * share)));
    }

    private static (PersonFoe Leader, PersonFoe? Troop, int Count) Foes(QuestFight fight, IReadOnlyList<int> levels, IRandomSource random)
    {
        var (count, level) = Size(fight.Strength, levels);
        var leader = Person(fight.Leaders!, level);
        return (leader, count == 1 ? null : Person(fight.Troops is { Count: > 0 } troops ? troops : fight.Leaders!, Math.Max(1, level - 1)), count - 1);

        PersonFoe Person(IReadOnlyList<string> jobs, int at) => new(Catalog.Instance.Job(jobs[random.NextInt(0, jobs.Count - 1)]), at);
    }

    private static JsonObject Foe(PersonFoe person, int count, string? distance, string? npc)
    {
        var foe = new JsonObject { ["creature"] = person.Id, ["count"] = count };
        if (distance is not null)
            foe["distance"] = distance;
        if (npc is not null)
            foe["npc"] = npc;
        return foe;
    }

    private static JsonObject Experience(int amount) => new() { ["type"] = "award_xp", ["amount"] = Math.Clamp(amount, 1, 10_000) };

    private static JsonObject Coins(int silver) => new() { ["type"] = "give_money", ["amount"] = silver, ["currency"] = "silver" };

    private static JsonObject Money(int silver) => Text(new($"{silver} d'argent", $"{silver} silver"));

    private static JsonObject Text(LocalizedText text) => new() { ["fr"] = text.French, ["en"] = text.English };
}
