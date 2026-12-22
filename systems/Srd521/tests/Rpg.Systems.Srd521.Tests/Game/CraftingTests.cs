using Rpg.AI;
using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Characters;
using Rpg.Systems.Srd521.Tests.Combat;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>
/// Tools and items, continued: crafting (nonmagical items, Potions of Healing, Spell Scrolls), reading a scroll, a flask
/// thrown at an object outside fights, Heroic Inspiration spent case by case.
/// </summary>
public class CraftingTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static Srd521PlayerCharacter Character(CharacterSheet sheet) => (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(sheet);

    private static CharacterSheet With(CharacterSheet sheet, params string[] items) =>
        sheet with { Inventory = [.. sheet.Inventory, .. items.Select(i => new InventoryEntry(i))] };

    private static GmAction Craft(string item, int quantity = 1) => GmAction.Create(Srd521GameRules.Craft, new { item, quantity });

    /// <summary>Mira (Acolyte): Calligrapher's Supplies proficiency, the supplies in hand, 100 GP.</summary>
    private static CharacterSheet Mira() => With(SpellActionTests.Mira(), "calligraphers-supplies") with { Purse = Money.Gp(100) };

    [Fact]
    public void ATool_CraftsTheItemsOfItsList()
    {
        var smith = (ToolDefinition)Catalog.Items["smiths-tools"];
        var made = Crafting.Crafts(smith, Catalog).Select(i => i.Id).ToList();
        Assert.Contains("longsword", made);
        Assert.Contains("chain-mail", made);
        Assert.DoesNotContain("club", made);
        Assert.DoesNotContain("hide-armor", made);
        Assert.DoesNotContain("longbow", made);
        Assert.Contains("longbow", Crafting.Crafts((ToolDefinition)Catalog.Items["woodcarvers-tools"], Catalog).Select(i => i.Id));
        Assert.Equal(["calligraphers-supplies"], Crafting.ToolsFor(Catalog.Items["ink"], Catalog).Select(t => t.Id));
        // Every spell has its scroll.
        var scroll = (GearDefinition)Catalog.Items[Crafting.ScrollId("cure-wounds")];
        Assert.Equal("Parchemin de sort (Soins)", scroll.Name.French);
        Assert.Equal(Money.Gp(50), scroll.Price);
    }

    [Fact]
    public void CraftingAnItem_PaysHalfItsPrice_AndTakesADayPerTenGold()
    {
        var mira = Character(Mira());
        var ink = Catalog.Items["ink"];
        var applied = Assert.IsType<GmActionApplied>(mira.Apply(Craft("Encre", 3)));
        // 3 × 10 GP: 15 GP of raw materials, 3 days of work.
        Assert.Equal(3, mira.Sheet.Inventory.Where(e => e.ItemId == "ink").Sum(e => e.Quantity));
        Assert.Equal(Money.Gp(85), mira.Sheet.Purse);
        Assert.Equal(2 * 24 * 60 + 8 * 60, applied.Elapsed);
        Assert.Contains("Mira fabrique 3 × Encre avec Matériel de calligraphe : 3 jour(s) de travail", applied.Note.French);
        Assert.Contains(ink.Name.English, applied.Note.English);

        // Without the tool, or without proficiency with it: refused, with what is needed.
        var noTools = Mira() with { Inventory = [.. Mira().Inventory.Where(e => e.ItemId != "calligraphers-supplies")] };
        var error = Character(noTools).Validate(Craft("Encre"));
        Assert.Contains("demande d’avoir et de maîtriser : Matériel de calligraphe", error!.French);
        Assert.Contains("Outils de forgeron", Character(Mira()).Validate(Craft("Épée longue"))!.French);
        Assert.Contains("n'est pas un objet des règles", Character(Mira()).Validate(Craft("Statue de marbre"))!.French);
        // Not enough money.
        Assert.Contains("Matières premières", Character(Mira() with { Purse = Money.Gp(1) }).Validate(Craft("Encre"))!.French);
    }

    [Fact]
    public void AHelperProficientWithTheTool_HalvesTheTime()
    {
        var mira = Character(Mira());
        var elora = Character(MagicTests.Elora()); // Sage: Calligrapher's Supplies too
        _ = new Srd521Party(new Party(mira, [new PartyMember("elora", elora)]));
        var applied = Assert.IsType<GmActionApplied>(mira.Apply(Craft("Encre", 4)));
        Assert.Contains("aidé par Elora", applied.Note.French);
        Assert.Contains("2 jour(s) de travail", applied.Note.French);
    }

    [Fact]
    public void APotionOfHealing_AsksAnHerbalismKit()
    {
        var error = Character(Mira()).Validate(Craft("Potion de guérison"));
        Assert.Contains("Matériel d’herboriste", error!.French);
    }

    [Fact]
    public void AScroll_IsScribed_FromAPreparedSpell_AtItsLevelsCost()
    {
        var mira = Character(Mira());
        var spell = CharacterEvaluator.Evaluate(mira.Sheet, Catalog).Stats!.Spells.First(s => s.Spell.Level == 1).Spell;
        var applied = Assert.IsType<GmActionApplied>(mira.Apply(Craft($"Parchemin de sort ({spell.Name.French})")));
        Assert.Equal(1, mira.Sheet.Inventory.Count(e => e.ItemId == Crafting.ScrollId(spell.Id)));
        Assert.Equal(Money.Gp(75), mira.Sheet.Purse);
        Assert.Equal(8 * 60, applied.Elapsed);
        // A spell not prepared cannot be scribed.
        Assert.Contains("doit avoir préparé", mira.Validate(Craft("Parchemin de sort (Boule de feu)"))!.French);
    }

    private static GmAction FromScroll(string spell, string target = "soi-même") =>
        GmAction.Create(Srd521GameRules.CastSpell, new { spell, target, mode = "parchemin" });

    [Fact]
    public void AScrollOnTheReadersList_CastsItsSpell_WithoutASlot_ThenCrumbles()
    {
        var sheet = With(SpellActionTests.Mira() with { CurrentHitPoints = 3 }, Crafting.ScrollId("cure-wounds"));
        var mira = Character(sheet);
        var cast = FromScroll("Soins");
        Assert.IsType<GmRollRequired>(mira.Apply(cast));
        var resolution = mira.Roll(cast, new ScriptedRandomSource([8, 8]));
        Assert.Contains("parchemin de sort, sans emplacement", resolution.Detail.French);
        Assert.True(mira.Sheet.CurrentHitPoints > 3);
        Assert.DoesNotContain(mira.Sheet.Inventory, e => e.ItemId == Crafting.ScrollId("cure-wounds"));
        Assert.DoesNotContain(mira.Sheet.ExpendedUses, u => u.Key.StartsWith("spell-slots", StringComparison.Ordinal) && u.Value > 0);

        // Without the scroll, or a spell off the reader's lists.
        Assert.Contains("n’a pas de parchemin de Soins", mira.Validate(cast)!.French);
        var elora = Character(With(MagicTests.Elora(), Crafting.ScrollId("cure-wounds")));
        Assert.Contains("inintelligible", elora.Validate(cast)!.French);
    }

    [Fact]
    public void AScrollAboveTheReadersSlots_AsksAnAbilityCheck_OrTheSpellVanishes()
    {
        // Lesser Restoration (level 2) read by a level 1 Cleric: a Wisdom check, DC 12.
        var mira = Character(With(SpellActionTests.Mira(), Crafting.ScrollId("lesser-restoration"), Crafting.ScrollId("lesser-restoration")));
        var cast = FromScroll("Restauration partielle");
        Assert.IsType<GmRollRequired>(mira.Apply(cast));
        var failed = mira.Roll(cast, new ScriptedRandomSource([1]));
        Assert.False(failed.Success);
        Assert.Contains("le sort s'efface du parchemin", failed.Detail.French);
        Assert.Equal(1, mira.Sheet.Inventory.Count(e => e.ItemId == Crafting.ScrollId("lesser-restoration")));

        var cast2 = mira.Roll(cast, new ScriptedRandomSource([20]));
        Assert.True(cast2.Success);
        Assert.Contains("Sort lancé : Restauration partielle", cast2.Detail.French);
        Assert.DoesNotContain(mira.Sheet.Inventory, e => e.ItemId == Crafting.ScrollId("lesser-restoration"));
    }

    private static GmAction Use(string item, string target) => GmAction.Create(Srd521GameRules.UseItem, new { item, target });

    [Fact]
    public void AFlask_ThrownAtAnObject_DealsItsDamage_ToBeNarrated()
    {
        var pip = Character(With(FightTests.Pip(), "acid", "holy-water", "oil"));
        var acid = Use("Acide", "objet : la serrure");
        var roll = Assert.IsType<GmRollRequired>(pip.Apply(acid));
        Assert.Equal("Lancer : Acide sur la serrure (2d6 acide)", roll.Description.French);
        var resolution = pip.Roll(acid, new ScriptedRandomSource([3, 4]));
        Assert.Contains("Acide lancé sur la serrure", resolution.Detail.French);
        Assert.Contains("7 dégâts d’acide", resolution.Detail.French);
        Assert.Contains("Un objet n'a pas de jet de sauvegarde", resolution.GmReport.French);
        Assert.DoesNotContain(pip.Sheet.Inventory, e => e.ItemId == "acid");

        // Holy Water hurts only Fiends and Undead; Oil covers the object.
        Assert.Contains("sans effet sur un objet", Assert.IsType<GmActionApplied>(pip.Apply(Use("Eau bénite", "objet: la porte"))).Note.French);
        Assert.Contains("les prochains dégâts de feu", Assert.IsType<GmActionApplied>(pip.Apply(Use("Huile", "object: the rope"))).Note.French);
        // At a creature: still an attack.
        Assert.Contains("c'est une attaque", Character(With(FightTests.Pip(), "acid")).Validate(Use("Acide", "le gobelin"))!.French);
    }

    private static GmAction Check(string test, int dc) => GmAction.Create(Srd521GameRules.RequestCheck, new { test, dc, mode = "normal", reason = "guetter" });

    [Fact]
    public void HeroicInspiration_OnRequest_HoldsTheFailedRoll_UntilThePlayerChooses()
    {
        var mira = Character(SpellActionTests.Mira() with { HeroicInspiration = true });
        Assert.Contains("attendra son choix", mira.Command("inspiration ask").French);
        Assert.True(mira.Sheet.AskInspiration);

        var check = Check("Perception", 20);
        var held = mira.Roll(check, new ScriptedRandomSource([2]));
        Assert.True(held.Held);
        Assert.Contains("relancer avec l’Inspiration héroïque ?", held.Detail.French);
        Assert.True(mira.Sheet.HeroicInspiration);
        var choice = mira.PendingChoices!;
        Assert.Equal("Jet raté : Inspiration héroïque ?", choice.Title.French);
        Assert.Equal(2, choice.Next([]).Question!.Options.Count);

        // Reroll: the next confirmation rolls again and spends the Inspiration.
        choice.Apply([["reroll"]]);
        Assert.Null(mira.PendingChoices);
        var rerolled = mira.Roll(check, new ScriptedRandomSource([18]));
        Assert.False(rerolled.Held);
        Assert.True(rerolled.Success);
        Assert.Contains("Inspiration héroïque dépensée, premier jet", rerolled.Detail.French);
        Assert.False(mira.Sheet.HeroicInspiration);

        // Keep the failure (or just confirm): the first result stands, the Inspiration stays.
        var keeper = Character(SpellActionTests.Mira() with { HeroicInspiration = true, AskInspiration = true });
        Assert.True(keeper.Roll(check, new ScriptedRandomSource([2])).Held);
        var kept = keeper.Roll(check, new ScriptedRandomSource());
        Assert.False(kept.Success);
        Assert.False(kept.Held);
        Assert.True(keeper.Sheet.HeroicInspiration);
    }

    /// <summary>A save may lay out the arguments of the action otherwise than the game master's answer did: the roll held for it is found, never rolled again.</summary>
    [Fact]
    public void AHeldRoll_IsFoundAgain_HoweverTheSaveLaysItOut()
    {
        var check = Check("Perception", 20);
        var indented = System.Text.Json.JsonSerializer.Serialize(check.Arguments, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        var again = new GmAction(check.Type, System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(indented));
        var keeper = Character(SpellActionTests.Mira() with { HeroicInspiration = true, AskInspiration = true });
        Assert.True(keeper.Roll(check, new ScriptedRandomSource([2])).Held);
        var older = Character(keeper.Sheet with { HeldRoll = keeper.Sheet.HeldRoll! with { Action = $"{check.Type} {indented}" } });

        // No die to roll: the first result stands.
        Assert.False(keeper.Roll(again, new ScriptedRandomSource()).Held);
        Assert.False(older.Roll(check, new ScriptedRandomSource()).Held);
    }

    private static string Gm(string narration, params object[] actions)
 => System.Text.Json.JsonSerializer.Serialize(new { narration, actions });

    [Fact]
    public async Task TheEngine_WaitsForTheChoice_BeforeTheGmNarratesTheRoll()
    {
        var session = GameSession.Create("g", "G", Srd521GameRules.Instance,
            Srd521GameRules.Instance.CreateCharacter(SpellActionTests.Mira() with { HeroicInspiration = true, AskInspiration = true }), Language.French, 1);
        var provider = new ScriptedProvider(
        [
            Gm("Vous guettez.", new { type = "request_check", test = "Perception", dc = 30, mode = "normal", reason = "guetter" }),
            Gm("Rien en vue."),
        ]);
        var engine = new GameEngine(session, Srd521GameRules.Instance, provider);
        await engine.StartAsync();
        var outcome = await engine.RollAsync();
        // Held: still pending, the GM not asked yet.
        Assert.Single(session.PendingRolls);
        Assert.Single(provider.Requests);
        Assert.NotNull(engine.Character.PendingChoices);
        engine.Choose([["keep"]]);
        outcome = await engine.RollAsync();
        Assert.Empty(session.PendingRolls);
        Assert.Equal(2, provider.Requests.Count);
        Assert.Contains("ÉCHEC", string.Join("\n", provider.Requests[1].Messages.Select(m => m.Content)));
        Assert.Contains(outcome.Outputs, o => o.Text.French == "Rien en vue.");
    }
}
