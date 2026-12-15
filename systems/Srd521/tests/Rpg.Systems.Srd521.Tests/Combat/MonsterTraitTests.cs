using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// Monster traits of the bestiary the engine plays instead of showing as text: Regeneration, Death Burst,
/// Parry, auras, conditions on a hit that worsen, Life Drain, Multiattack with an action, Bonus Actions forcing a save.
/// </summary>
public class MonsterTraitTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static Fight Start(CharacterSheet sheet, EnemyGroup group, params int[] dice) =>
        Fight.Start(Catalog, sheet, [group], new ScriptedRandomSource(dice));

    [Fact]
    public void TheBestiary_ModelsItsCombatTraits()
    {
        var m = Catalog.Monsters;
        Assert.True(m["imp"].Has<MagicResistanceTrait>());
        Assert.Equal(3, m["unicorn"].Traits.OfType<LegendaryResistanceTrait>().Single().PerDay);
        Assert.Equal(3, m["gladiator"].Traits.OfType<ParryTrait>().Single().Bonus);
        Assert.DoesNotContain("Gnoll", m["gladiator"].Traits.OfType<ParryTrait>().Single().Description.English);
        Assert.True(m["giant-boar"].Traits.OfType<BloodiedAdvantageTrait>().Single().MeleeOnly);
        Assert.True(m["owl"].Has<NoOpportunityAttacksTrait>());
        Assert.Equal(DamageType.Lightning, m["flesh-golem"].Traits.OfType<DamageAbsorptionTrait>().Single().DamageType);
        Assert.Equal("2d6", m["salamander"].Traits.OfType<DamageAuraTrait>().Single().Damage);
        Assert.Equal((Condition.Frightened, 30), m["sea-hag"].Traits.OfType<TurnStartAuraTrait>().Select(a => (a.Condition, a.RangeFeet)).Single());
        Assert.False(m["vampire-spawn"].Traits.OfType<NimbleEscapeTrait>().Single().Hide);

        var glare = m["mummy"].SaveAttacks.Single(a => a.Id == "dreadful-glare");
        Assert.Equal((ConditionEnd.SourceTurnEnd, true), (glare.Until!.Value, glare.ImmuneOnSuccess));
        Assert.Equal(["dreadful-glare"], m["mummy"].Traits.OfType<MultiattackTrait>().Single().With);
        Assert.Equal(["life-drain"], m["wight"].Traits.OfType<MultiattackTrait>().Single().Replace);
        Assert.Equal((1, "constrict"), m["giant-constrictor-snake"].Traits.OfType<MultiattackTrait>().Select(t => (t.Count, t.With.Single())).Single());
        Assert.Equal(Condition.Petrified, m["basilisk"].SaveAttacks.Single().Worsens);
        Assert.True(m["elephant"].SaveAttacks.Single(a => a.Id == "trample").BonusAction);
        Assert.Equal(20, m["sea-hag"].SaveAttacks.Single(a => a.Id == "death-glare").DropsToZeroAt);
        Assert.Equal(Condition.Paralyzed, m["ghast"].Attacks.Single(a => a.Id == "claw").SaveOnHit!.Condition);
        // What became data is no longer a text trait.
        Assert.DoesNotContain(m["wight"].Traits, t => t is TextTrait && t.Name.English == "Life Drain");
        Assert.DoesNotContain(m["ghast"].Traits, t => t is TextTrait);
    }

    [Fact]
    public void ATroll_AtZeroHitPoints_StaysAlive_AndRegeneratesOnItsTurn()
    {
        // Thorin (20) acts before the troll (1) and fells it: 19 + 5 hits, 2d6 [3, 3] (Savage Attacker [3, 3]) + 3. On its
        // turn the troll regains 15 Hit Points and misses its three attacks [1, 1, 1].
        var fight = Start(FightTests.Thorin(), new EnemyGroup("troll", 1, CombatRange.Melee, HitPoints: 1), 20, 1, 19, 3, 3, 3, 3, 1, 1, 1);
        fight.Attack("greatsword", "troll");
        var troll = fight.Enemies[0];
        Assert.False(troll.Dead, Text(fight));
        Assert.Equal(0, troll.HitPoints);
        Assert.Null(fight.Outcome);
        Assert.Contains("à terre à 0 point de vie, mais vivant (Régénération)", Text(fight));

        fight.EndTurn();
        Assert.Equal(15, troll.HitPoints);
        Assert.Contains("Troll se régénère (Régénération) : 0 → 15 PV.", Text(fight));
    }

    [Fact]
    public void TheTrollsRegeneration_IsStoppedByAcidAndFire()
    {
        var troll = Catalog.Monsters["troll"].Traits.OfType<RegenerationTrait>().Single();
        Assert.Equal(15, troll.HitPoints);
        Assert.Equal([DamageType.Acid, DamageType.Fire], troll.StoppedBy);
    }

    [Fact]
    public void AMagmin_ExplodesWhenItDies()
    {
        // Thorin kills the magmin (1 HP): its Death Burst rolls 2d6 [3, 3] Fire, Thorin fails his Dexterity save [1].
        var fight = Start(FightTests.Thorin(), new EnemyGroup("magmin", 1, CombatRange.Melee, HitPoints: 1), 20, 1, 19, 3, 3, 3, 3, /* burst */ 3, 3, /* save */ 1);
        int max = fight.Player.MaxHitPoints;
        fight.Attack("greatsword", "magmin");
        Assert.True(Text(fight).Contains("Magmatique explose (Explosion finale) : Thorin."), Text(fight));
        Assert.Equal(max - 6, fight.Player.HitPoints);
        Assert.Equal(CombatOutcome.Victory, fight.Outcome);
    }

    [Fact]
    public void ANoble_ParriesAHitThatItsBonusTurnsIntoAMiss()
    {
        // Thorin’s 10 + 5 = 15 hits AC 15, but the noble’s Parry (+2) makes it miss; only the greatsword’s Graze (3) lands.
        var fight = Start(FightTests.Thorin(), new EnemyGroup("noble", 1, CombatRange.Melee), 20, 1, 10);
        fight.Attack("greatsword", "noble");
        Assert.Contains("Noble pare (Parade, Réaction) : CA 17 contre cette attaque → raté.", Text(fight));
        Assert.Equal(fight.Enemies[0].MaxHitPoints - 3, fight.Enemies[0].HitPoints);
    }

    [Fact]
    public void ACockatricesBite_Restrains_ThenPetrifiesOnASecondFailure()
    {
        // The cockatrice (20) bites Thorin (1): 19 hits, 1d4 [1] + 1, Constitution save [1] → Restrained; at the end of
        // Thorin's turn the repeated save [1] fails → Petrified, and the lone hero has lost.
        var fight = Start(FightTests.Thorin(), new EnemyGroup("cockatrice", 1, CombatRange.Melee), 1, 20, 19, 1, 1, /* repeated save */ 1);
        Assert.True(fight.Player.Conditions.Has(Condition.Restrained), Text(fight));
        fight.EndTurn();
        Assert.True(fight.Player.Conditions.Has(Condition.Petrified), Text(fight));
        Assert.False(fight.Player.Conditions.Has(Condition.Restrained));
        Assert.Equal(CombatOutcome.Defeat, fight.Outcome);
    }

    [Fact]
    public void ACockatricesPetrification_OutlastsTheFight_For24Hours()
    {
        // Same fight as above: the Petrified condition is the SRD's "for 24 hours", kept on the sheet's clock after the fight
        // (and through a saved fight), while the Restrained of the first failure ends with it.
        var fight = Start(FightTests.Thorin(), new EnemyGroup("cockatrice", 1, CombatRange.Melee), 1, 20, 19, 1, 1, 1);
        fight.EndTurn();
        var restored = Fight.Restore(Catalog, fight.Save(), new ScriptedRandomSource([]));

        var after = Srd521.Game.Srd521PlayerCharacter.AfterFight(restored.ResultingSheet, dead: false, heldTheField: false);
        Assert.True(after.Conditions.Has(Condition.Petrified));
        Assert.False(after.Conditions.Has(Condition.Restrained));
        Assert.Equal((EffectEnd.Timer, (int?)24 * 60), (after.Effect(TimedEffect.Of(Condition.Petrified))!.EndsWith, after.MinutesLeft(TimedEffect.Of(Condition.Petrified))));
    }

    [Fact]
    public void APetrificationEndedInTheFight_DoesNotOutlastIt()
    {
        // Greater Restoration (here: the condition removed) before the end of the fight leaves nothing on the clock.
        var fight = Start(FightTests.Thorin(), new EnemyGroup("cockatrice", 1, CombatRange.Melee), 1, 20, 19, 1, 1, 1);
        fight.EndTurn();
        fight.Player.Conditions = fight.Player.Conditions.Without(Condition.Petrified);

        var after = Srd521.Game.Srd521PlayerCharacter.AfterFight(fight.ResultingSheet, dead: false, heldTheField: false);
        Assert.False(after.Conditions.Has(Condition.Petrified));
        Assert.DoesNotContain(after.Effects, e => e.Condition == Condition.Petrified);
    }

    [Theory]
    [InlineData("basilisk", "petrifying-gaze")]
    [InlineData("gorgon", "petrifying-breath")]
    [InlineData("medusa", "petrifying-gaze")]
    public void PetrifyingGazesAndBreaths_LastUntilCured(string monster, string action)
    {
        var save = Catalog.Monsters[monster].SaveAttacks.Single(a => a.Id == action);
        Assert.Equal((Condition.Petrified, EffectEnd.Cure, (int?)null), (save.Worsens!.Value, save.Lasting!.End, save.Lasting.Minutes));
    }

    [Fact]
    public void LifeDrain_LowersTheHitPointMaximum_UntilALongRest()
    {
        var sheet = FightTests.Thorin() with { HitPointMaximumReduction = 5 };
        var stats = CharacterEvaluator.Evaluate(sheet, Catalog).Stats!;
        int full = CharacterEvaluator.Evaluate(FightTests.Thorin(), Catalog).Stats!.MaxHitPoints;
        Assert.Equal(full - 5, stats.MaxHitPoints);

        var rested = Rests.LongRest(stats).Sheet;
        Assert.Equal(0, rested.HitPointMaximumReduction);
        Assert.Equal(full, rested.CurrentHitPoints);
    }

    [Theory]
    [InlineData(true, "Désavantage")]
    [InlineData(false, "")]
    public void SunlightSensitivity_GivesDisadvantageInSunlight(bool sunlight, string expected)
    {
        Assert.True(Catalog.Monsters["kobold-warrior"].Has<SunlightSensitivityTrait>());
        // The kobold (20) attacks Thorin (1) first: [20, 1] with Disadvantage misses; without, the 20 is a Critical Hit.
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("kobold-warrior", 1, CombatRange.Melee)],
            new ScriptedRandomSource(1, 20, 20, 1, 1, 1, 1, 1), sunlight: sunlight);
        Assert.Equal(sunlight, fight.Sunlight);
        Assert.Equal(sunlight, fight.Player.HitPoints == fight.Player.MaxHitPoints);
        if (sunlight)
            Assert.Contains("Sensibilité au soleil", Text(fight));
        Assert.Contains(expected, Text(fight));
    }

    [Fact]
    public void AShamblingMoundsEngulf_BlindsRestrainsAndBurns_UntilTheGrappleEnds()
    {
        var engulf = Catalog.Monsters["shambling-mound"].SaveAttacks.Single(a => a.Id == "engulf");
        Assert.Equal([Condition.Blinded, Condition.Restrained], engulf.Grapple!.While);
        Assert.Equal(["engulf"], Catalog.Monsters["shambling-mound"].Traits.OfType<MultiattackTrait>().Single().Replace);
        int engulfed = 0;
        for (ulong seed = 1; seed <= 40 && engulfed < 2; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin() with { HeroicInspiration = false }, [new EnemyGroup("shambling-mound", 1, CombatRange.Melee)], new SeededRandomSource(seed));
            if (fight.IsOver || fight.Current != fight.Player || fight.Player.Conditions.Has(Condition.Grappled))
                continue;
            fight.EndTurn();
            if (!fight.Player.Conditions.Has(Condition.Grappled) || fight.IsOver)
                continue;
            engulfed++;
            Assert.True(fight.Player.Conditions.Has(Condition.Blinded) && fight.Player.Conditions.Has(Condition.Restrained), Text(fight));
            Assert.True(Text(fight).Contains("Tant que dure l’empoignade : Aveuglé, Entravé ; 3d6 dégâts de foudre au début de chacun de ses tours."), Text(fight));
            // The mound's Lightning at the start of Thorin's turn, then an escape: the grapple's conditions end with it.
            Assert.Contains(" foudre.", Text(fight));
            if (fight.Current == fight.Player && !fight.Player.IsDown && fight.CanEscape() is null)
            {
                FightCommands.Execute(fight, "évasion");
                if (!fight.Player.Conditions.Has(Condition.Grappled))
                    Assert.False(fight.Player.Conditions.Has(Condition.Blinded) || fight.Player.Conditions.Has(Condition.Restrained), Text(fight));
            }
        }
        Assert.True(engulfed > 0);
    }

    [Fact]
    public void AGelatinousCube_EngulfsEveryoneInMelee_AndBurnsThemOnItsTurns()
    {
        Assert.Equal(4, Catalog.Monsters["gelatinous-cube"].SaveAttacks.Single(a => a.Id == "engulf").Grapple!.Limit);
        int engulfed = 0;
        for (ulong seed = 1; seed <= 60 && engulfed < 2; seed++)
        {
            var companions = new List<FightCompanion> { new("pip", FightTests.Pip(), CompanionTactics.Parse("fighter")) };
            var fight = Fight.Start(Catalog, FightTests.Thorin() with { HeroicInspiration = false }, [new EnemyGroup("gelatinous-cube", 1, CombatRange.Melee)],
                new SeededRandomSource(seed), companions: companions);
            if (fight.IsOver || fight.Current != fight.Player || fight.Party.Any(p => p.Conditions.Has(Condition.Grappled)))
                continue;
            fight.EndTurn();
            var held = fight.Party.Where(p => p.Conditions.Has(Condition.Grappled)).ToList();
            if (held.Count == 0 || fight.IsOver || fight.Party.Any(p => p.IsDown))
                continue;
            engulfed++;
            Assert.All(held, p => Assert.True(p.Conditions.Has(Condition.Restrained)));
            Assert.True(Text(fight).Contains("Tant que dure l’empoignade : Entravé ; 3d6 dégâts d’acide au début de chacun des tours de Cube gélatineux."), Text(fight));
            // Its next turn: those it holds burn first, and it does not engulf them again.
            int before = held[0].HitPoints;
            int logged = fight.Log.Count;
            while (!fight.IsOver && fight.Current != fight.Enemies[0] && fight.Current == fight.Player)
                fight.EndTurn();
            var later = string.Join(" | ", fight.Log.Skip(logged).Select(e => e.Text.French));
            if (held[0].Conditions.Has(Condition.Grappled) && !held[0].IsDown)
                Assert.True(held[0].HitPoints < before || later.Contains("acide"), later);
            Assert.DoesNotContain($"Enveloppement : {held[0].Name.French}, jet", later);
        }
        Assert.True(engulfed > 0);
    }

    [Fact]
    public void AnUnnoticedGelatinousCube_IsWalkedInto_AndSomeoneInsideCanBePulledOut()
    {
        var cube = Catalog.Monsters["gelatinous-cube"];
        Assert.Equal((12, "3d6"), cube.Traits.OfType<OozeCubeTrait>().Select(t => (t.PullDc, t.PullDamage)).Single());
        Assert.Equal(15, cube.Traits.OfType<TransparentTrait>().Single().Dc);
        int walkedIn = 0, pulled = 0;
        for (ulong seed = 1; seed <= 60 && (walkedIn < 2 || pulled < 1); seed++)
        {
            var companions = new List<FightCompanion> { new("thorin", FightTests.Thorin() with { HeroicInspiration = false }, CompanionTactics.Parse("fighter")) };
            var fight = Fight.Start(Catalog, FightTests.Pip(), [new EnemyGroup("gelatinous-cube", 1, CombatRange.Near)],
                new SeededRandomSource(seed), companions: companions);
            var ooze = fight.Enemies[0];
            if (fight.IsOver || fight.Current != fight.Player || ooze.Noticed)
                continue;
            fight.Approach(ooze.Id);
            Assert.True(ooze.Noticed);
            var log = Text(fight);
            // Thorin's passive Perception (13) misses it: he walks in, with Disadvantage on the save.
            Assert.Contains("Thorin ne voit pas Cube gélatineux (Perception passive 13, DD 15) et entre dedans !", log);
            Assert.Contains("entré dans Cube gélatineux", log);
            walkedIn++;
            // Pip (the hero) sees it in time and pulls Thorin out when he is caught.
            Assert.Contains("Pip remarque à temps Cube gélatineux", log);
            var caught = fight.Companions[0];
            if (caught.GrappledBy != ooze.Id || fight.Player.GrappledBy == ooze.Id || fight.IsOver || fight.Player.IsDown)
                continue;
            Assert.Equal(caught, Assert.Single(fight.PullableOut));
            int before = fight.Player.HitPoints;
            FightCommands.Execute(fight, "extraire");
            Assert.Contains("Pip plonge les bras dans Cube gélatineux pour en extraire Thorin", Text(fight));
            Assert.True(fight.Player.HitPoints < before || fight.Player.IsDown, Text(fight));
            Assert.Throws<LocalizedException>(() => fight.PullOut(caught.Id)); // the action is spent
            pulled++;
        }
        Assert.True(walkedIn > 0 && pulled > 0, $"{walkedIn} {pulled}");
    }

    [Fact]
    public void ARoper_GrapplesFromAfarWithItsTentacles_ReelsThemIn_ThenBitesTwice()
    {
        var roper = Catalog.Monsters["roper"];
        var tentacle = roper.Attacks.Single(a => a.Id == "tentacle");
        Assert.True(tentacle.NoDamage);
        Assert.Equal((60, 14, Condition.Poisoned), (tentacle.Reach, tentacle.Grapple!.EscapeDc, tentacle.Grapple.While.Single()));
        Assert.Equal(2, roper.Traits.OfType<MultiattackTrait>().Single().Limits["bite"]);
        Assert.DoesNotContain(roper.Traits, t => t is TextTrait && t.Name.English is "Tentacle" or "Reel");
        int reeled = 0;
        for (ulong seed = 1; seed <= 60 && reeled < 2; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin() with { HeroicInspiration = false }, [new EnemyGroup("roper", 1, CombatRange.Near)], new SeededRandomSource(seed));
            if (fight.IsOver || fight.Current != fight.Player)
                continue;
            int logged = fight.Log.Count;
            fight.EndTurn();
            var lines = fight.Log.Skip(logged).Select(e => e.Text.French).ToList();
            var turn = string.Join("\n", lines);
            Assert.True(turn.Split("Enlaceur → Thorin, Morsure").Length - 1 <= 2, turn);
            if (!turn.Contains("Traction : Thorin est tiré vers lui (au contact)."))
                continue;
            reeled++;
            Assert.Contains("Enlaceur → Thorin, Tentacule", turn);
            Assert.Contains("Thorin subit l’état Agrippé (Tentacule de Enlaceur, évasion DD 14)", turn);
            Assert.Contains("Tant que dure l’empoignade : Empoisonné.", turn);
            Assert.DoesNotContain("Tentacule : touché →", turn);
            // The tentacle hit dealt no damage: the line of the hit is followed by the grapple, not by damage.
            int hit = lines.FindIndex(line => line.StartsWith("Enlaceur → Thorin, Tentacule") && line.EndsWith("touché"));
            Assert.Contains("Agrippé", lines[hit + 1]);
            Assert.True(fight.Enemies[0].Range == CombatRange.Melee || fight.Player.IsDown, turn);
        }
        Assert.True(reeled > 0);
    }

    [Fact]
    public void ARopersTentacle_HoldsAPartyMemberBeyondMelee()
    {
        // Pip, a companion who stays with the party, is grappled from 30 feet; the grapple is not ended for being out of melee.
        for (ulong seed = 1; seed <= 80; seed++)
        {
            var companions = new List<FightCompanion> { new("pip", FightTests.Pip(), CompanionTactics.Parse("fighter")) };
            var fight = Fight.Start(Catalog, FightTests.Thorin() with { HeroicInspiration = false }, [new EnemyGroup("roper", 1, CombatRange.Far)],
                new SeededRandomSource(seed), companions: companions);
            if (fight.IsOver || fight.Current != fight.Player)
                continue;
            fight.EndTurn();
            var held = fight.Party.FirstOrDefault(p => p.GrappledBy == fight.Enemies[0].Id && Fight.RangeBetween(p, fight.Enemies[0]) != CombatRange.Melee);
            if (held is null || fight.IsOver)
                continue;
            Assert.True(held.Conditions.Has(Condition.Grappled) && held.Conditions.Has(Condition.Poisoned), Text(fight));
            Assert.Throws<LocalizedException>(() => fight.Retreat());
            return;
        }
        Assert.Fail("no grapple from afar");
    }
    [Fact]
    public void ATrollCutBadly_LosesALimb_ThatFightsOnItsOwn_AndGrowsItBackWhenItRegenerates()
    {
        var limbs = Catalog.Monsters["troll"].Traits.OfType<LoathsomeLimbsTrait>().Single();
        Assert.Equal((4, 15, DamageType.Slashing, "troll-limb"), (limbs.PerDay, limbs.Threshold, limbs.DamageType, limbs.Limb));
        var fighter = Builds.AtLevel(FightTests.Thorin() with { HeroicInspiration = false }, 5, Catalog);
        int severed = 0;
        for (ulong seed = 1; seed <= 60 && severed < 2; seed++)
        {
            var fight = Fight.Start(Catalog, fighter, [new EnemyGroup("troll", 1, CombatRange.Melee, HitPoints: 50)], new SeededRandomSource(seed));
            if (fight.IsOver || fight.Current != fight.Player)
                continue;
            var troll = fight.Enemies[0];
            var sword = fight.AttacksOf(fight.Player).First(o => o.Melee);
            do
                fight.Attack(sword.Id, troll.Id);
            while (!fight.IsOver && fight.Player.AttacksLeft > 0);
            int logged = fight.Log.Count;
            int hitPoints = troll.HitPoints;
            bool cut = troll.Bloodied && 50 - hitPoints >= 15 && !troll.Dead;
            fight.EndTurn();
            var after = string.Join("\n", fight.Log.Skip(logged).Select(e => e.Text.French));
            if (!cut)
            {
                Assert.DoesNotContain("Membres abominables", after);
                continue;
            }
            severed++;
            Assert.Contains("Troll — Membres abominables (4/jour) : un membre tranché", after);
            var limb = fight.Enemies.Single(e => e.Monster!.Id == "troll-limb");
            Assert.Equal(0, Fight.ExperienceOf(limb));
            // It acts right after the troll, whose regeneration grew the limb back first.
            Assert.Equal(fight.Order.ToList().IndexOf(troll) + 1, fight.Order.ToList().IndexOf(limb));
            Assert.Contains("Les membres manquants de Troll repoussent (Épuisement −1).", after);
            Assert.Contains("Troll se régénère", after);
            Assert.Equal(0, troll.Conditions.ExhaustionLevel);
            Assert.Contains("Abattis de troll 1 →", after);
            Assert.Equal("troll-limb", Restored(fight).Enemies.Single(e => e.Id == limb.Id).Monster!.Id);
        }
        Assert.True(severed > 0);
    }

    [Fact]
    public void AGhost_PossessesACompanion_StrikesThroughTheBody_UntilItDropsToZero()
    {
        var possession = Catalog.Monsters["ghost"].SaveAttacks.Single(a => a.Id == "possession");
        Assert.True(possession is { Possesses: true, Dc: 13, Recharge: 6, ImmuneOnSuccess: true });
        Assert.DoesNotContain(Catalog.Monsters["ghost"].Traits, t => t is TextTrait && t.Name.English.StartsWith("Possession"));
        int possessed = 0;
        for (ulong seed = 1; seed <= 80 && possessed < 2; seed++)
        {
            var companions = new List<FightCompanion> { new("pip", FightTests.Pip(), CompanionTactics.Parse("fighter")) };
            var fight = Fight.Start(Catalog, FightTests.Thorin() with { HeroicInspiration = false }, [new EnemyGroup("ghost", 1, CombatRange.Melee)],
                new SeededRandomSource(seed), companions: companions);
            var ghost = fight.Enemies[0];
            for (int turn = 0; turn < 3 && !fight.IsOver && ghost.Possessing is null; turn++)
                fight.EndTurn();
            if (ghost.Possessing is not { } bodyId || fight.IsOver || fight.Current != fight.Player)
                continue;
            var body = fight.Find(bodyId);
            if (body == fight.Player)
                continue;
            possessed++;
            Assert.Equal(ghost.Id, body.PossessedBy);
            Assert.True(body.Conditions.Has(Condition.Incapacitated));
            Assert.Contains("Fantôme possède Pip !", string.Join("\n", fight.Log.Select(e => e.Highlight?.French ?? "")));
            var sword = fight.AttacksOf(fight.Player).First(o => o.Melee);
            Assert.Contains("a disparu dans le corps de Pip", fight.CheckAttack(fight.Player, sword, ghost)!.French);
            Assert.Equal(bodyId, Restored(fight).Enemies[0].Possessing);
            // Thorin strikes Pip's body down to free him: the ghost comes out.
            Assert.Null(fight.CheckAttack(fight.Player, sword, body));
            typeof(Combatant).GetProperty(nameof(Combatant.HitPoints))!.SetValue(body, 1);
            for (int i = 0; i < 3 && body.HitPoints > 0 && fight.CheckAttack(fight.Player, sword, body) is null && (fight.Player.AttacksLeft > 0 || !fight.Player.ActionUsed); i++)
                FightCommands.Execute(fight, $"attaque {body.Id} {sword.Id}");
            if (body.HitPoints == 0)
            {
                Assert.Null(ghost.Possessing);
                Assert.Null(body.PossessedBy);
                Assert.Contains("Fantôme quitte le corps de Pip (le corps tombe à 0 point de vie)", Text(fight));
                Assert.Null(fight.CheckAttack(fight.Player, sword, ghost));
            }
        }
        Assert.True(possessed > 0);
    }

    [Fact]
    public void AGhost_StrikesThroughThePossessedBody_AndNeverPossessesALoneHero()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var alone = Fight.Start(Catalog, FightTests.Thorin() with { HeroicInspiration = false }, [new EnemyGroup("ghost", 1, CombatRange.Melee)], new SeededRandomSource(seed));
            for (int turn = 0; turn < 3 && !alone.IsOver; turn++)
                alone.EndTurn();
            Assert.Null(alone.Enemies[0].Possessing);
        }
        for (ulong seed = 1; seed <= 80; seed++)
        {
            var companions = new List<FightCompanion> { new("pip", FightTests.Pip(), CompanionTactics.Parse("fighter")) };
            var fight = Fight.Start(Catalog, FightTests.Thorin() with { HeroicInspiration = false }, [new EnemyGroup("ghost", 1, CombatRange.Melee)],
                new SeededRandomSource(seed), companions: companions);
            var ghost = fight.Enemies[0];
            for (int turn = 0; turn < 3 && !fight.IsOver && ghost.Possessing is null; turn++)
                fight.EndTurn();
            if (ghost.Possessing is null || fight.IsOver)
                continue;
            int logged = fight.Log.Count;
            fight.EndTurn();
            var later = string.Join("\n", fight.Log.Skip(logged).Select(e => e.Text.French));
            if (!later.Contains("Fantôme fait frapper Pip :"))
                continue;
            Assert.Contains("Pip ne peut pas agir.", later);
            Assert.Contains("Fantôme → Thorin, ", later);
            return;
        }
        Assert.Fail("the ghost never struck through a body");
    }

    /// <summary>A companion possessed away from the hero: the hero goes over to the body (it stands with the party) to strike it.</summary>
    [Fact]
    public void AHero_GoesOverToAPossessedCompanion_StandingApart()
    {
        for (ulong seed = 1; seed <= 80; seed++)
        {
            var companions = new List<FightCompanion> { new("pip", FightTests.Pip(), CompanionTactics.Parse("fighter")) };
            var fight = Fight.Start(Catalog, FightTests.Thorin() with { HeroicInspiration = false }, [new EnemyGroup("ghost", 1, CombatRange.Melee)],
                new SeededRandomSource(seed), companions: companions);
            var ghost = fight.Enemies[0];
            for (int turn = 0; turn < 3 && !fight.IsOver && ghost.Possessing is null; turn++)
                fight.EndTurn();
            if (ghost.Possessing is not { } bodyId || fight.IsOver || fight.Current != fight.Player || bodyId == fight.Player.Id)
                continue;
            var body = fight.Find(bodyId);
            typeof(Combatant).GetProperty(nameof(Combatant.Advance))!.SetValue(body, (int)CombatRange.Near);
            fight.Approach(body.Id);
            Assert.Equal(CombatRange.Melee, Fight.RangeBetween(fight.Player, body));
            Assert.Contains("Thorin s’approche de Pip", Text(fight));
            return;
        }
        Assert.Fail("the ghost never possessed the companion on the hero's turn");
    }

    [Fact]
    public void AnUnderwaterFight_ImpedesWeapons_ResistsFire_AndLetsTheSahuaginCharge()
    {
        var sahuagin = Catalog.Monsters["sahuagin-warrior"];
        Assert.Equal(40, sahuagin.SwimSpeed);
        Assert.True(sahuagin.Traits.OfType<BonusMoveTrait>().Single() is { Feet: 40, Underwater: true });
        Assert.Equal("Frénésie sanguinaire", sahuagin.Traits.OfType<BloodFrenzyTrait>().Single().Name.French);
        Assert.Equal(10, Catalog.Monsters["seahorse"].Traits.OfType<BonusMoveTrait>().Single().Feet);

        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("sahuagin-warrior", 1, CombatRange.Melee)], new SeededRandomSource(1), underwater: true);
        Assert.Contains("Combat sous l’eau", Text(fight));
        Assert.Equal(15, fight.Speed(fight.Player)); // no Swim Speed: half of 30 feet
        var enemy = fight.Enemies[0];
        Assert.Equal(40, fight.Speed(enemy));
        var sword = fight.AttacksOf(fight.Player).First(o => o.Melee && o.DamageType == DamageType.Slashing);
        Assert.Contains(fight.BuildAttack(fight.Player, sword, enemy, CombatRange.Melee).AdvantageSources, s => s.Source.French == "sous l’eau, sans Vitesse de nage");
        // The sahuagin swims: its Claws are not impeded.
        var claw = fight.AttacksOf(enemy).First(o => o.Melee);
        Assert.DoesNotContain(fight.BuildAttack(enemy, claw, fight.Player, CombatRange.Melee).AdvantageSources, s => s.Source.French.StartsWith("sous l’eau"));
        Assert.True(Restored(fight).Underwater);

        // A ranged weapon misses beyond its normal range; Fire Bolt (a spell) is not impeded, but the water resists its fire.
        var wizard = Pregenerated.OfClass("wizard")!;
        int burnt = 0;
        for (ulong seed = 1; seed <= 30 && burnt == 0; seed++)
        {
            var elora = Fight.Start(Catalog, wizard, [new EnemyGroup("sahuagin-warrior", 1, CombatRange.Far)], new SeededRandomSource(seed), underwater: true);
            if (elora.IsOver || elora.Current != elora.Player)
                continue;
            if (elora.AttacksOf(elora.Player).FirstOrDefault(o => !o.Melee && o.SpellId is null && o.RangeNormal < 60) is { } shot)
                Assert.NotEmpty(elora.BuildAttack(elora.Player, shot, elora.Enemies[0], CombatRange.Far).AutoFailSources);
            elora.CastSpell("fire-bolt", elora.Enemies[0].Id);
            if (Text(elora).Contains("sous l’eau)"))
                burnt++;
        }
        Assert.True(burnt > 0);

        // Aquatic Charge only underwater: from 30 feet away, the Bonus Action brings it into melee.
        int charged = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            foreach (bool water in new[] { true, false })
            {
                var far = Fight.Start(Catalog, FightTests.Thorin() with { HeroicInspiration = false }, [new EnemyGroup("sahuagin-warrior", 1, CombatRange.Far)], new SeededRandomSource(seed), underwater: water);
                if (far.IsOver || far.Current != far.Player)
                    continue;
                far.EndTurn();
                bool used = Text(far).Contains("Combattant sahuagin : Charge aquatique (action Bonus)");
                if (!water)
                    Assert.False(used, Text(far));
                else if (used)
                    charged++;
            }
        }
        Assert.True(charged > 0);
    }

    [Fact]
    public void TheGm_StartsAnUnderwaterFight()
    {
        var character = Rpg.Systems.Srd521.Game.Srd521GameRules.Instance.CreateCharacter(FightTests.Pip());
        var wet = Rpg.Game.Rules.GmAction.Create(Rpg.Systems.Srd521.Game.Srd521GameRules.StartCombat, new { monster = "Combattant sahuagin", count = 1, distance = "au contact", underwater = "sous l'eau" });
        Assert.Null(character.Validate(wet));
        var bad = Rpg.Game.Rules.GmAction.Create(Rpg.Systems.Srd521.Game.Srd521GameRules.StartCombat, new { monster = "Combattant sahuagin", count = 1, distance = "au contact", underwater = "dans la boue" });
        Assert.NotNull(character.Validate(bad));
        var encounter = (Rpg.Systems.Srd521.Game.Srd521Encounter)character.StartEncounter([wet], new SeededRandomSource(2));
        Assert.True(encounter.Fight.Underwater);
    }

    [Fact]
    public void AWerewolf_ShiftsIntoTheFormWhoseAttacksDoTheMost_AndBitesOnlyInIt()
    {
        var werewolf = Catalog.Monsters["werewolf"];
        var shift = werewolf.Traits.OfType<ShapeShiftTrait>().Single();
        Assert.Equal(["humanoid", "hybrid", "wolf"], shift.Forms.Select(f => f.Id));
        Assert.Equal((Size.Large, (int?)null), (shift.Forms[1].Size!.Value, shift.Forms[1].Speed));
        Assert.Equal(40, shift.Forms[2].Speed);
        Assert.Equal(["wolf", "hybrid"], werewolf.Attacks.Single(a => a.Id == "bite").Forms);
        Assert.Equal(1, werewolf.Traits.OfType<MultiattackTrait>().Single().Limits["bite"]);
        foreach (var id in new[] { "werebear", "wereboar", "wererat", "weretiger" })
            Assert.DoesNotContain(Catalog.Monsters[id].Traits, t => t is TextTrait && t.Name.English == "Shape-Shift");

        int shifted = 0;
        for (ulong seed = 1; seed <= 30 && shifted < 2; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin() with { HeroicInspiration = false }, [new EnemyGroup("werewolf", 1, CombatRange.Melee)], new SeededRandomSource(seed));
            var wolf = fight.Enemies[0];
            // In its true form, it can't bite.
            if (wolf.Form is null)
                Assert.DoesNotContain(fight.AttacksOf(wolf), o => o.Id == "bite");
            if (fight.IsOver || fight.Current != fight.Player || wolf.Form is not null)
                continue;
            int logged = fight.Log.Count;
            fight.EndTurn();
            var turn = string.Join("\n", fight.Log.Skip(logged).Select(e => e.Text.French));
            if (wolf.Dead || !turn.Contains("Loup-garou : Changement d’aspect (action Bonus) → forme hybride (taille G"))
                continue;
            shifted++;
            Assert.Equal("hybrid", wolf.Form);
            Assert.Contains(fight.AttacksOf(wolf), o => o.Id == "bite");
            Assert.True(turn.Split("Loup-garou → Thorin, Morsure").Length - 1 <= 1, turn);
            Assert.Contains("forme hybride", FightCommands.Status(fight).French);
            Assert.Equal("hybrid", Restored(fight).Enemies[0].Form);
        }
        Assert.True(shifted > 0);
    }

    private static Fight Restored(Fight fight) =>
        Fight.Restore(Catalog, System.Text.Json.JsonSerializer.Deserialize<FightState>(System.Text.Json.JsonSerializer.Serialize(fight.Save(), CharacterSheetJson.Options), CharacterSheetJson.Options)!,
            new ScriptedRandomSource([1]));
}
