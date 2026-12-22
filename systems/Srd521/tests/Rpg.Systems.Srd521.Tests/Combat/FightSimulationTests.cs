using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>Balance tools: characters raised to a level without a player, planned fights simulated, spell slots in automatic turns.</summary>
public class FightSimulationTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();
    private static readonly Srd521GameRules Rules = Srd521GameRules.Instance;

    /// <summary>Every class has its pregenerated character, complete at each level the content covers.</summary>
    [Fact]
    public void EveryClass_IsBuiltAtEveryLevel()
    {
        foreach (var @class in Catalog.Classes.Values)
        {
            var pregenerated = Pregenerated.OfClass(@class.Id);
            Assert.NotNull(pregenerated);
            for (int level = 1; level <= @class.MaxLevel; level++)
            {
                var sheet = Builds.AtLevel(pregenerated, level, Catalog);
                var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);
                Assert.True(evaluation.IsComplete, $"{@class.Id} {level}: " + string.Join(" ", evaluation.Errors.Select(e => e.English).Concat(evaluation.PendingChoices.Select(c => c.ChoiceId))));
                Assert.Equal(level, sheet.Level);
                Assert.Equal(evaluation.Stats!.MaxHitPoints, sheet.CurrentHitPoints);
            }
        }
    }

    [Fact]
    public void RecommendedBuilds_TakeTheSubclassAndRaiseTheMainAbility()
    {
        var thorin = CharacterEvaluator.Evaluate(Builds.AtLevel(Pregenerated.OfClass("fighter")!, 5, Catalog), Catalog).Stats!;
        Assert.Equal(19, thorin.Abilities.Strength);
        Assert.Equal(2, thorin.AttacksPerAction);
        Assert.Equal(["champion"], thorin.Sheet.Choices["class.fighter.subclass"]);

        var elora = CharacterEvaluator.Evaluate(Builds.AtLevel(Pregenerated.OfClass("wizard")!, 5, Catalog), Catalog).Stats!;
        Assert.Contains(elora.Spells, s => s.Spell.Id == "fireball");
        // A level already reached is kept.
        Assert.Equal(5, Builds.AtLevel(elora.Sheet, 2, Catalog).Level);
    }

    [Fact]
    public void ASimulation_IsReproducible_AndCountsItsFights()
    {
        var adventure = Rules.Adventures.Single(a => a.Id == "willowford-shrine");
        var hero = Pregenerated.OfClass("fighter")!;

        var first = FightSimulation.Run(Catalog, hero, [], adventure, runs: 20, firstSeed: 1);
        var second = FightSimulation.Run(Catalog, hero, [], adventure, runs: 20, firstSeed: 1);

        Assert.Equal(first, second);
        Assert.Equal(["forest", "ruins", "crypt", "crypt"], first.Select(f => f.SceneId));
        Assert.All(first, f => Assert.Equal(20, f.Runs));
        Assert.All(first, f => Assert.InRange(f.Victories + f.Deaths, 0, 20));
        Assert.True(first[0].WinRate > 0.8, "The Fighter beats the wolf.");
        // Grisk is named in his fight.
        var groups = FightSimulation.Groups(adventure, adventure.FindScene("ruins")!.Encounters[0]);
        Assert.Contains(groups, g => g.Name == "Grisk" && g.Count == 1);
    }

    /// <summary>Hard-pressed (three enemies), the automatic turn spends a spell slot on the spell that hurts them most.</summary>
    [Fact]
    public void AutomaticTurns_SpendSpellSlots_WhenHardPressed()
    {
        var elora = Builds.AtLevel(Pregenerated.OfClass("wizard")!, 5, Catalog);
        var fight = Enumerable.Range(1, 200)
            .Select(seed => Fight.Start(Catalog, elora, [new EnemyGroup("gnoll-warrior", 3, CombatRange.Near)], new SeededRandomSource((ulong)seed)))
            .First(f => f.Round == 1 && f.Current == f.Player);

        CombatTactics.PlayPlayerTurn(fight);

        Assert.Contains(fight.Log, e => e.Text.French.Contains("Elora lance Boule de feu (emplacement du niveau 3)"));
    }

    /// <summary>Against a lone weak enemy, the slots are kept: a cantrip does the job.</summary>
    [Fact]
    public void AutomaticTurns_KeepTheirSlots_AgainstALoneEnemy()
    {
        var elora = Builds.AtLevel(Pregenerated.OfClass("wizard")!, 5, Catalog);
        var fight = Enumerable.Range(1, 200)
            .Select(seed => Fight.Start(Catalog, elora, [new EnemyGroup("goblin-minion", 1, CombatRange.Near)], new SeededRandomSource((ulong)seed)))
            .First(f => f.Round == 1 && f.Current == f.Player);

        CombatTactics.PlayPlayerTurn(fight);

        Assert.DoesNotContain(fight.Log, e => e.Text.French.Contains("emplacement du niveau"));
        Assert.Contains(fight.Log, e => e.Text.French.Contains("(sort mineur)"));
    }

    /// <summary>Enemies with many turns of cantrips in Hit Points (two ogres at level 5) make a hard spot: a slot is spent.</summary>
    [Fact]
    public void AutomaticTurns_SpendSpellSlots_AgainstAToughEnemy()
    {
        var elora = Builds.AtLevel(Pregenerated.OfClass("wizard")!, 5, Catalog);
        var fight = Enumerable.Range(1, 200)
            .Select(seed => Fight.Start(Catalog, elora, [new EnemyGroup("ogre", 2, CombatRange.Near)], new SeededRandomSource((ulong)seed)))
            .First(f => f.Round == 1 && f.Current == f.Player);

        CombatTactics.PlayPlayerTurn(fight);

        Assert.Contains(fight.Log, e => e.Text.French.Contains("emplacement du niveau"));
    }

    /// <summary>Enemies coming to fight in melee: the Cleric's automatic turn casts Spirit Guardians.</summary>
    [Fact]
    public void AutomaticTurns_CastSpiritGuardians_AgainstAGroupInMelee()
    {
        var mira = Builds.AtLevel(Pregenerated.OfClass("cleric")!, 5, Catalog);
        var fight = Enumerable.Range(1, 200)
            .Select(seed => Fight.Start(Catalog, mira, [new EnemyGroup("gnoll-warrior", 4, CombatRange.Melee)], new SeededRandomSource((ulong)seed)))
            .First(f => f.Round == 1 && f.Current == f.Player);

        CombatTactics.PlayPlayerTurn(fight);

        Assert.Contains(fight.Log, e => e.Text.English.StartsWith("Mira casts Spirit Guardians", StringComparison.Ordinal));
    }
}
