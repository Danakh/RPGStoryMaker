using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Combat;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>The SRD's sample poisons: the GM's hazard naming a poison, the clock of their effects, injury poisons in fights.</summary>
public class PoisonTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static Srd521PlayerCharacter Character(CharacterSheet sheet) => (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(sheet);

    /// <summary>Mira (human): 10 HP, Constitution save +2, Speed 30 feet.</summary>
    private static Srd521PlayerCharacter Mira(int hitPoints = 10) => Character(SpellActionTests.Mira() with { CurrentHitPoints = hitPoints });

    private static GmAction Poison(string poison, string targets = "un personnage") =>
        GmAction.Create(Srd521GameRules.Hazard, new { poison, damage = "aucun", damage_type = "poison", save = "aucun", dc = 10, on_success = "moitié des dégâts",
            condition = "aucun", until = "repos long", targets, reason = "une coupe empoisonnée" });

    private static GmAction End(string condition) => GmAction.Create(Srd521GameRules.EndCondition, new { condition, reason = "test" });

    [Fact]
    public void Catalog_HasTheFourteenSamplePoisons_UnderTheirOfficialNames()
    {
        var poisons = Poisons.All(Catalog);
        Assert.Equal(14, poisons.Count);
        Assert.Equal("spiders-sting", Consumables.FindInCatalog(Catalog, "Dard de l’Araignée")!.Id);
        Assert.Equal("essence-of-ether", Consumables.FindInCatalog(Catalog, "Essence éthérée")!.Id);
        Assert.Equal(PoisonKind.Injury, ((PoisonItemUse)((GearDefinition)Catalog.Items["wyvern-poison"]).Use!).Type);
        // The GM's hazard offers them by name.
        var hazard = Srd521GameRules.Instance.Actions(Rpg.Localization.Language.French).Single(a => a.Type == Srd521GameRules.Hazard);
        Assert.Contains(hazard.Parameters, p => p.Name == "poison");
    }

    [Fact]
    public void AssassinsBlood_DamageAndPoisonedFor24Hours_ThenItWearsOff()
    {
        var mira = Mira();
        var cup = Poison("Sang d’assassin");
        var roll = Assert.IsType<GmRollRequired>(mira.Apply(cup));
        Assert.StartsWith("Poison : Sang d’assassin (ingestion) — JS de Constitution DD 10 ; échec : 1d12 dégâts de poison, Empoisonné pendant 1 jour ; réussite : moitié des dégâts", roll.Description.French);

        // Save 5 + 2 = 7 < 10, then 1d12 = 6.
        var resolution = mira.Roll(cup, new ScriptedRandomSource([5, 6]));
        Assert.False(resolution.Success);
        Assert.Equal(4, mira.Sheet.CurrentHitPoints);
        Assert.Contains(Condition.Poisoned, mira.Sheet.ActiveConditions);
        Assert.Equal(24 * 60, mira.Sheet.MinutesLeft(TimedEffect.Of(Condition.Poisoned)));
        Assert.Contains("Poisons : Sang d’assassin.", mira.Describe().French);

        // A rest does not end it: its time does.
        mira.Group.TimePasses(23 * 60);
        Assert.Contains(Condition.Poisoned, mira.Sheet.ActiveConditions);
        mira.Group.TimePasses(60);
        Assert.DoesNotContain(Condition.Poisoned, mira.Sheet.ActiveConditions);
        Assert.Empty(Poisons.Active(mira.Sheet, Catalog));
    }

    [Fact]
    public void AssassinsBlood_ASuccessfulSave_HalvesTheDamageOnly()
    {
        var mira = Mira();
        mira.Roll(Poison("Sang d’assassin"), new ScriptedRandomSource([15, 7]));
        Assert.Equal(7, mira.Sheet.CurrentHitPoints);
        Assert.DoesNotContain(Condition.Poisoned, mira.Sheet.ActiveConditions);
    }

    [Fact]
    public void SerpentVenom_ADwarfResistsItsDamage()
    {
        var thorin = Character(FightTests.Thorin());
        int before = thorin.Sheet.CurrentHitPoints;
        var resolution = thorin.Roll(Poison("Venin de serpent"), new ScriptedRandomSource([1, 3, 3, 3]));
        Assert.Equal(before - 4, thorin.Sheet.CurrentHitPoints);
        Assert.Contains("résistance (poison)", resolution.Detail.French);
    }

    [Fact]
    public void SpidersSting_FailedByFive_PutsToSleep_UntilShakenOrHurt()
    {
        var mira = Mira();
        mira.Roll(Poison("Dard de l’Araignée"), new ScriptedRandomSource([1]));
        Assert.Contains(Condition.Unconscious, mira.Sheet.ActiveConditions);
        Assert.Contains(Condition.Poisoned, mira.Sheet.ActiveConditions);

        // Shaken awake: still Poisoned.
        Assert.Null(mira.Validate(End("Inconscient")));
        mira.Apply(End("Inconscient"));
        Assert.DoesNotContain(Condition.Unconscious, mira.Sheet.ActiveConditions);
        Assert.Contains(Condition.Poisoned, mira.Sheet.ActiveConditions);

        // Failed by less than 5: Poisoned only.
        var other = Mira();
        other.Roll(Poison("Dard de l’Araignée"), new ScriptedRandomSource([8]));
        Assert.Equal([Condition.Poisoned], other.Sheet.ActiveConditions);
    }

    [Fact]
    public void OilOfTaggit_OnlyDamageWakesTheSleeper()
    {
        var mira = Mira();
        mira.Roll(Poison("Huile de taggit"), new ScriptedRandomSource([1]));
        Assert.Contains(Condition.Unconscious, mira.Sheet.ActiveConditions);
        Assert.Contains("Seuls des dégâts", mira.Validate(End("Inconscient"))!.French);

        var bump = GmAction.Create(Srd521GameRules.Hazard, new { poison = "aucun", damage = "1d4", damage_type = "contondants", save = "aucun", dc = 10,
            on_success = "moitié des dégâts", condition = "aucun", until = "repos long", targets = "un personnage", reason = "une chute" });
        var woken = mira.Roll(bump, new ScriptedRandomSource([2]));
        Assert.Contains("Mira se réveille.", woken.Detail.French);
        Assert.DoesNotContain(Condition.Unconscious, mira.Sheet.ActiveConditions);
        Assert.Contains(Condition.Poisoned, mira.Sheet.ActiveConditions);
    }

    [Fact]
    public void Malice_BlindsWhilePoisoned_AndBothEndTogether()
    {
        var mira = Mira();
        mira.Roll(Poison("Malice"), new ScriptedRandomSource([1]));
        Assert.Contains(Condition.Blinded, mira.Sheet.ActiveConditions);

        // Ending Poisoned ends what it gave.
        mira.Apply(End("Empoisonné"));
        Assert.DoesNotContain(Condition.Blinded, mira.Sheet.ActiveConditions);
        Assert.Empty(Poisons.Active(mira.Sheet, Catalog));

        var timed = Mira();
        timed.Roll(Poison("Malice"), new ScriptedRandomSource([1]));
        timed.Group.TimePasses(60);
        Assert.DoesNotContain(Condition.Blinded, timed.Sheet.ActiveConditions);
        Assert.DoesNotContain(Condition.Poisoned, timed.Sheet.ActiveConditions);
    }

    [Fact]
    public void Torpor_HalvesTheSpeed_ForHoursRolledOnce()
    {
        var mira = Mira();
        int speed = mira.Stats().Speed;
        var resolution = mira.Roll(Poison("Torpeur"), new ScriptedRandomSource([1, 2, 2, 2, 2]));
        Assert.Contains("pendant 8 h (4d6 [2, 2, 2, 2] = 8)", resolution.Detail.French);
        Assert.Equal(speed / 2, mira.Stats().Speed);
        mira.Group.TimePasses(8 * 60);
        Assert.Equal(speed, mira.Stats().Speed);
    }

    [Fact]
    public void TruthSerum_IsToldToTheGm()
    {
        var mira = Mira();
        var resolution = mira.Roll(Poison("Sérum de vérité"), new ScriptedRandomSource([1]));
        Assert.Contains("incapable de mentir sciemment", resolution.Detail.French);
        Assert.Contains("ne peut mentir sciemment", mira.Describe().French);
    }

    [Fact]
    public void PaleTincture_CantBeHealed_SavesEvery24Hours_UntilSevenSuccesses()
    {
        var mira = Mira();
        mira.Roll(Poison("Teinture pâle"), new ScriptedRandomSource([1, 3]));
        Assert.Equal(7, mira.Sheet.CurrentHitPoints);
        Assert.Equal(3, mira.Sheet.UnhealablePoisonDamage);
        Assert.Equal(7, mira.Stats().MaxHitPoints);
        var heal = GmAction.Create(Srd521GameRules.Heal, new { hit_points = "tous", reason = "un prêtre" });
        Assert.Contains("a déjà tous ses points de vie", mira.Validate(heal)!.French);

        // A failed save after a day: 1d6 more that can't be healed.
        var day = mira.Group.TimePasses(24 * 60, random: new ScriptedRandomSource([1, 2])).French;
        Assert.Contains("Mira — Teinture pâle", day);
        Assert.Equal(5, mira.Sheet.CurrentHitPoints);
        Assert.Equal(5, mira.Sheet.UnhealablePoisonDamage);

        // Seven successes, day after day: the poison ends and the Hit Points can be healed again.
        mira.Group.TimePasses(7 * 24 * 60, random: new ScriptedRandomSource([20, 20, 20, 20, 20, 20, 20]));
        Assert.DoesNotContain(Condition.Poisoned, mira.Sheet.ActiveConditions);
        Assert.Equal(0, mira.Sheet.UnhealablePoisonDamage);
        Assert.Equal(10, mira.Stats().MaxHitPoints);
        Assert.Null(mira.Validate(heal));
    }

    [Fact]
    public void PaleTincture_WithoutDice_TheSaveWaits()
    {
        var mira = Mira();
        mira.Roll(Poison("Teinture pâle"), new ScriptedRandomSource([1, 3]));
        mira.Group.TimePasses(30 * 60);
        Assert.Equal(0, mira.Sheet.Effect(Poisons.EntryOf("pale-tincture"))!.Minutes);
        mira.Group.TimePasses(1, random: new ScriptedRandomSource([20]));
        Assert.Equal(1, mira.Sheet.Effect(Poisons.EntryOf("pale-tincture"))!.Count);
    }

    [Fact]
    public void MidnightTears_NothingUntilMidnight_UnlessNeutralized()
    {
        var mira = Mira();
        mira.Perceive(new Rpg.Game.World.Surroundings(null, Rpg.Game.World.LightLevel.Bright, Time: 20 * 60));
        var tears = Poison("Larmes de minuit");
        var applied = Assert.IsType<GmActionApplied>(mira.Apply(tears));
        Assert.Contains("aux douze coups de minuit (dans 4 h)", applied.Note.French);
        Assert.DoesNotContain(Condition.Poisoned, mira.Sheet.ActiveConditions);

        // At midnight: the save, 9d6 halved on a success.
        mira.Group.TimePasses(4 * 60, random: new ScriptedRandomSource([20, 1, 1, 1, 1, 1, 1, 1, 1, 1]));
        Assert.Equal(6, mira.Sheet.CurrentHitPoints);
        Assert.Empty(Poisons.Delayed(mira.Sheet, Catalog));

        // Neutralized before: an effect ending the Poisoned condition.
        var saved = Mira();
        saved.Apply(tears);
        Assert.Null(saved.Validate(End("Empoisonné")));
        Assert.Contains("neutralisées", Assert.IsType<GmActionApplied>(saved.Apply(End("Empoisonné"))).Note.French);
        saved.Group.TimePasses(24 * 60, random: new ScriptedRandomSource([1]));
        Assert.Equal(10, saved.Sheet.CurrentHitPoints);
    }

    [Fact]
    public void BurntOthurFumes_RepeatsTheSaveEachTurn_UntilThreeSuccesses()
    {
        var mira = Mira();
        // Fails (3d6 = 3), then: success, failure (1d6 = 1), success, success.
        var resolution = mira.Roll(Poison("Fumées d’othur"), new ScriptedRandomSource([1, 1, 1, 1, 20, 1, 1, 20, 20]));
        Assert.Equal(6, mira.Sheet.CurrentHitPoints);
        Assert.Contains("Après 3 réussites, le poison prend fin.", resolution.Detail.French);
        Assert.DoesNotContain(Condition.Poisoned, mira.Sheet.ActiveConditions);
    }

    [Fact]
    public void CrawlerMucus_ParalyzesUntilASaveSucceeds_WithinTheMinute()
    {
        var mira = Mira();
        var resolution = mira.Roll(Poison("Mucus de rampant"), new ScriptedRandomSource([1, 1, 20]));
        Assert.Contains("l’état Paralysé pendant 2 round(s) (12 secondes)", resolution.Detail.French);
        Assert.Empty(mira.Sheet.ActiveConditions);
    }

    [Fact]
    public void WholeParty_EachMemberSaves()
    {
        var mira = Mira();
        var resolution = mira.Roll(Poison("Essence éthérée", targets: "tout le groupe"), new ScriptedRandomSource([1]));
        Assert.Contains(Condition.Unconscious, mira.Sheet.ActiveConditions);
        Assert.Contains("Poison : Essence éthérée (inhalation)", resolution.Detail.French);
    }

    [Fact]
    public void AnInjuryPoison_CoatsTheWeapon_UntilItsHit()
    {
        var pip = Character(FightTests.Pip() with { Inventory = [.. FightTests.Pip().Inventory, new InventoryEntry("serpent-venom", 1)] });
        var use = GmAction.Create(Srd521GameRules.UseItem, new { item = "Venin de serpent", target = "soi-même" });
        Assert.IsType<GmActionApplied>(pip.Apply(use));
        Assert.NotNull(Consumables.CoatedPoison(pip.Sheet, Catalog));
        // It lasts through a rest ("until delivered through a wound or washed off").
        var rested = Rests.ShortRest(pip.Stats(), new ScriptedRandomSource([5]));
        Assert.NotNull(Consumables.CoatedPoison(rested.Sheet, Catalog));

        // A non-injury poison is given to an NPC, not drunk by the character.
        var mira = Character(SpellActionTests.Mira() with { Inventory = [.. SpellActionTests.Mira().Inventory, new InventoryEntry("truth-serum", 1)] });
        Assert.Contains("hazard", mira.Validate(GmAction.Create(Srd521GameRules.UseItem, new { item = "Sérum de vérité", target = "soi-même" }))!.French);
        Assert.IsType<GmActionApplied>(mira.Apply(GmAction.Create(Srd521GameRules.UseItem, new { item = "Sérum de vérité", target = "le geôlier" })));
    }

    [Fact]
    public void Fight_AnInjuryPoison_TheTargetSaves_ThenTheCoatingIsGone()
    {
        var sheet = FightTests.Pip() with { Inventory = [.. FightTests.Pip().Inventory, new InventoryEntry("wyvern-poison", 1)] };
        var fight = Fight.Start(Catalog, sheet, [new EnemyGroup("ogre", 1, CombatRange.Melee)], new SeededRandomSource(5));
        FightCommands.Execute(fight, "enduire");
        Assert.NotNull(Consumables.CoatedPoison(fight.ResultingSheet, Catalog));
        for (int i = 0; i < 30 && !fight.IsOver && Consumables.CoatedPoison(fight.ResultingSheet, Catalog) is not null; i++)
        {
            if (fight.Current == fight.Player && !fight.Player.ActionUsed)
                FightCommands.Execute(fight, "attaque 1");
            else
                FightCommands.Execute(fight, "fin");
        }
        Assert.Null(Consumables.CoatedPoison(fight.ResultingSheet, Catalog));
        var log = string.Join("\n", fight.Log.Select(e => e.Text.French));
        Assert.Contains("Poison de vouivre : Ogre, jet de sauvegarde de Constitution", log);
        Assert.Contains("Poison de vouivre 7d6", log);
    }

    [Fact]
    public void Fight_ASleeperFromAPoison_IsShakenAwake()
    {
        var mira = Mira();
        mira.Roll(Poison("Essence éthérée"), new ScriptedRandomSource([1]));
        var thorin = FightTests.Thorin();
        var fight = Fight.Start(Catalog, thorin, [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], new SeededRandomSource(3),
            companions: [new FightCompanion("mira", mira.Sheet, CompanionTactics.Parse("fighter"))]);
        var sleeper = fight.Party.Single(p => p.Name.French == "Mira");
        Assert.True(sleeper.Conditions.Has(Condition.Unconscious));
        for (int i = 0; i < 10 && fight.Current != fight.Player; i++)
            FightCommands.Execute(fight, "fin");
        Assert.Contains(fight.Wakeable, p => p == sleeper);
        fight.Wake(sleeper.Id);
        Assert.False(sleeper.Conditions.Has(Condition.Unconscious));
        Assert.True(sleeper.Conditions.Has(Condition.Poisoned));
        Assert.DoesNotContain(Condition.Unconscious, fight.ResultingSheetOf(sleeper).ActiveConditions);
    }
}
