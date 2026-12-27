using Rpg.AI;
using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>Part II, isekai mode: the arrival, bonus points and Character Reset, the options' effects, Rumor.</summary>
public class IsekaiTests
{
    private static readonly Catalog Content = Catalog.Instance;

    private static (HitloawParty Party, HitloawCharacter Hero) Arrived()
    {
        var attributes = CharacterBuilder.Recruit("Ren", Content.FindSpecies("human"), Content.Job("explorer"), 5).Attributes;
        var hero = new HitloawCharacter(CharacterBuilder.Arrival("ren", "Ren", attributes) with { OriginKind = HeroOriginKind.Transported });
        var party = new HitloawParty(new Party(hero));
        party.Perceive(new Surroundings("town", LightLevel.Bright, Time: 600));
        return (party, hero);
    }

    private static GmActionResult Do(HitloawCharacter actor, string type, object arguments) => actor.Apply(GmAction.Create(type, arguments));

    [Fact]
    public void AHeroFromOurWorld_WakesUpAsALevelOneVillager_WithFortyPoints()
    {
        var (party, hero) = Arrived();
        Assert.True(hero.Sheet.Isekai);
        Assert.Equal(("villager", 1), (hero.Sheet.ActiveJob, hero.Sheet.Level));
        Assert.Equal(3L * Terms.CopperPerSilver, hero.Sheet.Money);
        Assert.Equal("club", hero.Sheet.Weapon?.Id);
        Assert.Equal(40, Isekai.Points);
        // The same at every level.
        Assert.Equal((39, 39), (Isekai.Free(hero.Sheet), Isekai.Free(hero.Sheet with { Jobs = new Dictionary<string, JobLevel> { ["villager"] = new(50) } })));
        Assert.Contains("sees their own status", party.Describe()[Language.English] + hero.Describe()[Language.English]);
        // Taken along by someone else, they have no such power.
        var companion = new HitloawCharacter(hero.Sheet with { Isekai = false });
        _ = new HitloawParty(new Party(new HitloawCharacter(Pregenerated.All[0]), [new PartyMember("c1", companion)]));
        Assert.False(companion.Sheet.Isekai);
        Assert.IsType<GmActionRejected>(Do(companion, HitloawGameRules.CharacterReset, new { options = "appraisal" }));
    }

    [Fact]
    public void AHeroFromOurWorld_HasNoManaStone_AndBuysOneAtTheGuild()
    {
        var (_, hero) = Arrived();
        Assert.Null(hero.Sheet.ManaStone);
        long money = hero.Sheet.Money;
        hero.Sheet = hero.Sheet with { Money = 9 };
        Assert.NotNull(hero.Validate(GmAction.Create(HitloawGameRules.SellManaStone, new { })));
        hero.Sheet = hero.Sheet with { Money = money };
        Assert.Null(hero.Validate(GmAction.Create(HitloawGameRules.SellManaStone, new { })));
        Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.SellManaStone, new { }));
        Assert.Equal((0, money - HitloawCharacter.ManaStonePrice), (hero.Sheet.ManaStone, hero.Sheet.Money));
        // An empty stone is worth nothing yet.
        Assert.NotNull(hero.Validate(GmAction.Create(HitloawGameRules.SellManaStone, new { })));
    }

    [Fact]
    public void TheActions_AreOfferedOnlyInAnIsekaiGame()
    {
        var rules = HitloawGameRules.Instance;
        Assert.DoesNotContain(rules.Actions(Language.English), a => a.Type == HitloawGameRules.CharacterReset);
        Assert.Contains(rules.Actions(Language.English, new GmContext([1], new HashSet<string>()) { Isekai = true }), a => a.Type == HitloawGameRules.CharacterReset);
    }

    [Fact]
    public void CharacterReset_SpendsThePoints_OnTheScaleOfLevels()
    {
        var (_, hero) = Arrived();
        // 1 for the Reset, 15 for Greater Gain 4, 1 for Appraisal, 2 attributes, 3 for Reserve HP 3: 22 of 40.
        Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.CharacterReset, new { options = "greater-gain 4, appraisal, attribute-str 2, reserve-hp 3" }));
        Assert.Equal(22, Isekai.Spent(hero.Sheet.Bonus));
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.CharacterReset, new { options = "greater-gain 5, crystallization 4" }));
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.CharacterReset, new { options = "silent-casting" }));
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.CharacterReset, new { options = "flight 1" }));
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.CharacterReset, new { options = "appraisal", job = "Explorer" }));
    }

    private static string[] Numbers(CreationQuestion question, params (string Id, int Level)[] bought) =>
        [.. question.Options.Select(o => bought.FirstOrDefault(b => b.Id == o.Id).Level.ToString())];

    [Fact]
    public void ThePlayer_SpreadsThePoints_WithoutTheGm()
    {
        var (_, hero) = Arrived();
        hero.Sheet = hero.Sheet.With(Deeds.ThreeNarrowWins);
        var reset = hero.PendingChoices!;
        Assert.True(reset.Optional);
        Assert.Equal("Character Reset: 39 free points", reset.Title[Language.English]);
        var points = reset.Next([]).Question!;
        Assert.Equal(39, points.Budget);
        Assert.All(points.Options, o => Assert.False(string.IsNullOrWhiteSpace(o.Tooltip![Language.French])));
        // Too dear, and an option without the one it requires.
        Assert.NotNull(reset.Next([Numbers(points, ("greater-gain", 5), ("lower-need", 4))]).Error);
        Assert.NotNull(reset.Next([Numbers(points, ("silent-casting", 1))]).Error);

        var spent = Numbers(points, ("bonus-weapon", 3), ("job-setting", 1), ("additional-jobs", 1), ("attribute-str", 2));
        Assert.Equal(CreationInputKind.Choice, reset.Next([spent]).Question!.Kind);
        Assert.Contains(reset.Next([spent, ["spear"]]).Question!.Options, o => o.Id == "survivor");
        Assert.Equal(CreationInputKind.MultiChoice, reset.Next([spent, ["spear"], ["survivor"]]).Question!.Kind);
        Assert.Null(reset.Next([spent, ["spear"], ["survivor"], ["villager"]]).Question);
        Assert.Contains("Character Reset", reset.Apply([spent, ["spear"], ["survivor"], ["villager"]])[Language.English]);
        Assert.Equal(["survivor", "villager"], hero.Sheet.ActiveJobIds);
        Assert.EndsWith("-spear", hero.Sheet.Weapon!.Id);

        // What is held is where the next reset starts, and the weapon kept is the same one.
        var again = hero.PendingChoices!;
        Assert.Equal(spent, again.Next([]).Question!.Suggested);
        Assert.Equal("keep", again.Next([spent]).Question!.Default);
        var weapon = hero.Sheet.Weapon.Id;
        again.Apply([spent, ["keep"], ["villager"], ["survivor"]]);
        Assert.Equal((weapon, 1), (hero.Sheet.Weapon!.Id, hero.Sheet.Count(weapon)));
        Assert.Null(new HitloawCharacter(Pregenerated.All[0]).PendingChoices);
    }

    [Fact]
    public void AJobOfALowerLevel_StillPaysForTheOptions()
    {
        var (_, hero) = Arrived();
        hero.Sheet = hero.Sheet.With(Deeds.ThreeNarrowWins) with { Jobs = new Dictionary<string, JobLevel> { ["villager"] = new(10) } };
        // 40 points, the Reset included: 1 + 1 + 15 + 23.
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.CharacterReset, new { options = "job-setting, greater-gain 4, reserve-hp 24" }));
        Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.CharacterReset, new { options = "job-setting, greater-gain 4, reserve-hp 23", job = "survivor" }));
        Assert.Equal((1, 0), (hero.Sheet.Level, Isekai.Free(hero.Sheet)));
    }

    [Fact]
    public void TheOptions_ChangeTheFigures_AndAResetRestoresNothing()
    {
        var (_, hero) = Arrived();
        var plain = hero.Stats;
        Do(hero, HitloawGameRules.CharacterReset, new { options = "attribute-str 2, reserve-hp 3, critical-edge 3, greater-gain 2, lower-need 1" });
        var stats = hero.Stats;
        Assert.Equal(plain[Stat.Str] + 2, stats[Stat.Str]);
        Assert.Equal(plain.MaxHitPoints + 15, stats.MaxHitPoints);
        Assert.Equal(plain.HitPoints, stats.HitPoints);
        Assert.Equal(15, stats.CriticalFrom);
        // ×3 received, ÷2 needed: 100 XP become 300, against 51 / 2 for level 2.
        Assert.Equal(300, Isekai.Gain(hero.Sheet, hero.Sheet, 100));
        Assert.True(hero.Sheet.Earn(Ranks.ExperienceToNext(1) / 2).Level == 2);
        // The Reserve taken back: the HP go down to the new maximum.
        Do(hero, HitloawGameRules.CharacterReset, new { options = "" });
        Assert.Equal(plain.MaxHitPoints, hero.Stats.HitPoints);
    }

    [Fact]
    public void JobSetting_ShowsEveryUnlockedJob_SecretOnesIncluded_AndChangesWithoutAnAltar()
    {
        var (_, hero) = Arrived();
        hero.Sheet = hero.Sheet.With(Deeds.ThreeNarrowWins);
        Assert.DoesNotContain("Survivor", hero.Describe()[Language.English]);
        Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.CharacterReset, new { options = "job-setting", job = "Survivor" }));
        Assert.Equal("survivor", hero.Sheet.ActiveJob);
        Assert.Contains("Survivor", hero.Describe()[Language.English]);
        Assert.Equal(3L * Terms.CopperPerSilver, hero.Sheet.Money);
    }

    [Fact]
    public void AHeroFromOurWorld_IsToldEachUnlockedJobOnce_SecretOnesIncluded_ANativeNever()
    {
        var (party, hero) = Arrived();
        Assert.Equal(LocalizedText.Empty, party.TakeNews());
        hero.Sheet = hero.Sheet.With(Deeds.Labyrinth).With(Deeds.ThreeNarrowWins);
        // The name is told at once: no dream.
        Assert.DoesNotContain("dream", party.Rest(RestKind.Night)[Language.English]);
        var news = party.TakeNews()[Language.English];
        Assert.StartsWith("Jobs unlocked: ", news);
        Assert.Contains("Explorer", news);
        Assert.Contains("Survivor", news);
        Assert.Equal(LocalizedText.Empty, party.TakeNews());
        Assert.Contains("Survivor", hero.Describe()[Language.English]);

        var native = new HitloawCharacter(CharacterBuilder.Recruit("Maud", Content.FindSpecies("human"), Content.Job("villager"), 5));
        native.Sheet = native.Sheet.With(Deeds.Labyrinth).With(Deeds.ThreeNarrowWins);
        Assert.Equal(LocalizedText.Empty, new HitloawParty(new Party(native)).TakeNews());
    }

    [Fact]
    public async Task AnUnlockedJob_IsShownAtTheEndOfTheTurn_AndKeptInTheHistory()
    {
        var hero = new HitloawCharacter(CharacterBuilder.Recruit("Ren", Content.FindSpecies("human"), Content.Job("villager"), 5));
        hero.Sheet = hero.Sheet.With(Deeds.Labyrinth) with { Fights = 1, OriginKind = HeroOriginKind.Transported };
        var session = GameSession.Create("news", "News", HitloawGameRules.Instance, hero, Language.English, 1, "A town.");
        var engine = new GameEngine(session, HitloawGameRules.Instance, new ScriptedProvider(
        [
            """{ "narration": "You wake up in a field.", "actions": [] }""",
            """{ "narration": "You walk.", "actions": [] }""",
        ]));

        var first = await engine.StartAsync();
        var second = await engine.PlayAsync("I walk.");

        Assert.Contains(first.Outputs, o => o.Text.English == "Jobs unlocked: Explorer, Warrior.");
        Assert.DoesNotContain(second.Outputs, o => o.Text.English.StartsWith("Jobs unlocked", StringComparison.Ordinal));
        Assert.Contains(GameHistory.Replay(engine.Session), o => o.Text.English == "Jobs unlocked: Explorer, Warrior.");
    }

    private static Fight Start(HitloawCharacter hero, string foe, int count, ulong seed = 1) =>
        Fight.Start([new FightMember("c0", hero, Tactics.Thrifty)], [new(Content.FindCreature(foe)!, count)], new SeededRandomSource(seed), Surprised.Foes);

    private static string LogOf(Fight fight) => string.Join("\n", fight.Log.Select(x => x.Text[Language.English]));

    [Fact]
    public void BonusEquipment_Appears_OfATierEqualToItsLevel_AndVanishesWhenTakenBack()
    {
        var (_, hero) = Arrived();
        Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.CharacterReset, new { options = "bonus-weapon 3, bonus-accessory 2", shape = "spear" }));
        Assert.Equal((3, true), (hero.Sheet.Weapon!.Tier, hero.Sheet.Weapon.Id.EndsWith("-spear", StringComparison.Ordinal)));
        Assert.Equal(Isekai.BonusRing, hero.Sheet.Worn(Slots.Accessory)?.Id);
        var spear = hero.Sheet.Weapon.Id;
        Do(hero, HitloawGameRules.CharacterReset, new { options = "bonus-accessory 2" });
        Assert.Equal(0, hero.Sheet.Count(spear));
        // The ring given away keeps its points.
        hero.Sheet = hero.Sheet.Remove(Isekai.BonusRing, 1);
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.CharacterReset, new { options = "" }));
        Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.CharacterReset, new { options = "bonus-accessory 2, appraisal" }));
    }

    [Fact]
    public void TheMightyWeapon_IsWithinReachOnArrival_TheMightiestNever()
    {
        var (_, hero) = Arrived();
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.CharacterReset, new { options = "bonus-weapon 6" }));
        Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.CharacterReset, new { options = "bonus-weapon 5" }));
        Assert.Equal(5, Isekai.MightyWeapon(hero.Sheet));
        var fight = Start(hero, "horned-rabbit-1", 1);
        fight.Enemies[0].HitPoints = 1_000;
        for (int i = 0; i < 10 && !LogOf(fight).Contains(" hit: ", StringComparison.Ordinal); i++)
            fight.Act("attack 1");
        Assert.Matches(@"hit: (5|10)d8 \(\d+\) \+ \d+ − 0 = ", LogOf(fight));
    }

    [Fact]
    public void BonusSpells_AreChanted_OrTakeEffectAtOnceWithShortChant()
    {
        var (_, hero) = Arrived();
        Do(hero, HitloawGameRules.CharacterReset, new { options = "stellar-burst, reserve-mp 10" });
        // A reset restores nothing: the new MP come with rest.
        hero.Sheet = hero.Sheet with { MissingMagicPoints = 0 };
        var fight = Start(hero, "horned-rabbit-1", 1);
        fight.Act("burst");
        Assert.Contains("begins to chant", LogOf(fight));
        Assert.True(fight.IsOver || LogOf(fight).Contains("blinding flash"));
        Assert.Contains(Deeds.Fight, hero.Sheet.Deeds);

        Do(hero, HitloawGameRules.CharacterReset, new { options = "law-of-99, short-chant" });
        hero.Sheet = hero.Sheet with { MissingMagicPoints = 0 };
        fight = Fight.Start([new FightMember("c0", hero, Tactics.Thrifty)], [new(Content.FindCreature("warrior-99")!, 1), new(Content.FindCreature("warrior-5")!, 1)], new SeededRandomSource(2), Surprised.Foes);
        fight.Act("law 2");
        Assert.Contains("names: Law of 99", LogOf(fight));
        Assert.Contains("nothing", LogOf(fight));
        Assert.Throws<LocalizedException>(() => fight.Act("starfall"));
    }

    [Fact]
    public void AdditionalJobs_AreActiveTogether_AndAllReceiveTheXp()
    {
        var (_, hero) = Arrived();
        hero.Sheet = hero.Sheet with { Jobs = new Dictionary<string, JobLevel>(hero.Sheet.Jobs) { ["explorer"] = new(5), ["warrior"] = new(12) } };
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.CharacterReset, new { options = "job-setting, additional-jobs 1", extra_jobs = "explorer, warrior" }));
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.CharacterReset, new { options = "additional-jobs 1", extra_jobs = "explorer" }));
        Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.CharacterReset, new { options = "job-setting, additional-jobs 2", extra_jobs = "explorer, warrior" }));
        Assert.Equal(["villager", "explorer", "warrior"], hero.Sheet.ActiveJobIds);
        // The highest job sets the level; the Soul Card shows the first.
        Assert.Equal((12, "villager"), (hero.Sheet.Level, hero.Sheet.ActiveJob));
        Assert.True(hero.Stats.Has("item-box"));
        var earned = hero.Sheet.Earn(Ranks.ExperienceToNext(1));
        Assert.Equal((2, 5, 12), (earned.Jobs["villager"].Level, earned.Jobs["explorer"].Level, earned.Jobs["warrior"].Level));
        Assert.Equal(Ranks.ExperienceToNext(1), earned.Jobs["warrior"].Experience);
        // Isekai off: only the first job stays active.
        Assert.Equal(["villager"], (hero.Sheet with { Isekai = false }).ActiveJobIds);
    }

    [Fact]
    public void Rumor_RisesWithWitnesses_AndCallsForTheWorldsAnswer()
    {
        var (_, hero) = Arrived();
        Do(hero, HitloawGameRules.RaiseRumor, new { seen_by = "witnesses" });
        var crowd = Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.RaiseRumor, new { seen_by = "crowd" }));
        Assert.Equal(4, hero.Sheet.Rumor);
        Assert.Contains("asks questions", crowd.GmReport![Language.English]);
    }
}
