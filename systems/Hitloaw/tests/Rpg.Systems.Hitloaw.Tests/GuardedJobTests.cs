using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>The guarded jobs of level 30 and more, the advanced jobs, and their skills.</summary>
public class GuardedJobTests
{
    private static readonly Catalog Content = Catalog.Instance;

    private static HitloawCharacter As(string job, int level = 30) =>
        new(CharacterBuilder.Recruit(job, Content.FindSpecies(Content.Job(job).Unlock.Species ?? "human"), Content.Job(job), level));

    private static Fight Start(IReadOnlyList<HitloawCharacter> party, string foe, int count, IRandomSource random) =>
        Fight.Start([.. party.Select((c, i) => new FightMember($"c{i}", c, Tactics.Thrifty))], [new(Content.FindCreature(foe)!, count)], random, Surprised.Foes);

    private static string LogOf(Fight fight) => string.Join("\n", fight.Log.Select(x => x.Text[Language.English]));

    [Theory]
    [InlineData("knight", "warrior")]
    [InlineData("paladin", "knight")]
    [InlineData("grand-mage", "mage")]
    [InlineData("cook", "explorer")]
    public void AGuardedJob_IsUnlockedByTheLevelOfAnother(string job, string before)
    {
        var sheet = As("villager", 5).Sheet;
        int needed = Content.Job(job).Unlock.Levels![before];
        Assert.False(sheet.HasUnlocked(Content.Job(job)));
        sheet = sheet with { Jobs = new Dictionary<string, JobLevel>(sheet.Jobs) { [before] = new(needed) } };
        Assert.True(sheet.HasUnlocked(Content.Job(job)));
    }

    [Fact]
    public void AnAdvancedJob_KeepsTheSkillsOfTheJobBefore_AndRaisesItsEffectsOneSize()
    {
        foreach (var (advanced, before) in new[] { ("paladin", "knight"), ("beast-king", "beast-warrior"), ("master-blacksmith", "blacksmith"), ("high-priest", "priest"), ("hermit", "monk"), ("wealthy-merchant", "merchant") })
        {
            var (a, b) = (Content.Job(advanced), Content.Job(before));
            Assert.Equal(b.Skills.Where(s => s != "item-box"), a.Skills.Where(s => s != "item-box"));
            Assert.Equal(b.Growth, a.Growth);
            Assert.All(b.Effects, e => Assert.Equal((EffectSize)Math.Min((int)e.Value + 1, (int)EffectSize.Large), a.Effects[e.Key]));
            Assert.Equal(b.Unlock.Species, a.Unlock.Species);
        }
    }

    [Fact]
    public void TheAssassin_AsksForAMonsterKilledByPoison()
    {
        var hero = As("warrior", 30);
        hero.Receive("copper-dagger+venom-ant!", 1);
        Assert.False(hero.Sheet.HasUnlocked(Content.Job("assassin")));
        // Poisoned on a 9 or 10, then killed by it at the end of its turn.
        for (ulong seed = 1; seed <= 200 && !hero.Sheet.Deeds.Contains(Deeds.PoisonKill); seed++)
        {
            var fight = Start([hero], "horned-rabbit-1", 1, new SeededRandomSource(seed));
            fight.Enemies[0].HitPoints = 1_000;
            for (int turn = 0; turn < 40 && !fight.IsOver; turn++)
                if (fight.Enemies[0].Poison > 0)
                {
                    fight.Enemies[0].HitPoints = 1;
                    fight.Act("defend");
                }
                else
                    fight.Act("attack 1");
        }
        Assert.Contains(Deeds.PoisonKill, hero.Sheet.Deeds);
        Assert.True(hero.Sheet.HasUnlocked(Content.Job("assassin")));
    }

    [Fact]
    public void Bulwark_RaisesTheDefenseOfTheWholeParty_ForThreeRounds()
    {
        var knight = As("knight", 30);
        var friend = As("explorer", 30);
        var fight = Start([knight, friend], "iron-troll-19", 2, new SeededRandomSource(5));
        int before = friend.Stats.Defense;
        fight.Act("bulwark");
        Assert.True(fight.Sheltered(fight.Members.Last()));
        Assert.Contains("+4 Defense", LogOf(fight));
        Assert.Contains($"− {before + 4} =", LogOf(Play(fight, 3)).Replace("−  ", "− "));
        Assert.Equal(4 + 4, knight.Stats.MaxMagicPoints - knight.Stats.MagicPoints);
    }

    private static Fight Play(Fight fight, int rounds)
    {
        for (int i = 0; i < rounds && !fight.IsOver; i++)
            fight.Act("defend");
        return fight;
    }

    [Fact]
    public void AGreaterSpell_CostsHalfAgain_AndRollsHalfAsManyDiceAgain()
    {
        var mage = As("grand-mage", 50);
        var fight = Start([mage], "walking-carp-17", 1, new SeededRandomSource(2));
        Assert.Throws<LocalizedException>(() => fight.Act("bolt 1 thunder greater"));
        fight.Act("bolt 1 fire greater");
        // Bolt at Rank 6: 2 + 6 = 8 MP, 12 for the Greater one; nine dice.
        Assert.Equal(12, mage.Stats.MaxMagicPoints - mage.Stats.MagicPoints);
        Assert.Contains("Bolt (greater)", LogOf(fight));
        var mage2 = As("mage", 50);
        var refused = Start([mage2], "walking-carp-17", 1, new SeededRandomSource(2));
        Assert.Throws<LocalizedException>(() => refused.Act("bolt 1 fire greater"));
        Assert.Throws<LocalizedException>(() => refused.Act("bolt 1 ice"));
    }

    [Fact]
    public void Ice_FindsAWeaknessToWaterOrEarth_AndThunder_IsResistedByNoOne()
    {
        var mage = As("grand-mage", 30);
        string Strike(string foe, string element)
        {
            var fight = Start([mage], foe, 1, new SeededRandomSource(1));
            fight.Act($"bolt 1 {element}");
            Play(fight, 1);
            return LogOf(fight);
        }
        // The Shear Lizard is weak to Earth; the Drake resists all four first elements.
        Assert.Contains("Ice) strikes Shear Lizard", Strike("shear-lizard-23", "ice"));
        Assert.Contains("(weakness)", Strike("shear-lizard-23", "ice"));
        Assert.DoesNotContain("(resistance)", Strike("drake-23", "thunder"));
        Assert.Contains("(resistance)", Strike("drake-23", "ice"));
    }

    [Fact]
    public void FineButchery_DoublesTheRareDropsThatAreFood()
    {
        var rabbit = (MonsterStats)Content.FindCreature("horned-rabbit-1")!;
        int Meat(bool butchery) => Enumerable.Range(1, 400).Count(seed =>
            Spoils.Collect(As("villager", 5).Sheet, [rabbit], new SeededRandomSource((ulong)seed), butchery).Bearer.Count("meat") > 0);
        Assert.True(Meat(true) > Meat(false) * 3 / 2);
    }

    [Fact]
    public void Hardened_ShakesOffAPoisonThatAllowsNoCheck()
    {
        var assassin = As("assassin", 30);
        bool shook = false;
        for (ulong seed = 1; seed <= 100 && !shook; seed++)
        {
            var fight = Start([assassin], "venom-ant-10", 1, new SeededRandomSource(seed));
            Play(fight, 4);
            shook = LogOf(fight).Contains("hardened against Poisoned", StringComparison.Ordinal);
        }
        Assert.True(shook);
    }
}
