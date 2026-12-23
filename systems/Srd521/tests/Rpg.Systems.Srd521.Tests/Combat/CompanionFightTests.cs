using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Tests.Game;

namespace Rpg.Systems.Srd521.Tests.Combat;

public class CompanionFightTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    /// <summary>The Death Burst of a mephit takes the last Hit Point of the one who kills it: their second dagger stays where it is.</summary>
    [Fact]
    public void ACharacterFelledByTheirOwnAttack_StopsThere()
    {
        int felled = 0;
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("steam-mephit", 3, CombatRange.Melee, HitPoints: 1)], new SeededRandomSource(seed),
                companions: [new FightCompanion("pip", FightTests.Pip() with { CurrentHitPoints = 1 }, CompanionTactics.Parse("fighter"))]);
            CombatTactics.AutoResolve(fight);
            felled += fight.Companions[0].IsDown ? 1 : 0;
        }
        Assert.NotEqual(0, felled);
    }

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text[Language.French]));

    private static Fight Start(CharacterSheet hero, IReadOnlyList<FightCompanion> companions, string enemies, ulong seed) =>
        Fight.Start(Catalog, hero, Encounters.Parse(Catalog, enemies, CombatRange.Melee), new SeededRandomSource(seed), companions: companions);

    private static FightCompanion Mira(string tactics = "support", int? hitPoints = null)
    {
        var sheet = SpellActionTests.Mira();
        return new("mira", hitPoints is { } hp ? sheet with { CurrentHitPoints = hp } : sheet, CompanionTactics.Parse(tactics));
    }

    [Fact]
    public void Companions_RollInitiative_AndFightAlongsideTheCharacter()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var fight = Start(FightTests.Thorin(), [Mira(), new("pip", FightTests.Pip(), CompanionTactics.Parse("fighter"))], "3 goblin-warrior", seed);
            Assert.Equal(3, fight.Companions.Count + 1);
            Assert.Equal(6, fight.Order.Count);
            Assert.Equal("mira", Fight.CompanionId(fight.CompanionOf("mira")!));
            Assert.True(fight.IsOver || fight.Current == fight.Player);
            CombatTactics.AutoResolve(fight);
            var log = Text(fight);
            Assert.Contains("Pip → ", log);
            Assert.True(log.Contains("Mira → ") || log.Contains("Mira lance"), log);
            // The party is never attacked by itself.
            Assert.DoesNotContain("→ Pip, ", log.Split('\n').Where(line => line.StartsWith("Thorin") || line.StartsWith("Mira")).Aggregate("", (a, b) => a + b));
        }
    }

    [Fact]
    public void Monsters_SpreadTheirAttacks_OverTheParty()
    {
        var targeted = new HashSet<string>();
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var fight = Start(FightTests.Thorin(), [Mira("fighter")], "2 goblin-warrior", seed);
            CombatTactics.AutoResolve(fight);
            foreach (var line in fight.Log.Select(e => e.Text[Language.French]).Where(l => l.StartsWith("Combattant gobelin")))
                targeted.Add(line.Contains("→ Mira") ? "mira" : line.Contains("→ Thorin") ? "thorin" : "");
        }
        Assert.Contains("mira", targeted);
        Assert.Contains("thorin", targeted);
    }

    [Fact]
    public void AHealingCompanion_HealsTheWoundedCharacter_WithABonusActionSpell()
    {
        bool healed = false;
        for (ulong seed = 1; seed <= 10 && !healed; seed++)
        {
            var fight = Start(FightTests.Thorin() with { CurrentHitPoints = 4 }, [Mira()], "goblin-warrior", seed);
            CombatTactics.AutoResolve(fight);
            healed = Text(fight).Contains("Mira lance Mot de guérison") && Text(fight).Contains("→ Thorin");
        }
        Assert.True(healed);
    }

    /// <summary>
    /// At level 11 a level 1 Healing Word (2d4 + 5) does not put a badly wounded Fighter back on their feet: the companion
    /// spends the slot or the spell that heals enough (half their Hit Point maximum; half of that for a Bonus Action).
    /// </summary>
    [Fact]
    public void AHealingCompanion_HealsEnough_WithAHigherSlotOrABiggerSpell()
    {
        var thorin = Builds.AtLevel(Pregenerated.OfClass("fighter")!, 11, Catalog);
        var mira = Builds.AtLevel(Pregenerated.OfClass("cleric")!, 11, Catalog);
        int maximum = CharacterEvaluator.Evaluate(thorin, Catalog).Stats!.MaxHitPoints;
        var fight = Fight.Start(Catalog, thorin with { CurrentHitPoints = 10 }, Encounters.Parse(Catalog, "2 ogre", CombatRange.Far),
            new SeededRandomSource(1), companions: [new("mira", mira, CompanionTactics.Default)]);
        CombatTactics.AutoResolve(fight);
        var heal = fight.Log.Select(e => e.Text[Language.English]).FirstOrDefault(t => t.StartsWith("Mira casts", StringComparison.Ordinal) && t.Contains("→ Thorin"));
        Assert.True(heal is not null, Text(fight));
        Assert.DoesNotContain("level 1 spell slot", heal);
        var healed = fight.Log.Select(e => e.Text[Language.English]).SkipWhile(t => t != heal).Skip(1).First(t => t.Contains("Thorin +", StringComparison.Ordinal));
        Assert.True(int.Parse(System.Text.RegularExpressions.Regex.Match(healed, @"Thorin \+(\d+) HP").Groups[1].Value) >= maximum / 4, Text(fight));
    }

    [Fact]
    public void TheFightGoesOn_WhileACompanionStands_AndTheCompanionTendsTheDyingCharacter()
    {
        var sawCare = false;
        for (ulong seed = 1; seed <= 30; seed++)
        {
            var fight = Start(FightTests.Thorin() with { CurrentHitPoints = 1 }, [Mira("healer")], "2 goblin-warrior", seed);
            CombatTactics.AutoResolve(fight);
            var log = Text(fight);
            if (log.Contains("Thorin : 1 → 0 PV") || log.Contains("Thorin : 1 → 0"))
            {
                // Mira still standing when Thorin fell: the fight did not end on his fall.
                var fall = fight.Log.ToList().FindIndex(e => e.Text[Language.French].Contains("Thorin : 1 → 0"));
                Assert.True(fight.Log.Count > fall + 1);
                sawCare |= log.Contains("→ Thorin") && (log.Contains("Mot de guérison") || log.Contains("Soins") || log.Contains("Stabilisé"));
            }
            if (fight.Outcome == CombatOutcome.Defeat)
                Assert.True(fight.Player.Dead || fight.Party.All(p => p.Dead || (p.HitPoints == 0 && p.Stable)));
        }
        Assert.True(sawCare);
    }

    [Fact]
    public void AFightWithCompanions_IsSavedAndRestored()
    {
        var fight = Start(FightTests.Thorin(), [Mira()], "2 goblin-warrior", 3);
        var state = fight.Save();
        var json = JsonSerializer.Serialize(state, CharacterSheetJson.Options);
        var restored = Fight.Restore(Catalog, JsonSerializer.Deserialize<FightState>(json, CharacterSheetJson.Options)!, new SeededRandomSource(3));
        Assert.Single(restored.Companions);
        var mira = restored.CompanionOf("mira")!;
        Assert.Equal("Mira", mira.Name[Language.French]);
        Assert.Equal(CompanionTactics.Parse("support"), mira.Tactics);
        Assert.Equal(fight.CompanionOf("mira")!.HitPoints, mira.HitPoints);
        Assert.Equal("Mira", restored.ResultingSheetOf(mira).Name);
    }

    [Fact]
    public void ACompanionAtZeroHitPoints_StaysOutOfTheFight()
    {
        var fight = Start(FightTests.Thorin(), [Mira(hitPoints: 0)], "goblin-warrior", 1);
        Assert.Empty(fight.Companions);
    }

    [Fact]
    public void Tactics_AreParsedFromPresetsOrJson()
    {
        Assert.Equal("healer", CompanionTactics.Parse("Soigneur").PresetId);
        var custom = CompanionTactics.Parse("""[{"action":"heal","below":30,"who":"hero"},{"action":"attack","target":"weakest"}]""");
        Assert.Null(custom.PresetId);
        Assert.Equal(new CompanionRule(CompanionAction.Heal, 30, CompanionWho.Hero), custom.Rules[0]);
        Assert.Equal(CompanionTarget.Weakest, custom.Rules[1].Target);
        Assert.Equal(custom, CompanionTactics.FromJson(custom.ToJson()));
        Assert.Contains("soigne le personnage sous 30 %", custom.Describe()[Language.French]);
        Assert.Throws<LocalizedException>(() => CompanionTactics.Parse("berserk"));
    }

    [Fact]
    public void OnlyTheCharacter_LeadsTheParty()
    {
        var fight = Start(FightTests.Thorin(), [Mira()], "goblin-warrior:far", 2);
        // Retreating moves the whole party: the companions are told so.
        if (!fight.IsOver && fight.Current == fight.Player && fight.Player.MovementLeft >= fight.RetreatCost)
        {
            fight.Retreat();
            Assert.Contains("Thorin et ses compagnons", Text(fight));
        }
    }
}
