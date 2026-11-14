using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// Weapons and armor eaten away: the Corrosive Form of the gray ooze and the black pudding, the rust monster's Antennae (also
/// by Reaction when it is hit), and Mending.
/// </summary>
public class CorrosionTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static int ArmorClass(CharacterSheet sheet) => CharacterEvaluator.Evaluate(sheet, Catalog).Stats!.ArmorClass.Total;

    private static string ArmorOf(CharacterSheet sheet) => sheet.Inventory.Where(e => e.Equipped).Select(e => Catalog.Items[e.ItemId])
        .OfType<ArmorDefinition>().Single(a => a.Category != ArmorCategory.Shield).Id;

    [Fact]
    public void TheBestiary_ModelsCorrosion()
    {
        var m = Catalog.Monsters;
        Assert.Null(m["gray-ooze"].Traits.OfType<CorrosiveFormTrait>().Single().Damage);
        Assert.Equal(("1d8", DamageType.Acid), m["black-pudding"].Traits.OfType<CorrosiveFormTrait>().Select(t => (t.Damage, t.DamageType!.Value)).Single());
        Assert.Equal("antennae", m["rust-monster"].Traits.OfType<ReactionOnHitTrait>().Single().Action);
        Assert.Equal(["antennae", "antennae"], m["rust-monster"].Traits.OfType<MultiattackTrait>().Single().With);
        Assert.True(m["rust-monster"].SaveAttacks.Single().CorrodesMetal);
        Assert.DoesNotContain(m["rust-monster"].Traits, t => t is TextTrait && t.Name.English is "Antennae" or "Multiattack" or "Reflexive Antennae");
    }

    [Fact]
    public void AWeapon_IsDestroyedAtMinusFive_ArmorWhenItsArmorClassReachesTen_AShieldWhenItOffersNothing()
    {
        var sheet = FightTests.Thorin();
        var greatsword = Catalog.Items["greatsword"];
        for (int i = 1; i <= 4; i++)
        {
            (sheet, _, bool gone) = Corrosion.Corrode(sheet, greatsword);
            Assert.False(gone);
        }
        Assert.Equal(4, Corrosion.Of(sheet, "greatsword"));
        (sheet, var text, bool destroyed) = Corrosion.Corrode(sheet, greatsword);
        Assert.True(destroyed);
        Assert.Equal("Épée à deux mains est détruit.", text.French);
        Assert.DoesNotContain(sheet.Inventory, e => e.ItemId == "greatsword");
        Assert.Equal(0, Corrosion.Of(sheet, "greatsword"));

        var chainMail = (ArmorDefinition)Catalog.Items["chain-mail"];
        Assert.False(Corrosion.Corrode(sheet, chainMail).Destroyed);
        Assert.True(Corrosion.Corrode(sheet with { Corrosion = new Dictionary<string, int> { ["chain-mail"] = chainMail.ArmorClass - 11 } }, chainMail).Destroyed);
        var shield = Catalog.Items["shield"];
        Assert.True(Corrosion.Corrode(sheet with { Corrosion = new Dictionary<string, int> { ["shield"] = 1 } }, shield).Destroyed);

        Assert.False(Corrosion.Corrodible(Catalog.Items["leather-armor"], metalOnly: true));
        Assert.True(Corrosion.Corrodible(Catalog.Items["leather-armor"], metalOnly: false));
        Assert.False(Corrosion.Corrodible(Catalog.Items["quarterstaff"], metalOnly: true));
        Assert.False(Corrosion.Corrodible(Catalog.Items["longsword-plus-1"], metalOnly: false));
    }

    [Fact]
    public void CorrodedArmor_LowersTheArmorClass_UntilMended()
    {
        var sheet = FightTests.Thorin();
        int ac = ArmorClass(sheet);
        var armor = ArmorOf(sheet);
        var eaten = sheet with { Corrosion = new Dictionary<string, int> { [armor] = 2 } };
        Assert.Equal(ac - 2, ArmorClass(eaten));
        var mended = Corrosion.Mend(eaten, armor)!;
        Assert.Equal(ac, ArmorClass(mended));
        Assert.Null(Corrosion.Mend(mended, armor));
    }

    [Fact]
    public void HittingAGrayOoze_EatsTheWeaponAway()
    {
        // Thorin (20) before the ooze (1): 19 hits, 2d6 [3, 3] (Savage Attacker [3, 3]) + 3.
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("gray-ooze", 1, CombatRange.Melee)], new ScriptedRandomSource(20, 1, 19, 3, 3, 3, 3));
        fight.Attack("greatsword", "gray-ooze");
        Assert.Equal(1, Corrosion.Of(fight.ResultingSheet, "greatsword"));
        Assert.Contains("Masse corrosive : Épée à deux mains est rongé : −1 aux jets d’attaque.", Text(fight));
        var greatsword = fight.AttacksOf(fight.Player).First(a => a.ItemId == "greatsword");
        Assert.Contains(greatsword.BuildTest().Modifiers, m => m.Value == -1 && m.Source.French == "Épée à deux mains corrodé");
    }

    [Fact]
    public void HittingABlackPuddingInMelee_BurnsTheAttacker()
    {
        // Thorin (20) before the pudding (1): 19 hits, 2d6 [3, 3] (Savage Attacker [3, 3]) + 3; Corrosive Form 1d8 [4] Acid.
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("black-pudding", 1, CombatRange.Melee)], new ScriptedRandomSource(20, 1, 19, 3, 3, 3, 3, 4));
        fight.Attack("greatsword", "black-pudding");
        Assert.Equal(fight.Player.MaxHitPoints - 4, fight.Player.HitPoints);
        Assert.Contains("Pouding noir — Masse corrosive : Thorin.", Text(fight));
    }

    [Fact]
    public void ARustMonstersAntennae_EatTheArmorAway()
    {
        // The rust monster (20) before Thorin (1): its Bite misses [1]; Thorin fails the first Antennae save [1] and succeeds on
        // the second [20].
        var sheet = FightTests.Thorin() with { HeroicInspiration = false };
        int ac = ArmorClass(sheet);
        var fight = Fight.Start(Catalog, sheet, [new EnemyGroup("rust-monster", 1, CombatRange.Melee)], new ScriptedRandomSource(1, 20, 1, 1, 20));
        Assert.Equal(1, Corrosion.Of(fight.ResultingSheet, ArmorOf(sheet)));
        Assert.Equal(ac - 1, fight.Player.ArmorClass);
        Assert.Contains($"CA de Thorin : {ac - 1}.", Text(fight));
    }

    [Fact]
    public void ARustMonsterHit_UsesItsAntennaeByReaction()
    {
        // Thorin (20) before the rust monster (1): 19 hits, 2d6 [3, 3] (Savage Attacker [3, 3]) + 3; Reflexive Antennae: Thorin's
        // Dexterity save fails [1].
        var sheet = FightTests.Thorin() with { HeroicInspiration = false };
        var fight = Fight.Start(Catalog, sheet, [new EnemyGroup("rust-monster", 1, CombatRange.Melee)], new ScriptedRandomSource(20, 1, 19, 3, 3, 3, 3, 1));
        fight.Attack("greatsword", "rust-monster");
        Assert.Contains("Oxydeur réagit (Antennes réactives, Réaction).", Text(fight));
        Assert.Equal(1, Corrosion.Of(fight.ResultingSheet, ArmorOf(sheet)));
        Assert.True(fight.Enemies[0].ReactionUsed);
    }
}
