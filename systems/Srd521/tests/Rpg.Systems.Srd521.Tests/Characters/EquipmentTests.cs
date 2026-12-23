using System.Text.Json;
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

namespace Rpg.Systems.Srd521.Tests.Characters;

public class EquipmentTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();
    private static readonly Srd521GameRules Rules = new(Catalog);

    private static IEnumerable<string> InHand(CharacterSheet sheet) => Equipment.WeaponsInHand(sheet, Catalog).Select(w => w.Id);

    private static bool Equipped(CharacterSheet sheet, string itemId) => sheet.Inventory.Any(e => e.ItemId == itemId && e.Equipped);

    /// <summary>Thorin with a shield and a longsword in the pack.</summary>
    private static CharacterSheet ThorinWithShield()
    {
        var thorin = FightTests.Thorin();
        return thorin with { Inventory = [.. thorin.Inventory, new InventoryEntry("shield"), new InventoryEntry("longsword")] };
    }

    /// <summary>A fight where the character plays first (no enemy attack before their turn).</summary>
    private static Fight FirstTurn(CharacterSheet sheet, string monster, CombatRange range) => Enumerable.Range(1, 100)
        .Select(seed => Fight.Start(Catalog, sheet, [new EnemyGroup(monster, 1, range)], new SeededRandomSource((ulong)seed)))
        .First(f => f.Round == 1 && f.Distance(f.Player, f.Enemies[0]) == range.Feet() && f.Log.All(e => !e.Text.French.Contains(" → Thorin", StringComparison.Ordinal)));

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    [Fact]
    public void ANewCharacter_HoldsTheirBestWeapons()
    {
        var thorin = FightTests.Thorin();
        Assert.Equal(["greatsword"], InHand(thorin));
        Assert.True(Equipped(thorin, "chain-mail"));
        Assert.Equal(CharacterSheet.CurrentVersion, thorin.SheetVersion);
        // Rogue: the shortsword and a dagger, for two-weapon fighting; the other dagger stays in the pack.
        var pip = FightTests.Pip();
        Assert.Equal(["dagger", "shortsword"], InHand(pip).Order());
        Assert.Contains(pip.Inventory, e => e.ItemId == "dagger" && !e.Equipped); // the other daggers stay in the pack
    }

    [Fact]
    public void AWeaponInHand_PutsAwayTheOneHeld_ButALightWeaponStaysNextToAnother()
    {
        var (thorin, note) = Equipment.Equip(FightTests.Thorin(), Catalog, "fléau");
        Assert.Equal(["flail"], InHand(thorin));
        Assert.Equal("Fléau d’armes en main (rangé : Épée à deux mains).", note.French);

        // Pip: shortsword + dagger in hand; the shortsword put away, the second dagger joins the first.
        var pip = Equipment.Unequip(FightTests.Pip(), Catalog, "Épée courte").Sheet;
        Assert.Equal(["dagger"], InHand(pip));
        pip = Equipment.Equip(pip, Catalog, "dagger").Sheet;
        Assert.Equal(["dagger", "dagger"], InHand(pip));
        Assert.Equal(["dagger", "dagger"], InHand(Equipment.Equip(pip, Catalog, "dagger").Sheet)); // one more: still one per hand
        // A non-Light weapon puts both away.
        pip = Equipment.Equip(pip, Catalog, "shortbow").Sheet;
        Assert.Equal(["shortbow"], InHand(pip));
        Assert.DoesNotContain(pip.Inventory, e => e.ItemId == "dagger" && e.Equipped);
        Assert.Single(pip.Inventory, e => e.ItemId == "dagger"); // stacks merged back
    }

    [Fact]
    public void AShield_TakesAHand_AndATwoHandedWeaponNeedsBoth()
    {
        var (thorin, note) = Equipment.Equip(ThorinWithShield(), Catalog, "shield");
        Assert.Empty(InHand(thorin)); // the greatsword is Two-Handed
        Assert.Contains("Épée à deux mains", note.French);
        thorin = Equipment.Equip(thorin, Catalog, "longsword").Sheet;
        Assert.Equal(["longsword"], InHand(thorin));
        Assert.True(Equipped(thorin, "shield"));

        // With a shield, a Versatile weapon is wielded with one hand.
        var fight = Fight.Start(Catalog, thorin, [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)], new SeededRandomSource(1));
        Assert.False(fight.AttacksOf(fight.Player).Single(o => o.Id == "longsword").TwoHandedMelee);
        // In a fight a weapon goes into free hands only: none here.
        var error = Assert.Throws<LocalizedException>(() => fight.Draw("javelin"));
        Assert.Contains("rangez d’abord", error.Text.French);

        // Out of fights, the greatsword takes the shield off.
        var (twoHanded, removed) = Equipment.Equip(thorin, Catalog, "greatsword");
        Assert.Equal(["greatsword"], InHand(twoHanded));
        Assert.False(Equipped(twoHanded, "shield"));
        Assert.Contains("Bouclier", removed.French);
    }

    [Fact]
    public void BodyArmor_ReplacesTheOneWorn_AndOnlyEquippedArmorCounts()
    {
        var thorin = FightTests.Thorin();
        thorin = thorin with { Inventory = [.. thorin.Inventory, new InventoryEntry("leather-armor")] };
        int chainMail = CharacterEvaluator.Evaluate(thorin, Catalog).Stats!.ArmorClass.Total;

        thorin = Equipment.Equip(thorin, Catalog, "Armure de cuir").Sheet;
        Assert.False(Equipped(thorin, "chain-mail"));
        var stats = CharacterEvaluator.Evaluate(thorin, Catalog).Stats!;
        Assert.Equal("leather-armor", stats.EquippedArmor!.Id);
        Assert.True(stats.ArmorClass.Total < chainMail);

        thorin = Equipment.Unequip(thorin, Catalog, "leather-armor").Sheet;
        Assert.Null(CharacterEvaluator.Evaluate(thorin, Catalog).Stats!.EquippedArmor);
        Assert.Throws<LocalizedException>(() => Equipment.Draw(thorin, Catalog, "chain-mail")); // in a fight, only weapons
    }

    [Fact]
    public void Gear_CannotBeEquipped()
    {
        var error = Assert.Throws<LocalizedException>(() => Equipment.Equip(FightTests.Thorin(), Catalog, "dungeoneers-pack-nothing"));
        Assert.Contains("ne possède pas", error.Text.French);
        var pip = FightTests.Pip();
        var gear = pip.Inventory.Select(e => Catalog.Items[e.ItemId]).First(i => i is GearDefinition);
        error = Assert.Throws<LocalizedException>(() => Equipment.Equip(pip, Catalog, gear.Id));
        Assert.Contains("ne s’équipe pas", error.Text.French);
    }

    [Fact]
    public void AnOlderSheet_GetsItsBestWeaponInHand_ButAWeaponPutAwayStaysPutAway()
    {
        var old = FightTests.Thorin() with { SheetVersion = 0 };
        old = old with { Inventory = [.. old.Inventory.Select(e => Catalog.Items[e.ItemId] is WeaponDefinition ? e with { Equipped = false } : e)] };
        var character = (Srd521PlayerCharacter)Rules.CreateCharacter(old);
        Assert.Equal(["greatsword"], InHand(character.Sheet));
        Assert.Equal(CharacterSheet.CurrentVersion, character.Sheet.SheetVersion);

        // A current sheet without a weapon in hand fights with its fists.
        var unarmed = Equipment.Unequip(FightTests.Thorin(), Catalog, "greatsword").Sheet;
        var fight = Fight.Start(Catalog, unarmed, [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)], new SeededRandomSource(1));
        Assert.Equal([AttackOptions.UnarmedStrikeId], fight.AttacksOf(fight.Player).Select(o => o.Id));
        Assert.Contains("Armes rangées", FightCommands.Status(fight).French);
    }

    [Fact]
    public void StoryItems_CanBeWorn_AndTheGmSeesWhatIsEquipped()
    {
        var character = (Srd521PlayerCharacter)Rules.CreateCharacter(FightTests.Thorin());
        character.Apply(GmAction.Create(Srd521GameRules.GiveItem, new { item = "Amulette de lumière", quantity = 1 }));
        Assert.Contains("Sac (non équipé, sans effet) : ", character.Describe().French);

        Assert.Equal("Amulette de lumière équipé.", character.Command("équiper amulette de lumière").French);
        Assert.True(character.Sheet.StoryItems.Single().Equipped);
        var equipped = character.Describe().French.Split('\n').Single(line => line.StartsWith("Équipé : ", StringComparison.Ordinal));
        Assert.Contains("Épée à deux mains (en main)", equipped);
        Assert.Contains("Cotte de mailles (équipé)", equipped);
        Assert.EndsWith("Amulette de lumière", equipped.TrimEnd());
        Assert.DoesNotContain("Fléau", equipped);

        Assert.Equal("Amulette de lumière retiré.", character.Command("unequip Amulette de lumière").French);
        Assert.Throws<LocalizedException>(() => character.Command("danser"));
    }

    [Fact]
    public void TheSheet_OffersToEquip_OutOfFights()
    {
        var character = (Srd521PlayerCharacter)Rules.CreateCharacter(FightTests.Thorin());
        SheetEntry Line(string name) => character.View().Sections.Single(s => s.Title.French == "Équipement").Entries.Single(e => e.Label.French == name);

        Assert.Equal("en main", Line("Épée à deux mains").Value.French);
        Assert.Equal("unequip greatsword", Line("Épée à deux mains").Commands.Single().Command);
        Assert.Equal(("En main", "equip flail"), (Line("Fléau d’armes").Commands.Single().Label.French, Line("Fléau d’armes").Commands.Single().Command));
        Assert.Equal("unequip chain-mail", Line("Cotte de mailles").Commands.Single().Command);
        Assert.Empty(Line("Bourse").Commands);
    }

    [Fact]
    public void InAFight_AWeaponIsDrawnIntoAFreeHand_AndEachHandlingSpendsAManipulation()
    {
        var fight = FirstTurn(FightTests.Thorin(), "ogre", CombatRange.Melee);
        var pc = fight.Player;
        Assert.Equal((1, 0), (fight.ManipulationsLeft, fight.FreeHands));
        Assert.Empty(fight.DrawableAttacksOf(pc)); // both hands hold the greatsword
        var error = Assert.Throws<LocalizedException>(() => fight.Draw("flail"));
        Assert.Contains("rangez d’abord Épée à deux mains", error.Text.French);

        // Putting the greatsword away: the free interaction.
        fight.Stow("greatsword");
        Assert.Equal((0, 2), (fight.ManipulationsLeft, fight.FreeHands));
        Assert.Contains("Thorin (interaction gratuite) : Épée à deux mains rangé.", Text(fight));

        // The flail drawn with the attack: no manipulation spent.
        Assert.Contains(fight.DrawableAttacksOf(pc), o => o.Id == "flail");
        Assert.True(FightCommands.Execute(fight, "attaque 1 dégainer fléau"));
        Assert.Contains("Thorin dégaine Fléau d’armes en attaquant.", Text(fight));
        Assert.Equal(["flail"], fight.WeaponsInHand.Select(w => w.Id));
        Assert.Equal(0, fight.ManipulationsLeft);
        // Nothing left: no manipulation, the action is used.
        Assert.Null(fight.WeaponHandlingCost);
        Assert.Throws<LocalizedException>(() => fight.Draw("javelin"));

        // An attack without drawing leaves its manipulation for later.
        fight = FirstTurn(Equipment.Equip(FightTests.Thorin(), Catalog, "flail").Sheet, "ogre", CombatRange.Melee);
        fight.Attack("flail", fight.Enemies[0].Id);
        Assert.Equal(2, fight.ManipulationsLeft);
        fight.Stow("flail");   // the attack's
        fight.Draw("javelin"); // the free interaction
        Assert.Equal(0, fight.ManipulationsLeft);
        Assert.Contains("Thorin (manipulation de l’attaque) : Fléau d’armes rangé.", Text(fight));
        Assert.Contains("Thorin dégaine (interaction gratuite) : Javeline en main.", Text(fight));
    }

    [Fact]
    public void WithoutManipulations_DrawingTakesTheUtilizeAction()
    {
        var fight = FirstTurn(FightTests.Thorin(), "ogre", CombatRange.Far);
        fight.Stow("greatsword");
        Assert.Equal(HandlingCost.Action, fight.WeaponHandlingCost);
        fight.Draw("javelin");
        Assert.True(fight.Player.ActionUsed);
        Assert.Contains("Thorin dégaine (action Utilisation) : Javeline en main.", Text(fight));
        Assert.Empty(fight.DrawableAttacksOf(fight.Player)); // no attack left to draw with
    }

    [Fact]
    public void TheShield_IsTakenOff_WithTheUtilizeAction()
    {
        var thorin = Equipment.Equip(Equipment.Equip(ThorinWithShield(), Catalog, "shield").Sheet, Catalog, "longsword").Sheet;
        var fight = FirstTurn(thorin, "ogre", CombatRange.Far);
        int ac = fight.Player.ArmorClass;
        Assert.Null(fight.CanDoffShield());
        Assert.True(FightCommands.Execute(fight, "retirer bouclier"));
        Assert.True(fight.Player.ActionUsed);
        Assert.Null(fight.WornShield);
        Assert.Contains("Thorin (action Utilisation) : Bouclier retiré.", Text(fight));
        Assert.Equal(1, fight.ManipulationsLeft); // the free interaction is still there
        Assert.Equal(ac - 2, CharacterEvaluator.Evaluate(fight.ResultingSheet, Catalog).Stats!.ArmorClass.Total);
    }

    [Fact]
    public void InAFight_TheSheetAndTheEnemiesOfferWeaponHandling()
    {
        var character = (Srd521PlayerCharacter)Rules.CreateCharacter(FightTests.Thorin());
        SheetEntry Line(string name) => character.View().Sections.Single(s => s.Title.French == "Équipement").Entries.Single(e => e.Label.French == name);
        var encounter = (Srd521Encounter)character.StartEncounter(
            [GmAction.Create(Srd521GameRules.StartCombat, new { monster = "Combattant gobelin", count = 1, distance = "loin" })], new SeededRandomSource(3));
        Assert.Same(encounter.Fight.Player, encounter.Fight.Current); // monsters play until the character's turn

        var stow = Line("Épée à deux mains").Commands.Single();
        Assert.Equal(("Ranger", "stow greatsword", CommandColor.Green), (stow.Label.French, stow.Command, stow.Color));
        Assert.StartsWith("Manipulation : ", stow.Hint!.French);
        Assert.Empty(Line("Fléau d’armes").Commands);     // no free hand
        Assert.Empty(Line("Cotte de mailles").Commands);  // armor is not changed in a fight

        Assert.True(encounter.Act(stow.Command));
        var draw = Line("Fléau d’armes").Commands.Single();
        Assert.Equal(("Dégainer", "draw flail", CommandColor.Orange), (draw.Label.French, draw.Command, draw.Color));
        Assert.StartsWith("Action : Utilisation : ", draw.Hint!.French);

        // The goblin is far: the javelin can be drawn and thrown.
        var goblin = encounter.View.Commands[0];
        var throwJavelin = goblin.Commands.Single(c => c.Label.French == "Dégainer et attaquer : Javeline (lancer)");
        Assert.Equal(("attack 1 draw javelin-thrown", CommandColor.Orange), (throwJavelin.Command, throwJavelin.Color));
        Assert.True(encounter.Act(throwJavelin.Command));
        Assert.Contains("Thorin dégaine Javeline en attaquant.", string.Join("\n", encounter.TakeNewLines().Select(l => l.Text.French)));
        // Thrown, the javelin left the hand: it is picked up after the fight.
        Assert.DoesNotContain(character.Sheet.Inventory, e => e.ItemId == "javelin" && e.Equipped);
        Assert.Equal(7, character.Sheet.Inventory.Single(e => e.ItemId == "javelin").Quantity);
        Assert.Equal(1, character.Sheet.SpentInFight["thrown:javelin"]);
    }

    [Fact]
    public void Ammunition_IsSpentPieceByPiece_AndHalfOfItIsRecoveredAfterTheFight()
    {
        var pip = FightTests.Pip();
        pip = pip with { Inventory = [.. pip.Inventory.Where(e => e.ItemId != "arrows"), new InventoryEntry("arrows", 2)], ItemUsesSpent = new Dictionary<string, int> { ["arrows"] = 18 } };
        var arrows = (GearDefinition)Catalog.Items["arrows"];
        Assert.Equal(22, Ammunition.Left(pip, arrows));
        var shot = new AttackOption
        {
            Id = "shortbow", Name = new("Arc court", "Shortbow"), Melee = false, BuildTest = () => throw new InvalidOperationException(),
            DamageBonus = 0, DamageType = DamageType.Piercing, AmmunitionId = "arrows",
        };
        for (int i = 0; i < 5; i++)
            pip = Ammunition.Spend(pip, Catalog, shot);
        // The quiver being used emptied after two arrows; three were shot from the next one.
        Assert.Equal(1, pip.Inventory.Single(e => e.ItemId == "arrows").Quantity);
        Assert.Equal(17, Ammunition.Left(pip, arrows));
        Assert.Equal(5, pip.SpentInFight["arrows"]);

        var (kept, note) = Ammunition.Recover(pip, Catalog, heldTheField: true);
        Assert.Equal(19, Ammunition.Left(kept, arrows));
        Assert.Empty(kept.SpentInFight);
        Assert.Contains("Flèches (20) : 5 tirée(s), 2 récupérée(s)", note!.French);

        // Fleeing, nothing is picked up.
        var (fled, lost) = Ammunition.Recover(pip, Catalog, heldTheField: false);
        Assert.Equal(17, Ammunition.Left(fled, arrows));
        Assert.Contains("5 tirée(s), 0 récupérée(s)", lost!.French);
    }

    [Fact]
    public void GiveItem_RefusesExperienceAndMoney_ButNotAnItemNamedAfterThem()
    {
        var character = (Srd521PlayerCharacter)Rules.CreateCharacter(FightTests.Pip());
        LocalizedText? Given(string item) => character.Validate(GmAction.Create(Srd521GameRules.GiveItem, new { item, quantity = 25 }));

        // Gemma 4 12B, 2026-12-04: "XP" ×25 handed to the companion besides award_xp.
        Assert.Contains("award_xp", Given("XP")!.English);
        Assert.Contains("award_xp", Given("points d'expérience")!.French);
        Assert.Contains("give_money", Given("Gold pieces")!.English);
        Assert.Contains("give_money", Given("po")!.French);
        Assert.Contains("give_money", Given("pièces d'or")!.French);

        Assert.Null(Given("Gold Ring"));
        Assert.Null(Given("Oak-Leaf Chalice"));
        Assert.Null(Given("Bourse de pièces anciennes"));
    }

    [Fact]
    public void Ammunition_IsFoundOrGivenAwayByThePiece_OrByTheBundleWhenNamedSo()
    {
        var pip = FightTests.Pip();
        var character = (Srd521PlayerCharacter)Rules.CreateCharacter(pip with
        {
            Inventory = [.. pip.Inventory.Where(e => e.ItemId != "arrows"), new InventoryEntry("arrows", 1)], ItemUsesSpent = new Dictionary<string, int> { ["arrows"] = 3 },
        });
        var arrows = (GearDefinition)Catalog.Items["arrows"];
        Assert.Equal(17, Ammunition.Left(character.Sheet, arrows));

        // Twelve arrows found: 29, a full quiver and one with 9.
        var found = Assert.IsType<GmActionApplied>(character.Apply(GmAction.Create(Srd521GameRules.GiveItem, new { item = "flèches", quantity = 12 })));
        Assert.Equal("Objet obtenu : Flèches ×12 (29 en tout)", found.Note.French);
        Assert.Equal(29, Ammunition.Left(character.Sheet, arrows));
        Assert.Equal(2, character.Sheet.Inventory.Single(e => e.ItemId == "arrows").Quantity);
        Assert.Equal("Flèches", Assert.Single(found.ItemsGained).Name.French);

        // A quiver named by its full name holds 20.
        character.Apply(GmAction.Create(Srd521GameRules.GiveItem, new { item = "Arrows (20)", quantity = 1 }));
        Assert.Equal(49, Ammunition.Left(character.Sheet, arrows));

        // Given away by the piece; no more than owned.
        Assert.Null(character.Validate(GmAction.Create(Srd521GameRules.TakeItem, new { item = "flèche", quantity = 49 })));
        Assert.NotNull(character.Validate(GmAction.Create(Srd521GameRules.TakeItem, new { item = "flèche", quantity = 50 })));
        Assert.Equal("Flèches", character.Release("flèches", 40).French);
        Assert.Equal(9, Ammunition.Left(character.Sheet, arrows));
        Assert.Equal(1, character.Sheet.Inventory.Single(e => e.ItemId == "arrows").Quantity);
        character.Release("flèches", 9);
        Assert.DoesNotContain(character.Sheet.Inventory, e => e.ItemId == "arrows");
        Assert.False(character.Sheet.ItemUsesSpent.ContainsKey("arrows"));

        // Picked up again from where they were left.
        Assert.Equal("Flèches", character.Receive("Flèches", 9).French);
        Assert.Equal(9, Ammunition.Left(character.Sheet, arrows));
    }

    [Fact]
    public void AThrownWeapon_ComesBackAfterAFightWon_InHandWhenTheHandsAreEmpty()
    {
        var thorin = FightTests.Thorin();
        thorin = Equipment.Equip(thorin, Catalog, "javelin").Sheet;
        var option = new AttackOption
        {
            Id = "javelin-thrown", Name = new("Javeline (lancer)", "Javelin (thrown)"), Melee = false, BuildTest = () => throw new InvalidOperationException(),
            DamageBonus = 0, DamageType = DamageType.Piercing, ThrownWeaponId = "javelin",
        };
        var thrown = Ammunition.Spend(thorin, Catalog, option);
        Assert.Empty(InHand(thrown));
        Assert.Equal(7, thrown.Inventory.Where(e => e.ItemId == "javelin").Sum(e => e.Quantity));

        var (back, note) = Ammunition.Recover(thrown, Catalog, heldTheField: true);
        Assert.Equal(8, back.Inventory.Where(e => e.ItemId == "javelin").Sum(e => e.Quantity));
        Assert.NotEmpty(InHand(back));
        Assert.Contains("Javeline : 1 ramassée(s)", note!.French);
        Assert.Contains("Javeline : 1 perdue(s)", Ammunition.Recover(thrown, Catalog, heldTheField: false).Note!.French);
    }

    [Fact]
    public void TheEngine_RunsCharacterCommands_WithoutTheGm_AndReplaysThem()
    {
        var session = GameSession.Create("g", "G", Rules, Rules.CreateCharacter(FightTests.Thorin()), Language.French, 1);
        var engine = new GameEngine(session, Rules, new ScriptedProvider([]));

        var outcome = engine.CharacterCommand("equip flail");
        Assert.Equal("Fléau d’armes en main (rangé : Épée à deux mains).", outcome.Outputs.Single().Text.French);
        var saved = session.Character.Deserialize<CharacterSheet>(CharacterSheetJson.Options)!;
        Assert.Equal(["flail"], InHand(saved));
        Assert.Contains(GameHistory.Replay(session), o => o.Text.French.StartsWith("Fléau d’armes en main", StringComparison.Ordinal));

        Assert.Throws<LocalizedException>(() => engine.CharacterCommand("equip chain-mail")); // already worn: nothing changes
        Assert.Single(session.Log.OfType<CharacterCommanded>());
    }

    [Fact]
    public void TheAutomaticTurn_PutsAwayItsWeapon_ForOneThatReaches_AFarEnemy()
    {
        var fight = FirstTurn(FightTests.Thorin(), "goblin-warrior", CombatRange.Far);
        CombatTactics.PlayPlayerTurn(fight);
        var log = Text(fight);
        Assert.Contains("Thorin (interaction gratuite) : Épée à deux mains rangé.", log);
        Assert.Contains("en attaquant.", log);
        Assert.DoesNotContain("greatsword", fight.WeaponsInHand.Select(w => w.Id));
    }
}
