using Rpg.AI;
using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Combat;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>Consumables: potions, Antitoxin, Basic Poison, Healer's Kit outside fights; drinking and throwing flasks in fights.</summary>
public class ConsumableTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static CharacterSheet With(CharacterSheet sheet, params (string Id, int Quantity)[] items) =>
        sheet with { Inventory = [.. sheet.Inventory, .. items.Select(i => new InventoryEntry(i.Id, i.Quantity))] };

    private static int Count(CharacterSheet sheet, string itemId) => sheet.Inventory.Where(e => e.ItemId == itemId).Sum(e => e.Quantity);

    private static Srd521PlayerCharacter Character(CharacterSheet sheet) => (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(sheet);

    private static GmAction Use(string item, string target = "soi-même") => GmAction.Create(Srd521GameRules.UseItem, new { item, target });

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    [Fact]
    public void Catalog_HasTheConsumables_FoundByTheirOfficialNamesAndAliases()
    {
        Assert.Equal("potion-of-healing", Consumables.FindInCatalog(Catalog, "Potion de guérison")!.Id);
        Assert.Equal("potion-of-healing", Consumables.FindInCatalog(Catalog, "potion de soins")!.Id);
        Assert.Equal("potion-of-healing-greater", Consumables.FindInCatalog(Catalog, "Potion of Healing (Greater)")!.Id);
        Assert.Equal("antitoxin", Consumables.FindInCatalog(Catalog, "Antidote")!.Id);
        Assert.Equal("alchemists-fire", Consumables.FindInCatalog(Catalog, "Feu grégeois")!.Id);
        Assert.Equal("holy-water", Consumables.FindInCatalog(Catalog, "fiole d'eau bénite")!.Id);
        Assert.IsType<HealItemUse>(((GearDefinition)Catalog.Items["potion-of-healing-supreme"]).Use);
        Assert.Equal(10, ((GearDefinition)Catalog.Items["healers-kit"]).Use!.Uses);
    }

    [Fact]
    public void GivenPotion_IsTheCatalogPotion_AndAnOldStoryPotionIsAdopted()
    {
        var mira = Character(SpellActionTests.Mira());
        mira.Apply(GmAction.Create(Srd521GameRules.GiveItem, new { item = "Potion de soins", quantity = 2 }));
        Assert.Equal(2, Count(mira.Sheet, "potion-of-healing"));
        Assert.DoesNotContain(mira.Sheet.StoryItems, i => i.Name.Contains("Potion"));

        var old = Character(SpellActionTests.Mira() with { StoryItems = [new StoryItem("Potion de soins"), new StoryItem("Lettre scellée")] });
        Assert.Equal(1, Count(old.Sheet, "potion-of-healing"));
        Assert.Equal(["Lettre scellée"], old.Sheet.StoryItems.Select(i => i.Name));
    }

    [Fact]
    public void UseItem_Potion_IsAPendingRoll_ThatHealsAndUsesThePotionUp()
    {
        var mira = Character(With(SpellActionTests.Mira(), ("potion-of-healing", 1)) with { CurrentHitPoints = 2 });
        var result = mira.Apply(Use("Potion de soins"));
        var roll = Assert.IsType<GmRollRequired>(result);
        Assert.Equal("Potion de guérison (2d4+2)", roll.Description.French);
        Assert.Equal(1, Count(mira.Sheet, "potion-of-healing"));

        var resolution = mira.Roll(Use("Potion de soins"), new ScriptedRandomSource([3, 1]));
        Assert.Equal("Potion de guérison : 2d4+2 : [3, 1] + 2 = 6 → +6 PV (8/10).", resolution.Detail.French);
        Assert.Equal(8, mira.Sheet.CurrentHitPoints);
        Assert.Equal(0, Count(mira.Sheet, "potion-of-healing"));

        // Nothing left to drink; at full Hit Points a potion would be wasted.
        Assert.NotNull(mira.Validate(Use("potion")));
        var full = Character(With(SpellActionTests.Mira(), ("potion-of-healing", 1)));
        Assert.Contains("déjà tous ses points de vie", full.Validate(Use("potion"))!.French);
    }

    [Fact]
    public void SheetButton_DrinksThePotion_WithTheGameDice()
    {
        var mira = Character(With(SpellActionTests.Mira(), ("potion-of-healing", 2)) with { CurrentHitPoints = 1 });
        var line = mira.View().Sections.Single(s => s.Title.English == "Equipment").Entries.Single(e => e.Label.English == "Potion of Healing");
        var command = Assert.Single(line.Commands);
        Assert.Equal(("Boire", "use potion-of-healing"), (command.Label.French, command.Command));

        var note = mira.Command(command.Command, new ScriptedRandomSource([4, 4]));
        Assert.Equal("Potion de guérison : 2d4+2 : [4, 4] + 2 = 10 → +9 PV (10/10).", note.French);
        Assert.Equal(1, Count(mira.Sheet, "potion-of-healing"));
        // At full Hit Points, no button.
        Assert.Empty(mira.View().Sections.Single(s => s.Title.English == "Equipment").Entries.Single(e => e.Label.English == "Potion of Healing").Commands);
    }

    [Fact]
    public void Antitoxin_GivesAdvantageOnSavesAgainstPoison_UntilARest()
    {
        var mira = Character(With(SpellActionTests.Mira(), ("antitoxin", 1)));
        Assert.IsType<GmActionApplied>(mira.Apply(Use("Antidote")));
        Assert.Equal([Consumables.AntitoxinEffect], mira.Sheet.ItemEffects);
        Assert.Contains("Effets d’objets : Antidote", mira.Describe().French);

        var save = GmAction.Create(Srd521GameRules.RequestSave, new { ability = "Constitution", dc = 12, against = "Empoisonné", mode = "normal" });
        Assert.Contains("Antidote", mira.Roll(save, new ScriptedRandomSource([4, 15])).Detail.French);

        var rested = Rests.ShortRest(CharacterEvaluator.Evaluate(mira.Sheet, Catalog).Stats!, new ScriptedRandomSource([]));
        Assert.Empty(rested.Sheet.ItemEffects);
    }

    [Fact]
    public void HealersKit_StabilizesAnotherCreature_TenTimes()
    {
        var mira = Character(With(SpellActionTests.Mira(), ("healers-kit", 1)));
        Assert.Contains("autre créature", mira.Validate(Use("Trousse de soins"))!.French);
        var note = ((GmActionApplied)mira.Apply(Use("Trousse de soins", "le garde blessé"))).Note.French;
        Assert.Equal("Trousse de soins : le garde blessé est stabilisé (0 point de vie, plus de jets de sauvegarde contre la mort) — 9 utilisation(s) restante(s).", note);
        Assert.Equal(1, Count(mira.Sheet, "healers-kit"));
        Assert.Contains("9/10 utilisations", mira.View().Sections.Single(s => s.Title.English == "Equipment").Entries.Single(e => e.Label.English == "Healer’s Kit").Value.French);
        for (int i = 0; i < 9; i++)
            mira.Apply(Use("healers-kit", "le garde blessé"));
        Assert.Equal(0, Count(mira.Sheet, "healers-kit"));
    }

    [Fact]
    public void ThrownFlask_OutsideAFight_IsAnAttack()
    {
        var mira = Character(SpellActionTests.Mira()); // the Priest's Pack has Holy Water
        Assert.Contains("start_combat", mira.Validate(Use("Eau bénite", "le zombi"))!.French);
    }

    [Fact]
    public void BasicPoison_CoatsTheWeaponInHand()
    {
        var pip = Character(With(FightTests.Pip(), ("basic-poison", 2)));
        Assert.IsType<GmActionApplied>(pip.Apply(Use("Poison standard")));
        Assert.Contains(Consumables.WeaponPoisonEffect, pip.Sheet.ItemEffects);
        Assert.Contains("déjà enduite", pip.Validate(Use("Poison standard"))!.French);
        Assert.Equal(1, Count(pip.Sheet, "basic-poison"));
    }

    [Fact]
    public void MissedIntent_APotionDrunkInTheInput_WithoutUseItem()
    {
        var mira = Character(With(SpellActionTests.Mira(), ("potion-of-healing", 1)) with { CurrentHitPoints = 3 });
        GmIntent[] drink = [new("boire ma potion", GmIntent.Use)];
        var nudge = mira.MissedIntent(drink, [], []);
        Assert.Contains("use_item", nudge!.French);
        Assert.Null(mira.MissedIntent(drink, [Use("Potion de guérison")], []));
        Assert.Null(mira.MissedIntent(drink, [], ["boire ma potion"]));
        Assert.Null(mira.MissedIntent([new("regarder ma potion", GmIntent.Search)], [], []));
    }

    [Fact]
    public void MissedIntent_WhatTheEngineRefused_IsNotAskedForAgain()
    {
        var mira = Character(With(SpellActionTests.Mira(), ("potion-of-healing", 1)));
        GmIntent[] drink = [new("boire ma potion", GmIntent.Use)];
        Assert.NotNull(mira.MissedIntent(drink, [], []));
        Assert.Null(mira.MissedIntent(drink, [], [], refused: [Use("Potion de guérison")]));
        // Another item refused, or a fight: the potion is still forgotten.
        Assert.NotNull(mira.MissedIntent(drink, [], [], refused: [Use("Antidote"), GmAction.Create(Srd521GameRules.StartCombat, new { })]));
        // A spell without a slot left.
        GmIntent[] heal = [new("lancer Soins sur Bob", GmIntent.Cast)];
        var cast = GmAction.Create(Srd521GameRules.CastSpell, new { spell = "Soins" });
        Assert.NotNull(mira.MissedIntent(heal, [], []));
        Assert.Null(mira.MissedIntent(heal, [], [], refused: [cast]));
    }

    /// <summary>
    /// A potion at full Hit Points, seen in every bench game of 2026-12-28: refused by the engine, taken out as told, then asked
    /// for by the net, until the GM told that it was drunk.
    /// </summary>
    [Fact]
    public async Task InAGame_APotionThatWouldBeWasted_IsRefusedOnce_ThenLeftAlone()
    {
        var session = GameSession.Create("mira", "Mira", Srd521GameRules.Instance,
            Srd521GameRules.Instance.CreateCharacter(With(SpellActionTests.Mira(), ("potion-of-healing", 1))), Language.French, 1, "Une chapelle.");
        var provider = new ScriptedProvider([
            """{ "narration": "La chapelle.", "actions": [] }""",
            """{ "narration": "Vous buvez.", "actions": [{ "type": "use_item", "item": "Potion de guérison", "target": "soi-même" }] }""",
            """{ "narration": "Vous n'êtes pas blessée : la fiole reste bouchée.", "actions": [] }""",
        ]);
        var engine = new GameEngine(session, Srd521GameRules.Instance, provider);
        await engine.StartAsync();
        await engine.PlayAsync("Je bois ma potion.");

        Assert.Equal(0, provider.RemainingResponses);
        Assert.Contains("perdue", Assert.Single(Assert.Single(session.Log.OfType<GmAnswerRejected>()).Errors));
    }

    // ───────────── Fights ─────────────

    [Fact]
    public void Fight_DrinkingAPotion_IsABonusAction()
    {
        var sheet = With(FightTests.Thorin(), ("potion-of-healing", 1)) with { CurrentHitPoints = 4 };
        var fight = Fight.Start(Catalog, sheet, [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], new ScriptedRandomSource([12, 7, 2, 3]));
        Assert.Contains("Consommables : Huile ×2, Trousse de soins, Potion de guérison", FightCommands.Status(fight).French);

        FightCommands.Execute(fight, "boire potion");
        Assert.True(fight.Player.BonusActionUsed);
        Assert.Equal(11, fight.Player.HitPoints);
        Assert.Contains("Thorin — Potion de guérison : 2d4+2 : [2, 3] + 2 = 7 → +7 PV (11/13).", Text(fight));
        Assert.Equal(0, Count(fight.ResultingSheet, "potion-of-healing"));
        Assert.NotNull(fight.CanUseItem("potion-of-healing"));
    }

    [Fact]
    public void Fight_ThrowingAcid_ReplacesAnAttack_DexteritySaveOrDamage()
    {
        // Thorin (Dex +1, PB +2: DC 11) holds his greatsword in one hand to throw.
        var sheet = With(FightTests.Thorin(), ("acid", 2));
        var fight = Fight.Start(Catalog, sheet, [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)], new ScriptedRandomSource([12, 7, 2, 3, 4]));
        FightCommands.Execute(fight, "jeter acide 1");
        var text = Text(fight);
        Assert.Contains("Thorin lance Acide sur Combattant gobelin (DD 11).", text);
        Assert.Contains("2d6 [3, 4] = 7 acide", text);
        Assert.Equal(3, fight.Enemies[0].HitPoints);
        Assert.True(fight.Player.ActionUsed);
        Assert.Equal(1, Count(fight.ResultingSheet, "acid"));
        Assert.NotNull(fight.CanThrowItem("acid", fight.Enemies[0].Id)); // the action is spent
    }

    [Fact]
    public void Fight_Throwing_NeedsAFreeHand_AndAnEnemyWithinReach()
    {
        // Mira: mace and shield in hand.
        var mira = With(SpellActionTests.Mira(), ("acid", 1));
        var fight = Fight.Start(Catalog, mira, [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], new ScriptedRandomSource([20, 1]));
        Assert.Contains("main libre", fight.CanThrowItem("acid", null)!.French);

        var far = Fight.Start(Catalog, With(FightTests.Thorin(), ("acid", 1)), [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], new ScriptedRandomSource([20, 1]));
        Assert.Contains("hors de portée", far.CanThrowItem("acid", null)!.French);
    }

    [Fact]
    public void Fight_HolyWater_HurtsOnlyFiendsAndUndead()
    {
        var sheet = With(FightTests.Thorin(), ("holy-water", 2));
        var goblin = Fight.Start(Catalog, sheet, [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)], new ScriptedRandomSource([12, 7, 2]));
        FightCommands.Execute(goblin, "throw holy-water 1");
        Assert.Contains("n’est pas Fiélon ni Mort-vivant : sans effet", Text(goblin));

        var zombie = Fight.Start(Catalog, sheet, [new EnemyGroup("zombie", 1, CombatRange.Melee)], new ScriptedRandomSource([12, 1, 2, 5, 6]));
        FightCommands.Execute(zombie, "lancer eau bénite 1");
        Assert.Contains("2d8 [5, 6] = 11 radiants", Text(zombie));
        Assert.Equal(zombie.Enemies[0].MaxHitPoints - 11, zombie.Enemies[0].HitPoints);
    }

    [Fact]
    public void Fight_AlchemistsFire_SetsAlight_UntilAThinkingFoePutsItOut()
    {
        var sheet = With(FightTests.Thorin(), ("alchemists-fire", 1));
        // Initiative, save 2 (failed), 1d4 = 2; the goblin's turn: burning 1d4 = 3, then it rolls on the ground.
        var fight = Fight.Start(Catalog, sheet, [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)], new ScriptedRandomSource([12, 7, 2, 2, 3]));
        FightCommands.Execute(fight, "jeter feu grégeois");
        Assert.Contains("prend feu", Text(fight));
        FightCommands.Execute(fight, "fin");
        var text = Text(fight);
        Assert.Contains("Embrasement 1d4 [3] = 3 feu", text);
        Assert.Contains("se jette au sol et se roule pour éteindre les flammes (À terre)", text);
        Assert.Equal(5, fight.Enemies[0].HitPoints);
        Assert.Equal(fight.Player, fight.Current);
    }

    [Fact]
    public void Fight_Oil_ThenFire_Deals5FireMore()
    {
        var sheet = With(FightTests.Thorin(), ("oil", 1), ("alchemists-fire", 1));
        // Oil: save 2 (failed). The goblin misses (natural 1). Fire: save 2 (failed), 1d4 = 2, the oil burns: 5 more.
        var fight = Fight.Start(Catalog, sheet, [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)], new ScriptedRandomSource([12, 7, 2, 1, 2, 2]));
        FightCommands.Execute(fight, "jeter huile");
        Assert.Contains("couvert d’huile", Text(fight));
        // Saved with the fight.
        var saved = Fight.Restore(Catalog, fight.Save(), new ScriptedRandomSource([1, 2, 2]));
        Assert.Equal(11, saved.Enemies[0].OiledUntilRound);
        FightCommands.Execute(saved, "fin");
        FightCommands.Execute(saved, "jeter feu grégeois");
        Assert.Contains("Huile enflammée 5", Text(saved));
        Assert.Equal(3, saved.Enemies[0].HitPoints);
    }

    [Fact]
    public void Fight_BasicPoison_AddsPoisonDamageToTheNextHit_ThenIsGone()
    {
        var sheet = With(FightTests.Pip(), ("basic-poison", 1));
        var fight = Fight.Start(Catalog, sheet, [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)], new SeededRandomSource(5));
        FightCommands.Execute(fight, "enduire");
        Assert.True(Consumables.HasEffect(fight.ResultingSheet, Consumables.WeaponPoisonEffect));
        for (int i = 0; i < 20 && !fight.IsOver && Consumables.HasEffect(fight.ResultingSheet, Consumables.WeaponPoisonEffect); i++)
        {
            if (fight.Current == fight.Player && !fight.Player.ActionUsed)
                FightCommands.Execute(fight, "attaque 1");
            else
                FightCommands.Execute(fight, "fin");
        }
        Assert.False(Consumables.HasEffect(fight.ResultingSheet, Consumables.WeaponPoisonEffect));
        Assert.Contains("Poison standard 1d4", Text(fight));
    }

    [Fact]
    public void Fight_Buttons_ThrowAtEachEnemy_AndDrink()
    {
        var sheet = With(FightTests.Thorin(), ("acid", 1), ("potion-of-healing", 1)) with { CurrentHitPoints = 5 };
        var character = Character(sheet);
        var encounter = (Srd521Encounter)character.StartEncounter([GmAction.Create(Srd521GameRules.StartCombat,
            new { monster = "Combattant gobelin", count = 1, distance = "au contact", surprise = "aucune" })], new ScriptedRandomSource([12, 7]));
        var commands = encounter.View.Commands.SelectMany(g => g.Commands).ToList();
        var thrown = commands.Single(c => c.Command == "throw acid 1");
        Assert.Equal(CommandColor.Orange, thrown.Color);
        var drink = commands.Single(c => c.Command == "use potion-of-healing");
        Assert.Equal((CommandColor.Green, "Boire : Potion de guérison (×1)"), (drink.Color, drink.Label.French));
        // The sheet offers the same Bonus Action.
        var line = character.View().Sections.Single(s => s.Title.English == "Equipment").Entries.Single(e => e.Label.English == "Potion of Healing");
        Assert.Equal("use potion-of-healing", Assert.Single(line.Commands).Command);
    }

    [Fact]
    public void AutoTurn_DrinksAPotion_WhenLow()
    {
        var sheet = With(FightTests.Pip(), ("potion-of-healing", 1)) with { CurrentHitPoints = 3 };
        var fight = Fight.Start(Catalog, sheet, [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], new SeededRandomSource(1));
        Assert.Equal(fight.Player, fight.Current);
        CombatTactics.PlayPlayerTurn(fight);
        Assert.Contains("Pip — Potion de guérison", Text(fight));
        Assert.Equal(0, Count(fight.ResultingSheet, "potion-of-healing"));
    }
}
