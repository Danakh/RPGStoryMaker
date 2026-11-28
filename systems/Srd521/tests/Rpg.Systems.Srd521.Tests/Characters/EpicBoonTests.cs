using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Magic;
using Rpg.Systems.Srd521.Tests.Classes;

namespace Rpg.Systems.Srd521.Tests.Characters;

/// <summary>
/// The 7 Epic Boon feats (level 19, <c>Content/Data/feats.json</c> category "epicBoon"): Boon of Combat Prowess, Boon of
/// Dimensional Travel, Boon of Fate, Boon of Irresistible Offense, Boon of Spell Recall, Boon of the Night Spirit, Boon of
/// Truesight. These tests clone the Fighter or Wizard class in memory with test-only features (any of the real class's own
/// features from level 16 on removed first, since the level 16-20 agents gave Fighter and Wizard their own): a level 1
/// feature granting a feat directly (<see cref="FeatGrant"/>, like a background's fixed feat: no prerequisite check, only
/// the mechanics are under test) and a level 19 feature offering the Epic Boon choice, in the same JSON pattern as the
/// real classes.
/// </summary>
public class EpicBoonTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static CharacterSheet Thorin => Pregenerated.OfClass("fighter")!;
    private static CharacterSheet Elora => Pregenerated.OfClass("wizard")!;

    /// <summary>A clone of <paramref name="classId"/> (Fighter or Wizard), levels 16 and up of the real class removed, with a
    /// level 1 feature granting <paramref name="featIds"/> directly and a level 19 feature offering the Epic Boon choice.</summary>
    private static RulesCatalog TestCatalog(string classId, params string[] featIds)
    {
        var original = Catalog.Classes[classId];
        var modified = original with
        {
            MaxLevel = 19,
            Features =
            [
                .. original.Features.Where(f => f.Level < 16),
                new ClassFeatureDefinition(1, new TraitDefinition($"test-grants-{classId}", new("Test", "Test"), new("Test.", "Test."))
                {
                    Grants = [.. featIds.Select(id => new FeatGrant(id))],
                }),
                new ClassFeatureDefinition(19, new TraitDefinition("epic-boon-test", new("Niveau 19 : Faveur épique (test)", "Level 19: Epic Boon (test)"), new("Test.", "Test."))
                {
                    Grants =
                    [
                        new FeatChoiceGrant($"class.{classId}.feat19Test", new("Niveau 19 : choisissez un don (une Faveur épique ou un autre)", "Level 19: choose a feat (an Epic Boon or another)"),
                            Categories: ["epicBoon", "general", "origin", "fightingStyle"], Scoped: true),
                    ],
                }),
            ],
        };
        return new RulesCatalog(Catalog.Items.Values, Catalog.Species.Values, Catalog.Backgrounds.Values,
            Catalog.Classes.Values.Where(c => c.Id != classId).Append(modified),
            Catalog.Feats.Values, Catalog.Languages.Values, Catalog.Monsters.Values, Catalog.Spells.Values);
    }

    private static CharacterStats Stats(CharacterSheet sheet, RulesCatalog catalog)
    {
        var evaluation = CharacterEvaluator.Evaluate(sheet, catalog);
        Assert.True(evaluation.IsComplete, string.Join(" ", evaluation.Errors.Select(e => e.English).Concat(evaluation.PendingChoices.Select(c => c.ChoiceId))));
        return evaluation.Stats!;
    }

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    /// <summary>Every later roll comes back as the minimum, so a save or check fails unless something boosts it.</summary>
    private sealed class LowDice : IRandomSource
    {
        public int NextInt(int minInclusive, int maxInclusive) => minInclusive;
    }

    [Theory]
    [InlineData("boon-of-combat-prowess", "Boon of Combat Prowess")]
    [InlineData("boon-of-dimensional-travel", "Boon of Dimensional Travel")]
    [InlineData("boon-of-fate", "Boon of Fate")]
    [InlineData("boon-of-irresistible-offense", "Boon of Irresistible Offense")]
    [InlineData("boon-of-spell-recall", "Boon of Spell Recall")]
    [InlineData("boon-of-the-night-spirit", "Boon of the Night Spirit")]
    [InlineData("boon-of-truesight", "Boon of Truesight")]
    public void EpicBoonFeat_IsInTheCatalog_AsAnEpicBoon_OfLevel19(string id, string englishName)
    {
        var feat = Catalog.Feats[id];
        Assert.Equal("epicBoon", feat.Category);
        Assert.Equal(19, feat.MinimumLevel);
        Assert.Equal(englishName, feat.Name.English);
    }

    [Fact]
    public void AbilityScoreIncrease_EpicBoon_ReachesThirty_ButNoFurther()
    {
        var catalog = TestCatalog("fighter", "boon-of-truesight");
        CharacterSheet At(int baseStrength) => Thorin with { BaseAbilityScores = Thorin.BaseAbilityScores with { Strength = baseStrength } };

        // Base 27 + the Soldier's background +2 = 29, then the boon's own +1 reaches the 30 only this grant allows.
        var reachesThirty = At(27).WithChoice("feat.boonOfTruesight.increase", ["Strength"]);
        Assert.Equal(30, Stats(reachesThirty, catalog).Abilities.Strength);

        // Already at 30 (base 28 + background): even the boon's own Maximum of 30 refuses to go further.
        var alreadyThirty = At(28).WithChoice("feat.boonOfTruesight.increase", ["Strength"]);
        var evaluation = CharacterEvaluator.Evaluate(alreadyThirty, catalog);
        Assert.Contains(evaluation.Errors, e => e.English.Contains("cannot go above 30", StringComparison.Ordinal));
    }

    [Fact]
    public void AbilityScoreIncrease_OrdinaryGrant_StaysCappedAtTwenty_UnlikeAnEpicBoon()
    {
        // Ability Score Improvement (Maximum 20, the usual cap): a Strength already at 20 cannot be pushed to 21 by it,
        // even though an Epic Boon could (the two Grant kinds share the same validation, only Maximum differs).
        var sheet = Thorin.WithChoice("class.fighter.feat4", ["ability-score-improvement"])
            .WithChoice("class.fighter.feat4/feat.abilityScoreImprovement.increases", ["Strength", "Strength"])
            with
            {
                BaseAbilityScores = Thorin.BaseAbilityScores with { Strength = 18 }, // + background +2 = 20
                Level = 4,
                Experience = Advancement.ExperienceThresholds[3],
            };
        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);
        Assert.Contains(evaluation.Errors, e => e.English.Contains("cannot go above 20", StringComparison.Ordinal));
    }

    [Fact]
    public void CombatProwess_PeerlessAim_TurnsAMissIntoAHit_OncePerTurn()
    {
        var catalog = TestCatalog("fighter", "boon-of-combat-prowess");
        var sheet = Thorin.WithChoice("feat.boonOfCombatProwess.increase", ["Dexterity"]);
        // Thorin +5 to hit vs the swarm's AC 11: a 5 totals 10, a miss Peerless Aim turns into a hit.
        var fight = Fight.Start(catalog, sheet, [new EnemyGroup("swarm-of-insects", 1, CombatRange.Melee)], new ThenTen(20, 1, 5, 6, 6));
        fight.Attack("greatsword", "swarm-of-insects");
        var text = Text(fight);
        Assert.Contains("Visée infaillible", text);
        Assert.Contains("touché", text);
    }

    [Fact]
    public void IrresistibleOffense_OverwhelmingStrike_AndOverrcomeDefenses_OnANatural20()
    {
        var catalog = TestCatalog("fighter", "boon-of-irresistible-offense");
        var sheet = Thorin.WithChoice("feat.boonOfIrresistibleOffense.increase", ["Strength"]);
        Assert.Equal(18, Stats(sheet, catalog).Abilities.Strength); // Thorin's 17 + the boon's +1
        // A natural 20 (always a hit and a Critical Hit): 4d6 [6,6,6,6] + Strength modifier +4, then Overwhelming
        // Strike's +18 (the Strength score itself); the swarm resists Slashing, but Overcome Defenses ignores it.
        var fight = Fight.Start(catalog, sheet, [new EnemyGroup("swarm-of-insects", 1, CombatRange.Melee)], new ThenTen(20, 1, 20, 6, 6, 6, 6));
        fight.Attack("greatsword", "swarm-of-insects");
        var text = Text(fight);
        Assert.Contains("Frappe écrasante", text);
        Assert.DoesNotContain("résistance", text);
        Assert.True(fight.Enemies[0].Dead);
    }

    [Fact]
    public void BoonOfFate_OneUse_BonusToAFailedSave_RegainedWhenInitiativeIsRolled()
    {
        var catalog = TestCatalog("fighter", "boon-of-fate");
        // Wisdom 15 (+1 from the boon = 16, modifier +3): with every roll at its minimum, the save alone (1 + 3 = 4)
        // still fails DC 11, but by only 7 — within 2d4's reach (2 to 8).
        var sheet = Thorin.WithChoice("feat.boonOfFate.increase", ["Wisdom"])
            with
            { BaseAbilityScores = Thorin.BaseAbilityScores with { Wisdom = 15 } };
        var stats = Stats(sheet, catalog);
        Assert.Equal(1, stats.BoonOfFate!.Maximum);
        Assert.Equal(1, stats.BoonOfFate.ShortRestRecovery);

        // The sea hag's Vile Appearance forces a Wisdom save (DC 11) at the start of Thorin's turn; with every roll at
        // its minimum the save alone fails, but Boon of Fate's 2d4 bonus still kicks in (within its reach of the DC).
        var fight = Fight.Start(catalog, sheet, [new EnemyGroup("sea-hag", 1, CombatRange.Near)], new LowDice());
        for (int i = 0; i < 8 && !Text(fight).Contains("Faveur du destin", StringComparison.Ordinal) && !fight.IsOver; i++)
            fight.EndTurn();
        var text = Text(fight);
        Assert.Contains("Faveur du destin", text);
        Assert.Contains("bonus", text);
        Assert.Equal(0, fight.Stats().RemainingUses(fight.Stats().BoonOfFate!));

        // Starting a new fight rolls Initiative again: the use is regained (like Persistent Rage, Perfect Focus).
        var again = Fight.Start(catalog, fight.ResultingSheet, [new EnemyGroup("swarm-of-insects", 1, CombatRange.Near)], new ThenTen(20, 1));
        Assert.Equal(1, again.Stats().RemainingUses(again.Stats().BoonOfFate!));
    }

    [Fact]
    public void BoonOfFate_PenaltyTurnsAnEnemysSuccessfulSaveIntoAFailure()
    {
        var catalog = TestCatalog("fighter", "boon-of-fate");
        var sheet = Thorin.WithChoice("feat.boonOfFate.increase", ["Wisdom"])
            .WithChoice("class.fighter.weaponMastery", ["battleaxe", "flail", "javelin"])
            with
            { Inventory = [.. Thorin.Inventory, new InventoryEntry("battleaxe")] };
        sheet = Equipment.Equip(sheet, catalog, "battleaxe").Sheet;
        // Topple's DC: 8 + Strength modifier (+3) + Proficiency Bonus (+2) = 13. Thorin's Savage Attacker rolls the
        // battleaxe's damage die twice (two 1d10); the attack hits (total 13 vs AC 11). The swarm's Constitution save:
        // 1d20 [11] + 2 = 13, a success; Boon of Fate's 2d4 [1, 1] penalty brings it to 11, a failure (no Prone).
        var fight = Fight.Start(catalog, sheet, [new EnemyGroup("swarm-of-insects", 1, CombatRange.Melee)], new ThenTen(20, 1, 8, 5, 5, 11, 1, 1));
        fight.Attack("battleaxe", "swarm-of-insects");
        var text = Text(fight);
        Assert.Contains("Faveur du destin", text);
        Assert.Contains("malus", text);
        Assert.False(fight.Enemies[0].Conditions.Has(Condition.Prone));
    }

    [Fact]
    public void SpellRecall_RollsOneDFour_WhenALevel1To4SlotIsSpent()
    {
        var catalog = TestCatalog("wizard", "boon-of-spell-recall");
        var sheet = Elora.WithChoice("feat.boonOfSpellRecall.increase", ["Intelligence"]);
        var stats = Stats(sheet, catalog);
        int before = stats.RemainingSlots(1);
        Assert.True(before > 0);
        var spell = stats.Spells.First(s => s.Spell.Level == 1).Spell;

        // A 1d4 of 1 matches the level 1 slot: it is not expended.
        var plan = Spellcasting.Plan(stats, spell, ritual: false, slotLevel: 1);
        var kept = Spellcasting.Cast(sheet, plan, stats, new ThenTen(1));
        Assert.Equal(before, Stats(kept, catalog).RemainingSlots(1));

        // Any other result spends it as usual.
        var spent = Spellcasting.Cast(sheet, plan, stats, new ThenTen(2));
        Assert.Equal(before - 1, Stats(spent, catalog).RemainingSlots(1));

        // Without the feat, the slot is always spent regardless of the roll.
        var plainCatalog = TestCatalog("wizard");
        var noBoon = Elora;
        var noBoonStats = Stats(noBoon, plainCatalog);
        var noBoonPlan = Spellcasting.Plan(noBoonStats, spell, ritual: false, slotLevel: 1);
        var stillSpent = Spellcasting.Cast(noBoon, noBoonPlan, noBoonStats, new ThenTen(1));
        Assert.Equal(before - 1, Stats(stillSpent, plainCatalog).RemainingSlots(1));
    }

    [Fact]
    public void NightSpirit_GivesNecroticResistance_AndMergeWithShadowsUntilTheNextTurn()
    {
        var catalog = TestCatalog("fighter", "boon-of-the-night-spirit");
        var sheet = Thorin.WithChoice("feat.boonOfTheNightSpirit.increase", ["Constitution"]);
        Assert.Contains(DamageType.Necrotic, Stats(sheet, catalog).Resistances);

        var fight = Fight.Start(catalog, sheet, [new EnemyGroup("swarm-of-insects", 1, CombatRange.Near)], new ThenTen(20, 1));
        Assert.Null(fight.CanUseAbility("merge-with-shadows"));
        fight.UseAbility("merge-with-shadows");
        Assert.True(fight.Player.Conditions.Has(Condition.Invisible));
        Assert.True(fight.Player.BonusActionUsed);
        Assert.NotNull(fight.CanUseAbility("merge-with-shadows")); // already Invisible

        fight.EndTurn(); // the swarm's turn, then back to Thorin: Invisible ends at the start of his next turn.
        Assert.False(fight.Player.Conditions.Has(Condition.Invisible));
    }

    [Fact]
    public void Truesight_SeesInvisibleCreatures()
    {
        var catalog = TestCatalog("fighter", "boon-of-truesight");
        var sheet = Thorin.WithChoice("feat.boonOfTruesight.increase", ["Constitution"]);
        var fight = Fight.Start(catalog, sheet, [new EnemyGroup("swarm-of-insects", 1, CombatRange.Near)], new ThenTen(20, 1));
        fight.Enemies[0].Conditions = fight.Enemies[0].Conditions.With(Condition.Invisible);
        Assert.True(fight.SeesInvisible(fight.Player, fight.Enemies[0]));
    }

    [Fact]
    public void DimensionalTravel_GrantsMistyStepAtWill()
    {
        var catalog = TestCatalog("fighter", "boon-of-dimensional-travel");
        var sheet = Thorin.WithChoice("feat.boonOfDimensionalTravel.increase", ["Dexterity"]);
        var mistyStep = Stats(sheet, catalog).Spells.Single(s => s.Spell.Id == "misty-step");
        Assert.True(mistyStep.AtWill);
    }

    /// <summary>Thorin with the Recommended build's choices through level 14 (subclass, weapon masteries, the Fighter's five
    /// Ability Score Improvements), then raised to level 19: the only choice still pending is the Epic Boon one.</summary>
    private static CharacterSheet ThorinReadyForLevel19 => Thorin
        .WithChoice("class.fighter.subclass", ["champion"])
        .WithChoice("class.fighter.weaponMastery4", ["longbow"])
        .WithChoice("class.fighter.feat4", ["ability-score-improvement"])
        .WithChoice("class.fighter.feat4/feat.abilityScoreImprovement.increases", ["Strength", "Strength"])
        .WithChoice("class.fighter.feat6", ["ability-score-improvement"])
        .WithChoice("class.fighter.feat6/feat.abilityScoreImprovement.increases", ["Constitution", "Constitution"])
        .WithChoice("class.fighter.feat8", ["ability-score-improvement"])
        .WithChoice("class.fighter.feat8/feat.abilityScoreImprovement.increases", ["Constitution", "Dexterity"])
        .WithChoice("class.fighter.fightingStyle2", ["fighting-style-great-weapon-fighting"])
        .WithChoice("class.fighter.weaponMastery10", ["dagger"])
        .WithChoice("class.fighter.feat12", ["ability-score-improvement"])
        .WithChoice("class.fighter.feat12/feat.abilityScoreImprovement.increases", ["Strength", "Constitution"])
        .WithChoice("class.fighter.feat14", ["ability-score-improvement"])
        .WithChoice("class.fighter.feat14/feat.abilityScoreImprovement.increases", ["Dexterity", "Dexterity"])
        with
        { Level = 19, Experience = Advancement.ExperienceThresholds[18] };

    [Fact]
    public void Level19Choice_OffersEveryEpicBoon_AndAnotherFeatAlreadyQualifiedFor()
    {
        var catalog = TestCatalog("fighter");
        var evaluation = CharacterEvaluator.Evaluate(ThorinReadyForLevel19, catalog);
        Assert.Empty(evaluation.Errors);
        var pending = Assert.Single(evaluation.PendingChoices);
        Assert.Equal("class.fighter.feat19Test", pending.ChoiceId);
        foreach (var boon in new[]
                 {
                     "boon-of-combat-prowess", "boon-of-dimensional-travel", "boon-of-fate", "boon-of-irresistible-offense",
                     "boon-of-spell-recall", "boon-of-the-night-spirit", "boon-of-truesight",
                 })
            Assert.Contains(pending.Options, o => o.Id == boon);
        // "or another feat of your choice for which you qualify": the repeatable Ability Score Improvement, among others.
        Assert.Contains(pending.Options, o => o.Id == "ability-score-improvement");
    }

    [Fact]
    public void Level19Choice_ResolvedWithAnEpicBoon_GrantsIt()
    {
        var catalog = TestCatalog("fighter");
        var sheet = ThorinReadyForLevel19
            .WithChoice("class.fighter.feat19Test", ["boon-of-truesight"])
            .WithChoice("class.fighter.feat19Test/feat.boonOfTruesight.increase", ["Wisdom"]);
        Assert.Contains("boon-of-truesight", Stats(sheet, catalog).Feats);
    }

    [Fact]
    public void Level19Choice_ResolvedWithAnotherFeatInstead_GrantsThatOne()
    {
        var catalog = TestCatalog("fighter");
        var sheet = ThorinReadyForLevel19
            .WithChoice("class.fighter.feat19Test", ["ability-score-improvement"])
            .WithChoice("class.fighter.feat19Test/feat.abilityScoreImprovement.increases", ["Wisdom", "Wisdom"]);
        var stats = Stats(sheet, catalog);
        Assert.Contains("ability-score-improvement", stats.Feats);
        Assert.DoesNotContain(stats.Feats, f => f.StartsWith("boon-of-", StringComparison.Ordinal));
    }
}
