using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Tests.Classes;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// Positions in a fight: a companion or an ally may go ahead of the party to reach an enemy; every distance is measured between
/// two combatants, the player character leading the party. The line itself: <see cref="LineFieldTests"/>.
/// </summary>
public class PositionTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    /// <summary>Thorin, Pip and a wolf that only bites, against goblins far away: the first seed where one of them went ahead on its own.</summary>
    private static Fight PipAhead()
    {
        var pip = FightTests.Pip() with { Name = "Pip" };
        for (ulong seed = 1; seed <= 80; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("goblin-warrior", 2, CombatRange.Far)], new SeededRandomSource(seed),
                companions: [new FightCompanion("pip", pip, CompanionTactics.Parse("""[{"action":"attack","target":"nearest"}]"""))],
                allies: [new FightAlly("Croc", "wolf")]);
            for (int turn = 0; turn < 3 && !fight.IsOver; turn++)
            {
                if (fight.PartySide.Any(fight.Apart) && fight.Current.IsHero)
                    return fight;
                fight.EndTurn();
            }
        }
        throw new InvalidOperationException("Nobody of the party went ahead.");
    }

    [Fact]
    public void Distances_AreMeasuredBetweenTwoCombatants()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], new SeededRandomSource(1),
            allies: [new FightAlly("Varek", "guard")]);
        var (goblin, varek) = (fight.Enemies[0], fight.Allies[0]);

        Assert.Equal(30, fight.Distance(fight.Player, goblin));
        Assert.True(fight.InMelee(fight.Player, varek));
        Assert.Equal(30, fight.Distance(varek, goblin));
        Assert.False(fight.Apart(varek));

        // Gone ahead, the one in front is in melee with the goblin, the party a band behind.
        var ahead = PipAhead();
        var front = ahead.PartySide.First(ahead.Apart);
        Assert.False(ahead.InMelee(front, ahead.Player));
        Assert.Equal(ahead.Distance(ahead.Player, front), ahead.Distance(front, ahead.Player));
    }

    [Fact]
    public void ACompanion_GoesAheadToReachAnEnemy_AndTheRetreatGathersTheParty()
    {
        var fight = PipAhead();
        var ahead = fight.PartySide.First(fight.Apart);
        var log = string.Join("\n", fight.Log.Select(e => e.Text.French));
        Assert.Contains($"{ahead.Name.French} s’avance vers", log);
        // An enemy in melee with the one ahead is not in melee with Thorin.
        Assert.All(fight.Enemies.Where(e => !e.Dead && fight.InMelee(ahead, e)), e => Assert.False(fight.InMelee(fight.Player, e)));

        // Saved with the fight.
        var restored = Fight.Restore(Catalog, fight.Save(), new SeededRandomSource(9));
        foreach (var a in fight.Order)
            Assert.All(fight.Order, b => Assert.Equal(fight.Distance(a, b), restored.Distance(restored.Find(a.Id), restored.Find(b.Id))));

        // Thorin backs away: everyone comes back with him.
        if (!fight.Player.ActionUsed && fight.Speed(fight.Player) > 0)
        {
            fight.Retreat();
            Assert.DoesNotContain(fight.PartySide, p => !p.Dead && fight.Apart(p));
        }
    }

    // ───────────── Around a companion gone ahead ─────────────

    private static string Log(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    /// <summary>Thorin's turn, then the enemy's, then that of <paramref name="companion"/>, gone ahead beside it.</summary>
    private static Fight WithOneAhead(CharacterSheet companion, string monster, CombatRange ahead, string tactics = """[{"action":"dodge"}]""", int initiative = 12)
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup(monster, 1, ahead)], new ThenTen(20, 2, initiative),
            companions: [new FightCompanion("ahead", companion, CompanionTactics.Parse(tactics))]);
        fight.Field.PlaceWith(fight.Companions[0], fight.Enemies[0]);
        Assert.Equal([fight.Player, fight.Enemies[0], fight.Companions[0]], fight.Order);
        // Everyone stands for as long as the test looks at them.
        foreach (var c in fight.Order)
            c.HitPoints = c.MaxHitPoints = 200;
        return fight;
    }

    [Fact]
    public void AShooterInMelee_StepsBack_WhereThereIsRoomTo()
    {
        var near = WithOneAhead(FightTests.Pip(), "assassin", CombatRange.Near, initiative: 5);
        near.EndTurn();
        Assert.True(Log(near).Contains("Assassin s’éloigne (loin"), Log(near));
        Assert.DoesNotContain("attaque d’Opportunité", Log(near));

        // At the end of the battlefield it fights where it stands.
        var far = WithOneAhead(FightTests.Pip(), "assassin", CombatRange.Far, initiative: 5);
        far.EndTurn();
        Assert.DoesNotContain("s’éloigne", Log(far));
        Assert.Contains("Assassin → Pip", Log(far));
    }

    [Fact]
    public void WhoeverGoesAway_IsStruckByThoseInMeleeWithIt()
    {
        static Fight Routed(CombatRange pip, CombatRange bandit)
        {
            var fight = WithOneAhead(FightTests.Pip(), "bandit", pip);
            var coward = fight.Enemies[0];
            fight.Field.Place(coward, bandit);
            coward.Fleeing = coward.Routed = true;
            fight.EndTurn();
            Assert.True(coward.Fled);
            return fight;
        }

        // Beside Pip, thirty feet from Thorin: Pip strikes.
        var beside = Log(Routed(CombatRange.Near, CombatRange.Near));
        Assert.Contains("Pip → Bandit", beside);
        Assert.DoesNotContain("Thorin → Bandit", beside);
        // Beside Thorin, Pip being ahead: Thorin strikes, then Pip as it runs past.
        var past = Routed(CombatRange.Near, CombatRange.Melee).Log.Where(e => e.Text.French.Contains("attaque d’Opportunité", StringComparison.Ordinal)).ToList();
        Assert.Equal(["Thorin", "Pip"], past.Select(e => e.Text.French.Split(' ')[0]));
        // Gone after it as far as it flees: it does not leave for nothing.
        Assert.Contains("Pip → Bandit", Log(Routed(CombatRange.Far, CombatRange.Far)));
    }

    [Fact]
    public void SpiritGuardians_GoWithTheirCaster()
    {
        var fight = WithOneAhead(Level3SpellTests.Mira5() with { ActiveSpells = ["spirit-guardians"] }, "ogre", CombatRange.Near);
        var (ogre, mira) = (fight.Enemies[0], fight.Companions[0]);
        // They slow down who comes to Mira, not who goes to Thorin.
        fight.Field.Place(ogre, CombatRange.Far);
        Assert.Equal(25 + 10, fight.NextStep(ogre, mira)!.Value.Cost);
        Assert.Equal([30, 25], fight.StepsToward(ogre, fight.Player).Select(s => s.Cost));
        // And strike who ends their turn beside her.
        fight.Field.PlaceWith(ogre, mira);
        fight.EndTurn();
        Assert.True(Log(fight).Contains("Ogre, jet de sauvegarde de Sagesse"), Log(fight));
    }

    [Fact]
    public void AnAreaLeftOnTheGround_HindersWhoWalksThere()
    {
        var fight = WithOneAhead(FightTests.Pip(), "ogre", CombatRange.Near);
        LocalizedText grease = new("Graisse", "Grease");
        Fight Greased(CombatRange where)
        {
            var greased = Fight.Restore(Catalog, fight.Save() with { LingeringAreas = [new LingeringArea(where, Ability.Dexterity, 13, Condition.Prone, grease)] }, new SeededRandomSource(1));
            greased.Field.Place(greased.Enemies[0], CombatRange.Far);
            return greased;
        }

        // Around Thorin, it is not in the way of who comes to Pip, thirty feet ahead.
        var around = Greased(CombatRange.Melee);
        Assert.Equal(25, around.NextStep(around.Enemies[0], around.Companions[0])!.Value.Cost);
        Assert.Equal([30, 25 + 10], around.StepsToward(around.Enemies[0], around.Player).Select(s => s.Cost));
        // At Pip's feet, it is.
        var ahead = Greased(CombatRange.Near);
        Assert.Equal(25 + 10, ahead.NextStep(ahead.Enemies[0], ahead.Companions[0])!.Value.Cost);
        Assert.Equal([30 + 10, 25], ahead.StepsToward(ahead.Enemies[0], ahead.Player).Select(s => s.Cost));
    }

    [Fact]
    public void AnAbjuredEnemy_ActsWhereItStands_WhenItHasSomeoneToStrike()
    {
        var fight = WithOneAhead(FightTests.Pip(), "zombie", CombatRange.Near);
        var zombie = fight.Enemies[0];
        zombie.AbjuredUntilRound = 10;
        zombie.Conditions = zombie.Conditions.With(Condition.Frightened);
        fight.EndTurn();
        Assert.Contains("Zombi → Pip", Log(fight));
    }

    /// <summary>The healing of a companion gone ahead: back to the wounded, whoever leads the party, as far as their movement goes.</summary>
    [Theory]
    [InlineData(CombatRange.Near)]
    [InlineData(CombatRange.Far)]
    public void AHealerGoneAhead_GoesBackToTheWounded_EvenWithoutTheHero(CombatRange ahead)
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("zombie", 1, ahead)], new ThenTen(20, 2, 3, 15),
            companions:
            [
                new FightCompanion("pip", FightTests.Pip() with { CurrentHitPoints = 1 }, CompanionTactics.Parse("""[{"action":"dodge"}]""")),
                new FightCompanion("sigrun", PaladinTests.Sigrun(), CompanionTactics.Parse("""[{"action":"heal","below":50}]""")),
            ]);
        var (pip, sigrun) = (fight.Companions[0], fight.Companions[1]);
        fight.Field.PlaceWith(sigrun, fight.Enemies[0]);
        // Tired: 25 feet of movement, less than the first step from far away.
        sigrun.Conditions = sigrun.Conditions.WithExhaustion(1);
        fight.Player.HitPoints = 0;
        fight.Player.Dead = true;
        fight.EndTurn();
        if (ahead == CombatRange.Near)
        {
            Assert.Contains("Sigrun revient vers Pip", Log(fight));
            Assert.Contains("Imposition des mains", Log(fight));
            Assert.True(pip.HitPoints > 1);
        }
        else
        {
            Assert.DoesNotContain("Sigrun revient", Log(fight));
        }
    }

    [Fact]
    public void SomeoneAtTheEndOfTheBattlefield_CannotBePushedFarther()
    {
        var thorin = FightTests.Thorin();
        var brom = thorin with
        {
            Id = "brom",
            Name = "Brom",
            Choices = new Dictionary<string, IReadOnlyList<string>>(thorin.Choices) { ["class.fighter.weaponMastery"] = ["greatclub", "flail", "javelin"] },
            Inventory = [new InventoryEntry("greatclub")],
        };
        foreach (var (where, told) in new[] { (CombatRange.Near, "Ogre est repoussé (proche (9 m))"), (CombatRange.Far, "Ogre n’a nulle part où reculer") })
        {
            var fight = WithOneAhead(brom, "ogre", where, "fighter");
            // Held where it stands, beside Brom.
            fight.Enemies[0].Conditions = fight.Enemies[0].Conditions.With(Condition.Restrained);
            fight.EndTurn();
            Assert.Contains($"Poussée : {told}.", Log(fight));
        }
    }

    [Fact]
    public void ACompanionGoneAhead_UsesItsAbilities_AgainstWhoIsBesideIt()
    {
        var fight = WithOneAhead(MonkTests.Shen(5), "ogre", CombatRange.Near, "fighter");
        // Held where it stands, beside Shen.
        fight.Enemies[0].Conditions = fight.Enemies[0].Conditions.With(Condition.Restrained);
        fight.EndTurn();
        Assert.True(Log(fight).Contains("Shen prépare une Frappe étourdissante"), Log(fight));
    }
}
