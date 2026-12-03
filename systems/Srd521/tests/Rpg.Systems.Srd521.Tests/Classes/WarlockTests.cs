using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>Warlock levels 1–5: Pact Magic, Eldritch Invocations, Eldritch Blast, Hex, Hellish Rebuke, Fiend Patron.</summary>
public class WarlockTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    /// <summary>Halfling Warlock (Criminal): CHA 15 (spell DC 12, attack +4), Pact of the Tome; at level 4, CHA 17.</summary>
    internal static CharacterSheet Morwen(int level = 1)
    {
        var sheet = new CharacterSheet
        {
            Id = "morwen", Name = "Morwen", SpeciesId = "halfling", BackgroundId = "criminal", ClassId = "warlock",
            BaseAbilityScores = new AbilityScores(Strength: 8, Dexterity: 14, Constitution: 13, Intelligence: 10, Wisdom: 12, Charisma: 15),
            AbilityIncreases = new Dictionary<Ability, int> { [Ability.Dexterity] = 1, [Ability.Constitution] = 1, [Ability.Intelligence] = 1 },
            Choices = new Dictionary<string, IReadOnlyList<string>>
            {
                ["creation.languages"] = ["halfling", "elvish"],
                ["class.warlock.skills"] = ["Arcana", "Deception"],
                ["class.warlock.cantrips"] = ["eldritch-blast", "prestidigitation"],
                ["class.warlock.prepared"] = ["hex", "hellish-rebuke"],
                ["class.warlock.invocation1"] = ["pact-of-the-tome"],
                ["class.warlock.invocation1/feat.pactOfTheTome.cantrips"] = ["guidance", "sacred-flame", "druidcraft"],
                ["class.warlock.invocation1/feat.pactOfTheTome.rituals"] = ["detect-magic", "alarm"],
            },
        };
        sheet = CharacterCreation.ApplyStartingEquipment(sheet, Catalog, "A", "A");
        if (level >= 2)
            sheet = sheet.WithChoice("class.warlock.invocation2", ["agonizing-blast"]).WithChoice("class.warlock.invocation2b", ["armor-of-shadows"])
                .WithChoice("class.warlock.prepared2", ["charm-person"]);
        if (level >= 3)
            sheet = sheet.WithChoice("class.warlock.subclass", ["fiend-patron"]).WithChoice("class.warlock.prepared3", ["hold-person"]);
        if (level >= 4)
            sheet = sheet.WithChoice("class.warlock.cantrips4", ["chill-touch"]).WithChoice("class.warlock.prepared4", ["misty-step"])
                .WithChoice("class.warlock.feat4", ["ability-score-improvement"]).WithChoice("class.warlock.feat4/feat.abilityScoreImprovement.increases", ["Charisma", "Charisma"]);
        if (level >= 5)
            sheet = sheet.WithChoice("class.warlock.invocation5", ["repelling-blast"]).WithChoice("class.warlock.invocation5b", ["eldritch-mind"])
                .WithChoice("class.warlock.prepared5", ["counterspell"]);
        return CharacterCreation.WithFullHitPoints(sheet with { Level = level, Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
    }

    private static CharacterStats Stats(CharacterSheet sheet)
    {
        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);
        Assert.True(evaluation.IsComplete, string.Join(" ", evaluation.Errors.Select(e => e.English).Concat(evaluation.PendingChoices.Select(c => c.ChoiceId))));
        return evaluation.Stats!;
    }

    private static Fight Start(CharacterSheet sheet, string monster, CombatRange range, params int[] dice) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup(monster, 1, range)], new ThenTen(dice));

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    [Fact]
    public void Level1_PactMagic_AndPactOfTheTome()
    {
        var stats = Stats(Morwen());
        Assert.Equal([1], stats.SpellSlots.Select(s => s.Maximum));
        Assert.Equal(1, stats.SpellSlots[0].ShortRestRecovery);
        Assert.Equal(Ability.Charisma, stats.Spells.Single(s => s.Spell.Id == "sacred-flame").Ability);
        Assert.Contains(stats.Spells, s => s.Spell.Id == "alarm");

        // Level 3: two level 2 slots; a level 1 spell is cast with one of them.
        var three = Stats(Morwen(3));
        Assert.Equal([0, 2], three.SpellSlots.Select(s => s.Maximum));
        var fight = Start(Morwen(3), "gnoll-warrior", CombatRange.Near, 20, 1);
        fight.CastSpell("hex", "gnoll-warrior");
        Assert.Contains("Morwen lance Maléfice (emplacement du niveau 2) → Combattant gnoll.", Text(fight));
        var rested = Rests.ShortRest(Stats(fight.ResultingSheet), new ScriptedRandomSource([]), maxHitDice: 0).Sheet;
        Assert.Equal(0, rested.ExpendedUses.GetValueOrDefault(CharacterStats.SpellSlotId(2)));
    }

    [Fact]
    public void Invocations_HavePrerequisites_AndArmorOfShadowsIsAtWill()
    {
        var pending = CharacterEvaluator.Evaluate(Morwen() with { Choices = Morwen().Choices.Where(c => !c.Key.StartsWith("class.warlock.invocation1")).ToDictionary() }, Catalog)
            .PendingChoices.Single(c => c.ChoiceId == "class.warlock.invocation1");
        Assert.Contains(pending.Options, o => o.Id == "pact-of-the-blade");
        Assert.DoesNotContain(pending.Options, o => o.Id is "agonizing-blast" or "thirsting-blade"); // level 2+, level 5+ and Pact of the Blade

        var fight = Start(Morwen(2), "gnoll-warrior", CombatRange.Far, 20, 1);
        fight.CastSpell("mage-armor");
        Assert.Contains("Morwen lance Armure du mage (à volonté, sans emplacement).", Text(fight));
        Assert.False(fight.ResultingSheet.ExpendedUses.ContainsKey(CharacterStats.SpellSlotId(1)));
    }

    [Fact]
    public void EldritchBlast_TwoBeamsAtLevel5_WithAgonizingAndRepellingBlast()
    {
        // Beams in melee have Disadvantage (two d20s): 15 + 6, 1d10 [1] + 3 (CHA 17) each; Repelling pushes the gnoll.
        var fight = Start(Morwen(5), "gnoll-warrior", CombatRange.Melee, 20, 1, /* beam 1 */ 15, 15, 1, /* beam 2, pushed away: no Disadvantage */ 15, 1);
        fight.CastSpell("décharge occulte", "gnoll-warrior");
        Assert.Equal(2, fight.Log.Count(e => e.Text.French.StartsWith("Morwen → Combattant gnoll, Décharge occulte")));
        Assert.Equal(27 - 4 - 4, fight.Enemies[0].HitPoints);
        Assert.Contains("Décharge répulsive : Combattant gnoll est repoussé", Text(fight));
    }

    [Fact]
    public void Hex_AddsNecroticDamage_AndHellishRebukeAnswersDamage()
    {
        var fight = Start(Morwen(), "gnoll-warrior", CombatRange.Near, 20, 1, /* beam */ 15, 1, /* hex */ 4);
        fight.CastSpell("maléfice", "gnoll-warrior");
        fight.CastSpell("eldritch-blast", "gnoll-warrior");
        Assert.Contains("Maléfice 1d6 [4]", Text(fight));
        Assert.Equal(1, fight.ResultingSheet.ExpendedUses[CharacterStats.SpellSlotId(1)]);

        // No slot left at level 1: no Hellish Rebuke. At level 2 (two slots), the gnoll's hit is answered.
        var rebuke = Start(Morwen(2), "gnoll-warrior", CombatRange.Melee, 2, 20, /* gnoll: rend */ 19, 6);
        Assert.Contains("Morwen lance Représailles infernales en Réaction", Text(rebuke));
    }

    /// <summary>Hellish Rebuke's fire would do nothing to a creature immune to it: neither the slot nor the Reaction is spent.</summary>
    [Fact]
    public void HellishRebuke_IsNotWasted_OnACreatureImmuneToFire()
    {
        var fight = Start(Morwen(2), "magmin", CombatRange.Melee, 2, 20, /* magmin: touch */ 19, 3, 3);
        Assert.True(fight.Player.HitPoints < fight.Player.MaxHitPoints, Text(fight));
        Assert.DoesNotContain("Représailles infernales", Text(fight));
        Assert.False(fight.ResultingSheet.ExpendedUses.ContainsKey(CharacterStats.SpellSlotId(1)), Text(fight));
    }

    [Fact]
    public void DarkOnesBlessing_GivesTemporaryHitPoints_OnAKill()
    {
        var fight = Start(Morwen(3), "goblin-minion", CombatRange.Near, 20, 1, /* beam */ 15, 10);
        fight.CastSpell("eldritch-blast", "goblin-minion");
        Assert.True(fight.Enemies[0].Dead);
        Assert.Equal(2 + 3, fight.Player.TemporaryHitPoints); // CHA 2 + level 3
    }
}
