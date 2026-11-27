using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// The stat blocks of Challenge Rating 17, 19 and 20 (milestones 2b and 2c): the dragon turtle, the adult gold and red
/// dragons and the sphinx of valor (CR 17), the balor (CR 19), the pit fiend and the ancient brass and white dragons
/// (CR 20). The SRD 5.2.1 has no CR 18 monster. Legendary actions reuse an attack or a save action of the stat block,
/// never free text (<see cref="Definitions.LegendaryAction"/>); a spellcasting legendary action the engine cannot cast as
/// a monster spell (rays, Command, Fear) is approximated by a dedicated attack or save action instead, or left out.
/// </summary>
public class Cr17To20MonsterTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    /// <summary>Every roll a 1 (always misses, always fails): deterministic, side-effect-free rounds.</summary>
    private static ScriptedRandomSource Misses() => new(Enumerable.Repeat(1, 2000).ToArray());

    private static Fight Start(string monster, CombatRange range, ulong seed) =>
        Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup(monster, 1, range)], new SeededRandomSource(seed));

    [Fact]
    public void TheCatalog_HoldsTheEightStatBlocksOfChallengeRating17To20()
    {
        var m = Catalog.Monsters;
        Assert.Equal(["adult-gold-dragon", "adult-red-dragon", "dragon-turtle", "sphinx-of-valor"], m.Values.Where(x => x.ChallengeRating == "17").Select(x => x.Id).Order());
        Assert.Equal(["balor"], m.Values.Where(x => x.ChallengeRating == "19").Select(x => x.Id).Order());
        Assert.Equal(["ancient-brass-dragon", "ancient-white-dragon", "pit-fiend"], m.Values.Where(x => x.ChallengeRating == "20").Select(x => x.Id).Order());
        Assert.DoesNotContain("18", m.Values.Select(x => x.ChallengeRating));
    }

    [Theory]
    [InlineData("dragon-turtle", 356, 18000, null)]
    [InlineData("adult-gold-dragon", 243, 18000, 20000)]
    [InlineData("adult-red-dragon", 256, 18000, 20000)]
    [InlineData("sphinx-of-valor", 199, 18000, 20000)]
    [InlineData("balor", 287, 22000, null)]
    [InlineData("pit-fiend", 337, 25000, null)]
    [InlineData("ancient-white-dragon", 333, 25000, 33000)]
    [InlineData("ancient-brass-dragon", 332, 25000, 33000)]
    public void EachMonster_HasTheExperienceAndHitPointsOfItsChallengeRating(string id, int hitPoints, int experience, int? experienceInLair)
    {
        var monster = Catalog.Monsters[id];
        Assert.Equal((hitPoints, experience, experienceInLair), (monster.HitPoints, monster.Experience, monster.ExperienceInLair));
    }

    [Theory]
    [InlineData("dragon-turtle")]
    [InlineData("adult-gold-dragon")]
    [InlineData("adult-red-dragon")]
    [InlineData("sphinx-of-valor")]
    [InlineData("balor")]
    [InlineData("pit-fiend")]
    [InlineData("ancient-white-dragon")]
    [InlineData("ancient-brass-dragon")]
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

    // ───────────── Multiattack with limits: the Balor and the Pit Fiend ─────────────

    [Fact]
    public void ABalor_MakesOneFlameWhipAndOneLightningBladeAttack()
    {
        bool both = false;
        for (ulong seed = 1; seed <= 20 && !both; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin() with { Level = 15, Experience = 120000 }, [new EnemyGroup("balor", 1, CombatRange.Melee)], new SeededRandomSource(seed));
            if (fight.IsOver)
                continue;
            fight.Player.HitPoints = 500; // Sturdy enough to live through the whole Multiattack regardless of the rolls.
            fight.EndTurn();
            var text = Text(fight);
            both = text.Contains("Fouet embrasé") && text.Contains("Lame de foudre");
        }
        Assert.True(both);
        var multiattack = Catalog.Monsters["balor"].Traits.OfType<MultiattackTrait>().Single();
        Assert.Equal((2, 1, 1), (multiattack.Count, multiattack.Limits["flame-whip"], multiattack.Limits["lightning-blade"]));
    }

    [Fact]
    public void ABalor_HasNoLegendaryActions()
    {
        Assert.Null(Catalog.Monsters["balor"].LegendaryActions);
    }

    [Fact]
    public void APitFiend_MakesOneBiteTwoClawsAndOneMace()
    {
        bool all = false;
        for (ulong seed = 1; seed <= 20 && !all; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin() with { Level = 18, Experience = 180000 }, [new EnemyGroup("pit-fiend", 1, CombatRange.Melee)], new SeededRandomSource(seed));
            if (fight.IsOver)
                continue;
            fight.Player.HitPoints = 500; // Sturdy enough to live through the whole Multiattack regardless of the rolls.
            fight.EndTurn();
            var text = Text(fight);
            all = text.Contains("Morsure") && text.Contains("Griffe diabolique") && text.Contains("Masse d’armes ardente");
        }
        Assert.True(all);
        var multiattack = Catalog.Monsters["pit-fiend"].Traits.OfType<MultiattackTrait>().Single();
        Assert.Equal((4, 1, 2, 1), (multiattack.Count, multiattack.Limits["bite"], multiattack.Limits["devilish-claw"], multiattack.Limits["fiery-mace"]));
    }

    [Fact]
    public void APitFiend_HasNoLegendaryActions()
    {
        Assert.Null(Catalog.Monsters["pit-fiend"].LegendaryActions);
    }

    [Fact]
    public void APitFiendsFearAura_FrightensAnEnemyThatStartsItsTurnNearby()
    {
        var aura = Catalog.Monsters["pit-fiend"].Traits.OfType<TurnStartAuraTrait>().Single();
        Assert.Equal((Rpg.Systems.Srd521.Abilities.Ability.Wisdom, 21, Condition.Frightened, 20), (aura.Ability, aura.Dc, aura.Condition, aura.RangeFeet));
    }

    [Fact]
    public void ABalorsDeathThroes_HitsEveryoneInMeleeWhenItDies()
    {
        bool observed = false;
        for (ulong seed = 1; seed <= 30 && !observed; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin() with { Level = 15, Experience = 120000 }, [new EnemyGroup("balor", 1, CombatRange.Melee)], new SeededRandomSource(seed));
            var state = fight.Save();
            // The balor at 1 Hit Point: the first hit kills it, and Death Throes explodes on whoever is in melee with it.
            var weak = Fight.Restore(Catalog, state with { Combatants = [.. state.Combatants.Select(c => c.Id == fight.Enemies[0].Id ? c with { HitPoints = 1 } : c)] }, new SeededRandomSource(seed));
            int before = weak.Player.HitPoints;
            CombatTactics.AutoResolve(weak);
            if (weak.Outcome != CombatOutcome.Victory)
                continue;
            var text = Text(weak);
            if (!text.Contains("explose"))
                continue;
            observed = true;
            Assert.True(weak.Player.HitPoints <= before, text);
        }
        Assert.True(observed);
    }

    // ───────────── Monster spells ─────────────

    [Fact]
    public void AnAdultGoldDragon_CastsFlameStrike_WhenItBeatsItsAttacks()
    {
        var spell = Catalog.Monsters["adult-gold-dragon"].Spells.Single();
        Assert.Equal(("flame-strike", 5, 1, Rpg.Systems.Srd521.Abilities.Ability.Charisma), (spell.Spell, spell.Level, spell.PerDay, spell.Ability));
    }

    [Fact]
    public void AnAdultRedDragon_HasFireballOncePerDay()
    {
        var spell = Catalog.Monsters["adult-red-dragon"].Spells.Single();
        Assert.Equal(("fireball", 3, 1), (spell.Spell, spell.Level, spell.PerDay));
    }

    // ───────────── Legendary actions ─────────────

    [Fact]
    public void AnAdultGoldDragon_HasBanishGuidingLightAndPounceAsDataDrivenLegendaryOptions()
    {
        var legendary = Catalog.Monsters["adult-gold-dragon"].LegendaryActions!;
        Assert.Equal((3, 4), (legendary.Uses, legendary.UsesInLair));
        var banish = Assert.IsType<SaveAttackLegendaryAction>(legendary.Options.Single(o => o.Id == "banish"));
        Assert.True(banish.OncePerRound);
        var light = Assert.IsType<AttackLegendaryAction>(legendary.Options.Single(o => o.Id == "guiding-light"));
        Assert.Equal("guiding-bolt", light.AttackId);
        var pounce = Assert.IsType<MoveLegendaryAction>(legendary.Options.Single(o => o.Id == "pounce"));
        Assert.Equal("rend", pounce.AttackId);
    }

    [Fact]
    public void AnAdultGoldDragon_TakesBanish_RightAfterAnotherCreaturesTurn()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("adult-gold-dragon", 1, CombatRange.Melee)], Misses());
        var dragon = fight.Enemies[0];
        fight.EndTurn();
        Assert.Contains("— action Légendaire :", Text(fight));
        Assert.Equal(3, fight.LegendaryActionsLeft(dragon));
    }

    [Fact]
    public void AnAdultRedDragon_HasCommandingPresenceFieryRaysAndPounce()
    {
        var legendary = Catalog.Monsters["adult-red-dragon"].LegendaryActions!;
        var presence = Assert.IsType<SaveAttackLegendaryAction>(legendary.Options.Single(o => o.Id == "commanding-presence"));
        Assert.True(presence.OncePerRound);
        Assert.Equal("commanding-presence", presence.SaveAttackId);
        var rays = Assert.IsType<AttackLegendaryAction>(legendary.Options.Single(o => o.Id == "fiery-rays"));
        Assert.True(rays.OncePerRound);
        Assert.Equal("scorching-ray", rays.AttackId);
        Assert.Single(legendary.Options.OfType<MoveLegendaryAction>());
    }

    [Fact]
    public void ASphinxOfValor_HasOnlyArcaneProwlAsALegendaryOption()
    {
        // Weight of Years inflicts Exhaustion, which no legendary action kind plays yet: left out, narrated only.
        var legendary = Catalog.Monsters["sphinx-of-valor"].LegendaryActions!;
        var prowl = Assert.IsType<MoveLegendaryAction>(Assert.Single(legendary.Options));
        Assert.Equal(("arcane-prowl", "claw", 30), (prowl.Id, prowl.AttackId, prowl.Feet));
    }

    [Fact]
    public void ASphinxOfValor_UsesRoarAsPartOfItsMultiattack()
    {
        var multiattack = Catalog.Monsters["sphinx-of-valor"].Traits.OfType<MultiattackTrait>().Single();
        Assert.Equal(["roar"], multiattack.With);
        bool clawed = false;
        for (ulong seed = 1; seed <= 20 && !clawed; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin() with { Level = 12, Experience = 85000 }, [new EnemyGroup("sphinx-of-valor", 1, CombatRange.Melee)], new SeededRandomSource(seed));
            if (fight.IsOver)
                continue;
            fight.EndTurn();
            clawed = Text(fight).Contains("Griffe");
        }
        Assert.True(clawed);
    }

    [Fact]
    public void AnAncientWhiteDragon_HasFreezingBurstFrightfulPresenceAndPounce()
    {
        var legendary = Catalog.Monsters["ancient-white-dragon"].LegendaryActions!;
        Assert.Equal((3, 4), (legendary.Uses, legendary.UsesInLair));
        var burst = Assert.IsType<SaveAttackLegendaryAction>(legendary.Options.Single(o => o.Id == "freezing-burst"));
        Assert.True(burst.OncePerRound);
        var presence = Assert.IsType<SaveAttackLegendaryAction>(legendary.Options.Single(o => o.Id == "frightful-presence"));
        Assert.True(presence.OncePerRound);
        Assert.Single(legendary.Options.OfType<MoveLegendaryAction>());
    }

    [Fact]
    public void AnAncientBrassDragon_HasScorchingSandsBlazingLightAndPounce()
    {
        var legendary = Catalog.Monsters["ancient-brass-dragon"].LegendaryActions!;
        var sands = Assert.IsType<SaveAttackLegendaryAction>(legendary.Options.Single(o => o.Id == "scorching-sands"));
        Assert.True(sands.OncePerRound);
        var blazing = Assert.IsType<AttackLegendaryAction>(legendary.Options.Single(o => o.Id == "blazing-light"));
        Assert.Equal("scorching-ray", blazing.AttackId);
        Assert.Single(legendary.Options.OfType<MoveLegendaryAction>());
        Assert.Equal(["sleep-breath"], Catalog.Monsters["ancient-brass-dragon"].Traits.OfType<MultiattackTrait>().Single().Replace);
    }

    // ───────────── Traits played by the engine ─────────────

    [Fact]
    public void ADragonTurtlesTail_CanProneATargetInsteadOfBiting()
    {
        var tail = Catalog.Monsters["dragon-turtle"].Attacks.Single(a => a.Id == "tail");
        Assert.Equal((Condition.Prone, Size.Huge), (tail.ConditionOnHit, tail.ConditionOnHitMaxSize));
    }

    // ───────────── FR/EN trait texts ─────────────

    [Fact]
    public void TraitTexts_PairTheFrenchAndEnglishOfTheSameTrait()
    {
        string Fr(string monster, string english) => Catalog.Monsters[monster].Traits.Single(t => t.Name.English == english).Name.French;
        Assert.Equal("Amphibie", Fr("dragon-turtle", "Amphibious"));
        Assert.Equal("Résistance légendaire (3/jour, ou 4/jour dans son antre)", Fr("adult-gold-dragon", "Legendary Resistance (3/Day, or 4/Day in Lair)"));
        Assert.Equal("Insondable", Fr("sphinx-of-valor", "Inscrutable"));
        Assert.Equal("Spasmes d’agonie", Fr("balor", "Death Throes"));
        Assert.Equal("Aura de feu", Fr("balor", "Fire Aura"));
        Assert.Equal("Résistance à la magie", Fr("balor", "Magic Resistance"));
        Assert.Equal("Restauration diabolique", Fr("pit-fiend", "Diabolical Restoration"));
        Assert.Equal("Aura de terreur", Fr("pit-fiend", "Fear Aura"));
        Assert.Equal("Marche sur la glace", Fr("ancient-white-dragon", "Ice Walk"));
    }

    [Fact]
    public void LegendaryOptionTexts_PairTheFrenchAndEnglishOfTheSameOption()
    {
        string Fr(string monster, string id) => Catalog.Monsters[monster].LegendaryActions!.Options.Single(o => o.Id == id).Name.French;
        Assert.Equal("Bannissement", Fr("adult-gold-dragon", "banish"));
        Assert.Equal("Lumière traçante", Fr("adult-gold-dragon", "guiding-light"));
        Assert.Equal("Assaut incisif", Fr("adult-gold-dragon", "pounce"));
        Assert.Equal("Autorité naturelle", Fr("adult-red-dragon", "commanding-presence"));
        Assert.Equal("Rayons ignés", Fr("adult-red-dragon", "fiery-rays"));
        Assert.Equal("Traque arcanique", Fr("sphinx-of-valor", "arcane-prowl"));
        Assert.Equal("Décharge de gel", Fr("ancient-white-dragon", "freezing-burst"));
        Assert.Equal("Présence terrifiante", Fr("ancient-white-dragon", "frightful-presence"));
        Assert.Equal("Sables brûlants", Fr("ancient-brass-dragon", "scorching-sands"));
        Assert.Equal("Lumière aveuglante", Fr("ancient-brass-dragon", "blazing-light"));
    }
}
