using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Characters;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>Game time for an SRD character: timed effects counted down, rests that take time, journeys and forced marches.</summary>
public class TimeTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static Srd521PlayerCharacter Character(CharacterSheet sheet) => (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(sheet);

    private static GmAction Cast(string spell) => GmAction.Create(Srd521GameRules.CastSpell, new { spell, target = "soi-même", mode = "normal" });

    [Fact]
    public void SpellsWithADuration_EndWhenItsTimeIsUp()
    {
        Assert.Equal(480, Catalog.Spells["mage-armor"].DurationMinutes);
        Assert.Equal(10, Catalog.Spells["shield-of-faith"].DurationMinutes);
        Assert.Null(Catalog.Spells["cure-wounds"].DurationMinutes);

        var elora = Character(MagicTests.Elora());
        elora.Apply(Cast("Armure du mage"));
        Assert.Equal("", elora.Group.TimePasses(7 * 60).French);
        Assert.Contains("mage-armor", elora.Sheet.ActiveSpells);
        Assert.Contains("Effets en cours (temps restant) : Armure du mage (1 h).", elora.Describe().French);

        var ended = elora.Group.TimePasses(60);
        Assert.Equal("Fin de : Armure du mage.", ended.French);
        Assert.DoesNotContain("mage-armor", elora.Sheet.ActiveSpells);
        Assert.Empty(elora.Sheet.Effects);
    }

    [Fact]
    public void TheEndOfAScene_CountsHalfItsTime_ForAnEffectStartedDuringIt()
    {
        var mira = Character(SpellActionTests.Mira());
        mira.Apply(Cast("Bouclier de la foi"));
        // Cast during the scene: of its last 15 minutes, 7 count.
        Assert.Equal("", mira.Group.TimePasses(15, uncertain: true).French);
        Assert.Equal(3, mira.Sheet.MinutesLeft(TimedEffect.OfSpell("shield-of-faith")));
        Assert.DoesNotContain(mira.Sheet.Effects, e => e.Started);
        // Afterwards it is counted in full.
        Assert.Equal("Fin de : Bouclier de la foi.", mira.Group.TimePasses(5, uncertain: true).French);
    }

    [Fact]
    public void Antitoxin_LastsAnHour()
    {
        var mira = Character(Consumables.WithEffect(SpellActionTests.Mira(), Consumables.AntitoxinEffect));
        Assert.Equal("", mira.Group.TimePasses(59).French);
        Assert.StartsWith("Fin de : Antidote", mira.Group.TimePasses(1).French);
        Assert.Empty(mira.Sheet.ItemEffects);
    }

    [Fact]
    public void AConditionUntilAShortRest_EndsAfterAnHour_EvenWithoutRest()
    {
        var mira = Character(SpellActionTests.Mira() with { HeroicInspiration = false });
        var needle = GmAction.Create(Srd521GameRules.Hazard, new
        {
            damage = "aucun", damage_type = "poison", save = "aucun", dc = 10, on_success = "aucun effet", condition = "Empoisonné",
            until = "repos court", targets = "un personnage", reason = "aiguille",
        });
        Assert.IsType<GmActionApplied>(mira.Apply(needle));
        Assert.Contains(Condition.Poisoned, mira.Sheet.ActiveConditions);
        Assert.Equal(60, Assert.Single(mira.Sheet.Effects).Minutes);

        mira.Group.TimePasses(30, uncertain: true);
        Assert.Equal(45, Assert.Single(mira.Sheet.Effects).Minutes);
        Assert.Equal("Fin de : Empoisonné.", mira.Group.TimePasses(45).French);
        Assert.DoesNotContain(Condition.Poisoned, mira.Sheet.ActiveConditions);
        Assert.Empty(mira.Sheet.Effects);
    }

    [Fact]
    public void Rests_TakeTheirTime()
    {
        var mira = Character(SpellActionTests.Mira());
        var shortRest = Assert.IsType<GmActionApplied>(mira.Apply(GmAction.Create(Srd521GameRules.Rest, new { kind = "court" })));
        Assert.Equal(60, shortRest.Elapsed);
        var longRest = Assert.IsType<GmActionApplied>(mira.Apply(GmAction.Create(Srd521GameRules.Rest, new { kind = "long" })));
        Assert.Equal(480, longRest.Elapsed);

        var wounded = Character(SpellActionTests.Mira() with { CurrentHitPoints = 3 });
        var rest = GmAction.Create(Srd521GameRules.Rest, new { kind = "court" });
        Assert.IsType<GmRollRequired>(wounded.Apply(rest));
        Assert.Equal(60, wounded.Roll(rest, new ScriptedRandomSource([5])).Elapsed);
    }

    [Fact]
    public void TheSrd_HasItsFourPaces()
    {
        var paces = Srd521GameRules.Instance.TravelPaces;
        Assert.Equal(["normal", "fast", "slow", "forced"], paces.Select(p => p.Id));
        Assert.Equal("allure rapide", paces[1].Name.French);
        Assert.Equal(0.75, paces[1].TimeFactor);
        Assert.Equal(Srd521GameRules.ForcedMarchHours, paces[3].HoursPerDay);
        Assert.Contains("Désavantage aux tests de Sagesse (Perception ou Survie)", paces[1].Effect.French);
    }

    [Fact]
    public void AForcedMarch_AsksAConstitutionSave_ForEachHourPastEight()
    {
        var mira = Character(SpellActionTests.Mira() with { HeroicInspiration = false });
        var forced = Srd521GameRules.Instance.TravelPaces[3];
        var text = mira.Group.Travel(new Journey(forced, [12 * 60], 12 * 60, []), new ScriptedRandomSource([20, 20, 1, 1])).French;

        Assert.Contains("Voyage prolongé, heure 9 : Jet de sauvegarde de Constitution", text);
        Assert.Contains("contre DD 11", text);
        Assert.Contains("contre DD 14", text);
        Assert.Equal(2, mira.Sheet.ExhaustionLevel);
        Assert.Contains("Épuisement : 1 → 2.", text);

        // Eight hours a day: no save.
        var rested = Character(SpellActionTests.Mira());
        Assert.Equal("", rested.Group.Travel(new Journey(Srd521GameRules.Instance.TravelPaces[0], [8 * 60], 8 * 60, []), new ScriptedRandomSource([])).French);
    }

    [Fact]
    public void EachNightOnTheWay_IsALongRest_ForTheParty()
    {
        var mira = Character(SpellActionTests.Mira() with { CurrentHitPoints = 4 });
        var normal = Srd521GameRules.Instance.TravelPaces[0];
        var text = mira.Group.Travel(new Journey(normal, [8 * 60, 8 * 60, 2 * 60], 2 * 24 * 60 + 120, []), new ScriptedRandomSource([])).French;

        Assert.Contains("Nuit 1 en chemin : ", text);
        Assert.Contains("Nuit 2 en chemin : ", text);
        Assert.DoesNotContain("Nuit 3", text);
        Assert.Equal(CharacterEvaluator.Evaluate(mira.Sheet, Catalog).Stats!.MaxHitPoints, mira.Sheet.CurrentHitPoints);
    }

    [Fact]
    public void ATorch_BurnsForAnHour_ThenIsGone()
    {
        var sheet = SpellActionTests.Mira();
        var mira = Character(sheet with { Inventory = [.. sheet.Inventory, new InventoryEntry("torch", 2)] });
        mira.Command("équiper torche");
        Assert.Equal("", mira.Group.TimePasses(59).French);
        Assert.Equal(1, mira.Sheet.MinutesLeft(TimedEffect.OfLight("torch")));
        // Put out, it keeps what is left of it.
        mira.Command("éteindre torche");
        Assert.Equal("", mira.Group.TimePasses(30).French);
        mira.Command("équiper torche");
        Assert.Contains("Torche de Mira : entièrement consumée, elle s’éteint.", mira.Group.TimePasses(1).French);
        Assert.Equal(1, mira.Sheet.Inventory.Where(e => e.ItemId == "torch").Sum(e => e.Quantity));
        Assert.DoesNotContain(mira.Sheet.Inventory, e => e.ItemId == "torch" && e.Equipped);
        Assert.Empty(Vision.Lights(mira.Sheet, Catalog));
        // The next torch burns for its own hour.
        mira.Command("équiper torche");
        Assert.Equal(60, mira.Sheet.MinutesLeft(TimedEffect.OfLight("torch")));
    }

    [Fact]
    public void ALamp_BurnsSixHoursOnAFlaskOfOil_ThenIsRefilledOrGoesOut()
    {
        var sheet = SpellActionTests.Mira();
        var mira = Character(sheet with { Inventory = [.. sheet.Inventory.Where(e => e.ItemId is not ("lamp" or "oil")), new InventoryEntry("lamp"), new InventoryEntry("oil")] });
        mira.Command("équiper lampe");
        var refilled = mira.Group.TimePasses(6 * 60).French;
        Assert.Contains("Mira remplit Lampe (Huile : 0 restante(s)).", refilled);
        Assert.Single(Vision.Lights(mira.Sheet, Catalog));
        var empty = mira.Group.TimePasses(6 * 60).French;
        Assert.Contains("Lampe de Mira est vide et s’éteint", empty);
        Assert.Empty(Vision.Lights(mira.Sheet, Catalog));
        // Lit again without oil, it goes out at once.
        Assert.Contains("est vide", mira.Command("équiper lampe").French);
        Assert.DoesNotContain(mira.Sheet.Inventory, e => e.ItemId == "lamp" && e.Equipped);
    }

    [Fact]
    public void ALamp_IsRefilledWhenThePlayerSaysSo_WhatWasLeftInItBeingLost()
    {
        var sheet = SpellActionTests.Mira();
        var mira = Character(sheet with { Inventory = [.. sheet.Inventory.Where(e => e.ItemId is not ("lamp" or "oil")), new InventoryEntry("lamp"), new InventoryEntry("oil", 2)] });
        // Never lit, it is full; no button to refill it.
        Assert.Throws<LocalizedException>(() => mira.Command("remplir lampe"));
        mira.Command("équiper lampe");
        mira.Group.TimePasses(5 * 60);
        Assert.Contains(mira.View().Sections.SelectMany(s => s.Entries).SelectMany(e => e.Commands), c => c.Command == "refill lamp");
        Assert.Equal("Mira remplit Lampe (Huile : 1 restante(s)).", mira.Command("remplir lampe").French);
        Assert.Equal(360, mira.Sheet.MinutesLeft(TimedEffect.OfLight("lamp")));
        Assert.Throws<LocalizedException>(() => mira.Command("refill lamp"));
        // Put out, it can be filled too, and keeps its oil unburnt.
        mira.Group.TimePasses(60);
        mira.Command("éteindre lampe");
        mira.Command("remplir");
        Assert.DoesNotContain(mira.Sheet.Inventory, e => e.ItemId == "oil");
        mira.Group.TimePasses(60);
        Assert.Equal(360, mira.Sheet.MinutesLeft(TimedEffect.OfLight("lamp")));
    }

    [Fact]
    public void AHoodedLantern_LoweredSheds_DimLightInFiveFeet()
    {
        var sheet = SpellActionTests.Mira();
        var mira = Character(sheet with { Inventory = [.. sheet.Inventory.Where(e => e.ItemId is not ("lamp" or "torch")), new InventoryEntry("hooded-lantern")] });
        mira.Perceive(new Rpg.Game.World.Surroundings("cave", Rpg.Game.World.LightLevel.Darkness));
        mira.Command("équiper lanterne");
        Assert.Equal(new LightEmission(30, 30) { Minutes = 360, Fuel = "oil", Hooded = new LightEmission(0, 5) }, Vision.Lights(mira.Sheet, Catalog).Single().Light);
        Assert.Contains("baisse la capote de Lanterne à capote : Lumière faible sur 1,50 m seulement.", mira.Command("capote").French);
        var lowered = Vision.Lights(mira.Sheet, Catalog).Single();
        Assert.Equal(5, lowered.Light.Reach);
        Assert.Equal("Lanterne à capote (capote baissée) : Lumière faible sur 1,50 m", Vision.Describe(lowered).French);
        Assert.Contains(mira.View().Sections.SelectMany(s => s.Entries).SelectMany(e => e.Commands), c => c.Label.French == "Relever la capote");
        // Put out and lit again: the hood is up.
        mira.Command("éteindre lanterne");
        Assert.Empty(mira.Sheet.HoodsLowered);
        mira.Command("équiper lanterne");
        Assert.Equal(60, Vision.Lights(mira.Sheet, Catalog).Single().Light.Reach);
        // A lamp has no hood.
        var lamp = Character(sheet);
        lamp.Command("équiper lampe");
        Assert.Throws<LocalizedException>(() => lamp.Command("capote"));
    }

    [Fact]
    public void AnOlderSheet_MovesItsTimersAndLastingConditionsToTheClock()
    {
        var current = SpellActionTests.Mira() with { ActiveSpells = ["mage-armor"], ItemEffects = [Consumables.AntitoxinEffect], ActiveConditions = [Condition.Poisoned] };
        var json = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(current, CharacterSheetJson.Options))!.AsObject();
        json.Remove("sheetVersion");
        json.Remove("effects");
        json["equipmentVersion"] = 1;
        json["effectMinutes"] = new System.Text.Json.Nodes.JsonObject { ["mage-armor"] = 400, ["item:antitoxin"] = 20, ["bless"] = 1 };
        json["startedEffects"] = new System.Text.Json.Nodes.JsonArray("mage-armor");
        json["lastingConditions"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["condition"] = "poisoned", ["endsWith"] = "cure" });

        var old = System.Text.Json.JsonSerializer.Deserialize<CharacterSheet>(json.ToJsonString(), CharacterSheetJson.Options)!;
        var sheet = Character(old).Sheet;
        Assert.Equal(CharacterSheet.CurrentVersion, sheet.SheetVersion);
        Assert.Equal(400, sheet.MinutesLeft(TimedEffect.OfSpell("mage-armor")));
        Assert.Equal(20, sheet.MinutesLeft(TimedEffect.OfItem(Consumables.AntitoxinEffect)));
        Assert.Equal(EffectEnd.Cure, sheet.Effect(TimedEffect.Of(Condition.Poisoned))!.EndsWith);
        Assert.Equal(3, sheet.Effects.Count);
        var saved = System.Text.Json.JsonSerializer.Serialize(sheet, CharacterSheetJson.Options);
        Assert.DoesNotContain("effectMinutes", saved);
        Assert.DoesNotContain("equipmentVersion", saved);
        Assert.DoesNotContain("lastingConditions", saved);
    }
}
