using Rpg.Game;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>Part II, isekai mode: the arrival, bonus points and Character Reset, the options' effects, Rumor.</summary>
public class IsekaiTests
{
    private static readonly Catalog Content = Catalog.Instance;

    private static (HitloawParty Party, HitloawCharacter Hero) Arrived()
    {
        var hero = new HitloawCharacter(CharacterBuilder.Recruit("Ren", Content.FindSpecies("human"), Content.Job("explorer"), 5));
        var party = new HitloawParty(new Party(hero));
        party.Perceive(new Surroundings("town", LightLevel.Bright, Time: 600));
        party.Configure(new GameOptions { Isekai = true });
        return (party, hero);
    }

    private static GmActionResult Do(HitloawCharacter actor, string type, object arguments) => actor.Apply(GmAction.Create(type, arguments));

    [Fact]
    public void AHeroFromOurWorld_WakesUpAsALevelOneVillager_WithThirtyPoints()
    {
        var (party, hero) = Arrived();
        Assert.True(hero.Sheet.Isekai);
        Assert.Equal(("villager", 1), (hero.Sheet.ActiveJob, hero.Sheet.Level));
        Assert.Equal(3L * Terms.CopperPerSilver, hero.Sheet.Money);
        Assert.Equal("club", hero.Sheet.Weapon?.Id);
        Assert.Equal(30, Isekai.Points(hero.Sheet));
        Assert.Contains("sees their own status", party.Describe()[Language.English] + hero.Describe()[Language.English]);
        // Off again: the hero stays who they are, their options do nothing.
        party.Configure(new GameOptions { Isekai = false });
        Assert.False(hero.Sheet.Isekai);
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.CharacterReset, new { options = "appraisal" }));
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
        // 1 for the Reset, 15 for Greater Gain 4, 1 for Appraisal, 2 attributes, 3 for Reserve HP 3: 22 of 30.
        Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.CharacterReset, new { options = "greater-gain 4, appraisal, attribute-str 2, reserve-hp 3" }));
        Assert.Equal(22, Isekai.Spent(hero.Sheet.Bonus));
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.CharacterReset, new { options = "greater-gain 5" }));
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.CharacterReset, new { options = "silent-casting" }));
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.CharacterReset, new { options = "flight 1" }));
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.CharacterReset, new { options = "appraisal", job = "Explorer" }));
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
    public void Rumor_RisesWithWitnesses_AndCallsForTheWorldsAnswer()
    {
        var (_, hero) = Arrived();
        Do(hero, HitloawGameRules.RaiseRumor, new { seen_by = "witnesses" });
        var crowd = Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.RaiseRumor, new { seen_by = "crowd" }));
        Assert.Equal(4, hero.Sheet.Rumor);
        Assert.Contains("asks questions", crowd.GmReport![Language.English]);
    }
}
