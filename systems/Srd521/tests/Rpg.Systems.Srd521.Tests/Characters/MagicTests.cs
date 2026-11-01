using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Characters;

/// <summary>Spellcasting of the characters: spells known, slots, rests.</summary>
public class MagicTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    /// <summary>High Elf Sage Wizard, INT 17: Prestidigitation (lineage), Light + Mage Hand and Shield (Magic Initiate), 3 cantrips, 4 prepared spells.</summary>
    internal static CharacterSheet Elora()
    {
        var sheet = new CharacterSheet
        {
            Id = "elora",
            Name = "Elora",
            SpeciesId = "elf",
            BackgroundId = "sage",
            ClassId = "wizard",
            BaseAbilityScores = new AbilityScores(Strength: 8, Dexterity: 14, Constitution: 13, Intelligence: 15, Wisdom: 12, Charisma: 10),
            AbilityIncreases = new Dictionary<Ability, int> { [Ability.Intelligence] = 2, [Ability.Constitution] = 1 },
            Choices = new Dictionary<string, IReadOnlyList<string>>
            {
                ["creation.languages"] = ["elvish", "draconic"],
                ["species.elf.lineage"] = ["high-elf"],
                ["species.elf.spellcastingAbility"] = ["Intelligence"],
                ["species.elf.keenSenses"] = ["Perception"],
                ["class.wizard.skills"] = ["Investigation", "Medicine"],
                ["feat.magicInitiateWizard.ability"] = ["Intelligence"],
                ["feat.magicInitiateWizard.cantrips"] = ["light", "mage-hand"],
                ["feat.magicInitiateWizard.spell"] = ["shield"],
                ["class.wizard.cantrips"] = ["fire-bolt", "ray-of-frost", "shocking-grasp"],
                ["class.wizard.spellbook"] = ["magic-missile", "sleep", "mage-armor", "detect-magic", "thunderwave", "burning-hands"],
                ["class.wizard.prepared"] = ["magic-missile", "sleep", "mage-armor", "burning-hands"],
            },
        };
        return CharacterCreation.WithFullHitPoints(CharacterCreation.ApplyStartingEquipment(sheet, Catalog, "A", "A"), Catalog);
    }

    private static CharacterStats Stats(CharacterSheet sheet)
    {
        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);
        Assert.True(evaluation.IsComplete, string.Join("\n", evaluation.Errors.Select(e => e.English)) + string.Join("\n", evaluation.PendingChoices.Select(p => p.ChoiceId)));
        return evaluation.Stats!;
    }

    [Fact]
    public void AWizard_KnowsCantripsAndPreparedSpells_WithTwoSlots()
    {
        var stats = Stats(Elora());

        Assert.Equal(["fire-bolt", "light", "mage-hand", "prestidigitation", "ray-of-frost", "shocking-grasp"],
            stats.Spells.Where(s => s.Spell.IsCantrip).Select(s => s.Spell.Id).Order());
        Assert.Equal(["burning-hands", "mage-armor", "magic-missile", "shield", "sleep"],
            stats.Spells.Where(s => !s.Spell.IsCantrip).Select(s => s.Spell.Id).Order());
        Assert.Equal((13, 5), (stats.SpellSaveDc(Ability.Intelligence), stats.SpellAttackBonus(Ability.Intelligence)));
        Assert.Equal(2, stats.RemainingSlots(1));
        Assert.Equal(0, stats.RemainingSlots(2));
    }

    [Fact]
    public void ArcaneRecovery_RecoversASlotOnAShortRest_OncePerLongRest()
    {
        var spent = Elora().WithExpendedUse(CharacterStats.SpellSlotId(1), 2).WithExpendedUse(CharacterStats.FreeCastIdOf("shield"));

        var first = Rests.ShortRest(Stats(spent), new ScriptedRandomSource([]));
        Assert.Equal(1, Stats(first.Sheet).RemainingSlots(1));
        Assert.Contains("Restauration magique : 1 emplacement(s) de sort récupéré(s).", first.Text.French);

        var second = Rests.ShortRest(Stats(first.Sheet), new ScriptedRandomSource([]));
        Assert.Equal(1, Stats(second.Sheet).RemainingSlots(1));

        var night = Rests.LongRest(Stats(second.Sheet));
        var rested = Stats(night.Sheet);
        Assert.Equal(2, rested.RemainingSlots(1));
        Assert.Equal(1, rested.RemainingUses(rested.FreeCasts.Single()));
        Assert.Equal(1, rested.RemainingUses(rested.ArcaneRecovery!));
        Assert.Contains("Emplacements de sorts du niveau 1 : 2/2", night.Text.French);
    }

    [Fact]
    public void TheSheet_ShowsTheSpellsToTheGmAndThePlayer()
    {
        var character = Srd521GameRules.Instance.CreateCharacter(Elora());

        var description = character.Describe().French;
        Assert.Contains("Sorts : (Intelligence, DD 13, attaque +5) sorts mineurs ", description);
        Assert.Contains("Bouclier (gratuit 1/1)", description);
        Assert.Contains("emplacements du niveau 1 : 2/2", description);

        var view = character.View();
        Assert.Contains(view.Gauges, g => g.Label.French == "Emplacements de sorts du niveau 1" && g.Value == 2);
        Assert.Contains(view.Stats, s => s.Label.French == "DD des sorts" && s.Value.French == "13");
        var spells = view.Sections.Single(s => s.Title.French == "Sorts");
        Assert.Contains(spells.Entries, e => e.Label.French == "Trait de feu" && e.Value.French == "mineur");
        Assert.Contains(spells.Entries, e => e.Label.French == "Détection de la magie" && e.Value.French == "grimoire, non préparé");
    }
}
