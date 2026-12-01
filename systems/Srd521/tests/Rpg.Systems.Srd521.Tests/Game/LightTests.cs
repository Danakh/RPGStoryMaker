using System.Text.Json;
using Rpg.AI;
using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Combat;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>Light and sight: light sources in hand or on the ground, what the GM is told, checks and fights in the dark.</summary>
public class LightTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    /// <summary>Mira (human cleric, no Darkvision; mace and shield in hand) with two torches in her pack.</summary>
    private static CharacterSheet Mira()
    {
        var mira = SpellActionTests.Mira();
        return mira with { Inventory = [.. mira.Inventory, new InventoryEntry("torch", 2)] };
    }

    private static Srd521PlayerCharacter Character(CharacterSheet sheet) => (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(sheet);

    private static bool Held(CharacterSheet sheet, string itemId) => sheet.Inventory.Any(e => e.ItemId == itemId && e.Equipped);

    private static int Torches(CharacterSheet sheet) =>
        sheet.Inventory.Concat(sheet.Ground).Where(e => e.ItemId == "torch").Sum(e => e.Quantity);

    private static GmAction LightSource(string item, string state) => GmAction.Create(Srd521GameRules.LightSource, new { item, state });

    [Fact]
    public void Darkvision_SeesDarknessAsDimLight_WithinItsRange_AndLightsShedBrightThenDimLight()
    {
        Assert.Equal(LightLevel.Dim, Vision.Seen(LightLevel.Darkness, 60, 30));
        Assert.Equal(LightLevel.Darkness, Vision.Seen(LightLevel.Darkness, 60, 90));
        Assert.Equal(LightLevel.Bright, Vision.Seen(LightLevel.Dim, 60, 5));
        Assert.Equal(LightLevel.Darkness, Vision.Seen(LightLevel.Darkness, 0, 0));
        Assert.False(Vision.CanSee(LightLevel.Darkness, 0, 5));

        CarriedLight[] torch = [new(new("Torche", "Torch"), new LightEmission(20, 20), Held: true)];
        Assert.Equal(LightLevel.Bright, Vision.LightAt(LightLevel.Darkness, torch, 5));
        Assert.Equal(LightLevel.Dim, Vision.LightAt(LightLevel.Darkness, torch, 30));
        Assert.Equal(LightLevel.Darkness, Vision.LightAt(LightLevel.Darkness, torch, 60));
        Assert.Equal(LightLevel.Bright, Vision.LightAt(LightLevel.Bright, [], 60));
    }

    [Fact]
    public void ATorch_TakesAHand_AndIsSetDownLitWhenRemoved_ThenPickedUpAgain()
    {
        var mira = Mira();
        Assert.True(Held(mira, "mace") && Held(mira, "shield"));

        var (lit, note) = Equipment.Equip(mira, Catalog, "torche");
        Assert.Equal("Torche en main, allumée (rangé : Masse d’armes).", note.French);
        Assert.True(Held(lit, "torch") && Held(lit, "shield"));
        Assert.False(Held(lit, "mace"));
        Assert.Equal(0, Equipment.FreeHands(lit, Catalog));
        Assert.Contains(Vision.Lights(lit, Catalog), l => l.Held && l.Light is { Bright: 20, Dim: 20, Minutes: 60 });

        // Removing it sets it down on the ground, still lit; the other torch stays in the pack.
        var (down, dropped) = Equipment.Unequip(lit, Catalog, "torch");
        Assert.Equal("Torche posée au sol, allumée : elle éclaire toujours les alentours.", dropped.French);
        Assert.Equal(new InventoryEntry("torch"), Assert.Single(down.Ground));
        Assert.False(Held(down, "torch"));
        Assert.Contains(Vision.Lights(down, Catalog), l => !l.Held);
        Assert.Equal(2, Torches(down));

        // Equipping a torch again picks the lit one up.
        var (again, picked) = Equipment.Equip(down, Catalog, "torch");
        Assert.StartsWith("Ramassée : Torche en main, allumée", picked.French);
        Assert.Empty(again.Ground);
        Assert.True(Held(again, "torch"));
        Assert.Equal(2, Torches(again));
    }

    [Fact]
    public void ATwoHandedWeapon_SetsTheTorchDown()
    {
        var thorin = FightTests.Thorin();
        thorin = thorin with { Inventory = [.. thorin.Inventory, new InventoryEntry("torch")] };
        Assert.True(Held(thorin, "greatsword"));

        var (lit, note) = Equipment.Equip(thorin, Catalog, "torch");
        Assert.Contains("rangé : Épée à deux mains", note.French);
        var (armed, armedNote) = Equipment.Equip(lit, Catalog, "greatsword");
        Assert.Equal("Épée à deux mains en main (posé au sol, allumé : Torche).", armedNote.French);
        Assert.True(Held(armed, "greatsword"));
        Assert.Equal("torch", Assert.Single(armed.Ground).ItemId);
    }

    [Fact]
    public void InDarkness_WithoutLight_TheGmIsToldTheCharacterSeesNothing_UntilATorchIsLit()
    {
        var mira = Character(Mira());
        Assert.DoesNotContain("Vision :", mira.Describe().French);
        Assert.Equal(LocalizedText.Empty, mira.Situation);

        mira.Perceive(new Surroundings("crypt", LightLevel.Darkness));
        var sheet = mira.Describe().French;
        Assert.Contains("Vision : Ténèbres ici", sheet);
        Assert.Contains("il ne voit RIEN", sheet);
        Assert.Contains("dans son sac : Lampe, Torche (à allumer : light_source)", sheet);
        Assert.Contains("ne voit rien", mira.Situation.French);
        Assert.Contains(mira.View().Stats, s => s.Label.French == "Lumière" && s.Value.French == "Ténèbres");

        Assert.Equal("Torche en main, allumée (rangé : Masse d’armes).", mira.Command("équiper torche").French);
        sheet = mira.Describe().French;
        Assert.Contains("Torche : Lumière vive sur 6 m, Lumière faible sur 6 m de plus", sheet);
        Assert.Contains("il voit normalement autour de lui, rien au-delà de 12 m", sheet);
        Assert.Contains("Torche (en main, allumée, encore 1 h)", sheet);
        Assert.Equal(LocalizedText.Empty, mira.Situation);
    }

    [Fact]
    public void ACompanionsLight_LightsTheCharacterToo_AndTheTileShowsWhatTheCharacterSees()
    {
        var hero = Character(Mira() with { Name = "Elsa" });
        var mira = Character(Mira());
        _ = new Srd521Party(new Party(hero, [new PartyMember("mira", mira)]));
        hero.Perceive(new Surroundings("crypt", LightLevel.Darkness));
        mira.Perceive(new Surroundings("crypt", LightLevel.Darkness));
        Assert.Contains("ne voit rien", hero.Situation.French);

        Assert.IsType<GmActionApplied>(mira.Apply(LightSource("torche", "allumée en main")));
        Assert.Equal(LocalizedText.Empty, hero.Situation);
        Assert.Contains("Torche (Mira) : Lumière vive sur 6 m", hero.Describe().French);
        var tile = Assert.Single(hero.View().Stats, s => s.Label.French == "Lumière");
        Assert.Equal("Lumière vive", tile.Value.French);
        Assert.StartsWith("Ici : Ténèbres. Vous voyez normalement", tile.Hint!.French);
        Assert.EndsWith("Torche (Mira)", tile.Hint!.French);
    }

    [Fact]
    public void Darkvision_SeesInShadesOfGray_WithDisadvantageOnPerception()
    {
        var thorin = Character(FightTests.Thorin()); // dwarf: Darkvision 120 ft.
        thorin.Perceive(new Surroundings("cave", LightLevel.Darkness));
        Assert.Contains("il voit en nuances de gris, sans couleurs, Visibilité réduite", thorin.Describe().French);
        Assert.Equal(LocalizedText.Empty, thorin.Situation);

        var check = GmAction.Create(Srd521GameRules.RequestCheck, new { test = "Perception", dc = 10, mode = "normal", reason = "guetter" });
        Assert.IsType<GmRollRequired>(thorin.Apply(check));
        var roll = thorin.Roll(check, new ScriptedRandomSource([15, 4]));
        Assert.Contains("[Désavantage : Visibilité réduite (Lumière faible)]", roll.Detail.French);
    }

    [Fact]
    public void Checks_InDarkness_WithoutLight_HaveDisadvantage_InBrightLightNot()
    {
        var mira = Character(Mira());
        var search = GmAction.Create(Srd521GameRules.RequestCheck, new { test = "Investigation", dc = 10, mode = "normal", reason = "fouiller" });
        Assert.DoesNotContain("Désavantage", mira.Roll(search, new ScriptedRandomSource([15])).Detail.French);

        mira.Perceive(new Surroundings("crypt", LightLevel.Darkness));
        Assert.Contains("[Désavantage : Visibilité nulle (Ténèbres)]", mira.Roll(search, new ScriptedRandomSource([15, 4])).Detail.French);
        // Persuasion does not need sight.
        var talk = GmAction.Create(Srd521GameRules.RequestCheck, new { test = "Persuasion", dc = 10, mode = "normal", reason = "parler" });
        Assert.DoesNotContain("Désavantage", mira.Roll(talk, new ScriptedRandomSource([15])).Detail.French);
    }

    [Fact]
    public void ItemsSetDown_AreTakenBack_WhenTheCharacterGoesElsewhere()
    {
        var mira = Character(Mira());
        mira.Perceive(new Surroundings("crypt", LightLevel.Darkness));
        mira.Command("équiper torche");
        mira.Command("poser torche");
        Assert.Equal("crypt", mira.Sheet.GroundPlace);
        Assert.Contains("Posé au sol ici : Torche (allumée, encore 1 h) (repris en partant ; pour le laisser ici : leave_item).", mira.Describe().French);
        Assert.Contains("il voit normalement", mira.Describe().French);
        Assert.Contains(mira.View().Sections.Single(s => s.Title.French == "Équipement").Entries,
            e => e.Label.French == "Torche" && e.Value.French == "au sol, allumée, encore 1 h" && e.Commands.Any(c => c.Command == "pickup torch"));

        Assert.Equal(LocalizedText.Empty, mira.Perceive(new Surroundings("crypt", LightLevel.Darkness)));
        Assert.Single(mira.Sheet.Ground);

        var notice = mira.Perceive(new Surroundings("inn", LightLevel.Bright));
        Assert.Equal("En partant, Mira reprend ce qu'il avait posé au sol. Ramassée : Torche en main, allumée.", notice.French);
        Assert.Empty(mira.Sheet.Ground);
        Assert.Null(mira.Sheet.GroundPlace);
        Assert.Equal(2, Torches(mira.Sheet));
        Assert.True(Held(mira.Sheet, "torch"));
    }

    [Fact]
    public void ACandleBurningInHand_IsNotSuggestedAgain_ForTheNextCandle()
    {
        // Only candles: one lit lights 5 feet, the character still sees nothing at 15; lighting another would not help.
        var sheet = Mira() with { Inventory = [.. Mira().Inventory.Where(e => e.ItemId is not ("lamp" or "torch")), new InventoryEntry("candle", 3)] };
        var mira = Character(sheet);
        mira.Perceive(new Surroundings("crypt", LightLevel.Darkness));
        Assert.Equal("I light my candle.", Assert.Single(mira.SuggestedInputs).English);
        mira.Command("équiper bougie");
        Assert.Empty(mira.SuggestedInputs);
        // A brighter light in the pack is offered before the candles.
        var lit = Character(sheet with { Inventory = [.. sheet.Inventory, new InventoryEntry("torch")] });
        lit.Perceive(new Surroundings("crypt", LightLevel.Darkness));
        Assert.Equal("I light my torch.", Assert.Single(lit.SuggestedInputs).English);
    }

    [Fact]
    public void ALampOutOfOil_IsNotSuggested_WithoutOilInThePack()
    {
        // Mira's Lamp burnt its oil and none is left (Claude Haiku, 2026-11-21: "I light my lamp" in every dark scene).
        var sheet = Mira() with
        {
            Inventory = [.. Mira().Inventory.Where(e => e.ItemId != "oil")],
            Effects = [.. Mira().Effects, new TimedEffect(TimedEffect.OfLight("lamp"), EffectEnd.Timer, 0)],
        };
        var mira = Character(sheet);
        mira.Perceive(new Surroundings("crypt", LightLevel.Darkness));
        Assert.Equal("I light my torch.", Assert.Single(mira.SuggestedInputs).English);
    }

    [Fact]
    public void ArrivingInADarknessTheCharacterCannotSeeIn_IsNoticed_AndLightingALampSuggested()
    {
        var mira = Character(Mira());
        Assert.Equal(LocalizedText.Empty, mira.Perceive(new Surroundings("inn", LightLevel.Bright)));
        Assert.Empty(mira.SuggestedInputs);

        var notice = mira.Perceive(new Surroundings("crypt", LightLevel.Darkness));
        Assert.Equal("Mira ne voit rien ici (Ténèbres, sans lumière ni Vision dans le noir) ; dans son sac : Lampe, Torche.", notice.French);
        Assert.Equal("I light my lamp.", Assert.Single(mira.SuggestedInputs).English);
        Assert.Equal(LocalizedText.Empty, mira.Perceive(new Surroundings("crypt", LightLevel.Darkness))); // already there

        mira.Command("équiper lampe");
        Assert.Empty(mira.SuggestedInputs);
        mira.Perceive(new Surroundings("inn", LightLevel.Bright));
        Assert.Equal(LocalizedText.Empty, mira.Perceive(new Surroundings("cellar", LightLevel.Darkness))); // the lamp lights it
    }

    [Fact]
    public async Task InAGame_GoingDownIntoTheDark_TheNoticeFollowsTheMove_AndLightingIsTheFirstSuggestion()
    {
        var rules = Srd521GameRules.Instance;
        var session = GameSession.Create("mira", "Mira", rules, rules.CreateCharacter(Mira()), Language.French, 1, "Une chapelle.");
        var provider = new ScriptedProvider([
            JsonSerializer.Serialize(new { narration = "La chapelle.", actions = new object[] { new { type = "change_location", location = "La chapelle", description = "En ruine." } } }),
            JsonSerializer.Serialize(new
            {
                narration = "Vous descendez l'escalier.",
                actions = new object[] { new { type = "change_location", location = "La crypte", description = "Froide.", light = "ténèbres" } },
                suggestions = new[] { "Écouter" },
            }),
        ]);
        var engine = new GameEngine(session, rules, provider);
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je descends dans la crypte.");

        Assert.Contains(outcome.Outputs, o => o.Text.French.StartsWith("Mira ne voit rien ici", StringComparison.Ordinal));
        Assert.Equal(["J'allume ma lampe.", "Écouter"], outcome.Suggestions);
        Assert.Contains("Mira ne voit rien ici", session.Story.CurrentChapter.Scenes[^1].Transcript[^1].Content);
    }

    [Fact]
    public void TheGm_LightsSetsDownAndPutsOut_ALightSource()
    {
        var mira = Character(Mira());
        Assert.NotNull(mira.Validate(LightSource("lanterne", "allumée en main")));
        Assert.NotNull(mira.Validate(LightSource("torche", "brandie")));

        var lit = Assert.IsType<GmActionApplied>(mira.Apply(LightSource("torche", "allumée en main")));
        Assert.Equal("Torche en main, allumée (rangé : Masse d’armes).", lit.Note.French);
        // Already in hand: nothing changes.
        Assert.Equal(LocalizedText.Empty, Assert.IsType<GmActionApplied>(mira.Apply(LightSource("torche", "allumée en main"))).Note);

        Assert.IsType<GmActionApplied>(mira.Apply(LightSource("torch", "set down on the ground")));
        Assert.Single(mira.Sheet.Ground);
        var putOut = Assert.IsType<GmActionApplied>(mira.Apply(LightSource("torche", "éteinte et rangée")));
        Assert.Equal("Torche éteinte et rangée dans le sac.", putOut.Note.French);
        Assert.Empty(mira.Sheet.Ground);
        Assert.Equal(2, mira.Sheet.Inventory.Single(e => e.ItemId == "torch").Quantity);
    }

    [Fact]
    public void LightingATorch_ForgottenByTheGm_IsPointedOut()
    {
        var mira = Character(Mira());
        var missed = mira.MissedIntent("J'allume une torche et je descends l'escalier.", [], []);
        Assert.Contains("light_source", missed!.French);
        Assert.Null(mira.MissedIntent("J'allume une torche et je descends l'escalier.", [LightSource("torche", "allumée en main")], []));
        Assert.Null(mira.MissedIntent("Je descends l'escalier.", [], []));
        // A torch already burns in hand, others in the pack: "I light my torch" again forgets nothing (Claude Haiku's bench, 2026-11-20).
        Assert.IsType<GmActionApplied>(mira.Apply(LightSource("torche", "allumée en main")));
        Assert.Null(mira.MissedIntent("J'allume une torche et je descends l'escalier.", [], []));
    }

    [Fact]
    public void InAFight_InDarkness_AnUnseenTargetGivesDisadvantage_AndAnUnseenAttackerAdvantage()
    {
        var fight = Fight.Start(Catalog, Mira(), [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)], new SeededRandomSource(1), light: LightLevel.Darkness);
        var pc = fight.Player;
        var goblin = fight.Enemies[0];
        Assert.False(fight.CanSee(pc, goblin));
        Assert.True(fight.CanSee(goblin, pc)); // Darkvision 60 ft.
        Assert.StartsWith("Lumière : Ténèbres ; Mira n’a aucune lumière ; invisibles pour vous : Combattant gobelin.", fight.Log[0].Text.French);

        var mace = fight.AttacksOf(pc).First(o => o.Id == "mace");
        Assert.Contains(fight.BuildAttack(pc, mace, goblin, CombatRange.Melee).AdvantageSources,
            s => s.Mode == RollMode.Disadvantage && s.Source.French == "cible invisible dans les Ténèbres");
        Assert.Contains(fight.BuildAttack(goblin, fight.AttacksOf(goblin)[0], pc, CombatRange.Melee).AdvantageSources,
            s => s.Mode == RollMode.Advantage && s.Source.French == "attaquant invisible dans les Ténèbres");

        // In Bright Light, nothing of the sort.
        var lit = Fight.Start(Catalog, Mira(), [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)], new SeededRandomSource(1));
        Assert.DoesNotContain(lit.BuildAttack(lit.Player, mace, lit.Enemies[0], CombatRange.Melee).AdvantageSources, s => s.Source.French.Contains("Ténèbres"));
    }

    [Fact]
    public void InAFight_ATorchLightsTheNearBand_NotTheFarOne()
    {
        var (sheet, _) = Equipment.Equip(Mira(), Catalog, "torch");
        var fight = Fight.Start(Catalog, sheet,
            [new EnemyGroup("bandit", 1, CombatRange.Near), new EnemyGroup("bandit", 1, CombatRange.Far)], new SeededRandomSource(1), light: LightLevel.Darkness);
        var near = fight.Enemies.Single(e => e.Range == CombatRange.Near);
        var far = fight.Enemies.Single(e => e.Range == CombatRange.Far);
        Assert.Equal(LightLevel.Bright, fight.LightAt(fight.Player));
        Assert.Equal(LightLevel.Dim, fight.LightAt(near));
        Assert.Equal(LightLevel.Darkness, fight.LightAt(far));
        Assert.True(fight.CanSee(fight.Player, near));
        Assert.False(fight.CanSee(fight.Player, far));
        // The bandits have no Darkvision but the torch-bearer is lit.
        Assert.True(fight.CanSee(far, fight.Player));

        // Without a torch, a bandit and Mira cannot see each other: Advantage and Disadvantage cancel out.
        var dark = Fight.Start(Catalog, Mira(), [new EnemyGroup("bandit", 1, CombatRange.Melee)], new SeededRandomSource(1), light: LightLevel.Darkness);
        Assert.False(dark.CanSee(dark.Enemies[0], dark.Player));
        var setup = dark.BuildAttack(dark.Player, dark.AttacksOf(dark.Player).First(o => o.Id == "mace"), dark.Enemies[0], CombatRange.Melee);
        Assert.Equal(RollMode.Normal, setup.EffectiveMode);
    }

    [Fact]
    public void InAFight_SettingTheTorchDownIsFree_ItStillLights_AndPickingItUpIsAManipulation()
    {
        var (sheet, _) = Equipment.Equip(Mira(), Catalog, "torch");
        var fight = Enumerable.Range(1, 100)
            .Select(seed => Fight.Start(Catalog, sheet, [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], new SeededRandomSource((ulong)seed), light: LightLevel.Darkness))
            .First(f => f.Round == 1 && f.Current == f.Player && f.Log.All(e => !e.Text.French.Contains(" → Mira", StringComparison.Ordinal)));
        Assert.Equal((1, 0), (fight.ManipulationsLeft, fight.FreeHands));

        FightCommands.Execute(fight, "ranger torche"); // a light source is set down, not put away
        Assert.Equal((1, 1), (fight.ManipulationsLeft, fight.FreeHands));
        Assert.Contains("(gratuit) : Torche posée au sol, allumée", fight.Log[^1].Text.French);
        Assert.Equal(LightLevel.Dim, fight.LightAt(fight.Enemies[0]));

        FightCommands.Execute(fight, "ramasser torche");
        Assert.EndsWith("(interaction gratuite) : Ramassée : Torche en main, allumée.", fight.Log[^1].Text.French);
        Assert.Equal((0, 0), (fight.ManipulationsLeft, fight.FreeHands));
        Assert.Empty(fight.ResultingSheet.Ground);

        // Set down again (free), the mace drawn with the Utilize action: no hand left to pick the torch up.
        FightCommands.Execute(fight, "poser torche");
        FightCommands.Execute(fight, "dégainer masse");
        Assert.True(fight.Player.ActionUsed);
        Assert.Throws<LocalizedException>(() => FightCommands.Execute(fight, "ramasser torche"));
    }

    [Fact]
    public void TheFirstAdventuresCrypt_IsDark()
    {
        var rules = Srd521GameRules.Instance;
        Assert.Equal(LightLevel.Darkness, rules.Adventures.Single(a => a.Id == "willowford-shrine").FindScene("crypt")!.Light);
        var world = rules.Worlds.Single(w => w.Id == "sunreach-lands");
        Assert.Equal(LightLevel.Darkness, world.Locations.Single(l => l.Id == "melissa-crypt").Light);
        Assert.Equal(LightLevel.Bright, world.Locations.Single(l => l.Id == "leaning-willow-inn").Light);
    }

    [Fact]
    public void TheLightCantrip_LightsTheDark_AndOutlastsAFight()
    {
        var mira = SpellActionTests.Mira() with { ActiveSpells = ["light"] };
        Assert.Contains(Vision.Lights(mira, Catalog), l => l.Light == Vision.LightSpell);
        var fight = Fight.Start(Catalog, mira, [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], new SeededRandomSource(1), light: LightLevel.Darkness);
        Assert.True(fight.CanSee(fight.Player, fight.Enemies[0]));
        Assert.Contains("light", Rpg.Systems.Srd521.Magic.Spellcasting.EndShortEffects(mira, afterFight: true).ActiveSpells);
        Assert.DoesNotContain("light", Rpg.Systems.Srd521.Magic.Spellcasting.EndShortEffects(mira).ActiveSpells);
    }
}
