using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>What depends on the party (the character and their companions) rather than on the character alone.</summary>
public class PartyTests
{
    /// <summary>Mira (cleric, lamp and torch in her pack) as a companion; the hero is a copy of her named Elsa, without lights.</summary>
    private static (Srd521PlayerCharacter Hero, Srd521PlayerCharacter Mira) Party(int? miraHitPoints = null)
    {
        var mira = SpellActionTests.Mira();
        var elsa = mira with { Name = "Elsa", Inventory = [.. mira.Inventory.Where(e => e.ItemId is not ("lamp" or "torch"))] };
        var hero = Character(elsa);
        var companion = Character(mira with { Inventory = [.. mira.Inventory, new InventoryEntry("torch")], CurrentHitPoints = miraHitPoints ?? mira.CurrentHitPoints });
        _ = new Srd521Party(new Party(hero, [new PartyMember("mira", companion)]));
        return (hero, companion);
    }

    private static Srd521PlayerCharacter Character(CharacterSheet sheet) => (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(sheet);

    private static GmAction Fight(int count) => GmAction.Create(Srd521GameRules.StartCombat, new { monster = "Combattant gobelin", count, distance = "proche" });

    [Fact]
    public void TheGm_SeesTheCompanionsSheets_AndThePartysBudget()
    {
        var (hero, mira) = Party();
        Assert.DoesNotContain("Compagnons", hero.Describe().French);
        var sheet = new Srd521Party(new Party(hero, [new PartyMember("mira", mira)])).Describe().French;
        Assert.Contains("Compagnons (« by » = celui qui agit) :", sheet);
        Assert.Contains("- Mira — ", sheet);
        Assert.Contains("Sac : ", sheet);
        Assert.Contains("Lampe", sheet[sheet.IndexOf("- Mira — ", StringComparison.Ordinal)..]);
        Assert.Contains("Équilibre pour le groupe : ", sheet);
    }

    [Fact]
    public void AnImprovisedFight_IsMeasuredAgainstTheWholeParty()
    {
        var alone = Character(SpellActionTests.Mira() with { Name = "Elsa" });
        Assert.Contains("combat trop dangereux pour Elsa, niveau 1", alone.Validate(Fight(3))!.French);

        var (hero, _) = Party();
        Assert.Null(hero.Validate(Fight(3)));
        Assert.Contains("le groupe (Elsa niveau 1, Mira niveau 1)", hero.Validate(Fight(5))!.French);
    }

    [Fact]
    public void InTheDark_TheCompanionsLights_AreOffered()
    {
        var (hero, mira) = Party();
        hero.Perceive(new Surroundings("crypt", LightLevel.Darkness));
        mira.Perceive(new Surroundings("crypt", LightLevel.Darkness));
        Assert.Contains("dans les sacs du groupe : Lampe (Mira), Torche (Mira) (à allumer : light_source, « by » = qui la porte)", hero.Describe().French);
        Assert.Equal("Mira, allume ta lampe.", Assert.Single(hero.SuggestedInputs).French);
    }

    [Fact]
    public void ACompanionAskedToLightTheirLamp_WithoutAction_IsSentBackWithWhoActs()
    {
        var (hero, _) = Party();
        var missed = hero.MissedIntent([new("allumer sa lampe", GmIntent.Use, "Mira")], [], []);
        Assert.NotNull(missed);
        Assert.Contains("light_source", missed.French);
        Assert.Contains("« by » = « Mira »", missed.French);

        var byMira = GmAction.Create(Srd521GameRules.LightSource, new { by = "Mira", item = "lampe", state = "allumée en main" });
        Assert.Null(hero.MissedIntent([new("allumer sa lampe", GmIntent.Use, "Mira")], [byMira], []));
        // The hero has no lamp: their own intent asks nothing.
        Assert.Null(hero.MissedIntent([new("allumer ma lampe", GmIntent.Use)], [], []));
    }

    [Fact]
    public void ARest_IsNettedWhileACompanionHasSomethingToRecover()
    {
        Assert.Null(Party().Hero.MissedIntent([new("me reposer un peu", GmIntent.Rest)], [], []));
        Assert.NotNull(Party(miraHitPoints: 1).Hero.MissedIntent([new("me reposer un peu", GmIntent.Rest)], [], []));
    }
}
