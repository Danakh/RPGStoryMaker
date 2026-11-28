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

/// <summary>Barbarian, Fighter, Monk and Rogue levels 16 to 20: the class table, the new features, the level-ups from 15 and each capstone.</summary>
public class Martial16To20Tests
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

    private static Fight StartVsPack(CharacterSheet sheet, string monster, int count, params int[] dice) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup(monster, count, CombatRange.Melee)], new ThenTen(dice));

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    /// <summary>The level 1 sheet of each martial class, raised to level 15 (level-up starting point for this test).</summary>
    private static CharacterSheet Level15SheetOf(string classId) => At(classId switch
    {
        "barbarian" => BarbarianTests.Korga(),
        "monk" => MonkTests.Shen(),
        _ => Pregenerated.OfClass(classId)!,
    }, 15);

    /// <summary>Level-up 15 → 20 through the pending choices: every level reached is complete, and the cap is 20.</summary>
    [Theory]
    [InlineData("barbarian")]
    [InlineData("fighter")]
    [InlineData("monk")]
    [InlineData("rogue")]
    public void LevelUp_From15To20_KeepsTheCharacterComplete_AndStopsAtTheCap(string classId)
    {
        var sheet = Level15SheetOf(classId);
        for (int level = 16; level <= 20; level++)
        {
            var (raised, note) = Advancement.Apply(sheet with { Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
            Assert.Equal(level, raised.Level);
            Assert.NotNull(note);
            sheet = At(raised, level);
            Stats(sheet);
        }
        Assert.Equal(20, Advancement.LevelCap(Catalog.Classes[classId]));
        Assert.Equal(20, Advancement.Apply(sheet with { Experience = 1000000 }, Catalog).Sheet.Level);
    }

    // ───────────── Barbarian ─────────────

    private static CharacterSheet Korga(int level) => At(BarbarianTests.Korga(), level);

    [Fact]
    public void Barbarian_RageTable_FollowsTheTable_AtLevels16To20()
    {
        var sixteen = Stats(Korga(16));
        Assert.Equal((5, 4), (sixteen.Rage!.Maximum, sixteen.RageDamage));
        var seventeen = Stats(Korga(17));
        Assert.Equal((6, 4), (seventeen.Rage!.Maximum, seventeen.RageDamage));
        Assert.Equal(2, seventeen.BrutalStrikeDice);
        Assert.NotNull(seventeen.GreaterBrutalStrikeSource);
        var eighteen = Stats(Korga(18));
        Assert.NotNull(eighteen.IndomitableMightSource);
    }

    [Fact]
    public void GreaterBrutalStrike_UsesTwoDifferentEffectsAtOnce()
    {
        var fight = Start(Korga(17), "gnoll-warrior", CombatRange.Melee, 20, 1, /* axe, Savage Attacker */ 1, 1, /* 2d10 */ 7, 7);
        fight.RecklessAttack();
        fight.UseAbility("brutal-strike", new AbilityUse(Option: "forceful"));
        fight.UseAbility("brutal-strike", new AbilityUse(Option: "hamstring"));
        fight.Attack("greataxe", "gnoll-warrior");
        var text = Text(fight);
        Assert.Contains("Coup appuyé", text);
        Assert.Contains("Coup au jarret", text);
    }

    [Fact]
    public void IndomitableMight_UsesTheStrengthScoreInPlaceOfALowerTotal()
    {
        var stats = Stats(Korga(18));
        var setup = stats.BuildTest(D20TestSpec.Save(Ability.Strength, 10));
        var result = D20TestResolver.Resolve(setup, new ThenTen(1)); // natural 1: a very low total
        Assert.Equal(stats.Abilities[Ability.Strength], result.Total);
    }

    [Fact]
    public void Barbarian_Level19EpicBoon_ResolvesToIrresistibleOffense_AndLevel20RaisesStrengthAndConstitution()
    {
        var nineteenSheet = Korga(19);
        var nineteen = Stats(nineteenSheet);
        Assert.Contains("boon-of-irresistible-offense", nineteen.Feats);
        // Chained from the already-resolved level 19 sheet: Primal Champion is not a player choice, so nothing else changes.
        var twenty = Stats(At(nineteenSheet, 20));
        Assert.Equal(Math.Min(25, nineteen.Abilities[Ability.Strength] + 4), twenty.Abilities[Ability.Strength]);
        Assert.Equal(Math.Min(25, nineteen.Abilities[Ability.Constitution] + 4), twenty.Abilities[Ability.Constitution]);
    }

    // ───────────── Fighter ─────────────

    private static CharacterSheet Thorin(int level) => At(Pregenerated.OfClass("fighter")!, level);

    [Fact]
    public void Fighter_Level16To20_Table()
    {
        var seventeen = Stats(Thorin(17));
        Assert.Equal(2, seventeen.ActionSurge!.Maximum);
        Assert.Equal(3, seventeen.Indomitable!.Maximum);
        var eighteen = Stats(Thorin(18));
        Assert.NotNull(eighteen.SurvivorSource);
        var twenty = Stats(Thorin(20));
        Assert.Equal(4, twenty.AttacksPerAction);
    }

    [Fact]
    public void Survivor_DefyDeath_TreatsEighteenOrNineteenAsANaturalTwenty_AndWakesUpWithOneHitPoint()
    {
        var thorin = Thorin(18) with { CurrentHitPoints = 1 };
        // Mirrors FightTests' own death save scenario (goblin-warrior, shortbow, Near), except the Champion's Remarkable
        // Athlete gives Thorin Advantage on Initiative (two low rolls, so the goblin still goes first); the death save then
        // rolls with Advantage too (Defy Death): 18 and 1, keeping 18 — the benefit of a natural 20.
        var fight = Start(thorin, "goblin-warrior", CombatRange.Near, /* Thorin's Initiative, Advantage */ 1, 1, /* goblin's Initiative */ 20,
            /* shortbow */ 15, 3, /* death save, Advantage */ 18, 1);
        Assert.False(fight.Player.Dead);
        Assert.Equal(1, fight.Player.HitPoints);
        Assert.Contains("reprend connaissance", Text(fight));
    }

    [Fact]
    public void HeroicRally_HealsABloodiedCharacter_AtTheStartOfItsTurn()
    {
        var stats = Stats(Thorin(18));
        var thorin = Thorin(18) with { CurrentHitPoints = 1 };
        var fight = Start(thorin, "gnoll-warrior", CombatRange.Far, 20, 1);
        Assert.Equal(1 + 5 + stats.AbilityModifier(Ability.Constitution), fight.Player.HitPoints);
        Assert.Contains("Résilience héroïque", Text(fight));
    }

    [Fact]
    public void Fighter_Level19EpicBoon_ResolvesToCombatProwess_AndLevel20AttacksFourTimes()
    {
        var nineteen = Stats(Thorin(19));
        Assert.Contains("boon-of-combat-prowess", nineteen.Feats);
        Assert.Equal(4, Stats(Thorin(20)).AttacksPerAction);
    }

    // ───────────── Monk ─────────────

    private static CharacterSheet Shen(int level) => At(MonkTests.Shen(), level);

    [Fact]
    public void Monk_Level16To20_Table()
    {
        var sixteen = Stats(Shen(16));
        Assert.Equal("1d10", sixteen.MartialArtsDie);
        Assert.Equal(30 + 25, sixteen.Speed);
        var seventeen = Stats(Shen(17));
        Assert.Equal("1d12", seventeen.MartialArtsDie);
        Assert.NotNull(seventeen.QuiveringPalmSource);
        var eighteen = Stats(Shen(18));
        Assert.NotNull(eighteen.SuperiorDefenseSource);
        Assert.Equal(30 + 30, eighteen.Speed);
    }

    [Fact]
    public void QuiveringPalm_StartsOnAnUnarmedStrikeHit_ThenEndsForMassiveForceDamage()
    {
        var fight = Start(Shen(17), "gnoll-warrior", CombatRange.Melee, 20, 1, /* unarmed hit */ 20, /* martial arts die */ 6);
        fight.UseAbility("quivering-palm");
        fight.Attack("unarmed-strike", "gnoll-warrior");
        Assert.Contains("Paume vibratoire", Text(fight));
        fight.EndTurn();
        fight.UseAbility("end-quivering-palm");
        var text = Text(fight);
        Assert.Contains("les vibrations prennent fin", text);
        Assert.True(fight.Enemies[0].Dead);
    }

    [Fact]
    public void SuperiorDefense_GivesResistanceToAllDamageButForce()
    {
        var fight = Start(Shen(18), "gnoll-warrior", CombatRange.Melee, 20, 1, /* gnoll attack */ 20, /* damage */ 6);
        fight.UseAbility("superior-defense");
        Assert.Contains("Défense supérieure", Text(fight));
        fight.EndTurn();
        Assert.Contains("résistance", Text(fight));
    }

    [Fact]
    public void Monk_Level19EpicBoon_ResolvesToIrresistibleOffense_AndLevel20RaisesDexterityAndWisdom()
    {
        var nineteenSheet = Shen(19);
        var nineteen = Stats(nineteenSheet);
        Assert.Contains("boon-of-irresistible-offense", nineteen.Feats);
        // Chained from the already-resolved level 19 sheet: Body and Mind is not a player choice, so nothing else changes.
        var twenty = Stats(At(nineteenSheet, 20));
        Assert.Equal(Math.Min(25, nineteen.Abilities[Ability.Dexterity] + 4), twenty.Abilities[Ability.Dexterity]);
        Assert.Equal(Math.Min(25, nineteen.Abilities[Ability.Wisdom] + 4), twenty.Abilities[Ability.Wisdom]);
    }

    // ───────────── Rogue ─────────────

    private static CharacterSheet Pip(int level) => At(Pregenerated.OfClass("rogue")!, level);

    [Fact]
    public void Rogue_Level16To20_Table()
    {
        var sixteen = Stats(Pip(16));
        Assert.Equal(8, sixteen.SneakAttack!.Count);
        var seventeen = Stats(Pip(17));
        Assert.Equal(9, seventeen.SneakAttack!.Count);
        Assert.NotNull(seventeen.ThiefsReflexesSource);
        var eighteen = Stats(Pip(18));
        Assert.NotNull(eighteen.ElusiveSource);
        var twenty = Stats(Pip(20));
        Assert.Equal(10, twenty.SneakAttack!.Count);
        Assert.NotNull(twenty.StrokeOfLuck);
    }

    [Fact]
    public void ThiefsReflexes_GivesASecondTurnDuringRound1_RemovedAfterward()
    {
        var fight = Start(Pip(17), "gnoll-warrior", CombatRange.Melee, 20, 1);
        Assert.True(fight.Current.IsPlayer);
        Assert.Equal(1, fight.Round);
        fight.EndTurn();
        Assert.True(fight.Current.IsPlayer); // the extra round 1 turn
        Assert.Equal(1, fight.Round);
        Assert.Contains("Réflexes de voleur", Text(fight));
        fight.EndTurn();
        Assert.True(fight.Current.IsPlayer); // round 2's single normal turn, after the enemy acted
        Assert.Equal(2, fight.Round);
    }

    [Fact]
    public void Elusive_RemovesAdvantageFromPackTactics()
    {
        var fight = StartVsPack(Pip(18), "wolf", 2, /* player init */ 20, /* wolf inits */ 10, 9);
        fight.EndTurn(); // the player's normal round 1 turn
        fight.EndTurn(); // Thief's Reflexes' extra round 1 turn, then both wolves act
        var text = Text(fight);
        Assert.Contains("Loup", text);
        Assert.DoesNotContain("Avantage", text);
    }

    [Fact]
    public void StrokeOfLuck_TurnsAMissedAttackIntoAHit()
    {
        // Pip is a Halfling: a natural 1 rerolls once (Halfling Luck) before Stroke of Luck even applies, so the reroll must
        // miss too (13 against AC 15) for the attack to actually fail and need Stroke of Luck.
        var fight = Start(Pip(20), "gnoll-warrior", CombatRange.Melee, 20, 1, /* natural 1, rerolled */ 1, /* reroll, still a miss */ 2);
        fight.Attack("dagger", "gnoll-warrior");
        Assert.True(Text(fight).Contains("Coup de chance"), Text(fight));
        Assert.True(fight.Enemies[0].HitPoints < fight.Enemies[0].MaxHitPoints);
    }

    [Fact]
    public void StrokeOfLuck_TurnsAFailedSaveIntoASuccess()
    {
        // Constrict (a save action): Strength save DC 12; Halfling Luck rerolls a natural 1 once, so the reroll must fail too.
        var fight = Start(Pip(20), "constrictor-snake", CombatRange.Melee, 20, 1, /* natural 1, rerolled */ 1, /* reroll, still fails */ 2);
        fight.EndTurn(); // the player's normal round 1 turn
        fight.EndTurn(); // Thief's Reflexes' extra round 1 turn, then the snake acts
        Assert.True(Text(fight).Contains("Coup de chance"), Text(fight));
        Assert.False(fight.Player.Conditions.Has(Condition.Grappled));
    }

    [Fact]
    public void Rogue_Level19EpicBoon_ResolvesToTheNightSpirit()
    {
        var nineteen = Stats(Pip(19));
        Assert.Contains("boon-of-the-night-spirit", nineteen.Feats);
    }
}
