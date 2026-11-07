using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>Ranger levels 1–5: Hunter's Mark (Favored Enemy), Ensnaring Strike, Deft Explorer, Fighting Style, Hunter.</summary>
public class RangerTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    /// <summary>Halfling Ranger (Criminal): DEX 17, WIS 14 (spell DC 12), studded leather (AC 15), longbow, scimitar, shortsword.</summary>
    /// <summary>The longbow in hand (the scimitar and shortsword put away).</summary>
    private static CharacterSheet Archer(CharacterSheet sheet) => Equipment.Equip(sheet, Catalog, "longbow").Sheet;

    internal static CharacterSheet Lyra()
    {
        var sheet = new CharacterSheet
        {
            Id = "lyra",
            Name = "Lyra",
            SpeciesId = "halfling",
            BackgroundId = "criminal",
            ClassId = "ranger",
            BaseAbilityScores = new AbilityScores(Strength: 10, Dexterity: 15, Constitution: 13, Intelligence: 8, Wisdom: 14, Charisma: 12),
            AbilityIncreases = new Dictionary<Ability, int> { [Ability.Dexterity] = 2, [Ability.Constitution] = 1 },
            Choices = new Dictionary<string, IReadOnlyList<string>>
            {
                ["creation.languages"] = ["halfling", "elvish"],
                ["class.ranger.skills"] = ["Nature", "Survival", "Perception"],
                ["class.ranger.weaponMastery"] = ["longbow", "scimitar"],
                ["class.ranger.prepared"] = ["ensnaring-strike", "cure-wounds"],
            },
        };
        return CharacterCreation.WithFullHitPoints(CharacterCreation.ApplyStartingEquipment(sheet, Catalog, "A", "A"), Catalog);
    }

    /// <summary>Lyra at <paramref name="level"/>: Archery, Hunter (Hunter's Prey option), ASI DEX +2, Barkskin at level 5.</summary>
    internal static CharacterSheet Lyra(int level, string prey = "colossus-slayer", string fightingStyle = "feat")
    {
        var sheet = Lyra();
        if (level >= 2)
        {
            sheet = sheet.WithChoice("class.ranger.expertise", ["Stealth"]).WithChoice("class.ranger.languages", ["dwarvish", "giant"])
                .WithChoice("class.ranger.fightingStyle", [fightingStyle]).WithChoice("class.ranger.prepared2", ["longstrider"]);
            sheet = fightingStyle == "feat"
                ? sheet.WithChoice("class.ranger.fightingStyleFeat", ["fighting-style-archery"])
                : sheet.WithChoice("class.ranger.druidicWarrior", ["guidance", "shillelagh"]);
        }
        if (level >= 3)
            sheet = sheet.WithChoice("class.ranger.prepared3", ["alarm"]).WithChoice("class.ranger.subclass", ["hunter"]).WithChoice("class.ranger.huntersPrey", [prey]);
        if (level >= 4)
            sheet = sheet.WithChoice("class.ranger.prepared4", ["jump"]).WithChoice("class.ranger.feat4", ["ability-score-improvement"])
                .WithChoice("class.ranger.feat4/feat.abilityScoreImprovement.increases", ["Dexterity", "Dexterity"]);
        if (level >= 5)
            sheet = sheet.WithChoice("class.ranger.prepared5", ["barkskin"]);
        return CharacterCreation.WithFullHitPoints(sheet with { Level = level, Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
    }

    private static CharacterStats Stats(CharacterSheet sheet)
    {
        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);
        Assert.True(evaluation.IsComplete, string.Join(" ", evaluation.Errors.Select(e => e.English).Concat(evaluation.PendingChoices.Select(c => c.ChoiceId))));
        return evaluation.Stats!;
    }

    private static Fight Start(CharacterSheet sheet, string monster, int count, CombatRange range, params int[] dice) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup(monster, count, range)], new ThenTen(dice));

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    [Fact]
    public void Level1_HasHuntersMark_WithTwoFreeCasts()
    {
        var stats = Stats(Lyra());
        Assert.Equal(15, stats.ArmorClass.Total);
        var mark = Assert.Single(stats.Spells, s => s.Spell.Id == "hunters-mark");
        Assert.Equal(2, stats.FreeCasts.Single(f => f.Id == mark.FreeCastId).Maximum);
        Assert.Equal([2], stats.SpellSlots.Select(s => s.Maximum));
        Assert.Equal(3, Stats(Lyra(5)).FreeCasts.Single(f => f.Id == mark.FreeCastId).Maximum);
    }

    [Fact]
    public void HuntersMark_AddsForceDamage_AndMovesWhenTheTargetDrops()
    {
        // Initiative: Lyra 20 (+3 DEX, +2 Alert), goblins 1. Longbow 15 + 5 hits: 1d8 [8] + 3 = 11, kills; mark 1d6 not rolled (dead).
        var fight = Start(Archer(Lyra()), "goblin-warrior", 2, CombatRange.Far, 20, 1, 1, /* attack */ 15, /* longbow */ 8, /* mark */ 3);
        fight.CastSpell("marque du chasseur", fight.Enemies[0].Id);
        Assert.Contains("Lyra lance Marque du chasseur (sans emplacement (une fois par Repos long)) → Combattant gobelin 1.", Text(fight));
        Assert.True(fight.Enemies[0].Marked);
        fight.Attack("longbow", fight.Enemies[0].Id);
        Assert.True(fight.Enemies[0].Dead);

        fight.EndTurn();
        // The marked goblin is dead: casting the spell again moves the mark (Bonus Action, no slot nor free cast).
        int freeCastsLeft = Stats(fight.ResultingSheet).RemainingUses(Stats(fight.ResultingSheet).FreeCasts.Single());
        fight.CastSpell("marque du chasseur", fight.Enemies[1].Id);
        Assert.Contains("Lyra déplace sa Marque du chasseur sur Combattant gobelin 2 (action Bonus).", Text(fight));
        Assert.True(fight.Enemies[1].Marked);
        Assert.Equal(freeCastsLeft, Stats(fight.ResultingSheet).RemainingUses(Stats(fight.ResultingSheet).FreeCasts.Single()));
    }

    [Fact]
    public void HuntersMark_DamageOnAHit()
    {
        var fight = Start(Archer(Lyra()), "gnoll-warrior", 1, CombatRange.Far, 20, 1, /* attack */ 15, /* longbow */ 1, /* mark */ 4);
        fight.CastSpell("hunters-mark", "gnoll-warrior");
        fight.Attack("longbow", "gnoll-warrior");
        Assert.Contains("Marque du chasseur 1d6 [4]", Text(fight));
        Assert.Equal(27 - 4 - 4, fight.Enemies[0].HitPoints);
    }

    [Fact]
    public void EnsnaringStrike_WorksWithARangedWeapon_AndRestrains()
    {
        var fight = Start(Archer(Lyra()), "gnoll-warrior", 1, CombatRange.Far, 20, 1, /* attack */ 15, /* longbow */ 1, /* smite */ 2, /* Strength save */ 3,
            /* gnoll's turn: 1d6 */ 4);
        fight.CastSpell("frappe piégeuse");
        fight.Attack("longbow", "gnoll-warrior");
        Assert.Contains("Lyra lance Frappe piégeuse (emplacement du niveau 1) → Combattant gnoll.", Text(fight));
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Restrained));
        fight.EndTurn();
        Assert.Contains("Frappe piégeuse 1d6 [4]", Text(fight));
    }

    [Fact]
    public void ColossusSlayer_AddsD8_ToAHurtTarget_OncePerTurn()
    {
        // Level 5: two attacks; the first one hurts the gnoll, the second gets Colossus Slayer, a third one would not.
        var fight = Start(Archer(Lyra(5)), "gnoll-warrior", 1, CombatRange.Far, 20, 1, /* attack */ 15, /* longbow */ 1, /* attack */ 15, 1, /* Colossus */ 5);
        fight.Attack("longbow", "gnoll-warrior");
        Assert.DoesNotContain("Goût du sang", Text(fight)); // not hurt yet
        fight.Attack("longbow", "gnoll-warrior");
        Assert.Contains("Goût du sang 1d8 [5]", Text(fight));
    }

    [Fact]
    public void HordeBreaker_AttacksAnotherCreatureNearTheTarget()
    {
        var fight = Start(Archer(Lyra(3, "horde-breaker")), "goblin-warrior", 2, CombatRange.Near, 20, 1, 1, /* attack */ 2, /* Horde Breaker */ 2);
        fight.Attack("longbow", fight.Enemies[0].Id);
        Assert.Contains("Lyra → Combattant gobelin 2, Arc long (Briseur de hordes)", Text(fight));
    }

    [Fact]
    public void Level5_ExtraAttack_Slots_Barkskin_AndDruidicWarrior()
    {
        var stats = Stats(Lyra(5));
        Assert.Equal(2, stats.AttacksPerAction);
        Assert.Equal([4, 2], stats.SpellSlots.Select(s => s.Maximum));
        Assert.Contains(Skill.Stealth, stats.Expertise);

        var barkskin = Stats(Lyra(5) with { ActiveSpells = ["barkskin"] });
        Assert.Equal(17, barkskin.ArmorClass.Total);
        Assert.Equal(30 + 10, Stats(Lyra(5) with { ActiveSpells = ["longstrider"] }).Speed);

        var druidic = Stats(Lyra(2, fightingStyle: "druidic-warrior"));
        Assert.Equal(Ability.Wisdom, druidic.Spells.Single(s => s.Spell.Id == "shillelagh").Ability);
    }
}
