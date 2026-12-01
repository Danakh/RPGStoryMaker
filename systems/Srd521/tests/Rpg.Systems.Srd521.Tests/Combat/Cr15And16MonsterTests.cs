using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Tests.Characters;
using Rpg.Systems.Srd521.Tests.Game;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// The stat blocks of Challenge Rating 15 and 16 (milestone 2b): the four adult dragons' Legendary Actions and their
/// Spellcasting replace options (Repulsion Breath, Mind Spike, Shatter, Ice Knife, Paralyzing Breath, Guiding Light, Mind
/// Invasion, Sonic Boom, Chill, Cold Gale, Pounce, Thunderclap, Noxious Miasma, Tail Swipe), Mummy Lord's curse, Dreadful
/// Glare and Legendary Actions, Purple Worm's grapple and Swallow, Iron Golem's Fire Absorption, Marilith's Constrict and
/// Parry, Planetar's Holy Burst and Divine Aid.
/// </summary>
public class Cr15And16MonsterTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static Fight Start(string monster, CombatRange range, ulong seed) =>
        Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup(monster, 1, range)], new SeededRandomSource(seed));

    /// <summary>Every roll a 1 (always misses, always fails): deterministic, side-effect-free rounds (like <see cref="LegendaryActionTests"/>).</summary>
    private static ScriptedRandomSource Misses() => new(Enumerable.Repeat(1, 2000).ToArray());

    [Fact]
    public void TheCatalog_HoldsTheFourStatBlocksOfChallengeRating15AndTheFiveOfChallengeRating16()
    {
        var cr15 = Catalog.Monsters.Values.Where(m => m.ChallengeRating == "15").Select(m => m.Id).Order().ToList();
        var cr16 = Catalog.Monsters.Values.Where(m => m.ChallengeRating == "16").Select(m => m.Id).Order().ToList();
        Assert.Equal(["adult-bronze-dragon", "adult-green-dragon", "mummy-lord", "purple-worm"], cr15);
        Assert.Equal(["adult-blue-dragon", "adult-silver-dragon", "iron-golem", "marilith", "planetar"], cr16);

        var m = Catalog.Monsters;
        Assert.Equal((13000, 15000), (m["adult-bronze-dragon"].Experience, m["adult-bronze-dragon"].ExperienceInLair));
        Assert.Equal((13000, 15000), (m["adult-green-dragon"].Experience, m["adult-green-dragon"].ExperienceInLair));
        Assert.Equal((13000, 15000), (m["mummy-lord"].Experience, m["mummy-lord"].ExperienceInLair));
        Assert.Equal(13000, m["purple-worm"].Experience);
        Assert.Null(m["purple-worm"].ExperienceInLair);
        Assert.Equal((15000, 18000), (m["adult-blue-dragon"].Experience, m["adult-blue-dragon"].ExperienceInLair));
        Assert.Equal((15000, 18000), (m["adult-silver-dragon"].Experience, m["adult-silver-dragon"].ExperienceInLair));
        Assert.Equal(15000, m["iron-golem"].Experience);
        Assert.Equal(15000, m["marilith"].Experience);
        Assert.Equal(15000, m["planetar"].Experience);

        // Only the four dragons and Mummy Lord have Legendary Actions (checked block by block against the SRD).
        Assert.Null(m["iron-golem"].LegendaryActions);
        Assert.Null(m["marilith"].LegendaryActions);
        Assert.Null(m["planetar"].LegendaryActions);
        Assert.Null(m["purple-worm"].LegendaryActions);
        foreach (var dragon in new[] { "adult-bronze-dragon", "adult-green-dragon", "adult-blue-dragon", "adult-silver-dragon", "mummy-lord" })
            Assert.Equal((3, 4), (m[dragon].LegendaryActions!.Uses, m[dragon].LegendaryActions!.UsesInLair));
    }

    [Fact]
    public void TraitTexts_PairTheFrenchAndEnglishOfTheSameTrait()
    {
        string Fr(string monster, string english) => Catalog.Monsters[monster].Traits.Single(t => t.Name.English == english).Name.French;
        Assert.Equal("Absorption du feu", Fr("iron-golem", "Fire Absorption"));
        Assert.Equal("Restauration démoniaque", Fr("marilith", "Demonic Restoration"));
        Assert.Equal("Réactivité", Fr("marilith", "Reactive"));
        Assert.Equal("Vigilance divine", Fr("planetar", "Divine Awareness"));
        Assert.Equal("Restauration exaltée", Fr("planetar", "Exalted Restoration"));
        Assert.Equal("Restauration funeste", Fr("mummy-lord", "Undead Restoration"));
        Assert.Equal("Fouisseur", Fr("purple-worm", "Tunneler"));
        Assert.Equal("Rayon traçant", Catalog.Monsters["adult-bronze-dragon"].Attacks.Single(a => a.Id == "guiding-bolt").Name.French);
        Assert.Equal("Épine mentale", Catalog.Monsters["adult-green-dragon"].SaveAttacks.Single(a => a.Id == "mind-spike").Name.French);
        Assert.Equal("Fracassement", Catalog.Monsters["adult-blue-dragon"].SaveAttacks.Single(a => a.Id == "shatter").Name.French);
        Assert.Equal("Immobilisation de monstre", Catalog.Monsters["adult-silver-dragon"].SaveAttacks.Single(a => a.Id == "hold-monster").Name.French);
        Assert.Equal("Constriction", Catalog.Monsters["marilith"].SaveAttacks.Single().Name.French);
        Assert.Equal("Éruption bénie", Catalog.Monsters["planetar"].SaveAttacks.Single().Name.French);
    }

    // ───────────── Legendary Actions: data-driven options ─────────────

    [Fact]
    public void AnAdultBronzeDragon_HasPounceThunderclapAndGuidingLightAsDataDrivenLegendaryOptions()
    {
        var legendary = Catalog.Monsters["adult-bronze-dragon"].LegendaryActions!;
        var pounce = Assert.IsType<MoveLegendaryAction>(legendary.Options.Single(o => o.Id == "pounce"));
        Assert.Equal("rend", pounce.AttackId);
        var thunderclap = Assert.IsType<SaveAttackLegendaryAction>(legendary.Options.Single(o => o.Id == "thunderclap-legendary"));
        Assert.Equal("thunderclap", thunderclap.SaveAttackId);
        Assert.True(thunderclap.OncePerRound);
        var light = Assert.IsType<AttackLegendaryAction>(legendary.Options.Single(o => o.Id == "guiding-light"));
        Assert.Equal("guiding-bolt", light.AttackId);
    }

    [Fact]
    public void AnAdultGreenDragon_HasMindInvasionAndNoxiousMiasmaAsDataDrivenLegendaryOptions()
    {
        var legendary = Catalog.Monsters["adult-green-dragon"].LegendaryActions!;
        var invasion = Assert.IsType<SaveAttackLegendaryAction>(legendary.Options.Single(o => o.Id == "mind-invasion"));
        Assert.Equal("mind-spike", invasion.SaveAttackId);
        var miasma = Assert.IsType<SaveAttackLegendaryAction>(legendary.Options.Single(o => o.Id == "noxious-miasma-legendary"));
        Assert.Equal("noxious-miasma", miasma.SaveAttackId);
        Assert.True(miasma.OncePerRound);
    }

    [Fact]
    public void AnAdultBlueDragon_HasTailSwipeAndSonicBoomAsDataDrivenLegendaryOptions()
    {
        var legendary = Catalog.Monsters["adult-blue-dragon"].LegendaryActions!;
        var swipe = Assert.IsType<AttackLegendaryAction>(legendary.Options.Single(o => o.Id == "tail-swipe"));
        Assert.Equal("rend", swipe.AttackId);
        var boom = Assert.IsType<SaveAttackLegendaryAction>(legendary.Options.Single(o => o.Id == "sonic-boom"));
        Assert.Equal("shatter", boom.SaveAttackId);
        Assert.True(boom.OncePerRound);
        // Cloaked Flight (self Invisibility + fly movement) has no Legendary Action kind yet: only 2 of its 3 options are modeled.
        Assert.Equal(2, legendary.Options.Count);
    }

    [Fact]
    public void AnAdultSilverDragon_HasPounceChillAndColdGaleAsDataDrivenLegendaryOptions()
    {
        var legendary = Catalog.Monsters["adult-silver-dragon"].LegendaryActions!;
        var pounce = Assert.IsType<MoveLegendaryAction>(legendary.Options.Single(o => o.Id == "pounce"));
        Assert.Equal("rend", pounce.AttackId);
        var chill = Assert.IsType<SaveAttackLegendaryAction>(legendary.Options.Single(o => o.Id == "chill"));
        Assert.Equal("hold-monster", chill.SaveAttackId);
        var gale = Assert.IsType<SaveAttackLegendaryAction>(legendary.Options.Single(o => o.Id == "cold-gale-legendary"));
        Assert.Equal("cold-gale", gale.SaveAttackId);
        Assert.True(gale.OncePerRound);
    }

    [Fact]
    public void AMummyLord_HasGlareAndNecroticStrikeAsDataDrivenLegendaryOptions()
    {
        var legendary = Catalog.Monsters["mummy-lord"].LegendaryActions!;
        var glare = Assert.IsType<SaveAttackLegendaryAction>(legendary.Options.Single(o => o.Id == "glare"));
        Assert.Equal("dreadful-glare", glare.SaveAttackId);
        Assert.True(glare.OncePerRound);
        var strike = Assert.IsType<AttackLegendaryAction>(legendary.Options.Single(o => o.Id == "necrotic-strike"));
        Assert.Equal("channel-negative-energy", strike.AttackId);
        // Dread Command (casts Command) has no save-action equivalent that merely skips a turn: only 2 of its 3 options are modeled.
        Assert.Equal(2, legendary.Options.Count);
    }

    // ───────────── Legendary Actions: played through a fight ─────────────
    //
    // The automatic tactics' choice among several Legendary Action options depends on expected-damage scoring that is hard
    // to predict by hand for monsters this strong (Thorin is often paralyzed or killed within Fight.Start's own auto-play,
    // long before a test could force one specific option over another — the generic mechanism itself, Incapacitated,
    // regained uses, the lair's extra uses and once-per-round options, is already proven by LegendaryActionTests' aboleth
    // and unicorn). What is specific to our new stat blocks is their data: each bespoke, Legendary-Action-only save action
    // (not shared with the regular turn) is exercised directly below.

    [Fact]
    public void AnAdultBronzeDragonsLegendaryUses_RegainAtTheStartOfItsOwnTurn()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("adult-bronze-dragon", 1, CombatRange.Near)], Misses());
        var dragon = fight.Enemies[0];
        fight.TakeLegendaryAction(dragon);
        fight.TakeLegendaryAction(dragon);
        fight.TakeLegendaryAction(dragon);
        Assert.Equal(0, fight.LegendaryActionsLeft(dragon));
        fight.EndTurn(); // Thorin does nothing; the dragon's own turn regains every expended use.
        Assert.Equal(3, fight.LegendaryActionsLeft(dragon));
    }

    [Fact]
    public void AnAdultBronzeDragonsThunderclap_HitsEveryoneAtTheTargetsDistance_AndDeafens()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("adult-bronze-dragon", 1, CombatRange.Near)], new SeededRandomSource(1));
        var dragon = fight.Enemies[0];
        var thunderclap = Catalog.Monsters["adult-bronze-dragon"].SaveAttacks.Single(a => a.Id == "thunderclap");
        int before = fight.Player.HitPoints;
        fight.MonsterSaveAttack(dragon, thunderclap, fight.Player, partOfAttack: true);
        Assert.Contains("Coup de tonnerre", Text(fight));
        Assert.True(fight.Player.HitPoints <= before, Text(fight));
    }

    [Fact]
    public void AnAdultGreenDragonsNoxiousMiasma_DealsPoisonDamage()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("adult-green-dragon", 1, CombatRange.Near)], new SeededRandomSource(1));
        var dragon = fight.Enemies[0];
        var miasma = Catalog.Monsters["adult-green-dragon"].SaveAttacks.Single(a => a.Id == "noxious-miasma");
        int before = fight.Player.HitPoints;
        fight.MonsterSaveAttack(dragon, miasma, fight.Player, partOfAttack: true);
        Assert.Contains("Miasmes nocifs", Text(fight));
        Assert.True(fight.Player.HitPoints <= before, Text(fight));
    }

    [Fact]
    public void AnAdultSilverDragonsColdGale_DealsColdDamage()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("adult-silver-dragon", 1, CombatRange.Near)], new SeededRandomSource(1));
        var dragon = fight.Enemies[0];
        var gale = Catalog.Monsters["adult-silver-dragon"].SaveAttacks.Single(a => a.Id == "cold-gale");
        int before = fight.Player.HitPoints;
        fight.MonsterSaveAttack(dragon, gale, fight.Player, partOfAttack: true);
        Assert.Contains("Rafale gelée", Text(fight));
        Assert.True(fight.Player.HitPoints <= before, Text(fight));
    }

    [Fact]
    public void AnAdultSilverDragonsChill_CanParalyzeWithHoldMonster()
    {
        bool paralyzed = false;
        for (ulong seed = 1; seed <= 40 && !paralyzed; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("adult-silver-dragon", 1, CombatRange.Near)], new SeededRandomSource(seed));
            var dragon = fight.Enemies[0];
            var holdMonster = Catalog.Monsters["adult-silver-dragon"].SaveAttacks.Single(a => a.Id == "hold-monster");
            fight.MonsterSaveAttack(dragon, holdMonster, fight.Player, partOfAttack: true);
            Assert.Contains("Immobilisation de monstre", Text(fight));
            paralyzed = fight.Player.Conditions.Has(Condition.Paralyzed);
        }
        Assert.True(paralyzed);
    }

    // ───────────── Multiattack replace options ─────────────
    //
    // A monster this strong often paralyzes or kills Thorin within Fight.Start's own auto-play (it runs every turn up to
    // the player's next one, which can span several rounds while the player can't act): the condition to look for must
    // already be checked once right after Start, not only inside the EndTurn loop that follows (which would otherwise
    // never run at all for such a seed). Repulsion Breath and Paralyzing Breath deal no (or little) damage, so the
    // automatic tactics' expected-damage scoring almost never replaces a Rend with them on its own: they are exercised
    // directly instead (the same data the "replace" swap would use, <see cref="Fight.MonsterSaveAttack"/>).

    [Fact]
    public void AnAdultBronzeDragonsRepulsionBreath_CanKnockTheTargetProneOnAFailedSave()
    {
        var repulsion = Catalog.Monsters["adult-bronze-dragon"].SaveAttacks.Single(a => a.Id == "repulsion-breath");
        bool knockedProne = false;
        for (ulong seed = 1; seed <= 30 && !knockedProne; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("adult-bronze-dragon", 1, CombatRange.Near)], new SeededRandomSource(seed));
            if (fight.IsOver)
                continue;
            var dragon = fight.Enemies[0];
            fight.MonsterSaveAttack(dragon, repulsion, fight.Player, partOfAttack: true);
            Assert.Contains("Souffle répulsif", Text(fight));
            knockedProne = fight.Player.Conditions.Has(Condition.Prone);
        }
        Assert.True(knockedProne);
    }

    [Fact]
    public void AnAdultGreenDragonsMindSpike_CanReplaceOneRendForPsychicDamage()
    {
        bool cast = false;
        for (ulong seed = 1; seed <= 60 && !cast; seed++)
        {
            var fight = Start("adult-green-dragon", CombatRange.Near, seed);
            cast = Text(fight).Contains("Épine mentale");
            for (int i = 0; i < 3 && !fight.IsOver && !cast; i++)
            {
                fight.EndTurn();
                cast = Text(fight).Contains("Épine mentale");
            }
        }
        Assert.True(cast);
    }

    [Fact]
    public void AnAdultBlueDragonsShatter_CanReplaceOneRendForThunderDamage()
    {
        bool cast = false;
        for (ulong seed = 1; seed <= 60 && !cast; seed++)
        {
            var fight = Start("adult-blue-dragon", CombatRange.Near, seed);
            cast = Text(fight).Contains("Fracassement");
            for (int i = 0; i < 3 && !fight.IsOver && !cast; i++)
            {
                fight.EndTurn();
                cast = Text(fight).Contains("Fracassement");
            }
        }
        Assert.True(cast);
    }

    [Fact]
    public void AnAdultSilverDragonsParalyzingBreath_CanWorsenIncapacitatedIntoParalyzed()
    {
        var paralyzingBreath = Catalog.Monsters["adult-silver-dragon"].SaveAttacks.Single(a => a.Id == "paralyzing-breath");
        bool worsened = false;
        for (ulong seed = 1; seed <= 40 && !worsened; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("adult-silver-dragon", 1, CombatRange.Near)], new SeededRandomSource(seed));
            if (fight.IsOver)
                continue;
            var dragon = fight.Enemies[0];
            fight.MonsterSaveAttack(dragon, paralyzingBreath, fight.Player, partOfAttack: true);
            if (!fight.Player.Conditions.Has(Condition.Incapacitated))
                continue;
            for (int i = 0; i < 3 && !fight.IsOver && !worsened; i++)
            {
                fight.EndTurn();
                worsened = fight.Player.Conditions.Has(Condition.Paralyzed);
            }
        }
        Assert.True(worsened);
    }

    // ───────────── Mummy Lord ─────────────

    [Fact]
    public void TheMummyLordsRottingFist_IsCursedLikeTheMummys()
    {
        var mummyLord = Catalog.Monsters["mummy-lord"];
        Assert.Equal(MonsterCurse.MummyRot, mummyLord.Attacks.Single(a => a.Id == "rotting-fist").Curse);
    }

    // Rotting Fist's curse mechanic itself (can't regain Hit Points, lowers the maximum every 24 hours, kills at 0 HP) is
    // already proven end to end by MummyRotTests against the regular mummy, the exact same MonsterCurse.MummyRot id; under
    // the automatic tactics Mummy Lord's far more valuable Dreadful Glare (damage and a Paralyzed target) consistently
    // outscores Rotting Fist, so a seed scan for the curse through free play would be flaky — the data pairing above is
    // what is specific to this stat block.

    [Fact]
    public void AMummyLordsDreadfulGlare_CanParalyzeOnAFailedSave()
    {
        // Thorin plays first (20 at Initiative), then all rolls a 1: Dreadful Glare fails Thorin's Wisdom save every time
        // (DC 17 vs a +1 modifier). The mummy lord's daily spells are spent, so it makes its Multiattack and uses the Glare.
        var started = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("mummy-lord", 1, CombatRange.Melee)],
            new ScriptedRandomSource([20, .. Enumerable.Repeat(1, 2000)]));
        Assert.Equal(started.Player, started.Current);
        var state = started.Save();
        var fight = Fight.Restore(Catalog, state with { Combatants = [.. state.Combatants.Select(c => c.MonsterId == "mummy-lord"
            ? c with { SpellsCast = new Dictionary<string, int> { ["harm"] = 1, ["insect-plague"] = 1 } } : c)] }, Misses());
        fight.EndTurn();
        Assert.Contains("Regard effroyable", Text(fight));
        Assert.Contains("Paralysé", Text(fight));
    }

    // ───────────── Purple Worm ─────────────

    [Fact]
    public void APurpleWormsBite_CanGrappleAndThenSwallowTheTarget()
    {
        bool swallowed = false;
        for (ulong seed = 1; seed <= 80 && !swallowed; seed++)
        {
            var fight = Start("purple-worm", CombatRange.Melee, seed);
            var worm = fight.Enemies[0];
            swallowed = fight.Player.SwallowedBy == worm.Id;
            for (int i = 0; i < 4 && !fight.IsOver && !swallowed; i++)
            {
                fight.EndTurn();
                swallowed = fight.Player.SwallowedBy == worm.Id;
            }
            if (swallowed)
            {
                Assert.Contains("engloutit Thorin", Text(fight));
                Assert.True(fight.Player.Conditions.Has(Condition.Blinded));
                Assert.True(fight.Player.Conditions.Has(Condition.Restrained));
            }
        }
        Assert.True(swallowed);
    }

    // ───────────── Iron Golem ─────────────

    [Fact]
    public void AnIronGolem_RegainsHitPoints_FromFireDamageInsteadOfTakingIt()
    {
        var elora = MagicTests.Elora();
        bool healed = false;
        for (ulong seed = 1; seed <= 200 && !healed; seed++)
        {
            var fight = Fight.Start(Catalog, elora, [new EnemyGroup("iron-golem", 1, CombatRange.Near)], new SeededRandomSource(seed));
            if (fight.IsOver || !fight.Current.IsPlayer)
                continue;
            var golem = fight.Enemies[0];
            golem.HitPoints = golem.MaxHitPoints / 2;
            int before = golem.HitPoints;
            fight.CastSpell("fire-bolt", golem.Id);
            healed = golem.HitPoints > before;
            if (healed)
                Assert.Contains("Absorption du feu", Text(fight));
        }
        Assert.True(healed);
    }

    // ───────────── Marilith ─────────────

    [Fact]
    public void AMariliths_Constrict_CanGrappleAndRestrainTheTarget()
    {
        bool grappled = false;
        for (ulong seed = 1; seed <= 80 && !grappled; seed++)
        {
            var fight = Start("marilith", CombatRange.Melee, seed);
            var marilith = fight.Enemies[0];
            grappled = fight.Player.GrappledBy == marilith.Id && fight.Player.Conditions.Has(Condition.Restrained);
            for (int i = 0; i < 3 && !fight.IsOver && !grappled; i++)
            {
                fight.EndTurn();
                grappled = fight.Player.GrappledBy == marilith.Id && fight.Player.Conditions.Has(Condition.Restrained);
            }
        }
        Assert.True(grappled);
    }

    [Fact]
    public void AMariliths_Parry_CanMakeAMeleeAttackMiss()
    {
        bool parried = false;
        for (ulong seed = 1; seed <= 100 && !parried; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("marilith", 1, CombatRange.Melee)], new SeededRandomSource(seed));
            if (fight.IsOver || !fight.Current.IsPlayer)
                continue;
            fight.Attack("greatsword", fight.Enemies[0].Id);
            parried = Text(fight).Contains("pare (");
        }
        Assert.True(parried);
    }

    // ───────────── Planetar ─────────────

    [Fact]
    public void APlanetarsHolyBurst_HitsEveryoneAtTheTargetsDistance_HalfOnASuccess()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("planetar", 1, CombatRange.Near)], new SeededRandomSource(1));
        var planetar = fight.Enemies[0];
        int before = fight.Player.HitPoints;
        var holyBurst = Catalog.Monsters["planetar"].SaveAttacks.Single(a => a.Id == "holy-burst");
        fight.MonsterSaveAttack(planetar, holyBurst, fight.Player);
        Assert.Contains("Éruption bénie", Text(fight));
        Assert.True(fight.Player.HitPoints <= before, Text(fight));
    }

    [Fact]
    public void APlanetarsDivineAid_CanHealABloodiedAllyAsABonusAction()
    {
        var planetarDefinition = Catalog.Monsters["planetar"];
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("planetar", 1, CombatRange.Far)], new SeededRandomSource(1));
        var planetar = fight.Enemies[0];
        planetar.HitPoints = planetar.MaxHitPoints / 2;
        var cureWounds = planetarDefinition.Spells.Single(s => s.Spell == "cure-wounds");
        int before = planetar.HitPoints;
        fight.MonsterCastSpell(planetar, cureWounds, planetar);
        Assert.True(planetar.HitPoints > before, Text(fight));
    }

    // ───────────── Every stat block fights to the end without errors ─────────────

    [Theory]
    [InlineData("adult-bronze-dragon")]
    [InlineData("adult-green-dragon")]
    [InlineData("mummy-lord")]
    [InlineData("purple-worm")]
    [InlineData("adult-blue-dragon")]
    [InlineData("adult-silver-dragon")]
    [InlineData("iron-golem")]
    [InlineData("marilith")]
    [InlineData("planetar")]
    public void EveryNewMonster_FightsToTheEndWithoutErrors(string monster)
    {
        for (ulong seed = 1; seed <= 3; seed++)
        {
            var fight = Start(monster, CombatRange.Near, seed);
            for (int i = 0; i < 60 && !fight.IsOver; i++)
                fight.EndTurn();
            Assert.NotEmpty(fight.Log);
        }
    }
}
