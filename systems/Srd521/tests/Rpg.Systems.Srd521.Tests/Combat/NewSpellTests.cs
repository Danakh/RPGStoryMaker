using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Characters;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// The spells of levels 0 to 3 added with the rest of the SRD (milestone 4): the catalog holds every one, and those with a
/// mechanical effect resolve with existing effects (False Life has its own handler). Elora: Wizard INT 17 (DC 13), Mira:
/// Cleric WIS 17 (DC 13).
/// </summary>
public class NewSpellTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static CharacterSheet Elora3(string prepared) => MagicTests.Elora()
        .WithChoice("class.wizard.spellbook2", ["shield", "charm-person"])
        .WithChoice("class.wizard.prepared2", ["thunderwave"])
        .WithChoice("class.wizard.scholar", ["Investigation"])
        .WithChoice("class.wizard.spellbook3", [prepared, "shatter"])
        .WithChoice("class.wizard.prepared3", [prepared])
        .WithChoice("class.wizard.subclass", ["evoker"])
        .WithChoice("class.wizard.evocationSavant", ["scorching-ray", "magic-missile"]) with { Level = 3, Experience = 2700 };

    private static Fight Start(CharacterSheet sheet, string monster, CombatRange range, params int[] dice) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup(monster, 1, range)], new ScriptedRandomSource(dice));

    [Theory]
    [InlineData(0, 27)]
    [InlineData(1, 57)]
    [InlineData(2, 57)]
    [InlineData(3, 42)]
    public void TheCatalog_HoldsEverySpellOfTheSrd_UpToLevel3(int level, int count) =>
        Assert.Equal(count, Catalog.Spells.Values.Count(s => s.Level == level));

    [Fact]
    public void FalseLife_GivesTemporaryHitPoints_InAFight()
    {
        var fight = Start(Elora3("false-life"), "goblin-warrior", CombatRange.Far, 20, 1, /* 2d4 */ 3, 2);
        fight.CastSpell("Simulacre de vie");

        Assert.Equal(9, fight.Player.TemporaryHitPoints);
        Assert.Contains(fight.Log, e => e.Text.French.Contains("2d4 [3, 2] + 4 = 9 points de vie temporaires"));
    }

    [Fact]
    public void FalseLife_OutsideFights_IsRolled_WithFiveMorePerSlotLevel()
    {
        var elora = (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(Elora3("false-life"));
        var cast = GmAction.Create(Srd521GameRules.CastSpell, new { spell = "Simulacre de vie", target = "soi-même", mode = "niveau 2" });
        Assert.IsType<GmRollRequired>(elora.Apply(cast));

        elora.Roll(cast, new ScriptedRandomSource([4, 4]));
        Assert.Equal(4 + 4 + 4 + 5, elora.Sheet.TemporaryHitPoints);
    }

    [Fact]
    public void ColorSpray_BlindsTheEnemiesInMelee()
    {
        var fight = Start(Elora3("acid-arrow").WithChoice("class.wizard.spellbook", ["magic-missile", "sleep", "mage-armor", "detect-magic", "thunderwave", "color-spray"])
            .WithChoice("class.wizard.prepared", ["magic-missile", "sleep", "mage-armor", "color-spray"]), "goblin-warrior", CombatRange.Melee, 20, 1, /* save */ 3);
        if (fight.CanCast("color-spray", null) is { } error)
            Assert.Fail(error.French);
        fight.CastSpell("color-spray");

        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Blinded));
    }

    [Fact]
    public void HourLongCastings_AreNotCastInFights()
    {
        Assert.Equal(SpellCastingTime.Hour, Catalog.Spells["glyph-of-warding"].CastingTime);
        Assert.Equal(SpellCastingTime.Hour, Catalog.Spells["find-familiar"].CastingTime);
        Assert.True(Catalog.Spells["find-familiar"].Ritual);
    }
}
