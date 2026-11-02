using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>Sorcerer levels 1–5: Innate Sorcery, Font of Magic, Metamagic, Draconic Sorcery, Sorcerous Restoration.</summary>
public class SorcererTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    /// <summary>Halfling Sorcerer (Criminal): CHA 15 (spell DC 12, spell attack +4), DEX 15.</summary>
    internal static CharacterSheet Vesper(int level = 1)
    {
        var sheet = new CharacterSheet
        {
            Id = "vesper", Name = "Vesper", SpeciesId = "halfling", BackgroundId = "criminal", ClassId = "sorcerer",
            BaseAbilityScores = new AbilityScores(Strength: 8, Dexterity: 14, Constitution: 13, Intelligence: 10, Wisdom: 12, Charisma: 15),
            AbilityIncreases = new Dictionary<Ability, int> { [Ability.Dexterity] = 1, [Ability.Constitution] = 1, [Ability.Intelligence] = 1 },
            Choices = new Dictionary<string, IReadOnlyList<string>>
            {
                ["creation.languages"] = ["halfling", "elvish"],
                ["class.sorcerer.skills"] = ["Arcana", "Persuasion"],
                ["class.sorcerer.cantrips"] = ["fire-bolt", "sorcerous-burst", "light", "prestidigitation"],
                ["class.sorcerer.prepared"] = ["magic-missile", "shield"],
            },
        };
        sheet = CharacterCreation.ApplyStartingEquipment(sheet, Catalog, "A", "A");
        if (level >= 2)
            sheet = sheet.WithChoice("class.sorcerer.metamagic", ["quickened", "heightened"]).WithChoice("class.sorcerer.prepared2", ["sleep", "burning-hands"]);
        if (level >= 3)
            sheet = sheet.WithChoice("class.sorcerer.subclass", ["draconic-sorcery"]).WithChoice("class.sorcerer.prepared3", ["scorching-ray", "hold-person"]);
        if (level >= 4)
            sheet = sheet.WithChoice("class.sorcerer.cantrips4", ["ray-of-frost"]).WithChoice("class.sorcerer.prepared4", ["misty-step"])
                .WithChoice("class.sorcerer.feat4", ["ability-score-improvement"]).WithChoice("class.sorcerer.feat4/feat.abilityScoreImprovement.increases", ["Charisma", "Charisma"]);
        if (level >= 5)
            sheet = sheet.WithChoice("class.sorcerer.prepared5", ["fireball", "haste"]);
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
    public void Level1_KnowsFourCantrips_AndInnateSorceryGivesAdvantage()
    {
        var stats = Stats(Vesper());
        Assert.Equal(12, stats.SpellSaveDc(Ability.Charisma));
        Assert.Equal(2, stats.InnateSorcery!.Maximum);
        Assert.Equal(6, stats.Spells.Count);

        var fight = Start(Vesper(), "gnoll-warrior", CombatRange.Near, 20, 1);
        fight.InnateSorcery();
        fight.CastSpell("fire-bolt", "gnoll-warrior");
        Assert.Contains("[Avantage : Sorcellerie innée]", Text(fight));
    }

    [Fact]
    public void QuickenedSpell_CastsWithTheBonusAction_AndHeightenedGivesDisadvantage()
    {
        var fight = Start(Vesper(2), "gnoll-warrior", CombatRange.Near, 20, 1);
        Assert.Equal(2, fight.RemainingSorceryPoints);
        FightCommands.Execute(fight, "sort trait de feu 1 accéléré");
        Assert.True(fight.Player.BonusActionUsed);
        Assert.False(fight.Player.ActionUsed);
        Assert.Contains("Métamagie : Sort accéléré (2 point(s) de Sorcellerie).", Text(fight));
        Assert.Equal(0, fight.RemainingSorceryPoints);
        Assert.NotNull(fight.CanCast("burning-hands", null, null, "heightened"));
    }

    [Fact]
    public void FontOfMagic_ConvertsSlotsAndPoints()
    {
        var sheet = Vesper(2).WithExpendedUse(CharacterStats.SorceryPointsId, 2);
        var fight = Start(sheet, "gnoll-warrior", CombatRange.Far, 20, 1);
        FightCommands.Execute(fight, "convertir 1");
        Assert.Equal(1, fight.RemainingSorceryPoints);
        Assert.Equal(1, fight.ResultingSheet.ExpendedUses[CharacterStats.SpellSlotId(1)]);
        var rich = Start(Vesper(2).WithExpendedUse(CharacterStats.SpellSlotId(1)), "gnoll-warrior", CombatRange.Far, 20, 1);
        FightCommands.Execute(rich, "emplacement 1");
        Assert.Equal(0, rich.RemainingSorceryPoints);
        Assert.Equal(0, rich.ResultingSheet.ExpendedUses[CharacterStats.SpellSlotId(1)]);
        Assert.True(rich.Player.BonusActionUsed);
    }

    [Fact]
    public void DraconicSorcery_ScalesAndSpells()
    {
        var one = Stats(Vesper());
        var three = Stats(Vesper(3));
        Assert.Equal(10 + 2 + 2, three.ArmorClass.Total); // DEX + CHA
        Assert.Equal(12, one.ArmorClass.Total);
        Assert.Contains(three.Spells, s => s.Spell.Id == "chromatic-orb");
        Assert.Contains(three.Spells, s => s.Spell.Id == "dragons-breath");
        Assert.Contains(Stats(Vesper(5)).Spells, s => s.Spell.Id == "fear");
        // d6 + CON 2 at level 1, then 4 + 2 per level, plus Draconic Resilience (1 per level).
        Assert.Equal(6 + 2 + 2 * 6 + 3, three.MaxHitPoints);
    }

    [Fact]
    public void Level5_SorcerousRestoration_OnAShortRest()
    {
        var sheet = Vesper(5).WithExpendedUse(CharacterStats.SorceryPointsId, 4);
        var rested = Rests.ShortRest(Stats(sheet), new ScriptedRandomSource([]), maxHitDice: 0).Sheet;
        Assert.Equal(2, rested.ExpendedUses[CharacterStats.SorceryPointsId]);
        Assert.Equal(1, rested.ExpendedUses[CharacterStats.SorcerousRestorationId]);
        Assert.Equal([4, 3, 2], Stats(Vesper(5)).SpellSlots.Select(s => s.Maximum));
    }
}
