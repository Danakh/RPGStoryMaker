using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Combat;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>SRD "Dehydration": a day's water on journeys, Exhaustion that no rest removes, the GM's hazard and end_condition.</summary>
public class DehydrationTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();
    private static readonly Srd521GameRules Rules = Srd521GameRules.Instance;
    private static readonly Dictionary<string, TravelPace> Paces = Rules.TravelPaces.ToDictionary(p => p.Id);

    private static Srd521PlayerCharacter Character(CharacterSheet sheet) => (Srd521PlayerCharacter)Rules.CreateCharacter(sheet);

    /// <summary>Thorin with <paramref name="waterskins"/> Waterskins and enough Rations.</summary>
    private static Srd521PlayerCharacter Thorin(int waterskins, int exhaustion = 0, int dehydration = 0) => Character(FightTests.Thorin() with
    {
        Inventory = [.. FightTests.Thorin().Inventory.Where(e => e.ItemId is not ("waterskin" or "rations")), new InventoryEntry("rations", 10),
            .. waterskins > 0 ? new[] { new InventoryEntry("waterskin", waterskins) } : []],
        ExhaustionLevel = exhaustion,
        DehydrationExhaustion = dehydration,
    });

    private static Journey Desert(string time) =>
        Journey.Plan([(new Location { Id = "d", Name = "Dunes", Description = "" }, time)], Paces["normal"], ["desert"], Rules.Terrains, Rules.TravelPaces);

    [Fact]
    public void InTheDesert_LessThanHalfADaysWater_GivesExhaustion_ThatTheNightDoesNotRemove()
    {
        var journey = Desert("deux jours de marche");
        Assert.Equal(1, journey.Nights);
        var thorin = Thorin(waterskins: 0);
        // The foraging check fails (1).
        var text = thorin.Group.Travel(journey, new ScriptedRandomSource(1)).French;
        Assert.Contains("Eau des outres : 0 L bus sur 4 L, 0 L restants.", text);
        Assert.Contains("Thorin n’a bu que 0 L sur 4 L (déshydratation) : Épuisement 0 → 1", text);
        Assert.Equal((1, 1), (thorin.Sheet.ExhaustionLevel, thorin.Sheet.DehydrationExhaustion));

        // A Long Rest does not remove it.
        var rested = Rests.LongRest(thorin.Stats());
        Assert.Equal(1, rested.Sheet.ExhaustionLevel);
    }

    [Fact]
    public void OneWaterskin_IsHalfADay_TwoAreAFullDay_ThreeLastTwoDays()
    {
        var journey = Desert("trois jours de marche");
        Assert.Equal(2, journey.Nights);
        // One Waterskin: half a day's water the first night (no Exhaustion), nothing the second.
        var thirsty = Thorin(waterskins: 1);
        thirsty.Group.Travel(journey, new ScriptedRandomSource(1, 1));
        Assert.Equal(1, thirsty.Sheet.DehydrationExhaustion);

        // Three: a full day the first night, half the second.
        var careful = Thorin(waterskins: 3);
        var text = careful.Group.Travel(journey, new ScriptedRandomSource(1, 1)).French;
        Assert.Contains("Eau des outres : 4 L bus sur 4 L, 2 L restants.", text);
        Assert.Equal(0, careful.Sheet.DehydrationExhaustion);
    }

    [Fact]
    public void OutsideTheDesert_OrLivingOffTheLand_TheWayGivesWater_AndQuenchesTheThirst()
    {
        var forest = Journey.Plan([(new Location { Id = "f", Name = "Sylve", Description = "" }, "deux jours de marche")], Paces["normal"], ["forest"], Rules.Terrains, Rules.TravelPaces);
        var thorin = Thorin(waterskins: 0, exhaustion: 2, dehydration: 2);
        var text = thorin.Group.Travel(forest, new ScriptedRandomSource(1)).French;
        Assert.Contains("Thorin boit son quota d’eau d’une journée : Épuisement 2 → 0.", text);
        Assert.Equal(0, thorin.Sheet.DehydrationExhaustion);

        // In the desert, a successful foraging finds water too.
        var foraged = Thorin(waterskins: 0);
        foraged.Group.Travel(Desert("deux jours de marche"), new ScriptedRandomSource(20));
        Assert.Equal(0, foraged.Sheet.ExhaustionLevel);
    }

    [Fact]
    public void ADecanterOfEndlessWater_IsWaterEnough()
    {
        var thorin = Character(Thorin(0).Sheet with { Inventory = [.. Thorin(0).Sheet.Inventory, new InventoryEntry("decanter-of-endless-water")] });
        thorin.Group.Travel(Desert("deux jours de marche"), new ScriptedRandomSource(1));
        Assert.Equal(0, thorin.Sheet.ExhaustionLevel);
    }

    [Fact]
    public void WaterNeeds_FollowTheSize()
    {
        Assert.Equal(8, Srd521Party.WaterNeed(Size.Medium));
        Assert.Equal(32, Srd521Party.WaterNeed(Size.Large));
        Assert.Equal("4 L", Srd521Party.Water(8, Rpg.Localization.Language.French));
        Assert.Equal("8 pints", Srd521Party.Water(8, Rpg.Localization.Language.English));
    }

    [Fact]
    public void Hazard_Dehydration_ThenDrinkingRemovesIt()
    {
        var mira = Character(SpellActionTests.Mira());
        var thirst = GmAction.Create(Srd521GameRules.Hazard, new { poison = "aucun", damage = "aucun", damage_type = "poison", save = "aucun", dc = 10,
            on_success = "moitié des dégâts", condition = "Épuisement (déshydratation)", until = "repos long", targets = "un personnage", reason = "un jour sans eau au cachot" });
        var applied = Assert.IsType<GmActionApplied>(mira.Apply(thirst));
        Assert.Contains("aucun repos ne le retire", applied.Note.French);
        Assert.Equal((1, 1), (mira.Sheet.ExhaustionLevel, mira.Sheet.DehydrationExhaustion));
        Assert.Contains("Déshydratation : 1 niveau(x)", mira.Describe().French);

        var drink = GmAction.Create(Srd521GameRules.EndCondition, new { condition = "Épuisement (déshydratation)", reason = "une cruche d’eau" });
        Assert.Null(mira.Validate(drink));
        mira.Apply(drink);
        Assert.Equal((0, 0), (mira.Sheet.ExhaustionLevel, mira.Sheet.DehydrationExhaustion));
        Assert.Contains("n’a pas d’Épuisement dû à la déshydratation", mira.Validate(drink)!.French);
    }
}
