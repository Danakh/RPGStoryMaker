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

/// <summary>Barbarian, Fighter, Monk and Rogue levels 11 to 15: the class table, the new features and the level-ups from 10.</summary>
public class Martial11To15Tests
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

    /// <summary>The level 1 sheet of each martial class, raised to level 10 (level-up starting point for this test).</summary>
    private static CharacterSheet Level10SheetOf(string classId) => At(classId switch
    {
        "barbarian" => BarbarianTests.Korga(),
        "monk" => MonkTests.Shen(),
        _ => Pregenerated.OfClass(classId)!,
    }, 10);

    /// <summary>Level-up 10 → 15 through the pending choices: every level reached is complete (the cap, now 20, is checked by <c>Martial16To20Tests</c>).</summary>
    [Theory]
    [InlineData("barbarian")]
    [InlineData("fighter")]
    [InlineData("monk")]
    [InlineData("rogue")]
    public void LevelUp_From10To15_KeepsTheCharacterComplete(string classId)
    {
        var sheet = Level10SheetOf(classId);
        for (int level = 11; level <= 15; level++)
        {
            var (raised, note) = Advancement.Apply(sheet with { Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
            Assert.Equal(level, raised.Level);
            Assert.NotNull(note);
            sheet = At(raised, level);
            Stats(sheet);
        }
        Assert.True(Advancement.LevelCap(Catalog.Classes[classId]) >= 15);
    }

    // ───────────── Barbarian ─────────────

    private static CharacterSheet Korga(int level) => At(BarbarianTests.Korga(), level);

    [Fact]
    public void Barbarian_RageTable_FollowsTheTable_AtLevels11To15()
    {
        var eleven = Stats(Korga(11));
        Assert.Equal((4, 3), (eleven.Rage!.Maximum, eleven.RageDamage));
        Assert.NotNull(eleven.RelentlessRageSource);
        var twelve = Stats(Korga(12));
        Assert.Equal(5, twelve.Rage!.Maximum);
        var fifteen = Stats(Korga(15));
        Assert.Equal((5, 3), (fifteen.Rage!.Maximum, fifteen.RageDamage));
        Assert.NotNull(fifteen.ImprovedBrutalStrikeSource);
        Assert.NotNull(fifteen.PersistentRage);
        Assert.NotNull(fifteen.IntimidatingPresence);
    }

    [Fact]
    public void RelentlessRage_SavesFromDropping_AndSetsHitPointsToTwiceTheLevel()
    {
        var korga = Korga(11) with { CurrentHitPoints = 10 };
        // Rage (Resistance to Bludgeoning), then a hit that drops Korga to 0: 2d8+4 = 20, halved to 10. Constitution save
        // DC 10 succeeds (roll 15), Hit Points set to 2 x 11 = 22.
        var fight = Start(korga, "ogre", CombatRange.Melee, 20, 1, /* ogre attack */ 15, 15, /* damage */ 8, 8, 8, 8, /* save (falls back to 10) */ 10);
        fight.Rage();
        fight.EndTurn();
        Assert.False(fight.Player.Dead);
        Assert.Equal(22, fight.Player.HitPoints);
        Assert.Contains("Rage implacable (DD 10)", Text(fight));
    }

    [Fact]
    public void ImprovedBrutalStrike_OffersStaggeringAndSunderingBlow()
    {
        var fight = Start(Korga(13), "gnoll-warrior", CombatRange.Melee, 20, 1, 15, /* axe, Savage Attacker */ 1, 1, /* d10 */ 7);
        fight.RecklessAttack();
        fight.UseAbility("brutal-strike", new AbilityUse(Option: "staggering"));
        fight.Attack("greataxe", "gnoll-warrior");
        var text = Text(fight);
        Assert.Contains("Coup stupéfiant", text);
    }

    [Fact]
    public void SunderingBlow_IsForTheNextAttackOfSomeoneElse_AndIsSpentByItAlone()
    {
        var fight = Fight.Start(Catalog, Korga(13), [new EnemyGroup("ogre", 1, CombatRange.Melee)], new ThenTen(20, 2, 3, 15),
            companions: [new FightCompanion("pip", Combat.FightTests.Pip(), CompanionTactics.Parse("fighter"))]);
        var (korga, pip, ogre) = (fight.Player, fight.Companions[0], fight.Enemies[0]);
        fight.RecklessAttack();
        fight.UseAbility("brutal-strike", new AbilityUse(Option: "sundering"));
        fight.Attack("greataxe", ogre.Id);
        Assert.Contains("Coup déchirant", Text(fight));

        bool Sundered(Combatant attacker) => fight.BuildAttack(attacker, fight.AttacksOf(attacker).First(o => o.Melee), ogre, 5).Modifiers.Any(m => m.Source.English == "Sundering Blow");
        Assert.False(Sundered(korga));
        // Weighing an attack, or an attack of the Barbarian, leaves it for the others.
        Assert.True(Sundered(pip));
        fight.Attack("greataxe", ogre.Id);
        Assert.True(Sundered(pip));
        fight.EndTurn();
        Assert.Contains(fight.Log, e => e.Text.French.StartsWith("Pip → Ogre", StringComparison.Ordinal) && e.Text.French.Contains("Coup déchirant", StringComparison.Ordinal));
        Assert.False(Sundered(pip));
    }

    [Fact]
    public void IntimidatingPresence_FrightensEnemiesInReach()
    {
        var fight = Start(Korga(14), "gnoll-warrior", CombatRange.Melee, 20, 1, /* Wisdom save */ 1);
        Assert.Null(fight.CanIntimidatingPresence());
        fight.IntimidatingPresence();
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Frightened));
        Assert.NotNull(fight.CanUseAbility("intimidating-presence")); // no use left (would need a Long Rest or a Rage use)
    }

    [Fact]
    public void PersistentRage_RegainsUsesOnInitiative()
    {
        var korga = Korga(15);
        var maximum = Stats(korga).Rage!.Maximum;
        // All Rage uses expended beforehand: Persistent Rage regains them when Initiative is rolled.
        var spent = korga with { ExpendedUses = new Dictionary<string, int>(korga.ExpendedUses) { [CharacterStats.RageId] = maximum } };
        var fight = Start(spent, "gnoll-warrior", CombatRange.Far, 20, 1);
        Assert.Contains("Rage persistante", Text(fight));
        Assert.Equal(maximum, Stats(fight.ResultingSheet).RemainingUses(Stats(fight.ResultingSheet).Rage!));
    }

    // ───────────── Fighter ─────────────

    private static CharacterSheet Thorin(int level) => At(Pregenerated.OfClass("fighter")!, level);

    [Fact]
    public void Fighter_Level11To15_Table_AndChampionFeatures()
    {
        Assert.Equal(3, Stats(Thorin(11)).AttacksPerAction);
        var thirteen = Stats(Thorin(13));
        Assert.Equal(2, thirteen.Indomitable!.Maximum);
        Assert.NotNull(thirteen.StudiedAttacksSource);
        var fifteen = Stats(Thorin(15));
        Assert.Equal(18, fifteen.CriticalMinimum);
    }

    [Fact]
    public void StudiedAttacks_AMissGivesAdvantageOnTheNextAttackAgainstThatTarget()
    {
        var fight = Start(Thorin(13), "gnoll-warrior", CombatRange.Melee, 20, 1, /* miss */ 1, /* second attack, Advantage: two rolls, keep the higher */ 3, 18);
        fight.Attack("greatsword", "gnoll-warrior");
        Assert.Contains("raté", Text(fight));
        fight.Attack("greatsword", "gnoll-warrior");
        Assert.Contains("[Avantage : Attaques avisées]", Text(fight));
    }

    // ───────────── Monk ─────────────

    private static CharacterSheet Shen(int level) => At(MonkTests.Shen(), level);

    [Fact]
    public void Monk_Level11To15_Table_AndWarriorOfTheOpenHandFeatures()
    {
        var eleven = Stats(Shen(11));
        Assert.Equal("1d10", eleven.MartialArtsDie);
        Assert.Equal(30 + 20, eleven.Speed);
        Assert.NotNull(eleven.FleetStepSource);
        var fourteen = Stats(Shen(14));
        Assert.Equal(30 + 25, fourteen.Speed);
        Assert.NotNull(fourteen.DeflectEnergySource);
        Assert.NotNull(fourteen.DisciplinedSurvivorSource);
        Assert.Equal(AbilityScores.All.ToHashSet(), fourteen.SavingThrowProficiencies);
        Assert.NotNull(Stats(Shen(15)).PerfectFocusSource);
    }

    [Fact]
    public void FleetStep_GivesAMoveAfterABonusActionOtherThanStepOfTheWind()
    {
        var fight = Start(Shen(11), "gnoll-warrior", CombatRange.Melee, 20, 1, 2);
        int speed = fight.Speed(fight.Player);
        int before = fight.Player.MovementLeft;
        fight.FlurryOfBlows("gnoll-warrior");
        Assert.Equal(before + speed, fight.Player.MovementLeft);
        Assert.Contains("Foulée preste", Text(fight));
    }

    [Fact]
    public void DeflectEnergy_ReducesDamageOfAnyType_NotOnlyPhysical()
    {
        // Specter's Life Drain (Necrotic, not one of Deflect Attacks' usual types): 20 + 4 hits, 2d6 damage, deflected by 1d10 + Dex + level.
        var fight = Start(Shen(13), "specter", CombatRange.Melee, 20, 1, /* attack */ 20, /* damage */ 4, 4, /* deflect d10 */ 5);
        fight.EndTurn();
        Assert.Contains("Déviation d’assaut", Text(fight));
    }

    [Fact]
    public void DisciplinedSurvivor_RerollsAFailedSave_WithAFocusPoint()
    {
        var fight = Start(Shen(14), "constrictor-snake", CombatRange.Melee, 1, 1, 15, /* bite */ 1, /* save */ 1, /* reroll */ 20);
        fight.Dodge();
        fight.EndTurn();
        Assert.Contains("Survivant discipliné", Text(fight));
    }

    [Fact]
    public void PerfectFocus_RegainsFocusPointsOnInitiative_WhenUncannyMetabolismIsAlreadyUsed()
    {
        var shen = Shen(15);
        int maxFocus = Stats(shen).Focus!.Maximum;
        var withSpent = shen with
        {
            ExpendedUses = new Dictionary<string, int>(shen.ExpendedUses)
            {
                [CharacterStats.UncannyMetabolismId] = 1,
                [CharacterStats.FocusId] = maxFocus - 2,
            },
        };
        var fight = Start(withSpent, "gnoll-warrior", CombatRange.Far, 20, 1);
        Assert.Contains("Credo parachevé", Text(fight));
        Assert.Equal(4, Stats(fight.ResultingSheet).RemainingUses(Stats(fight.ResultingSheet).Focus!));
    }

    // ───────────── Rogue ─────────────

    private static CharacterSheet Pip(int level) => At(Pregenerated.OfClass("rogue")!, level);

    [Fact]
    public void Rogue_Level11To15_Table_AndThiefFeatures()
    {
        var eleven = Stats(Pip(11));
        Assert.Equal(6, eleven.SneakAttack!.Count);
        Assert.NotNull(eleven.ImprovedCunningStrikeSource);
        var fourteen = Stats(Pip(14));
        Assert.NotNull(fourteen.DeviousStrikesSource);
        var fifteen = Stats(Pip(15));
        Assert.Equal(8, fifteen.SneakAttack!.Count);
        Assert.Contains(Ability.Wisdom, fifteen.SavingThrowProficiencies);
        Assert.Contains(Ability.Charisma, fifteen.SavingThrowProficiencies);
    }

    [Fact]
    public void ImprovedCunningStrike_AppliesTwoEffects_EachCostingItsOwnDie()
    {
        // Pip at 14 (Devious Strikes too): Trip (1d6) and Daze (2d6) together, Steady Aim for Advantage.
        var fight = Start(Pip(14), "gnoll-warrior", CombatRange.Melee, 20, 1,
            /* attack with Advantage */ 15, 15, /* dagger */ 1, /* Sneak Attack (7 - 1 trip - 2 daze) 4d6 */ 1, 1, 1, 1, /* trip save */ 2, /* daze save */ 1);
        fight.SteadyAim();
        FightCommands.Execute(fight, "frappe croc-en-jambe");
        FightCommands.Execute(fight, "frappe hebeter");
        fight.Attack("dagger", "gnoll-warrior");
        var text = Text(fight);
        Assert.Contains("Attaque sournoise 4d6", text);
        Assert.Contains("Croc-en-jambe", text);
        Assert.Contains("Hébéter", text);
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Prone));
        Assert.True(fight.Enemies[0].DazedPending);
    }

    [Fact]
    public void DeviousStrikes_Daze_MakesTheTargetDoOnlyOneThingOnItsNextTurn()
    {
        var fight = Start(Pip(14), "gnoll-warrior", CombatRange.Melee, 20, 1,
            /* attack with Advantage */ 15, 15, /* dagger */ 1, /* Sneak Attack (7 - 2 daze) 5d6 */ 1, 1, 1, 1, 1, /* daze save */ 2);
        fight.SteadyAim();
        FightCommands.Execute(fight, "frappe hebeter");
        fight.Attack("dagger", "gnoll-warrior");
        Assert.Contains("Hébéter", Text(fight));
        Assert.True(fight.Enemies[0].DazedPending);
    }

    [Fact]
    public void DeviousStrikes_Obscure_BlindsTheTargetUntilTheEndOfItsNextTurn()
    {
        var fight = Start(Pip(14), "gnoll-warrior", CombatRange.Melee, 20, 1,
            /* attack with Advantage */ 15, 15, /* dagger */ 1, /* Sneak Attack (7 - 3 obscure) 4d6 */ 1, 1, 1, 1, /* obscure save */ 2);
        fight.SteadyAim();
        FightCommands.Execute(fight, "frappe aveugler");
        fight.Attack("dagger", "gnoll-warrior");
        Assert.Contains("Aveugler", Text(fight));
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Blinded));
    }

    [Fact]
    public void DeviousStrikes_KnockOut_MakesTheTargetUnconscious_UntilDamaged()
    {
        var fight = Start(Pip(14), "gnoll-warrior", CombatRange.Melee, 20, 1,
            /* attack with Advantage */ 15, 15, /* dagger */ 1, /* Sneak Attack (7 - 6 knockout) 1d6 */ 1, /* knockout save */ 2);
        fight.SteadyAim();
        FightCommands.Execute(fight, "frappe assommer");
        fight.Attack("dagger", "gnoll-warrior");
        Assert.Contains("Assommer", Text(fight));
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Unconscious));
    }
}
