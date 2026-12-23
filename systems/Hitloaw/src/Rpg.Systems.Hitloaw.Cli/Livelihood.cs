using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Game.Adventures;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Cli;

/// <summary>What days in a labyrinth bring, on average.</summary>
/// <param name="Income">Copper a day for the whole party: what it sells, before any expense.</param>
/// <param name="Experience">XP a day for each member (the hero's, Greater Gain included).</param>
/// <param name="Kills">Monsters defeated a day.</param>
/// <param name="Lost">Share of the days that ended with a death or a lost fight.</param>
public sealed record DayResult(double Income, double Experience, double Kills, double Lost);

/// <summary>A career, year by year or milestone by milestone.</summary>
/// <param name="Savings">Copper per member, expenses and tax paid; may be negative.</param>
public sealed record CareerPoint(int Day, int Level, int Floor, long Savings);

/// <summary>
/// The economy (RULES.md, 8.4): days of exploration really fought, without a model, to see what a labyrinth pays and what it risks.
/// </summary>
public static class Livelihood
{
    /// <summary>Copper a day and per head: a rented room and plain food; an inn and its dinner; the entry of a day in the labyrinth.</summary>
    public const int ResidentCost = 100, TravelerCost = 320, Entry = 100;
    public const int Tax = 10 * Terms.CopperPerGold;

    private static readonly ParallelOptions HalfTheMachine = new() { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };

    /// <summary>Stretches of half an hour in a day's work.</summary>
    private const int Stretches = 16;

    /// <summary>
    /// What a monster leaves is worth on average (RULES.md, 8.1): its drop, its rare drop, its card once an altar has named it (sold at
    /// auction when it is worth the broker). Averages, because one lucky card outweighs months of ordinary drops.
    /// </summary>
    public static double Value(MonsterStats monster)
    {
        double drop = monster.Drop is { } usual ? Half(usual) : 0;
        double rare = monster.Species.RareDrop is { } found ? Half(found) * (monster.Species.RareUpTo - 1) / 100 : 0;
        var card = Catalog.Instance.Item(Catalog.CardPrefix + monster.Species.Id);
        return drop + rare + Math.Max(card.Price / 2.0, card.Price * 1.05 - HitloawCharacter.BrokerFee) / Spoils.CardOdds;

        static double Half(string item) => Catalog.Instance.Item(item).Price / 2.0;
    }

    /// <summary>One day on a floor from full HP and MP: stretches until night, a pause when someone is under half their HP, home when none is left.</summary>
    private static (double Income, int Experience, int Kills, bool Lost) Day(IReadOnlyList<CharacterSheet> party, Labyrinth labyrinth, int floor, IRandomSource random)
    {
        var members = party.Select(s => new HitloawCharacter(s)).ToList();
        _ = new HitloawParty(new Party(members[0], members.Skip(1).Select((m, i) => new PartyMember($"c{i + 1}", m))));
        double income = 0;
        int kills = 0, pauses = 0, experience = 0;
        for (int stretch = 0; stretch < Stretches; stretch++)
        {
            if (members.Any(m => m.Stats.HitPoints * 2 < m.Stats.MaxHitPoints))
            {
                if (pauses++ == HitloawParty.PausesPerDay)
                    break;
                members[0].Group!.Rest(RestKind.Pause);
                stretch++;
                continue;
            }
            var guide = members.MaxBy(m => Math.Max(m.Stats[Stat.Int], m.Stats[Stat.Agi]) + (m.Sheet.ActiveJobs.Any(j => j.Id == CharacterBuilder.Explorer) ? 3 : 0))!;
            var (roll, success, _) = guide.FindTheWay(floor, random, mapped: true);
            bool surprise = false;
            int count = random.NextInt(1, MonsterStats.MaximumInFight(floor));
            if (roll.IsCriticalFailure)
                (surprise, count) = random.NextInt(1, 2) == 1 ? (true, count) : (false, MonsterStats.MaximumInFight(floor));
            else if (success && random.NextInt(1, 10) > 4)
                continue;
            var foes = Enumerable.Range(0, count).Select(_ => Math.Max(1, floor - random.NextInt(1, 10) switch { <= 6 => 0, <= 8 => 1, 9 => 2, _ => 3 }))
                .GroupBy(home => home).Select(g => new FoeGroup(new MonsterStats(labyrinth.SpeciesOf(g.Key), floor, false), g.Count())).ToList();
            var items = members.Select(m => m.Sheet.Items).ToList();
            var fight = Fight.Start([.. members.Select((m, i) => new FightMember($"m{i}", m))], foes, random, surprise ? Surprised.Character : null, labyrinth: true);
            while (!fight.IsOver)
                fight.Act("auto");
            if (fight.Outcome != FightOutcome.Victory || members.Any(m => m.Sheet.Dead))
                return (income, experience, kills, true);
            // The hero finishes off their share of the monsters: Crystallization counts for those.
            income += foes.Sum(g => (Value((MonsterStats)g.Foe) + ((MonsterStats)g.Foe).Charges * (1 + (Characters.Isekai.CrystalFactor(party[0]) - 1.0) / party.Count)) * g.Count);
            kills += count;
            experience += fight.ExperienceEach;
            // Sold every evening: the bag never fills.
            foreach (var (member, had) in members.Zip(items))
                member.Sheet = member.Sheet with { Items = had };
        }
        return (income, experience, kills, false);
    }

    public static DayResult Days(IReadOnlyList<CharacterSheet> party, Labyrinth labyrinth, int floor, int days, ulong firstSeed = 1)
    {
        var results = new (double Income, int Experience, int Kills, bool Lost)[days];
        Parallel.For(0, days, HalfTheMachine, d => results[d] = Day(party, labyrinth, floor, new SeededRandomSource(firstSeed + (ulong)d)));
        return new DayResult(results.Average(r => r.Income), results.Average(r => (double)r.Experience), results.Average(r => r.Kills), results.Count(r => r.Lost) / (double)days);
    }

    /// <summary>
    /// Level after level, <paramref name="margin"/> floors above the deepest where the party loses none of the trial days, buying the
    /// equipment usual at each Rank. Each level is counted from the averages of its trial days: money is measured here, not luck.
    /// </summary>
    /// <param name="work">Share of the days spent in the labyrinth.</param>
    /// <param name="every">Days between two points of the career.</param>
    /// <param name="plan">What an isekai hero does with their points at each level.</param>
    public static IReadOnlyList<CareerPoint> Career(IReadOnlyList<CharacterSheet> party, Labyrinth labyrinth, int days, int dailyCost, int margin, double work, int every, Func<CharacterSheet, CharacterSheet>? plan = null, ulong seed = 1)
    {
        const int Trials = 24;
        double savings = party.Average(s => (double)s.Money), today = 0;
        int floor = 1;
        var points = new List<CareerPoint>();
        while (today < days)
        {
            party = [.. party.Select(s => Equipped(plan?.Invoke(s) ?? s, ref savings, party.Count))];
            while (floor < labyrinth.Floors - margin && Days(party, labyrinth, floor + 1 + margin, Trials, seed + 1000).Lost == 0)
                floor++;
            var result = Days(party, labyrinth, floor, Trials, seed);
            var leader = party[0];
            int level = leader.Level, need = Math.Max(1, Ranks.ExperienceToNext(level) / Characters.Isekai.NeedDivisor(leader));
            double spent = level < 99 && result.Experience > 0 ? need / (result.Experience * work) : days;
            for (double end = Math.Min(days, today + spent); today < end;)
            {
                // Step by step up to the next whole day: points and winter taxes fall on whole days.
                double next = Math.Min(end, Math.Floor(today) + 1);
                savings += ((result.Income / party.Count - Entry) * work - dailyCost) * (next - today);
                today = next;
                if (today != Math.Floor(today))
                    continue;
                if ((int)today % Calendar.DaysPerYear == Calendar.WinterStart)
                    savings -= Tax;
                if ((int)today % every == 0)
                    points.Add(new CareerPoint((int)today, level, floor, (long)savings));
            }
            party = [.. party.Select(s => s with { Jobs = s.Jobs.ToDictionary(j => j.Key, j => s.ActiveJobIds.Contains(j.Key) ? new JobLevel(Math.Min(99, level + 1)) : j.Value) })];
        }
        return points;
    }


    /// <summary>The weapon and the armor usual at the Rank, once the savings pay for them.</summary>
    private static CharacterSheet Equipped(CharacterSheet sheet, ref double savings, int members)
    {
        int tier = Ranks.UsualTier(Ranks.Of(sheet.Level));
        foreach (var slot in new[] { Slots.Weapon, Slots.Body })
        {
            if (sheet.Worn(slot) is not { } worn || worn.Tier >= tier || sheet.BonusItems.Contains(worn.Id))
                continue;
            var better = Catalog.Instance.Items.Where(i => i.BodySlot == slot && i.Tier == tier && i.Powers.Count == 0 && i.Price > 0
                && (slot == Slots.Weapon ? i.Weapon == worn.Weapon && i.Die == worn.Die : i.Weight == ArmorWeight.Light)).MinBy(i => i.Price);
            if (better is null || savings < better.Price)
                continue;
            savings -= (double)better.Price / members;
            sheet = sheet.Remove(worn.Id, 1).Receive(better.Id, 1);
        }
        return sheet;
    }

    /// <summary>The labyrinth of a shipped world, by the id of its place.</summary>
    public static Labyrinth Shipped(string place) =>
        Labyrinth.Read(HitloawGameRules.Instance.Worlds.SelectMany(w => w.Locations).First(l => l.Id == place).Rules!.Value)!;

    /// <summary>Four natives who hunt for a living: Warriors and an Explorer, of one level.</summary>
    public static IReadOnlyList<CharacterSheet> Natives(int level) =>
        [.. new[] { "warrior", "explorer", "warrior", "priest" }.Select((job, i) => CharacterBuilder.Recruit($"Native {i + 1}", Catalog.Instance.FindSpecies("human"), Catalog.Instance.Job(job), level))];

    /// <summary>A hero from another world on arrival, alone.</summary>
    public static CharacterSheet Isekai() =>
        CharacterBuilder.Recruit("Isekai", Catalog.Instance.FindSpecies("human"), Catalog.Instance.Job(CharacterBuilder.Villager), 1) with { OriginKind = Rpg.Game.Rules.HeroOriginKind.Transported, Isekai = true, Money = 300, ManaStone = 0 };

    /// <summary>
    /// How a sensible player spends the points (RULES.md, 13): a Tier 4 weapon, growth first; from level 5 a Warrior beside the
    /// Villager; from <paramref name="rich"/> on, Crystallization instead of growth.
    /// </summary>
    public static CharacterSheet Spend(CharacterSheet sheet, int rich, bool mighty = false)
    {
        int points = Characters.Isekai.Points(sheet);
        var options = new Dictionary<string, int> { [Characters.Isekai.EquipmentOption(Slots.Weapon)] = mighty && points >= 32 ? 5 : 4 };
        void Take(string option, int most)
        {
            for (int level = options.GetValueOrDefault(option) + 1; level <= most; level++)
                if (Characters.Isekai.Spent(new Dictionary<string, int>(options) { [option] = level }) <= points)
                    options[option] = level;
        }
        Take(Characters.Isekai.JobSetting, 1);
        if (sheet.Level >= 5)
            Take(Characters.Isekai.AdditionalJobs, 1);
        Take(Characters.Isekai.Crystallization, sheet.Level >= rich ? 4 : 0);
        Take(Characters.Isekai.LowerNeed, sheet.Level >= rich ? 1 : 3);
        Take(Characters.Isekai.GreaterGain, 3);
        foreach (var stat in new[] { Stat.Vit, Stat.Str, Stat.Agi })
            Take(Characters.Isekai.AttributePrefix + stat.ToString().ToLowerInvariant(), 5);
        Take(Characters.Isekai.ReserveHp, 20);

        var hero = new HitloawCharacter(sheet);
        var reset = GmAction.Create(HitloawGameRules.CharacterReset, new
        {
            options = string.Join(", ", options.Where(o => o.Value > 0).Select(o => $"{o.Key} {o.Value}")),
            extra_jobs = options.ContainsKey(Characters.Isekai.AdditionalJobs) ? "warrior" : "",
        });
        if (hero.Validate(reset) is { } error)
            throw new InvalidOperationException(error.ToString());
        hero.Apply(reset);
        return hero.Sheet;
    }
}
