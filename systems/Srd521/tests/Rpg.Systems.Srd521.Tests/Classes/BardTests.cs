using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>Bard levels 1–5: Bardic Inspiration, Jack of All Trades, College of Lore (Cutting Words), Font of Inspiration, Vicious Mockery.</summary>
public class BardTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    /// <summary>Halfling Bard (Criminal): CHA 15 (three Bardic Inspiration dice from level 4: CHA 17), leather armor (AC 13).</summary>
    internal static CharacterSheet Lirien(int level = 1)
    {
        var sheet = new CharacterSheet
        {
            Id = "lirien", Name = "Lirien", SpeciesId = "halfling", BackgroundId = "criminal", ClassId = "bard",
            BaseAbilityScores = new AbilityScores(Strength: 8, Dexterity: 14, Constitution: 13, Intelligence: 10, Wisdom: 12, Charisma: 15),
            AbilityIncreases = new Dictionary<Ability, int> { [Ability.Dexterity] = 1, [Ability.Constitution] = 1, [Ability.Intelligence] = 1 },
            Choices = new Dictionary<string, IReadOnlyList<string>>
            {
                ["creation.languages"] = ["halfling", "elvish"],
                ["class.bard.skills"] = ["Performance", "Persuasion", "Insight"],
                ["class.bard.instruments"] = ["lute", "flute", "drum"],
                ["class.bard.instrument"] = ["lute"],
                ["class.bard.cantrips"] = ["vicious-mockery", "light"],
                ["class.bard.prepared"] = ["healing-word", "charm-person", "dissonant-whispers", "sleep"],
            },
        };
        sheet = CharacterCreation.ApplyStartingEquipment(sheet, Catalog, "A", "A");
        if (level >= 2)
            sheet = sheet.WithChoice("class.bard.expertise", ["Performance", "Persuasion"]).WithChoice("class.bard.prepared2", ["cure-wounds"]);
        if (level >= 3)
            sheet = sheet.WithChoice("class.bard.subclass", ["college-of-lore"]).WithChoice("class.bard.loreSkills", ["Arcana", "History", "Medicine"])
                .WithChoice("class.bard.prepared3", ["shatter"]);
        if (level >= 4)
            sheet = sheet.WithChoice("class.bard.cantrips4", ["mage-hand"]).WithChoice("class.bard.prepared4", ["invisibility"])
                .WithChoice("class.bard.feat4", ["ability-score-improvement"]).WithChoice("class.bard.feat4/feat.abilityScoreImprovement.increases", ["Charisma", "Charisma"]);
        if (level >= 5)
            sheet = sheet.WithChoice("class.bard.prepared5", ["hypnotic-pattern", "fear"]);
        return CharacterCreation.WithFullHitPoints(sheet with { Level = level, Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
    }

    private static CharacterStats Stats(CharacterSheet sheet)
    {
        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);
        Assert.True(evaluation.IsComplete, string.Join(" ", evaluation.Errors.Select(e => e.English).Concat(evaluation.PendingChoices.Select(c => c.ChoiceId))));
        return evaluation.Stats!;
    }

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    [Fact]
    public void BardicInspiration_UsesCharisma_AndFontOfInspirationOnShortRests()
    {
        var one = Stats(Lirien());
        Assert.Equal(2, one.BardicInspiration!.Maximum);
        Assert.Equal(0, one.BardicInspiration.ShortRestRecovery);
        Assert.Contains(Lirien().Inventory, e => e.ItemId == "lute");
        Assert.Contains("lute", one.ToolProficiencies);

        var five = Stats(Lirien(5));
        Assert.Equal(3, five.BardicInspiration!.Maximum);
        Assert.Equal(3, five.BardicInspiration.ShortRestRecovery);
        Assert.Equal("1d8", five.BardicInspirationDie);
        Assert.Equal([4, 3, 2], five.SpellSlots.Select(s => s.Maximum));
    }

    [Fact]
    public void JackOfAllTrades_AddsHalfTheProficiencyBonus()
    {
        var stats = Stats(Lirien(2));
        var athletics = stats.BuildTest(D20TestSpec.Check(Skill.Athletics));
        Assert.Contains(athletics.Modifiers, m => m.Source.French == "Touche-à-tout" && m.Value == 1);
        Assert.Equal(2 * 2, stats.BuildTest(D20TestSpec.Check(Skill.Performance)).Modifiers.Single(m => m.Source.French == "Expertise").Value);
    }

    [Fact]
    public void CuttingWords_TurnsAHitIntoAMiss()
    {
        // The goblin acts first: scimitar 10 + 4 = 14 vs AC 13; Cutting Words 1d6 [6] → 8, a miss.
        var fight = Fight.Start(Catalog, Lirien(3), [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)], new ThenTen(2, 20, 10, 6));
        Assert.Contains("Mots cinglants (Réaction) : 1d6 [6], le jet d’attaque passe à 8 contre CA 13.", Text(fight));
        Assert.Equal(fight.Player.MaxHitPoints, fight.Player.HitPoints);
    }

    [Fact]
    public void ViciousMockery_GivesDisadvantage_OnTheNextAttack()
    {
        var fight = Fight.Start(Catalog, Lirien(), [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)], new ThenTen(20, 1, /* 1d6 */ 1, /* save */ 2));
        fight.CastSpell("moquerie cruelle", "goblin-warrior");
        Assert.Contains("Combattant gobelin a le Désavantage à sa prochaine attaque.", Text(fight));
    }
}
