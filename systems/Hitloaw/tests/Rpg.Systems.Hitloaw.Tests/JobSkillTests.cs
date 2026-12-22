using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>Racial jobs, and the skills and spells that change a fight: sweep, Double Grip, Wall, resonance, Plating, shots.</summary>
public class JobSkillTests
{
    private static readonly Catalog Content = Catalog.Instance;

    private static FoeGroup Foes(string id, int count = 1) => new(Content.FindCreature(id)!, count);

    private static HitloawCharacter As(string job, int level = 10, string? name = null) =>
        new(CharacterBuilder.Recruit(name ?? job, Content.FindSpecies(Content.Job(job).Unlock.Species ?? "human"), Content.Job(job), level));

    private static Fight Start(IReadOnlyList<HitloawCharacter> party, FoeGroup foes, IRandomSource random, Surprised? surprise = Surprised.Foes, bool labyrinth = false) =>
        Fight.Start([.. party.Select((c, i) => new FightMember($"c{i}", c, Tactics.Thrifty))], [foes], random, surprise, labyrinth: labyrinth);

    private static string LogOf(Fight fight) => string.Join("\n", fight.Log.Select(x => x.Text[Language.English]));

    // ───── Racial jobs ─────

    [Fact]
    public void ARacialAltar_TurnsOtherSpeciesAway_BeforeTheFee()
    {
        var hero = new HitloawCharacter(Pregenerated.All.Single(c => c.Name == "Maren") with { Money = 10_000 });
        Assert.IsType<GmActionRejected>(hero.Apply(GmAction.Create("change_job", new { job = "Blacksmith" })));
        Assert.Equal(10_000, hero.Sheet.Money);
    }

    [Fact]
    public void ADwarfWhoHitTwoMonstersAtOnce_BecomesABlacksmith()
    {
        var (dorrik, fight) = Enumerable.Range(1, 200).Select(seed =>
        {
            var dwarf = new HitloawCharacter(Pregenerated.All.Single(c => c.Name == "Dorrik") with { Money = 10_000 });
            var played = Start([dwarf], Foes("kobold-digger-2", 2), new SeededRandomSource((ulong)seed));
            Assert.True(played.Act("sweep 1 2"));
            while (!played.IsOver)
                played.Act("auto");
            Assert.Equal(LogOf(played).Contains("both hit", StringComparison.Ordinal), dwarf.Sheet.Deeds.Contains(Deeds.DoubleHit));
            return (dwarf, played);
        }).First(f => f.dwarf.Sheet.Deeds.Contains(Deeds.DoubleHit) && !f.dwarf.IsDead);
        Assert.NotEqual(FightOutcome.None, fight.Outcome);
        dorrik.Apply(GmAction.Create("change_job", new { job = "Forgeron", warned = "oui" }));
        Assert.Equal("blacksmith", dorrik.Sheet.ActiveJob);
    }

    [Fact]
    public void Sweeping_AsksForAHammer_AndTwoEnemies()
    {
        Assert.Throws<LocalizedException>(() => Start([As("swordsman")], Foes("kobold-digger-2", 2), new SeededRandomSource(1)).Act("sweep 1 2"));
        Assert.Throws<LocalizedException>(() => Start([As("blacksmith")], Foes("kobold-digger-2"), new SeededRandomSource(1)).Act("sweep 1 1"));
        Assert.Throws<LocalizedException>(() => Start([As("blacksmith")], Foes("kobold-digger-2", 2), new SeededRandomSource(1)).Act("sweep 1 1"));
    }

    [Theory]
    [InlineData("walking-bramble-1", false, true, false)]
    [InlineData("walking-bramble-1", true, true, true)]
    [InlineData("cave-ram-1", false, false, false)]
    public void Kills_AreRemembered_ForWhatTheyAre(string monster, bool labyrinth, bool forest, bool underground)
    {
        var hero = As("warrior", 30);
        var fight = Start([hero], Foes(monster), new SeededRandomSource(1), labyrinth: labyrinth);
        while (!fight.IsOver)
            fight.Act("auto");
        Assert.Contains(Deeds.LoneKill, hero.Sheet.Deeds);
        Assert.Equal(forest, hero.Sheet.Deeds.Contains(Deeds.ForestKill));
        Assert.Equal(underground, hero.Sheet.Deeds.Contains(Deeds.LabyrinthKill));
    }

    [Fact]
    public void ARecruitOfARacialJob_IsOfItsSpecies()
    {
        Recruit Of(string? species) => new("Brunn", "Blacksmith", 5, "", species is null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["species"] = species });
        Assert.Equal("dwarf", ((HitloawCharacter)HitloawGameRules.Instance.CreateCompanion(Of(null))!).Sheet.Species);
        Assert.Null(HitloawGameRules.Instance.ValidateRecruit(Of("Dwarf")));
        Assert.NotNull(HitloawGameRules.Instance.ValidateRecruit(Of("Elf")));
    }

    // ───── Double Grip ─────

    [Fact]
    public void ADragonKnight_FightsWithTwoGreatSwords_AndLosesTheGripWithTheJob()
    {
        var knight = As("dragon-knight");
        knight.Receive("copper-two-handed-sword", 1);
        knight.Command("equip copper-two-handed-sword");
        Assert.Equal(2, knight.Sheet.CountWorn("copper-two-handed-sword"));

        var fight = Start([knight], Foes("boss-shaggy-ox-4"), new SeededRandomSource(3));
        int before = fight.Log.Count;
        fight.Act("attack 1");
        Assert.Equal(2, fight.Log.Skip(before).Count(x => x.Text[Language.English].StartsWith("dragon-knight →", StringComparison.Ordinal)));

        Assert.Equal(1, knight.Sheet.Remove("copper-two-handed-sword", 1).CountWorn("copper-two-handed-sword"));
        Assert.Equal(1, knight.Sheet.ChangeJob(Content.Job("warrior")).CountWorn("copper-two-handed-sword"));
    }

    [Fact]
    public void ATowerShield_GoesWithAGreatSword_ForADragonKnightOnly()
    {
        var knight = As("dragon-knight");
        int defense = knight.Stats.Defense;
        knight.Receive("copper-tower-shield", 1);
        knight.Command("equip copper-tower-shield");
        Assert.Equal(defense + 1, knight.Stats.Defense);
        Assert.Equal("copper-two-handed-sword", knight.Sheet.Weapon?.Id);
        Assert.Null(knight.Sheet.ChangeJob(Content.Job("warrior")).Worn(Slots.OffHand));

        var warrior = As("warrior");
        warrior.Receive("copper-tower-shield", 1);
        Assert.Null(warrior.Sheet.Worn(Slots.OffHand));
        Assert.Throws<LocalizedException>(() => warrior.Command("equip copper-tower-shield"));
    }

    // ───── Spells ─────

    [Fact]
    public void AWall_BurnsWhoeverAttacksInMelee_UntilTheEndOfTheNextRound()
    {
        var fight = Start([As("mage", 20)], Foes("cave-ram-8"), new SeededRandomSource(2));
        fight.Act("mur feu");
        Assert.Single(fight.State.Walls);
        int hurt = fight.Enemies[0].HitPoints;
        fight.Act("defend");
        Assert.Empty(fight.State.Walls);
        Assert.True(fight.Enemies.Count == 0 || fight.Enemies[0].HitPoints < hurt);
    }

    [Fact]
    public void SpellsOfTheSameRound_DisturbEachOther()
    {
        var party = new[] { As("mage", name: "Anna"), As("mage", name: "Bert") };
        var fight = Fight.Start([.. party.Select((c, i) => new FightMember($"c{i}", c))], [Foes("cave-ram-8")], new SeededRandomSource(1), Surprised.Foes);
        fight.Act("bolt 1 fire");
        Assert.Contains("Resonance — Anna", LogOf(fight));
        Assert.Contains("Resonance — Bert", LogOf(fight));

        var alone = Start([As("mage")], Foes("cave-ram-8"), new SeededRandomSource(1));
        alone.Act("bolt 1 fire");
        Assert.DoesNotContain("Resonance", LogOf(alone));
    }

    [Fact]
    public void Plating_HalvesTheNextHit_Once()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var fight = Start([As("alchemist", 20)], Foes("cave-ram-8"), new SeededRandomSource(seed));
            fight.Act("placage");
            Assert.True(fight.Hero.Plated);
            Assert.Throws<LocalizedException>(() => fight.Act("plating"));
            fight.Act("defend");
            if (fight.Hero.HitPoints == fight.Hero.MaxHitPoints)
                continue;
            Assert.False(fight.Hero.Plated);
            Assert.Contains("only takes", LogOf(fight));
            return;
        }
        Assert.Fail("Never hit.");
    }

    // ───── Floors 12 to 22 ─────

    [Fact]
    public void ABat_AttacksTheBackRow()
    {
        var fight = Start([As("warrior", 30), As("mage", 30)], Foes("cave-bat-14"), new SeededRandomSource(1));
        for (int i = 0; i < 4 && !fight.IsOver; i++)
            fight.Act("defend");
        Assert.Contains("Cave Bat → mage", LogOf(fight));
        Assert.DoesNotContain("Cave Bat → warrior", LogOf(fight));
    }

    [Fact]
    public void ASpecies_StaysOnItsFloors()
    {
        Assert.NotNull(Content.FindCreature("giant-clam-25"));
        Assert.NotNull(Content.FindCreature("giant-clam-1"));
        Assert.Null(Content.FindCreature("giant-clam-8"));
        Assert.Null(Content.FindCreature("boss-giant-clam-1"));
        Assert.Null(Content.FindCreature("walking-bramble-15"));
        Assert.NotNull(new HitloawCharacter(Pregenerated.All[0]).Validate(GmAction.Create("start_combat", new { monster = "Giant Clam", level = 8, count = 1 })));
    }

    // ───── Remedies ─────

    [Fact]
    public void AnHerbalist_TurnsPlantsIntoMedicines()
    {
        var herbalist = As("herbalist");
        herbalist.Receive("pitcher-root", 3);
        int magic = herbalist.Stats.MagicPoints;
        Assert.IsType<GmActionApplied>(herbalist.Apply(GmAction.Create("make_remedy", new { plant = "Racine de plante-outre", quantity = 2 })));
        herbalist.Command("préparer pitcher-root");
        Assert.Equal(3, herbalist.Sheet.Count("healing-pill"));
        Assert.Equal(magic - 6, herbalist.Stats.MagicPoints);
        Assert.Throws<LocalizedException>(() => herbalist.Command("prepare pitcher-root"));

        var warrior = As("warrior");
        warrior.Receive("pitcher-root", 1);
        Assert.IsType<GmActionRejected>(warrior.Apply(GmAction.Create("make_remedy", new { plant = "Pitcher plant root" })));
    }

    /// <summary>A fight saved before walls and plating existed still loads.</summary>
    [Fact]
    public void AnOlderFight_StillLoads()
    {
        var state = JsonSerializer.Deserialize<FightState>("""{ "fighters": [], "round": 2, "queue": [], "started": true }""", CharacterSheet.JsonOptions)!;
        Assert.Empty(state.Walls);
        Assert.False(state.Labyrinth);
    }
}
