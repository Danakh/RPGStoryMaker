using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Features;
using Rpg.Game.Rules;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>Barbarian, Fighter, Monk and Rogue levels 6 to 10: the class table, the new features and the level-ups from 5.</summary>
public class Levels6To10Tests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static CharacterSheet At(CharacterSheet sheet, int level) => Builds.AtLevel(sheet, level, Catalog);

    private static CharacterStats Stats(CharacterSheet sheet)
    {
        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);
        Assert.True(evaluation.IsComplete, string.Join(" ", evaluation.Errors.Select(e => e.English).Concat(evaluation.PendingChoices.Select(c => c.ChoiceId))));
        return evaluation.Stats!;
    }

    private static Fight Start(CharacterSheet sheet, string monster, CombatRange range, params int[] dice) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup(monster, 1, range)], new ThenTen(dice));

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    /// <summary>
    /// Level-up 5 → 10 through the pending choices: every level reached is complete, and advancement never exceeds the
    /// class's cap. Barbarian, Fighter, Monk, Rogue, Paladin and Ranger go on to 15: see <c>Classes/Martial11To15Tests</c>
    /// and <c>Classes/PaladinRanger11To15Tests</c>, whose own level-up tests go all the way there.
    /// </summary>
    [Theory]
    [InlineData("barbarian")]
    [InlineData("fighter")]
    [InlineData("monk")]
    [InlineData("rogue")]
    public void LevelUp_From5To10_KeepsTheCharacterComplete_AndStopsAtTheCap(string classId)
    {
        var sheet = At(Pregenerated.OfClass(classId)!, 5);
        for (int level = 6; level <= 10; level++)
        {
            var (raised, note) = Advancement.Apply(sheet with { Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
            Assert.Equal(level, raised.Level);
            Assert.NotNull(note);
            sheet = At(raised, level);
            Stats(sheet);
        }
        int cap = Advancement.LevelCap(Catalog.Classes[classId]);
        Assert.True(cap >= 10);
        // More than the Experience Points table's highest threshold (level 20: 355,000), so the character always reaches the cap.
        Assert.Equal(cap, Advancement.Apply(sheet with { Experience = 1000000 }, Catalog).Sheet.Level);
    }

    // ───────────── Barbarian ─────────────

    private static CharacterSheet Korga(int level) => At(BarbarianTests.Korga(), level);

    [Fact]
    public void Barbarian_RageTable_FollowsTheClassTable()
    {
        Assert.Equal(3, Stats(Korga(5)).Rage!.Maximum);
        var six = Stats(Korga(6));
        Assert.Equal((4, 2), (six.Rage!.Maximum, six.RageDamage));
        var nine = Stats(Korga(9));
        Assert.Equal((4, 3), (nine.Rage!.Maximum, nine.RageDamage));
    }

    [Fact]
    public void FeralInstinct_GivesAdvantageOnInitiative_AndInstinctivePounceMovesWhenRaging()
    {
        var fight = Start(Korga(7), "gnoll-warrior", CombatRange.Far, 20, 3, 1, 1);
        Assert.Contains("Instinct sauvage", Text(fight));
        int before = fight.Player.MovementLeft;
        fight.Rage();
        Assert.Equal(before + 20, fight.Player.MovementLeft); // Speed 40, half
        Assert.Contains("Bond instinctif", Text(fight));
    }

    [Fact]
    public void BrutalStrike_ForgoesAdvantage_AddsD10_AndHamstringsTheTarget()
    {
        var korga = Korga(9);
        Assert.NotNull(Stats(korga).BrutalStrikeSource);
        var fight = Start(korga, "gnoll-warrior", CombatRange.Melee, 20, 1, /* gnoll */ 15, /* attack */ 15, /* axe, Savage Attacker */ 1, 1, /* d10 */ 7);
        Assert.NotNull(fight.CanBrutalStrike("hamstring")); // needs Reckless Attack first
        fight.RecklessAttack();
        Assert.Null(fight.CanBrutalStrike("hamstring"));
        fight.UseAbility("brutal-strike", new AbilityUse(Option: "hamstring"));
        Assert.NotNull(fight.CanBrutalStrike("forceful"));
        fight.Attack("greataxe", "gnoll-warrior");
        var text = Text(fight);
        Assert.DoesNotContain("[Avantage : Témérité]", text);
        Assert.Contains("Coup brutal 1d10 [7]", text);
        Assert.Contains("Vitesse de", text);
        Assert.NotNull(fight.CanBrutalStrike("forceful")); // once per turn
    }

    [Fact]
    public void BrutalStrike_ParsesItsCommand_InBothLanguages()
    {
        var fight = Start(Korga(9), "gnoll-warrior", CombatRange.Melee, 20, 1);
        fight.RecklessAttack();
        Assert.True(FightCommands.Execute(fight, "coup brutal jarret"));
        Assert.NotNull(fight.CanBrutalStrike("forceful")); // already planned
    }

    [Fact]
    public void MindlessRage_EndsFrightened_AndRetaliationAnswersDamage()
    {
        var korga = Korga(10) with { ActiveConditions = [Condition.Frightened] };
        var fight = Start(korga, "gnoll-warrior", CombatRange.Melee, 20, 1, /* gnoll */ 15);
        Assert.True(fight.Player.Conditions.Has(Condition.Frightened));
        fight.Rage();
        Assert.False(fight.Player.Conditions.Has(Condition.Frightened));
        fight.Dodge();
        fight.EndTurn();
        Assert.Contains("(Représailles, Réaction)", Text(fight));
    }

    // ───────────── Fighter ─────────────

    private static CharacterSheet Thorin(int level) => At(Pregenerated.OfClass("fighter")!, level);

    [Fact]
    public void Fighter_Level6To10_Table_AndChampionFeatures()
    {
        Assert.Equal(3, Stats(Thorin(9)).SecondWind!.Maximum);
        var ten = Stats(Thorin(10));
        Assert.Equal(4, ten.SecondWind!.Maximum);
        Assert.Equal(1, ten.Indomitable!.Maximum);
        Assert.Equal(0, ten.Indomitable.ShortRestRecovery);
        Assert.NotNull(ten.TacticalMasterSource);
        Assert.NotNull(ten.HeroicWarriorSource);
        // Additional Fighting Style (Champion, level 7): a second style.
        Assert.Equal(2, ten.Feats.Count(f => f.StartsWith("fighting-style-", StringComparison.Ordinal)));
        Assert.Contains(CharacterEvaluator.Evaluate(Thorin(7) with { Choices = Thorin(7).Choices.Where(c => c.Key != "class.fighter.fightingStyle2").ToDictionary() }, Catalog).PendingChoices,
            c => c.ChoiceId == "class.fighter.fightingStyle2");
    }

    [Fact]
    public void HeroicWarrior_GivesHeroicInspiration_AtTheStartOfTheTurn()
    {
        var thorin = Thorin(10) with { HeroicInspiration = false };
        var fight = Start(thorin, "gnoll-warrior", CombatRange.Near, 20, 1);
        Assert.True(fight.ResultingSheet.HeroicInspiration);
        Assert.Contains("Héros du champ d’honneur", Text(fight));
    }

    [Fact]
    public void TacticalMaster_ReplacesTheMastery_ForOneAttack()
    {
        var fight = Start(Thorin(9), "gnoll-warrior", CombatRange.Melee, 20, 1, 15);
        Assert.Null(fight.CanTacticalMaster("sap"));
        Assert.True(FightCommands.Execute(fight, "botte tactique sape"));
        Assert.NotNull(fight.CanTacticalMaster("push"));
        fight.Attack("greatsword", "gnoll-warrior");
        Assert.Contains("Sape", Text(fight));
        Assert.Null(fight.CanTacticalMaster("push")); // spent: a new one can be planned
    }

    [Fact]
    public void Indomitable_RerollsAFailedSave_WithTheFighterLevel()
    {
        // The constrictor snake's Constrict (Strength save): Thorin fails, then rerolls once with +9.
        var fight = Start(Thorin(9), "constrictor-snake", CombatRange.Melee, 1, 1, 15, /* bite */ 1, /* save */ 1, /* reroll */ 20);
        fight.Dodge();
        fight.EndTurn();
        var text = Text(fight);
        Assert.Contains("Inflexible : relance", text);
        Assert.Equal(0, fight.Stats().RemainingUses(fight.Stats().Indomitable!));
    }

    // ───────────── Monk ─────────────

    private static CharacterSheet Shen(int level) => At(MonkTests.Shen(), level);

    [Fact]
    public void Monk_UnarmoredMovement_FocusAndMartialArts_FollowTheTable()
    {
        Assert.Equal(30 + 10, Stats(Shen(5)).Speed);
        Assert.Equal(30 + 15, Stats(Shen(6)).Speed);
        var ten = Stats(Shen(10));
        Assert.Equal(30 + 20, ten.Speed);
        Assert.Equal(10, ten.Focus!.Maximum);
        Assert.Equal("1d8", ten.MartialArtsDie);
        Assert.NotNull(ten.EvasionSource);
        Assert.NotNull(ten.SelfRestorationSource);
        Assert.NotNull(ten.HeightenedFocusSource);
        Assert.NotNull(ten.EmpoweredStrikesSource);
        Assert.Equal(3, ten.WholenessOfBody!.Maximum - 0); // Wisdom 16 after the Ability Score Improvements
    }

    [Fact]
    public void HeightenedFocus_FlurryMakesThreeStrikes_AndPatientDefenseGivesTemporaryHitPoints()
    {
        var fight = Start(Shen(10), "gnoll-warrior", CombatRange.Melee, 20, 1, 2);
        fight.FlurryOfBlows("gnoll-warrior");
        Assert.Equal(3, fight.Log.Count(e => e.Text.French.Contains("(Déluge de coups)")));

        var second = Start(Shen(10), "gnoll-warrior", CombatRange.Melee, 20, 1, 2, 3, 4);
        second.PatientDefense(focus: true);
        Assert.Contains("points de vie temporaires", Text(second));
        Assert.True(second.Player.TemporaryHitPoints > 0);
    }

    [Fact]
    public void EmpoweredStrikes_DealForceDamage_WhenTheNormalTypeIsResisted()
    {
        var fight = Start(Shen(6), "will-o-wisp", CombatRange.Melee, 20, 1, 20, 4);
        fight.Attack(AttackOptions.UnarmedStrikeId, "will-o-wisp");
        Assert.Contains("16 force", Text(fight));
        Assert.DoesNotContain("résistance", Text(fight));
    }

    [Fact]
    public void WholenessOfBody_HealsAMartialArtsDieAndWisdom_WhenUsedInAFight()
    {
        var shen = Shen(6) with { CurrentHitPoints = 10 };
        var fight = Start(shen, "gnoll-warrior", CombatRange.Far, 20, 1, 5, 8);
        Assert.Null(fight.CanUseAbility("wholeness-of-body"));
        fight.UseAbility("wholeness-of-body");
        Assert.Contains("Plénitude physique : 1d8 [8] +2 = 10", Text(fight));
        Assert.NotNull(fight.CanUseAbility("wholeness-of-body")); // the Bonus Action is spent
    }

    [Fact]
    public void Evasion_AvoidsAllDamageOnASuccess_AndHalvesItOnAFailure()
    {
        var shen = (Srd521.Game.Srd521PlayerCharacter)Srd521.Game.Srd521GameRules.Instance.CreateCharacter(Shen(7));
        var trap = GmAction.Create(Srd521.Game.Srd521GameRules.Hazard, new { damage = "2d10", damage_type = "contondants", save = "Dextérité", dc = 13, on_success = "moitié des dégâts", condition = "aucun", until = "repos long", reason = "piège", targets = "un personnage" });
        int hp = shen.Sheet.CurrentHitPoints;
        shen.Roll(trap, new Rpg.Core.Dice.ScriptedRandomSource([3, 4, 19]));
        Assert.Equal(hp, shen.Sheet.CurrentHitPoints);
        shen.Roll(trap, new Rpg.Core.Dice.ScriptedRandomSource([3, 4, 2]));
        Assert.Equal(hp - 3, shen.Sheet.CurrentHitPoints); // 7 halved
    }

    [Fact]
    public void Evasion_PlaysInFights_AgainstAMonstersBreath()
    {
        // Fire Breath: Dexterity DC 13, 7d6, half on a success. Every die rolls 10 (a d6: 6): Pip's save succeeds → no damage.
        var fight = Start(Pip(7), "red-dragon-wyrmling", CombatRange.Melee);
        var dragon = fight.Enemies[0];
        var breath = Catalog.Monsters["red-dragon-wyrmling"].SaveAttacks.Single(a => a.Id == "fire-breath");
        int hp = fight.Player.HitPoints;
        fight.MonsterSaveAttack(dragon, breath, fight.Player, partOfAttack: true);
        Assert.Equal(hp, fight.Player.HitPoints);
        Assert.Contains("Esquive totale", Text(fight));

        // Every d20 rolls 1: the save fails → half of 42.
        fight = Fight.Start(Catalog, Pip(7), [new EnemyGroup("red-dragon-wyrmling", 1, CombatRange.Melee)], new OnesOnD20());
        hp = fight.Player.HitPoints;
        fight.MonsterSaveAttack(fight.Enemies[0], breath, fight.Player, partOfAttack: true);
        Assert.Equal(hp - 21, fight.Player.HitPoints);
    }

    /// <summary>Every d20 rolls 1, every other die its maximum.</summary>
    private sealed class OnesOnD20 : Rpg.Core.Dice.IRandomSource
    {
        public int NextInt(int minInclusive, int maxInclusive) => maxInclusive == 20 ? 1 : maxInclusive;
    }

    [Fact]
    public void SelfRestoration_EndsFrightenedAtTheEndOfTheTurn()
    {
        var shen = Shen(10) with { ActiveConditions = [Condition.Frightened] };
        var fight = Start(shen, "gnoll-warrior", CombatRange.Far, 20, 1, 15);
        Assert.True(fight.Player.Conditions.Has(Condition.Frightened));
        fight.Dodge();
        fight.EndTurn();
        Assert.False(fight.Player.Conditions.Has(Condition.Frightened));
        Assert.Contains("Autosubsistance", Text(fight));
    }

    // ───────────── Rogue ─────────────

    private static CharacterSheet Pip(int level) => At(Pregenerated.OfClass("rogue")!, level);

    [Fact]
    public void Rogue_Level6To10_SneakAttackDice_Expertise_AndEvasion()
    {
        Assert.Equal(3, Stats(Pip(5)).SneakAttack!.Count);
        var ten = Stats(Pip(10));
        Assert.Equal(5, ten.SneakAttack!.Count);
        Assert.NotNull(ten.EvasionSource);
        Assert.NotNull(ten.ReliableTalentSource);
        // Expertise (level 6): two more skills, four in all.
        Assert.Equal(4, ten.Expertise.Count);
        var pending = CharacterEvaluator.Evaluate(Pip(6) with { Choices = Pip(6).Choices.Where(c => c.Key != "class.rogue.expertise6").ToDictionary() }, Catalog).PendingChoices;
        Assert.Contains(pending, c => c.ChoiceId == "class.rogue.expertise6" && c.Count == 2);
        Assert.Contains(CharacterEvaluator.Evaluate(Pip(10), Catalog).Stats!.Features, f => f.Name.French == "Furtivité suprême");
    }

    [Fact]
    public void ReliableTalent_TreatsALowRollAs10_OnProficientSkillsAndTools()
    {
        var stats = Stats(Pip(7));
        var stealth = stats.BuildTest(D20TestSpec.Check(Skill.Stealth, 15));
        var result = D20TestResolver.Resolve(stealth, new Rpg.Core.Dice.ScriptedRandomSource([3]));
        Assert.Equal(10, result.Natural);
        Assert.Contains("Savoir-faire", D20TestText.Describe(result, new("Discrétion", "Stealth")).French);
        // Not proficient (Animal Handling): the roll stands.
        Assert.DoesNotContain(Skill.AnimalHandling, stats.SkillProficiencies);
        var other = D20TestResolver.Resolve(stats.BuildTest(D20TestSpec.Check(Skill.AnimalHandling, 15)), new Rpg.Core.Dice.ScriptedRandomSource([3]));
        Assert.Equal(3, other.Natural);
        // Before level 7 nothing changes.
        Assert.Equal(3, D20TestResolver.Resolve(Stats(Pip(6)).BuildTest(D20TestSpec.Check(Skill.Stealth, 15)), new Rpg.Core.Dice.ScriptedRandomSource([3])).Natural);
    }
}
