using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// The stat blocks of Challenge Rating 13 (milestone 2b): the adult brass and white dragons, the nalfeshnee, the rakshasa,
/// the storm giant and the vampire — the first monsters to carry Legendary Actions (<see cref="MonsterLegendaryActions"/>,
/// <see cref="FightLegendaryActions"/>).
/// </summary>
public class Cr13MonsterTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static Fight Start(string monster, CombatRange range, params int[] dice) =>
        Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup(monster, 1, range)], new ScriptedRandomSource(dice));

    /// <summary>A level 10 Fighter with two companions: sturdy enough to survive a few rounds against these monsters.</summary>
    private static Fight StartParty(string monster, CombatRange range, ulong seed) =>
        Fight.Start(Catalog, Builds.AtLevel(FightTests.Thorin(), 10, Catalog), [new EnemyGroup(monster, 1, range)], new SeededRandomSource(seed),
            companions: [new("mira", Game.SpellActionTests.Mira(), CompanionTactics.Parse("fighter")), new("pip", FightTests.Pip(), CompanionTactics.Parse("fighter"))]);

    [Fact]
    public void TheCatalog_HoldsTheSixStatBlocksOfChallengeRating13()
    {
        var cr13 = Catalog.Monsters.Values.Where(m => m.ChallengeRating == "13").Select(m => m.Id).Order().ToList();
        Assert.Equal(["adult-brass-dragon", "adult-white-dragon", "nalfeshnee", "rakshasa", "storm-giant", "vampire"], cr13);

        var m = Catalog.Monsters;
        // XP matches CR (10,000) and Hit Points are the average of the hit dice.
        Assert.All(cr13, id => Assert.Equal(10000, m[id].Experience));
        Assert.Equal(172, m["adult-brass-dragon"].HitPoints);
        Assert.Equal(195, m["vampire"].HitPoints);

        // The lair variant (uses, Legendary Resistance uses a day, victory XP) only on the dragons and the vampire.
        Assert.Equal(11500, m["adult-brass-dragon"].ExperienceInLair);
        Assert.Equal(11500, m["adult-white-dragon"].ExperienceInLair);
        Assert.Equal(11500, m["vampire"].ExperienceInLair);
        Assert.Null(m["nalfeshnee"].ExperienceInLair);
        Assert.Null(m["rakshasa"].ExperienceInLair);
        Assert.Null(m["storm-giant"].ExperienceInLair);
        Assert.Equal(4, m["vampire"].Traits.OfType<LegendaryResistanceTrait>().Single().PerDayInLair);

        // Legendary Actions: the two dragons and the vampire have them; the demons and the giant do not.
        foreach (var id in new[] { "adult-brass-dragon", "adult-white-dragon", "vampire" })
            Assert.NotNull(m[id].LegendaryActions);
        foreach (var id in new[] { "nalfeshnee", "rakshasa", "storm-giant" })
            Assert.Null(m[id].LegendaryActions);

        // Multiattack: a Rend replaced by a recharge breath (the brass dragon) and a Grave Strike Multiattack that also uses Bite.
        Assert.Equal(["sleep-breath"], m["adult-brass-dragon"].Traits.OfType<MultiattackTrait>().Single().Replace);
        Assert.Equal(["bite"], m["vampire"].Traits.OfType<MultiattackTrait>().Single().With);

        // A vampiric attack that grapples and a save action that drains the target's Hit Point maximum.
        Assert.Equal(2, m["vampire"].Attacks.Single(a => a.Id == "grave-strike").Grapple!.Limit);
        Assert.True(m["vampire"].SaveAttacks.Single(a => a.Id == "bite").DrainsMaximum);

        // Proficiency Bonus by Challenge Rating: +5 for CR 13–16.
        Assert.All(cr13, id => Assert.Equal(5, m[id].ProficiencyBonus));
    }

    [Fact]
    public void TraitTexts_PairTheFrenchAndEnglishOfTheSameTrait()
    {
        string Fr(string monster, string english) => Catalog.Monsters[monster].Traits.Single(t => t.Name.English == english).Name.French;
        Assert.Equal("Restauration démoniaque", Fr("nalfeshnee", "Demonic Restoration"));
        Assert.Equal("Téléportation", Fr("nalfeshnee", "Teleport"));
        Assert.Equal("Résistance à la magie suprême", Fr("rakshasa", "Greater Magic Resistance"));
        Assert.Equal("Restauration fiélonne", Fr("rakshasa", "Fiendish Restoration"));
        Assert.Equal("Amphibie", Fr("storm-giant", "Amphibious"));
        Assert.Equal("Échappatoire brumeuse", Fr("vampire", "Misty Escape"));
        Assert.Equal("Pattes d’araignée", Fr("vampire", "Spider Climb"));
        Assert.Equal("Marche sur la glace", Fr("adult-white-dragon", "Ice Walk"));
        Assert.Equal("Saignée", Catalog.Monsters["adult-white-dragon"].Attacks.Single(a => a.Id == "rend").Name.French);
        // Legendary options, paired by content (the EN and FR option lists are each alphabetical in their own language).
        string FrOption(string monster, string id) => Catalog.Monsters[monster].LegendaryActions!.Options.Single(o => o.Id == id).Name.French;
        Assert.Equal("Assaut incisif", FrOption("adult-brass-dragon", "pounce"));
        Assert.Equal("Sables brûlants", FrOption("adult-brass-dragon", "scorching-sands"));
        Assert.Equal("Décharge de gel", FrOption("adult-white-dragon", "freezing-burst"));
        Assert.Equal("Frappe immortelle", FrOption("vampire", "deathless-strike"));
    }

    // ───────────── Legendary Actions: the dragons' Pounce, and the vampire's Deathless Strike ─────────────

    [Fact]
    public void TheAdultBrassDragon_TakesALegendaryAction_EitherPounceOrScorchingSands()
    {
        var fight = Start("adult-brass-dragon", CombatRange.Near, Enumerable.Repeat(1, 200).ToArray());
        var dragon = fight.Enemies[0];
        fight.TakeLegendaryAction(dragon);
        var log = Text(fight);
        Assert.True(log.Contains("Assaut incisif") || log.Contains("Sables brûlants"), log);
        Assert.Equal(2, fight.LegendaryActionsLeft(dragon));
    }

    [Fact]
    public void TheAdultWhiteDragon_TakesALegendaryAction_EitherPounceOrFreezingBurst()
    {
        var fight = Start("adult-white-dragon", CombatRange.Near, Enumerable.Repeat(1, 200).ToArray());
        var dragon = fight.Enemies[0];
        fight.TakeLegendaryAction(dragon);
        var log = Text(fight);
        Assert.True(log.Contains("Assaut incisif") || log.Contains("Décharge de gel"), log);
    }

    [Fact]
    public void AVampire_TakesDeathlessStrike_MovingThenStrikingWithGraveStrike()
    {
        var fight = Start("vampire", CombatRange.Far, Enumerable.Repeat(1, 200).ToArray());
        var vampire = fight.Enemies[0];
        Assert.Equal((3, 4), (vampire.Monster!.LegendaryActions!.Uses, vampire.Monster.LegendaryActions!.UsesInLair));
        fight.TakeLegendaryAction(vampire);
        Assert.Contains("Frappe immortelle", Text(fight));
        Assert.Equal(2, fight.LegendaryActionsLeft(vampire));
    }

    // ───────────── Multiattack, save actions and conditions actually played ─────────────

    [Fact]
    public void AVampiresGraveStrike_Grapples_AndItsBite_DrainsTheTargetsMaximum()
    {
        bool grappled = false, drained = false;
        for (ulong seed = 1; seed <= 40 && !(grappled && drained); seed++)
        {
            var sheet = Builds.AtLevel(FightTests.Thorin(), 10, Catalog);
            var fight = Fight.Start(Catalog, sheet, [new EnemyGroup("vampire", 1, CombatRange.Melee)], new SeededRandomSource(seed));
            int before = fight.Player.MaxHitPoints;
            for (int i = 0; i < 6 && !fight.IsOver; i++)
            {
                fight.EndTurn();
                grappled |= fight.Player.GrappledBy is not null;
                drained |= fight.Player.MaxHitPoints < before;
            }
        }
        Assert.True(grappled);
        Assert.True(drained);
    }

    [Fact]
    public void AStormGiantsThunderbolt_BlindsOnAHit()
    {
        bool blinded = false;
        for (ulong seed = 1; seed <= 40 && !blinded; seed++)
        {
            var fight = StartParty("storm-giant", CombatRange.Far, seed);
            for (int i = 0; i < 6 && !fight.IsOver && !blinded; i++)
            {
                fight.EndTurn();
                blinded = Text(fight).Contains("Aveuglé");
            }
        }
        Assert.True(blinded);
    }

    [Fact]
    public void AStormGiantsLightningStorm_HitsTheWholeGroup_HalfDamageOnASuccessfulSave()
    {
        var giant = Catalog.Monsters["storm-giant"];
        var storm = giant.SaveAttacks.Single(a => a.Id == "lightning-storm");
        Assert.Equal(18, storm.Dc);
        Assert.True(storm.HalfOnSuccess);
        Assert.Equal(MonsterArea.Group, storm.Area);
    }

    [Fact]
    public void ANalfeshneesHorrorNimbus_FrightensOnAFailedWisdomSave()
    {
        var fight = Start("nalfeshnee", CombatRange.Melee, Enumerable.Repeat(1, 200).ToArray());
        var nalfeshnee = fight.Enemies[0];
        var horrorNimbus = Catalog.Monsters["nalfeshnee"].SaveAttacks.Single(a => a.Id == "horror-nimbus");
        fight.MonsterSaveAttack(nalfeshnee, horrorNimbus, fight.Player);
        Assert.True(fight.Player.Conditions.Has(Condition.Frightened), Text(fight));
        Assert.Contains("Halo d’épouvante", Text(fight));
    }

    [Fact]
    public void ARakshasasBalefulCommand_IncapacitatesOnAFailedWisdomSave()
    {
        // Thorin rolls a natural 20 for Initiative (acts first, so nothing has happened yet); every other roll a 1.
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("rakshasa", 1, CombatRange.Near)],
            new ScriptedRandomSource([20, .. Enumerable.Repeat(1, 40)]));
        var rakshasa = fight.Enemies[0];
        var balefulCommand = Catalog.Monsters["rakshasa"].SaveAttacks.Single(a => a.Id == "baleful-command");
        fight.MonsterSaveAttack(rakshasa, balefulCommand, fight.Player);
        Assert.True(fight.Player.Conditions.Has(Condition.Incapacitated), Text(fight));
        Assert.Contains("Injonction lugubre", Text(fight));
    }

    [Theory]
    [InlineData("adult-brass-dragon")]
    [InlineData("adult-white-dragon")]
    [InlineData("nalfeshnee")]
    [InlineData("rakshasa")]
    [InlineData("storm-giant")]
    [InlineData("vampire")]
    public void EveryMonsterOfCr13_FightsToTheEnd_WithoutErrors(string monster)
    {
        for (ulong seed = 1; seed <= 3; seed++)
        {
            var fight = StartParty(monster, CombatRange.Near, seed);
            CombatTactics.AutoResolve(fight);
            Assert.NotNull(fight.Outcome);
        }
    }
}
