using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>What the player attempts, sorted by kind (<see cref="GmIntent"/>), compared with the answer's actions: no verb is read.</summary>
public class TypedIntentTests
{
    /// <summary>Mira: a cleric with a lamp and a torch in her pack, who knows Bless and Cure Wounds.</summary>
    private static CharacterSheet Mira() => SpellActionTests.Mira() with { Inventory = [.. SpellActionTests.Mira().Inventory, new InventoryEntry("torch"), new InventoryEntry("potion-of-healing")] };

    private static Srd521PlayerCharacter Character(CharacterSheet sheet) => (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(sheet);

    private static string? Missed(Srd521PlayerCharacter hero, string input, GmAction[] actions, params GmIntent[] intents) => hero.MissedIntent(input, actions, [], intents)?.French;

    [Theory]
    // Verbs no list holds.
    [InlineData("Que la Bénédiction soit sur nous !", GmIntent.Cast, "appeler Bénédiction", "cast_spell")]
    [InlineData("Une flamme à ma torche, et j'avance.", GmIntent.Use, "enflammer une torche", "light_source")]
    [InlineData("Cul sec, la potion.", GmIntent.Use, "vider la potion", "use_item")]
    public void ADeedOfAKind_WithoutItsAction_IsSentBack(string input, string kind, string text, string action)
    {
        Assert.Contains(action, Missed(Character(Mira()), input, [], new GmIntent(text, kind)));
    }

    [Theory]
    // Verbs of the lists, another deed.
    [InlineData("Je lance un regard vers la torche et je demande une Bénédiction.", GmIntent.Talk, "demander une Bénédiction")]
    [InlineData("J'utilise la lumière du jour pour regarder ma potion.", GmIntent.Search, "regarder ma potion")]
    [InlineData("Ask Hobb to light a torch", GmIntent.Talk, "ask Hobb to light a torch")]
    // The kind, but nothing the character has or knows.
    [InlineData("Je lance Armure du mage.", GmIntent.Cast, "lancer Armure du mage")]
    [InlineData("Je bois une chope.", GmIntent.Use, "boire une chope")]
    public void AnotherDeed_OrNothingTheyOwn_IsNotSentBack(string input, string kind, string text)
    {
        Assert.Null(Missed(Character(Mira()), input, [], new GmIntent(text, kind)));
    }

    [Fact]
    public void ADeedDone_IsNotSentBack()
    {
        Assert.Null(Missed(Character(Mira()), "Cul sec, la potion.", [GmAction.Create(Srd521GameRules.UseItem, new { item = "Potion de guérison" })], new GmIntent("vider la potion", GmIntent.Use)));
    }

    [Fact]
    public void ACompanionsDeed_IsCheckedAgainstTheirThings()
    {
        var mira = Character(Mira());
        var hero = Character(Mira() with { Name = "Elsa", Inventory = [.. Mira().Inventory.Where(e => e.ItemId is not ("lamp" or "torch"))] });
        _ = new Srd521Party(new Party(hero, [new PartyMember("mira", mira)]));
        const string input = "Je descends pendant que ma compagne s'occupe de sa lampe.";
        GmIntent[] intents = [new("descendre", GmIntent.Go), new("allumer sa lampe", GmIntent.Use, "Mira")];

        Assert.Contains("« by » = « Mira »", Missed(hero, input, [], intents));
        Assert.Null(Missed(hero, input, [GmAction.Create(Srd521GameRules.LightSource, new { by = "Mira", item = "lampe", state = "allumée en main" })], intents));
        // An order the model took for talk is still one; a question names no deed.
        Assert.Contains("« by » = « Mira »", Missed(hero, input, [], new GmIntent("demander à Mira d'allumer sa lampe", GmIntent.Talk)));
        Assert.Null(Missed(hero, input, [], new GmIntent("demander à Mira où est sa lampe", GmIntent.Talk)));
        // Hers, not the hero's, who has no lamp.
        Assert.Null(Missed(hero, input, [], new GmIntent("allumer la lampe", GmIntent.Use)));
        // Only a companion lies down: the party does not rest.
        Assert.Null(Missed(hero, "Mira, va dormir.", [], new GmIntent("dormir", GmIntent.Sleep, "Mira")));
    }
}
