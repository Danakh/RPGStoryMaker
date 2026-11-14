using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Tests.Game;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>Ready, Study and Search in fights; monsters that grapple or hide (Nimble Escape); flasks in the automatic turn.</summary>
public class FightActionTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static Fight Start(CharacterSheet sheet, string monster, CombatRange range, params int[] dice) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup(monster, 1, range)], new ScriptedRandomSource(dice));

    private static Fight Restored(Fight fight) =>
        Fight.Restore(Catalog, JsonSerializer.Deserialize<FightState>(JsonSerializer.Serialize(fight.Save(), CharacterSheetJson.Options), CharacterSheetJson.Options)!,
            new ScriptedRandomSource([1]));

    [Fact]
    public void Ready_HoldsAnAttack_MadeWhenAnEnemyStepsIntoMelee()
    {
        // Thorin first; the wolf comes into melee: the readied greatsword strikes before its bite.
        var fight = Start(FightTests.Thorin(), "wolf", CombatRange.Near, 20, 1, /* readied attack */ 15, 3, 3, /* Savage Attacker */ 3, 3, /* bite */ 2);
        Assert.True(FightCommands.Execute(fight, "intention"));
        var thorin = fight.Player;
        Assert.True(thorin.Readied);
        Assert.True(thorin.ActionUsed);
        Assert.Contains("action de ce tour est déjà utilisée", fight.CanReady()!.French);
        Assert.True(Restored(fight).Player.Readied);

        fight.EndTurn();
        var log = Text(fight);
        Assert.True(log.Contains("Thorin entreprend l’action Intention"), log);
        int approach = log.IndexOf("Loup s’approche", StringComparison.Ordinal);
        int readied = log.IndexOf("Thorin → Loup, Épée à deux mains (Intention, Réaction)", StringComparison.Ordinal);
        int bite = log.IndexOf("Loup → Thorin", StringComparison.Ordinal);
        Assert.True(approach >= 0 && approach < readied && readied < bite, log);
        Assert.Equal(11 - 9, fight.Enemies[0].HitPoints);
        Assert.False(thorin.Readied);
    }

    [Fact]
    public void Ready_EndsUnused_AtTheStartOfTheNextTurn()
    {
        // The zombie (Speed 20) does not reach the party from far away.
        var fight = Start(FightTests.Thorin(), "zombie", CombatRange.Far, 20, 1);
        Assert.Null(fight.CanReady(targetId: "zombie"));
        fight.Ready(targetId: "zombie");
        fight.EndTurn();
        Assert.Contains("L’Intention de Thorin prend fin sans avoir servi.", Text(fight));
        Assert.False(fight.Player.Readied);
        Assert.Null(fight.CanReady());
    }

    [Fact]
    public void Study_RecallsTheCreaturesDefenses_OncePerKindOfCreature()
    {
        var fight = Start(FightTests.Thorin(), "skeleton", CombatRange.Near, 20, 1, /* Religion */ 15);
        Assert.Equal(Rpg.Systems.Srd521.Abilities.Skill.Religion, Fight.StudySkill(Catalog.Monsters["skeleton"]));
        Assert.Equal(10, Fight.StudyDc(Catalog.Monsters["skeleton"]));
        Assert.True(FightCommands.Execute(fight, "étude 1"));

        var log = Text(fight);
        Assert.Contains("Thorin entreprend l’action Étude", log);
        Assert.Contains("Vulnérabilités : contondant", log);
        Assert.Contains("Immunités : poison", log);
        Assert.True(fight.Player.ActionUsed);
        Assert.Contains("déjà étudié", fight.CanStudy("skeleton")!.French);
    }

    [Fact]
    public void NimbleEscape_TheGoblinHidesAfterAttacking_ThePartySearchesForIt()
    {
        // In Darkness Pip (no Darkvision) can't see the goblin, which sees him (Darkvision): it shoots (Advantage), then hides.
        var fight = Fight.Start(Catalog, FightTests.Pip(), [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)],
            new ScriptedRandomSource([/* Pip, with Advantage */ 1, 1, 20, /* shortbow */ 2, 2, /* Stealth +6 */ 10, /* Pip's Perception */ 15]), light: LightLevel.Darkness);
        var goblin = fight.Enemies[0];
        Assert.True(Text(fight).Contains("Combattant gobelin entreprend l’action Furtivité (Fuite agile)"), Text(fight));
        Assert.Equal(16, goblin.HideDc);
        Assert.True(goblin.Conditions.Has(Condition.Invisible));
        Assert.Contains("caché (DD 16 pour le trouver)", FightCommands.Status(fight).French);
        Assert.Equal(16, Restored(fight).Enemies[0].HideDc);

        Assert.True(FightCommands.Execute(fight, "observation"));
        Assert.Contains("Pip entreprend l’action Observation", Text(fight));
        Assert.Contains("Combattant gobelin n’est plus caché (Pip le repère)", Text(fight));
        Assert.Equal(0, goblin.HideDc);
        Assert.False(goblin.Conditions.Has(Condition.Invisible));
        Assert.Contains("Aucun adversaire caché", fight.CanSearch()!.French);
    }

    [Fact]
    public void AHiddenMonster_AttacksWithAdvantage_AndIsRevealedByItsAttack()
    {
        var fight = Fight.Start(Catalog, FightTests.Pip(), [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)],
            new ScriptedRandomSource([1, 1, 20, 2, 2, 10]), light: LightLevel.Darkness);
        var goblin = fight.Enemies[0];
        var shortbow = fight.AttacksOf(goblin).Single(o => o.Id == "shortbow");
        var setup = fight.BuildAttack(goblin, shortbow, fight.Player, CombatRange.Near);
        Assert.Contains(setup.AdvantageSources, s => s.Mode == RollMode.Advantage);
        // Pip's attacks against it have Disadvantage (target Invisible).
        var dagger = fight.AttacksOf(fight.Player).First(o => !o.Melee);
        Assert.Contains(fight.BuildAttack(fight.Player, dagger, goblin, CombatRange.Near).AdvantageSources, s => s.Source.French == "cible Invisible");
    }

    [Fact]
    public void TheGiantFrog_GrapplesWithItsBite_AndTheCharacterEscapes()
    {
        // The frog first: its Bite hits Thorin (Medium), who is Grappled (escape DC 11).
        var fight = Start(FightTests.Thorin(), "giant-frog", CombatRange.Melee, 1, 20, /* bite */ 18, 4, /* Athletics +5 */ 10);
        var thorin = fight.Player;
        Assert.Contains("Thorin subit l’état Agrippé (Morsure de Grenouille géante, évasion DD 11)", Text(fight));
        Assert.True(thorin.Conditions.Has(Condition.Grappled));
        Assert.Equal("giant-frog", thorin.GrappledBy);
        Assert.Equal(0, thorin.MovementLeft);
        Assert.Contains("agrippé par Grenouille géante (évasion DD 11)", FightCommands.Status(fight).French);
        Assert.Throws<LocalizedException>(() => fight.Retreat());
        Assert.Null(fight.CanEscape());
        Assert.Equal("giant-frog", Restored(fight).Player.GrappledBy);

        Assert.True(FightCommands.Execute(fight, "évasion"));
        Assert.Contains("Thorin tente d’échapper à Grenouille géante", Text(fight));
        Assert.Contains("Thorin n’est plus Agrippé (s’est libéré)", Text(fight));
        Assert.Null(thorin.GrappledBy);
        Assert.Equal(fight.Speed(thorin), thorin.MovementLeft);
    }

    [Fact]
    public void AGrappledCompanion_KeepsThePartyFromMovingAway_UntilTheGrapplerFalls()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("giant-frog", 1, CombatRange.Melee)], new ScriptedRandomSource([20, 1, 1]),
            companions: [new FightCompanion("mira", SpellActionTests.Mira(), CompanionTactics.Default)]);
        var mira = fight.CompanionOf("mira")!;
        var frog = fight.Enemies[0];
        // As if the frog had bitten Mira.
        typeof(Combatant).GetProperty(nameof(Combatant.GrappledBy))!.SetValue(mira, frog.Id);
        mira.GetType().GetProperty(nameof(Combatant.Conditions))!.SetValue(mira, mira.Conditions.With(Condition.Grappled));

        var error = Assert.Throws<LocalizedException>(() => fight.Retreat());
        Assert.Contains("Mira est Agrippé par Grenouille géante", error.Text.French);
        Assert.NotNull(fight.CanFlee());
    }

    [Fact]
    public void AlchemistsFire_IsThrownByTheAutomaticTurn_WhenItDoesBetter()
    {
        // A mummy (Vulnerable to Fire): the flask beats the mace, Sacred Flame and Holy Water.
        var mira = SpellActionTests.Mira();
        // Her lamp in hand (with the shield): set down to free a hand for the throw.
        mira = Equipment.Equip(mira with { Inventory = [.. mira.Inventory, new InventoryEntry("lamp"), new InventoryEntry("alchemists-fire")] }, Catalog, "lamp").Sheet;
        var fight = Enumerable.Range(1, 200)
            .Select(seed => Fight.Start(Catalog, mira, [new EnemyGroup("mummy", 1, CombatRange.Melee)], new SeededRandomSource((ulong)seed)))
            .First(f => f.Round == 1 && f.Current == f.Player && f.Log.All(e => !e.Text.French.Contains(" → Mira", StringComparison.Ordinal)));

        CombatTactics.PlayPlayerTurn(fight);

        Assert.Contains("Mira lance Feu grégeois sur Momie", Text(fight));
    }

    private static void SetHitPoints(Combatant c, int hitPoints) =>
        typeof(Combatant).GetProperty(nameof(Combatant.HitPoints))!.SetValue(c, hitPoints);

    [Fact]
    public void Ready_ASpell_IsCastNow_AndReleasedByTheReaction()
    {
        // Elora holds Fire Bolt against the wolf; it comes into melee: the bolt flies before its bite.
        var fight = Start(Characters.MagicTests.Elora(), "wolf", CombatRange.Near, 20, 1, /* spell attack, Disadvantage in melee */ 15, 15, /* 1d10 */ 5, /* bite */ 2);
        Assert.True(Fight.CanBeReadied(Catalog.Spells["fire-bolt"]));
        Assert.False(Fight.CanBeReadied(Catalog.Spells["sleep"]));
        Assert.True(FightCommands.Execute(fight, "intention sort trait de feu 1"));
        var elora = fight.Player;
        Assert.True(elora.Readied);
        Assert.Contains("Trait de feu (sort mineur) retenu par Concentration contre Loup", Text(fight));
        Assert.True(Restored(fight).Player.Readied);

        fight.EndTurn();
        var log = Text(fight);
        Assert.Contains("Elora libère Trait de feu (Intention, Réaction) → Loup.", log);
        Assert.True(log.IndexOf("libère", StringComparison.Ordinal) < log.IndexOf("Loup → Elora", StringComparison.Ordinal), log);
        Assert.True(fight.Enemies[0].HitPoints == 11 - 5, log);
        Assert.False(elora.Readied);
    }

    [Fact]
    public void TheGiantFrog_SwallowsASmallCharacter_DigestsAtTheEndOfItsNextTurn_ThenSpitsThemOut()
    {
        // The frog first: Bite (Pip grappled), next turn Swallow (Pip is Small), the turn after: 2d4 Acid, then spat out.
        var fight = Fight.Start(Catalog, FightTests.Pip(), [new EnemyGroup("giant-frog", 1, CombatRange.Melee)],
            new ScriptedRandomSource([1, 1, 20, /* bite */ 18, 4, /* acid */ 1, 1]));
        var pip = fight.Player;
        var frog = fight.Enemies[0];
        Assert.Equal(frog.Id, pip.GrappledBy);

        fight.EndTurn();
        Assert.Contains("Grenouille géante engloutit Pip", Text(fight));
        Assert.Equal(frog.Id, pip.SwallowedBy);
        Assert.True(pip.Conditions.Has(Condition.Blinded), Text(fight));
        Assert.True(pip.Conditions.Has(Condition.Restrained));
        Assert.False(pip.Conditions.Has(Condition.Grappled));
        Assert.Contains("englouti par Grenouille géante", FightCommands.Status(fight).French);
        Assert.Throws<LocalizedException>(() => fight.Retreat());
        Assert.Equal(frog.Id, Restored(fight).Player.SwallowedBy);
        Assert.Equal(10 - 6, pip.HitPoints); // nothing digested yet

        fight.EndTurn();
        Assert.Equal(4 - 2, pip.HitPoints);
        Assert.Contains("Pip sort de l’estomac (Grenouille géante le recrache) et tombe À terre.", Text(fight));
        Assert.Null(pip.SwallowedBy);
        Assert.Contains("Pip se relève.", Text(fight)); // Prone, he stands up at the start of his turn
        Assert.False(pip.Conditions.Has(Condition.Blinded));
    }

    [Fact]
    public void ASwallowedCharacter_StrikesOnlyTheSwallower_AndComesOutWhenItDies()
    {
        var fight = Fight.Start(Catalog, FightTests.Pip(), [new EnemyGroup("giant-frog", 2, CombatRange.Melee)],
            new ScriptedRandomSource([1, 1, 20, 19, /* bites */ 18, 4, 2, /* Pip's dagger, Disadvantage */ 20, 20, 1, 1, 1, 1]));
        var pip = fight.Player;
        var (first, second) = (fight.Enemies[0], fight.Enemies[1]);
        fight.EndTurn();
        Assert.Equal(first.Id, pip.SwallowedBy);
        var dagger = fight.AttacksOf(pip).First(o => o.Melee);
        Assert.Contains("ne peut atteindre que", fight.CheckAttack(pip, dagger, second)!.French);
        Assert.Contains("englouti", fight.CheckAttack(second, fight.AttacksOf(second)[0], pip)!.French);

        SetHitPoints(first, 1);
        fight.Attack(dagger.Id, first.Id);
        Assert.True(first.Dead);
        Assert.Contains("Pip sort de l’estomac (l’engloutisseur est hors de combat) et tombe À terre.", Text(fight));
        Assert.Null(pip.SwallowedBy);
    }

    [Fact]
    public void AGiantToad_GrapplesAndSwallowsAnAlly_TooAndThePartyWaitsForIt()
    {
        int swallowed = 0;
        for (ulong seed = 1; seed <= 80 && swallowed < 2; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin() with { HeroicInspiration = false }, [new EnemyGroup("giant-toad", 3, CombatRange.Melee)],
                new SeededRandomSource(seed), allies: [new FightAlly("Varek", "knight")]);
            var varek = fight.Allies[0];
            for (int turn = 0; turn < 3 && !fight.IsOver && varek.SwallowedBy is null; turn++)
                fight.EndTurn();
            if (varek.SwallowedBy is not { } toadId || fight.IsOver || varek.Dead || fight.Current != fight.Player)
                continue;
            swallowed++;
            Assert.True(varek.Conditions.Has(Condition.Blinded) && varek.Conditions.Has(Condition.Restrained), Text(fight));
            Assert.Contains("engloutit Varek", Text(fight));
            Assert.Throws<LocalizedException>(() => fight.Retreat());
            Assert.Equal(toadId, Restored(fight).Allies[0].SwallowedBy);
            // The toad falls: Varek comes out, Prone.
            var toad = fight.Find(toadId);
            SetHitPoints(toad, 1);
            if (fight.AttacksOf(fight.Player).First(o => o.Melee) is { } sword && fight.CheckAttack(fight.Player, sword, toad) is null)
            {
                for (int i = 0; i < 3 && !toad.Dead && fight.CheckAttack(fight.Player, sword, toad) is null; i++)
                    fight.Attack(sword.Id, toad.Id);
                if (toad.Dead)
                {
                    Assert.Null(varek.SwallowedBy);
                    Assert.Contains("Varek sort de l’estomac", Text(fight));
                }
            }
        }
        Assert.True(swallowed > 0);
    }

    [Fact]
    public void TheConstrictorSnake_Constricts_WhenItDoesBetterThanItsBite()
    {
        // Against Thorin (AC 17, Strength save +5): Constrict (DC 12, 3d4 and Grappled) beats the Bite (+4).
        var fight = Start(FightTests.Thorin(), "constrictor-snake", CombatRange.Melee, 1, 20, /* save */ 2, /* 3d4 */ 1, 1, 1);
        var thorin = fight.Player;
        Assert.Contains("Serpent constricteur → Thorin, Constriction", Text(fight));
        Assert.Equal(thorin.MaxHitPoints - 3, thorin.HitPoints);
        Assert.Equal("constrictor-snake", thorin.GrappledBy);
        Assert.Contains("évasion DD 12", FightCommands.Status(fight).French);
    }

    [Fact]
    public void TheAutomaticTurn_ReadiesAnAttack_WhenNothingIsInReach()
    {
        // Thorin without his ranged and thrown weapons, a zombie far away: he steps closer and readies the greatsword; the zombie comes.
        var thorin = FightTests.Thorin();
        thorin = thorin with { Inventory = [.. thorin.Inventory.Where(e => Catalog.Items.GetValueOrDefault(e.ItemId) is not WeaponDefinition { RangeNormal: not null })] };
        var fight = Start(thorin, "zombie", CombatRange.Far, 20, 1, /* readied attack */ 15, 3, 3, 3, 3, /* slam */ 2);

        CombatTactics.PlayPlayerTurn(fight);

        var log = Text(fight);
        Assert.True(log.Contains("Thorin entreprend l’action Intention"), log);
        Assert.Contains("Thorin → Zombi, Épée à deux mains (Intention, Réaction)", log);
    }
}
