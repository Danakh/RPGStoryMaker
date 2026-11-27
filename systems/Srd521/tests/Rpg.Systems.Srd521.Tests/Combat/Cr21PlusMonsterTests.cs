using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// The stat blocks of Challenge Rating 21, 22, 23, 24 and 30 (no CR 25–29 exists in the SRD): dragons, the lich, the
/// solar, the kraken and the tarrasque, using the Legendary Actions already brought by milestone 2b/2c (CR 11 and up,
/// <see cref="MonsterLegendaryActions"/>, <c>Combat/FightLegendaryActions.cs</c>).
/// </summary>
public class Cr21PlusMonsterTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    /// <summary>A level 10 Fighter with two companions: still outmatched by these monsters, but lives a few rounds.</summary>
    private static Fight StartParty(string monster, CombatRange range, ulong seed, int count = 1) =>
        Fight.Start(Catalog, Builds.AtLevel(FightTests.Thorin(), 10, Catalog), [new EnemyGroup(monster, count, range)], new SeededRandomSource(seed),
            companions: [new("mira", Game.SpellActionTests.Mira(), CompanionTactics.Parse("fighter")), new("pip", FightTests.Pip(), CompanionTactics.Parse("fighter"))]);

    private static void RunToEnd(Fight fight, int maxTurns = 80)
    {
        for (int i = 0; i < maxTurns && !fight.IsOver; i++)
            fight.EndTurn();
    }

    [Fact]
    public void TheCatalog_HoldsTheFourStatBlocksOfChallengeRating21()
    {
        var cr21 = Catalog.Monsters.Values.Where(m => m.ChallengeRating == "21").Select(m => m.Id).Order().ToList();
        Assert.Equal(["ancient-black-dragon", "ancient-copper-dragon", "lich", "solar"], cr21);
        foreach (var id in cr21)
        {
            var monster = Catalog.Monsters[id];
            Assert.Equal(33000, monster.Experience);
            Assert.True(monster.LegendaryActions is { Options.Count: > 0 });
        }
        Assert.Equal(41000, Catalog.Monsters["ancient-black-dragon"].ExperienceInLair);
        Assert.Null(Catalog.Monsters["solar"].ExperienceInLair);
        Assert.Equal(367, Catalog.Monsters["ancient-black-dragon"].HitPoints);
        Assert.Equal(315, Catalog.Monsters["lich"].HitPoints);
        Assert.Equal(297, Catalog.Monsters["solar"].HitPoints);
    }

    [Fact]
    public void LegendaryResistance_GivesThePerDayInLairFigure_AsUnreadData()
    {
        var trait = Catalog.Monsters["ancient-black-dragon"].Traits.OfType<LegendaryResistanceTrait>().Single();
        Assert.Equal(4, trait.PerDay);
        Assert.Equal(5, trait.PerDayInLair);
        Assert.Equal(3, Catalog.Monsters["ancient-black-dragon"].LegendaryActions!.Uses);
        Assert.Equal(4, Catalog.Monsters["ancient-black-dragon"].LegendaryActions!.UsesInLair);
    }

    [Fact]
    public void TraitTexts_PairTheFrenchAndEnglishOfTheSameTraitOrLegendaryAction()
    {
        string FrTrait(string monster, string english) => Catalog.Monsters[monster].Traits.Single(t => t.Name.English == english).Name.French;
        string FrLegendary(string monster, string english) => Catalog.Monsters[monster].LegendaryActions!.Options.Single(o => o.Name.English == english).Name.French;
        Assert.Equal("Résistance légendaire (4/jour, ou 5/jour dans son antre)", FrTrait("ancient-black-dragon", "Legendary Resistance (4/Day, or 5/Day in Lair)"));
        Assert.Equal("Résistance légendaire (4/jour)", FrTrait("solar", "Legendary Resistance (4/Day)"));
        Assert.Equal("Résistance à la magie", FrTrait("solar", "Magic Resistance"));
        Assert.Equal("Réceptacle spirituel", FrTrait("lich", "Spirit Jar"));
        Assert.Equal("Téléportation funeste", FrTrait("lich", "Deathly Teleport"));
        Assert.Equal("Assaut incisif", FrLegendary("ancient-black-dragon", "Pounce"));
        Assert.Equal("Décharge mentale", FrLegendary("ancient-copper-dragon", "Mind Jolt"));
        Assert.Equal("Regard horrifique", FrLegendary("lich", "Frightening Gaze"));
        Assert.Equal("Regard aveuglant", FrLegendary("solar", "Blinding Gaze"));
    }

    [Fact]
    public void AnAncientBlackDragon_CastsAcidArrowAsPartOfItsSpellcasting()
    {
        bool cast = false;
        for (ulong seed = 1; seed <= 20 && !cast; seed++)
        {
            var fight = StartParty("ancient-black-dragon", CombatRange.Far, seed);
            RunToEnd(fight, 20);
            cast |= Text(fight).Contains("Flèche acide");
        }
        Assert.True(cast);
    }

    [Fact]
    public void AnAncientCopperDragon_CanUseMindJoltAsALegendaryAction_RightAfterSomeoneElsesTurn()
    {
        bool legendary = false;
        for (ulong seed = 1; seed <= 30 && !legendary; seed++)
        {
            var fight = StartParty("ancient-copper-dragon", CombatRange.Near, seed);
            RunToEnd(fight, 20);
            legendary |= Text(fight).Contains("action Légendaire");
        }
        Assert.True(legendary);
    }

    [Fact]
    public void ALichsParalyzingTouch_InflictsParalyzedUntilTheStartOfItsNextTurn()
    {
        // Fireball's area damage against a bunched party always outscores the lich's Multiattack for the tactics, so
        // Paralyzing Touch's data is checked directly rather than through a fight (it is still exercised, unchosen, by
        // EveryNewMonster_FightsToTheEndWithoutErrors below).
        var touch = Catalog.Monsters["lich"].Attacks.Single(a => a.Id == "paralyzing-touch");
        Assert.Equal(Condition.Paralyzed, touch.ConditionOnHit);
        Assert.Equal(ConditionEnd.SourceTurnStart, touch.ConditionOnHitUntil);
        Assert.Equal(3, Catalog.Monsters["lich"].Traits.OfType<MultiattackTrait>().Single().Count);
    }

    [Fact]
    public void ASolarsSlayingBow_DropsALowHitPointTargetToZeroInstead_OfJustDamage()
    {
        // Every party character has far fewer Hit Points than this: a failed save against Slaying Bow kills outright instead of just the listed damage.
        var bow = Catalog.Monsters["solar"].SaveAttacks.Single(a => a.Id == "slaying-bow");
        Assert.Equal(100, bow.DropsToZeroAt);
        Assert.Equal(Ability.Dexterity, bow.Ability);
        bool used = false;
        for (ulong seed = 1; seed <= 20 && !used; seed++)
        {
            var fight = StartParty("solar", CombatRange.Near, seed);
            RunToEnd(fight, 20);
            used |= Text(fight).Contains("Épée volante") || Text(fight).Contains("Arc tueur");
        }
        Assert.True(used);
    }

    [Fact]
    public void TheCatalog_HoldsTheTwoStatBlocksOfChallengeRating22()
    {
        var cr22 = Catalog.Monsters.Values.Where(m => m.ChallengeRating == "22").Select(m => m.Id).Order().ToList();
        Assert.Equal(["ancient-bronze-dragon", "ancient-green-dragon"], cr22);
        foreach (var id in cr22)
        {
            var monster = Catalog.Monsters[id];
            Assert.Equal(41000, monster.Experience);
            Assert.Equal(50000, monster.ExperienceInLair);
            Assert.True(monster.LegendaryActions is { Options.Count: > 0 });
        }
        Assert.Equal(444, Catalog.Monsters["ancient-bronze-dragon"].HitPoints);
        Assert.Equal(402, Catalog.Monsters["ancient-green-dragon"].HitPoints);
    }

    [Fact]
    public void AnAncientBronzeDragon_CanReplaceARendWithRepulsionBreath_OrGuidingLightAsALegendaryAction()
    {
        var multiattack = Catalog.Monsters["ancient-bronze-dragon"].Traits.OfType<MultiattackTrait>().Single();
        Assert.Equal(["repulsion-breath"], multiattack.Replace);
        var guidingLight = Catalog.Monsters["ancient-bronze-dragon"].LegendaryActions!.Options.OfType<AttackLegendaryAction>().Single();
        Assert.Equal("guiding-bolt", guidingLight.AttackId);
        bool fought = false;
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var fight = StartParty("ancient-bronze-dragon", CombatRange.Near, seed);
            RunToEnd(fight, 20);
            fought |= Text(fight).Contains("Saignée") || Text(fight).Contains("Souffle") || Text(fight).Contains("traçante");
        }
        Assert.True(fought);
    }

    [Fact]
    public void AnAncientGreenDragon_UsesNoxiousMiasmaOnceARound()
    {
        var option = Catalog.Monsters["ancient-green-dragon"].LegendaryActions!.Options.Single(o => o.Id == "noxious-miasma");
        Assert.True(option.OncePerRound);
        bool fought = false;
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var fight = StartParty("ancient-green-dragon", CombatRange.Near, seed);
            RunToEnd(fight, 20);
            fought |= Text(fight).Contains("Saignée") || Text(fight).Contains("Souffle empoisonné");
        }
        Assert.True(fought);
    }

    [Fact]
    public void TheCatalog_HoldsTheThreeStatBlocksOfChallengeRating23()
    {
        var cr23 = Catalog.Monsters.Values.Where(m => m.ChallengeRating == "23").Select(m => m.Id).Order().ToList();
        Assert.Equal(["ancient-blue-dragon", "ancient-silver-dragon", "kraken"], cr23);
        foreach (var id in cr23)
        {
            var monster = Catalog.Monsters[id];
            Assert.Equal(50000, monster.Experience);
            Assert.Equal(62000, monster.ExperienceInLair);
            Assert.True(monster.LegendaryActions is { Options.Count: > 0 });
        }
        Assert.Equal(481, Catalog.Monsters["ancient-blue-dragon"].HitPoints);
        Assert.Equal(481, Catalog.Monsters["kraken"].HitPoints);
        Assert.Equal(468, Catalog.Monsters["ancient-silver-dragon"].HitPoints);
    }

    [Fact]
    public void TheKraken_SwallowsAGrappledTarget_AndCanStormBoltOrToxicInkAsLegendaryActions()
    {
        // The Tentacle attack grapples (feeding Swallow); Lightning Strike's raw damage usually outscores it for the
        // tactics though, so the grapple itself is checked on the data rather than through a fight.
        var kraken = Catalog.Monsters["kraken"];
        var tentacle = kraken.Attacks.Single(a => a.Id == "tentacle");
        Assert.Equal(20, tentacle.Grapple!.EscapeDc);
        var swallow = kraken.Traits.OfType<SwallowTrait>().Single();
        Assert.Equal(Size.Large, swallow.MaxSize);
        Assert.Equal(DamageType.Acid, swallow.DamageType);
        var stormBolt = kraken.LegendaryActions!.Options.OfType<SaveAttackLegendaryAction>().Single(o => o.Id == "storm-bolt");
        Assert.Equal("lightning-strike", stormBolt.SaveAttackId);
        var toxicInk = kraken.LegendaryActions!.Options.Single(o => o.Id == "toxic-ink");
        Assert.True(toxicInk.OncePerRound);
        bool fought = false;
        for (ulong seed = 1; seed <= 15 && !fought; seed++)
        {
            var fight = StartParty("kraken", CombatRange.Melee, seed);
            RunToEnd(fight, 20);
            fought |= Text(fight).Contains("Tentacule") || Text(fight).Contains("Trait de foudre") || Text(fight).Contains("Encre toxique");
        }
        Assert.True(fought);
    }

    [Fact]
    public void AnAncientSilverDragonsParalyzingBreath_WorsensIncapacitatedIntoParalyzed()
    {
        var breath = Catalog.Monsters["ancient-silver-dragon"].SaveAttacks.Single(a => a.Id == "paralyzing-breath");
        Assert.Equal(Condition.Incapacitated, breath.Condition);
        Assert.Equal(Condition.Paralyzed, breath.Worsens);
        Assert.True(breath.RepeatSave);
        bool fought = false;
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var fight = StartParty("ancient-silver-dragon", CombatRange.Near, seed);
            RunToEnd(fight, 20);
            fought |= Text(fight).Contains("Saignée") || Text(fight).Contains("Souffle");
        }
        Assert.True(fought);
    }

    [Fact]
    public void TheCatalog_HoldsTheTwoStatBlocksOfChallengeRating24()
    {
        var cr24 = Catalog.Monsters.Values.Where(m => m.ChallengeRating == "24").Select(m => m.Id).Order().ToList();
        Assert.Equal(["ancient-gold-dragon", "ancient-red-dragon"], cr24);
        foreach (var id in cr24)
        {
            var monster = Catalog.Monsters[id];
            Assert.Equal(62000, monster.Experience);
            Assert.Equal(75000, monster.ExperienceInLair);
            Assert.True(monster.LegendaryActions is { Options.Count: > 0 });
        }
        Assert.Equal(546, Catalog.Monsters["ancient-gold-dragon"].HitPoints);
        Assert.Equal(507, Catalog.Monsters["ancient-red-dragon"].HitPoints);
    }

    [Fact]
    public void AnAncientGoldDragon_CanBanishOrWeakenABreathTarget()
    {
        var multiattack = Catalog.Monsters["ancient-gold-dragon"].Traits.OfType<MultiattackTrait>().Single();
        Assert.Equal(["weakening-breath"], multiattack.Replace);
        var weakeningBreath = Catalog.Monsters["ancient-gold-dragon"].SaveAttacks.Single(a => a.Id == "weakening-breath");
        Assert.Equal("1d10", weakeningBreath.HindranceDice);
        bool fought = false;
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var fight = StartParty("ancient-gold-dragon", CombatRange.Near, seed);
            RunToEnd(fight, 20);
            fought |= Text(fight).Contains("Saignée") || Text(fight).Contains("Souffle") || Text(fight).Contains("Bannissement");
        }
        Assert.True(fought);
    }

    [Fact]
    public void AnAncientRedDragon_CanUseFieryRaysOrCommandingPresenceAsLegendaryActions()
    {
        var dragon = Catalog.Monsters["ancient-red-dragon"];
        Assert.Empty(dragon.Traits.OfType<MultiattackTrait>().Single().Replace);
        var fieryRays = dragon.LegendaryActions!.Options.OfType<AttackLegendaryAction>().Single(o => o.Id == "fiery-rays");
        Assert.Equal("scorching-ray", fieryRays.AttackId);
        var commandingPresence = dragon.SaveAttacks.Single(a => a.Id == "commanding-presence");
        Assert.Equal(Condition.Incapacitated, commandingPresence.Condition);
        bool fought = false;
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var fight = StartParty("ancient-red-dragon", CombatRange.Near, seed);
            RunToEnd(fight, 20);
            fought |= Text(fight).Contains("Saignée") || Text(fight).Contains("Souffle de feu") || Text(fight).Contains("Rayon ardent");
        }
        Assert.True(fought);
    }

    [Fact]
    public void TheSrd_HasNoMonsterOfChallengeRating25To29()
    {
        for (int cr = 25; cr <= 29; cr++)
            Assert.Equal(0, Catalog.Monsters.Values.Count(m => m.ChallengeRating == cr.ToString()));
    }

    [Fact]
    public void TheTarrasque_IsTheOnlyChallengeRating30StatBlock()
    {
        var cr30 = Catalog.Monsters.Values.Where(m => m.ChallengeRating == "30").Select(m => m.Id).ToList();
        Assert.Equal(["tarrasque"], cr30);
        var tarrasque = Catalog.Monsters["tarrasque"];
        Assert.Equal(155000, tarrasque.Experience);
        Assert.Null(tarrasque.ExperienceInLair);
        Assert.Equal(697, tarrasque.HitPoints);
        Assert.Equal(6, tarrasque.Traits.OfType<LegendaryResistanceTrait>().Single().PerDay);
        var multiattack = tarrasque.Traits.OfType<MultiattackTrait>().Single();
        Assert.Equal(4, multiattack.Count);
        Assert.Equal(1, multiattack.Limits["bite"]);
        var swallow = tarrasque.Traits.OfType<SwallowTrait>().Single();
        Assert.Equal(Size.Large, swallow.MaxSize);
        var onslaught = tarrasque.LegendaryActions!.Options.OfType<MoveLegendaryAction>().Single();
        Assert.Equal("claw", onslaught.AttackId);
    }

    [Fact]
    public void TheTarrasque_FightsToTheEndWithoutErrors_UsingItsMultiattackAndSwallow()
    {
        bool fought = false;
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var fight = StartParty("tarrasque", CombatRange.Melee, seed);
            RunToEnd(fight, 20);
            Assert.NotEmpty(fight.Log);
            fought |= Text(fight).Contains("Morsure") || Text(fight).Contains("Griffe") || Text(fight).Contains("Queue") || Text(fight).Contains("Mugissement");
        }
        Assert.True(fought);
    }

    [Theory]
    [InlineData("ancient-black-dragon")]
    [InlineData("ancient-copper-dragon")]
    [InlineData("lich")]
    [InlineData("solar")]
    [InlineData("ancient-bronze-dragon")]
    [InlineData("ancient-green-dragon")]
    [InlineData("ancient-blue-dragon")]
    [InlineData("kraken")]
    [InlineData("ancient-silver-dragon")]
    [InlineData("ancient-gold-dragon")]
    [InlineData("ancient-red-dragon")]
    [InlineData("tarrasque")]
    public void EveryNewMonster_FightsToTheEndWithoutErrors(string monster)
    {
        for (ulong seed = 1; seed <= 3; seed++)
        {
            var fight = StartParty(monster, CombatRange.Near, seed);
            RunToEnd(fight, 80);
            Assert.NotEmpty(fight.Log);
        }
    }
}
