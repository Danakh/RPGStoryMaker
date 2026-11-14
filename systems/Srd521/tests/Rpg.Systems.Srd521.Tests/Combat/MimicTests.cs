using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// The mimic: it starts a fight in object form (Shape-Shift), sticks to whoever hits it in melee in that form (Adhesive),
/// its grapples are escaped with Disadvantage, and its Bite is better against a creature it holds.
/// </summary>
public class MimicTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static Fight Restored(FightState state) =>
        Fight.Restore(Catalog, System.Text.Json.JsonSerializer.Deserialize<FightState>(System.Text.Json.JsonSerializer.Serialize(state, CharacterSheetJson.Options), CharacterSheetJson.Options)!,
            new ScriptedRandomSource([1]));

    [Fact]
    public void TheMimic_IsData()
    {
        var mimic = Catalog.Monsters["mimic"];
        Assert.Equal(["object", "blob"], mimic.Traits.OfType<ShapeShiftTrait>().Single().Forms.Select(f => f.Id));
        var adhesive = mimic.Traits.OfType<AdhesiveTrait>().Single();
        Assert.Equal((13, Size.Huge, "object"), (adhesive.EscapeDc, adhesive.MaxSize, adhesive.Form));
        var bite = mimic.Attacks.Single(a => a.Id == "bite");
        Assert.Equal(("1d8", DamageType.Acid, true, "2d8+3"), (bite.ExtraDamage, bite.ExtraDamageType!.Value, bite.AdvantageIfGrappled, bite.DamageIfGrappled));
        Assert.True(mimic.Attacks.Single(a => a.Id == "pseudopod").Grapple!.EscapeDisadvantage);
        Assert.DoesNotContain(mimic.Traits, t => t is TextTrait);
        Assert.True(Catalog.Monsters["ankheg"].Attacks.Single(a => a.Id == "bite").AdvantageIfGrappled);
        Assert.True(Catalog.Monsters["bugbear-warrior"].Attacks.Single(a => a.Id == "light-hammer").AdvantageIfGrappled);
        Assert.True(Catalog.Monsters["bugbear-stalker"].Attacks.Single(a => a.Id == "morningstar").AdvantageIfGrappled);
    }

    [Fact]
    public void HittingTheMimicInObjectForm_SticksTheAttackerToIt()
    {
        // Thorin (20) before the mimic (1): 19 hits, 2d6 [3, 3] (Savage Attacker [3, 3]) + 3.
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("mimic", 1, CombatRange.Melee)], new ScriptedRandomSource(20, 1, 19, 3, 3, 3, 3));
        var mimic = fight.Enemies[0];
        Assert.Equal("object", Fight.FormOf(mimic)!.Id);
        fight.Attack("greatsword", "mimic");
        var thorin = fight.Player;
        Assert.Contains("Mimique — Engluage (forme d’objet uniquement) : Thorin reste collé et subit l’état Agrippé (évasion DD 13, tests avec Désavantage).", Text(fight));
        Assert.Contains(fight.Log, e => e.Highlight?.French == "Thorin reste collé à Mimique !");
        Assert.True(thorin.Conditions.Has(Condition.Grappled));
        Assert.Equal("mimic", thorin.GrappledBy);
        Assert.Contains("agrippé par Mimique (évasion DD 13)", FightCommands.Status(fight).French);

        // Its Bite has Advantage and deals 2d8 + 3 against the creature it holds.
        var bite = fight.AttacksOf(mimic).Single(o => o.Id == "bite");
        Assert.Contains(fight.BuildAttack(mimic, bite, thorin, CombatRange.Melee).AdvantageSources,
            s => s.Mode == RollMode.Advantage && s.Source.French == "cible Agrippée par Mimique");
        var pseudopod = fight.AttacksOf(mimic).Single(o => o.Id == "pseudopod");
        Assert.True(fight.ExpectedDamage(mimic, bite, thorin, CombatRange.Melee) > fight.ExpectedDamage(mimic, pseudopod, thorin, CombatRange.Melee) + 3);

        // Escaping on the next turn has Disadvantage (kept in the saved fight).
        var restored = Restored(fight.Save());
        Assert.Equal("mimic", restored.Player.GrappledBy);
    }

    [Fact]
    public void EscapingTheMimic_HasDisadvantage()
    {
        // The mimic first: its Pseudopod hits Thorin (18, 1d8 [4] + 3, 1d8 [4] Acid): Grappled, escape DC 13 with Disadvantage.
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("mimic", 1, CombatRange.Melee)],
            new ScriptedRandomSource(1, 20, 18, 4, 4, /* escape */ 20, 2));
        Assert.Equal("mimic", fight.Player.GrappledBy);
        Assert.True(FightCommands.Execute(fight, "évasion"));
        var text = Text(fight);
        Assert.Contains("Thorin tente d’échapper à Mimique", text);
        Assert.Contains("prise de Mimique", text);
        Assert.Equal("mimic", fight.Player.GrappledBy);
    }

    [Fact]
    public void HittingTheMimicInBlobForm_DoesNotStick()
    {
        var start = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("mimic", 1, CombatRange.Melee)], new ScriptedRandomSource(20, 1));
        var state = start.Save();
        state = state with { Combatants = [.. state.Combatants.Select(c => c.Id == "mimic" ? c with { Form = "blob" } : c)] };
        var fight = Fight.Restore(Catalog, System.Text.Json.JsonSerializer.Deserialize<FightState>(System.Text.Json.JsonSerializer.Serialize(state, CharacterSheetJson.Options), CharacterSheetJson.Options)!,
            new ScriptedRandomSource(19, 3, 3, 3, 3));
        Assert.Equal("blob", Fight.FormOf(fight.Enemies[0])!.Id);
        fight.Attack("greatsword", "mimic");
        Assert.Contains("Thorin → Mimique, Épée à deux mains", Text(fight));
        Assert.Null(fight.Player.GrappledBy);
    }
}
