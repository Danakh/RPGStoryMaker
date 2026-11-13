using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Combat;

namespace Rpg.Systems.Srd521.Tests.Characters;

/// <summary>
/// The nine species of the SRD: Dragonborn, Gnome, Goliath, Orc and Tiefling (milestone 4) with their traits, and the spells
/// of the Elven Lineages and Fiendish Legacies at levels 3 and 5. Thorin (Fighter, CON 15) changes species for each test.
/// </summary>
public class SpeciesTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static CharacterSheet Thorin(string species, params (string Id, string Value)[] choices)
    {
        var sheet = FightTests.Thorin() with { SpeciesId = species };
        foreach (var (id, value) in choices)
            sheet = sheet.WithChoice(id, [value]);
        return CharacterCreation.WithFullHitPoints(sheet, Catalog);
    }

    private static CharacterStats Stats(CharacterSheet sheet)
    {
        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);
        Assert.Empty(evaluation.Errors);
        return evaluation.Stats!;
    }

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    [Fact]
    public void TheCatalog_HoldsTheNineSpecies() =>
        Assert.Equal(["dragonborn", "dwarf", "elf", "gnome", "goliath", "halfling", "human", "orc", "tiefling"], Catalog.Species.Keys.Order());

    [Fact]
    public void ANewSpecies_AsksItsChoices_ThenIsComplete()
    {
        var pending = CharacterEvaluator.Evaluate(Thorin("tiefling"), Catalog).PendingChoices.Select(c => c.ChoiceId).ToList();
        Assert.Contains(CharacterEvaluator.SizeChoiceId, pending);
        Assert.Contains("species.tiefling.legacy", pending);
        Assert.Contains("species.tiefling.spellcastingAbility", pending);

        var tiefling = Thorin("tiefling", ("species.tiefling.legacy", "infernal"), ("species.tiefling.spellcastingAbility", "Charisma")) with { Size = Size.Medium };
        var evaluation = CharacterEvaluator.Evaluate(tiefling, Catalog);
        Assert.True(evaluation.IsComplete, string.Join("; ", evaluation.Errors.Select(e => e.English).Concat(evaluation.PendingChoices.Select(p => p.ChoiceId))));
        var stats = evaluation.Stats!;
        Assert.Contains(DamageType.Fire, stats.Resistances);
        Assert.Contains(stats.Spells, s => s.Spell.Id == "fire-bolt" && s.Ability == Ability.Charisma);
        Assert.Contains(stats.Spells, s => s.Spell.Id == "thaumaturgy" && s.Ability == Ability.Charisma);
        Assert.DoesNotContain(stats.Spells, s => s.Spell.Id == "hellish-rebuke");
    }

    [Fact]
    public void FiendishLegacy_AndElvenLineage_GiveTheirSpells_AtLevels3And5_CastOnceWithoutASlot()
    {
        var infernal = Stats(Thorin("tiefling", ("species.tiefling.legacy", "infernal"), ("species.tiefling.spellcastingAbility", "Charisma")) with { Level = 5 });
        Assert.Contains(infernal.Spells, s => s.Spell.Id == "hellish-rebuke" && s.FreeCastId is not null);
        Assert.Contains(infernal.Spells, s => s.Spell.Id == "darkness" && s.FreeCastId is not null);
        Assert.Contains(infernal.FreeCasts, u => u.Id == CharacterStats.FreeCastIdOf("darkness") && u.Maximum == 1);

        var drow = Stats(MagicTests.Elora().WithChoice("species.elf.lineage", ["drow"]) with { Level = 3 });
        Assert.Contains(drow.Spells, s => s.Spell.Id == "faerie-fire" && s.FreeCastId is not null);
        Assert.DoesNotContain(drow.Spells, s => s.Spell.Id == "darkness");
        Assert.Equal(120, drow.Darkvision);
    }

    [Fact]
    public void ForestGnome_CastsSpeakWithAnimals_AsManyTimesAsItsProficiencyBonus_AndHasGnomishCunning()
    {
        var gnome = Stats(Thorin("gnome", ("species.gnome.lineage", "forest-gnome"), ("species.gnome.spellcastingAbility", "Wisdom")));
        Assert.Equal(Size.Small, gnome.Size);
        Assert.Contains(gnome.FreeCasts, u => u.Id == CharacterStats.FreeCastIdOf("speak-with-animals") && u.Maximum == 2);
        Assert.Contains(gnome.Spells, s => s.Spell.Id == "minor-illusion" && s.Ability == Ability.Wisdom);

        var save = gnome.BuildTest(D20TestSpec.Save(Ability.Wisdom));
        Assert.Contains(save.AdvantageSources, a => a.Source.English == "Gnomish Cunning" && a.Mode == RollMode.Advantage);
        Assert.DoesNotContain(gnome.BuildTest(D20TestSpec.Save(Ability.Strength)).AdvantageSources, a => a.Source.English == "Gnomish Cunning");
    }

    [Fact]
    public void Goliath_FiresBurn_AddsFireDamage_OncePerTurn()
    {
        var goliath = Thorin("goliath", ("species.goliath.ancestry", "fire"));
        Assert.Equal(35, Stats(goliath).Speed);
        // Greatsword 2d6 [1, 1] (Savage Attacker 2d6 [1, 1]) + 3 = 5, Fire's Burn 1d10 [7]: the zombie (15 HP) keeps 3.
        var fight = Fight.Start(Catalog, goliath, [new EnemyGroup("zombie", 1, CombatRange.Melee)], new ScriptedRandomSource([20, 1, 15, 1, 1, 1, 1, 7]));
        fight.Attack("greatsword", "zombie");

        Assert.Equal(3, fight.Enemies[0].HitPoints);
        Assert.True(Text(fight).Contains("Thorin — Brûlure ignée."), Text(fight));
        Assert.Equal(1, fight.ResultingSheet.ExpendedUses[CharacterStats.GiantAncestryId]);
    }

    [Fact]
    public void Dragonborn_BreathWeapon_ReplacesAnAttack_AndHitsEveryEnemyInTheCone()
    {
        var dragonborn = Thorin("dragonborn", ("species.dragonborn.ancestry", "red"));
        var stats = Stats(dragonborn);
        Assert.Contains(DamageType.Fire, stats.Resistances);
        Assert.Equal(2, stats.BreathWeapon!.Maximum);

        // DC 8 + 2 + 2 = 12; 1d10 [6]: the first goblin fails (6), the second succeeds (3).
        var fight = Fight.Start(Catalog, dragonborn, [new EnemyGroup("goblin-warrior", 2, CombatRange.Melee)], new ScriptedRandomSource([20, 1, 1, 6, 5, 18]));
        Assert.True(FightCommands.Execute(fight, "exhaler cône"));

        Assert.Equal(10 - 6, fight.Enemies[0].HitPoints);
        Assert.Equal(10 - 3, fight.Enemies[1].HitPoints);
        Assert.True(Text(fight).Contains("Souffle (feu) en un Cône de 4,50 m, JS de Dextérité DD 12"), Text(fight));
        Assert.Equal(0, fight.Current.AttacksLeft); // Thorin's one attack is spent
        Assert.NotNull(fight.CanBreathWeapon("cone"));
    }

    [Fact]
    public void Orc_RelentlessEndurance_LeavesOneHitPoint_OncePerLongRest()
    {
        var orc = Thorin("orc") with { CurrentHitPoints = 2 };
        Assert.Equal(120, Stats(orc).Darkvision);
        // The goblin acts first and hits: 1d6 + 2 → Thorin drops to 0, and stays at 1.
        var fight = Fight.Start(Catalog, orc, [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)], new ScriptedRandomSource([1, 20, 19, 4, 1, 1, 1, 1]));

        Assert.Equal(1, fight.Player.HitPoints);
        Assert.True(Text(fight).Contains("Acharnement : reste à 1 point de vie"), Text(fight));
        Assert.Equal(1, fight.ResultingSheet.ExpendedUses[CharacterStats.RelentlessEnduranceId]);
    }

    [Fact]
    public void Orc_AdrenalineRush_DashesAsABonusAction_WithTemporaryHitPoints()
    {
        var fight = Fight.Start(Catalog, Thorin("orc"), [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], new ScriptedRandomSource([20, 1]));
        int movement = fight.Current.MovementLeft;
        Assert.True(FightCommands.Execute(fight, "adrenaline"));

        Assert.Equal(movement + 30, fight.Current.MovementLeft);
        Assert.Equal(2, fight.Current.TemporaryHitPoints);
        Assert.True(fight.Current.BonusActionUsed);
    }

    [Fact]
    public void Goliath_LargeForm_AtLevel5_MakesItLarge_WithAdvantageOnStrengthChecks()
    {
        var level1 = Stats(Thorin("goliath", ("species.goliath.ancestry", "stone")));
        Assert.Null(level1.LargeForm);
        Assert.Equal(level1.Abilities.Strength * 30, level1.CarryingCapacity); // Powerful Build

        var goliath = Builds.AtLevel(Thorin("goliath", ("species.goliath.ancestry", "stone")), 5, Catalog);
        var character = (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(goliath);
        var result = character.Apply(GmAction.Create(Srd521GameRules.UseAbility, new { ability = "Forme de géant", target = "", amount = 0 }));
        Assert.True(result is GmActionApplied, (result as GmActionRejected)?.Reason.French);

        var stats = Stats(character.Sheet);
        Assert.True(stats.InLargeForm);
        Assert.Equal(Size.Large, stats.Size);
        Assert.Equal(45, stats.Speed);
        Assert.Contains(stats.BuildTest(D20TestSpec.Check(Skill.Athletics)).AdvantageSources, a => a.Source.English == "Large Form");
        Assert.IsType<GmActionRejected>(character.Apply(GmAction.Create(Srd521GameRules.UseAbility, new { ability = "Forme de géant", target = "", amount = 0 })));
    }

    [Fact]
    public void Goliath_StonesEndurance_ReducesHeavyDamage_WithItsReaction()
    {
        var goliath = Thorin("goliath", ("species.goliath.ancestry", "stone"));
        // Bugbear's Light Hammer? A goblin hit of 1d6 + 2 [6] = 8, a quarter of Thorin's 13 HP or more: 1d12 [3] + 2 → −5.
        var fight = Fight.Start(Catalog, goliath, [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)], new ScriptedRandomSource([1, 20, 19, 6, 3, 1, 1, 1]));

        Assert.True(Text(fight).Contains("Endurance de la pierre (Réaction) : 1d12 [3] +2 → −5 dégâts"), Text(fight));
        Assert.Equal(fight.Player.MaxHitPoints - 3, fight.Player.HitPoints);
    }
}
