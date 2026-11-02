using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>Paladin levels 1–5: Lay On Hands, spells and smites, Fighting Style, Channel Divinity, Oath of Devotion.</summary>
public class PaladinTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    /// <summary>Dwarf Paladin (Soldier): STR 17, CHA 14 (spell DC 12), chain mail and shield (AC 18), longsword, 6 javelins.</summary>
    internal static CharacterSheet Sigrun()
    {
        var sheet = new CharacterSheet
        {
            Id = "sigrun",
            Name = "Sigrun",
            SpeciesId = "dwarf",
            BackgroundId = "soldier",
            ClassId = "paladin",
            BaseAbilityScores = new AbilityScores(Strength: 15, Dexterity: 10, Constitution: 13, Intelligence: 8, Wisdom: 12, Charisma: 14),
            AbilityIncreases = new Dictionary<Ability, int> { [Ability.Strength] = 2, [Ability.Constitution] = 1 },
            Choices = new Dictionary<string, IReadOnlyList<string>>
            {
                ["creation.languages"] = ["dwarvish", "giant"],
                ["background.soldier.gamingSet"] = ["dice-set"],
                ["class.paladin.skills"] = ["Insight", "Persuasion"],
                ["class.paladin.weaponMastery"] = ["longsword", "javelin"],
                ["class.paladin.prepared"] = ["searing-smite", "heroism"],
            },
        };
        return CharacterCreation.WithFullHitPoints(CharacterCreation.ApplyStartingEquipment(sheet, Catalog, "A", "A"), Catalog);
    }

    /// <summary>Sigrun at <paramref name="level"/>: Defense, then Divine Favor, Bless, Protection… prepared; Oath of Devotion; ASI CHA +2.</summary>
    internal static CharacterSheet Sigrun(int level, string fightingStyle = "feat")
    {
        var sheet = Sigrun();
        if (level >= 2)
        {
            sheet = sheet.WithChoice("class.paladin.fightingStyle", [fightingStyle]).WithChoice("class.paladin.prepared2", ["divine-favor"]);
            sheet = fightingStyle == "feat"
                ? sheet.WithChoice("class.paladin.fightingStyleFeat", ["fighting-style-defense"])
                : sheet.WithChoice("class.paladin.blessedWarrior", ["sacred-flame", "guidance"]);
        }
        if (level >= 3)
            sheet = sheet.WithChoice("class.paladin.prepared3", ["bless"]).WithChoice("class.paladin.subclass", ["oath-of-devotion"]);
        if (level >= 4)
            sheet = sheet.WithChoice("class.paladin.prepared4", ["cure-wounds"]).WithChoice("class.paladin.feat4", ["ability-score-improvement"])
                .WithChoice("class.paladin.feat4/feat.abilityScoreImprovement.increases", ["Charisma", "Charisma"]);
        if (level >= 5)
            sheet = sheet.WithChoice("class.paladin.prepared5", ["shining-smite"]);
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
    public void Level1_HasLayOnHands_AndTwoPreparedSpells()
    {
        var stats = Stats(Sigrun());
        Assert.Equal(18, stats.ArmorClass.Total);
        Assert.Equal(5, stats.LayOnHands!.Maximum);
        Assert.Equal([2], stats.SpellSlots.Select(s => s.Maximum));
        Assert.Equal(12, stats.SpellSaveDc(Ability.Charisma));
        Assert.Contains(stats.Spells, s => s.Spell.Id == "searing-smite");
    }

    [Fact]
    public void LayOnHands_HealsFromThePool()
    {
        var fight = Start(Sigrun() with { CurrentHitPoints = 4 }, "goblin-warrior", CombatRange.Far, 20, 1);
        fight.LayOnHands();
        Assert.Equal(9, fight.Player.HitPoints);
        Assert.Equal(0, fight.LayOnHandsPool);
        Assert.NotNull(fight.CanLayOnHands());
        Assert.Contains("Imposition des mains : +5 PV (9/13), 0 PV restants dans la réserve.", Text(fight));
    }

    [Fact]
    public void DivineSmite_IsReadied_ThenCastOnTheNextMeleeHit_FreeFirst()
    {
        var sigrun = Sigrun(2);
        var stats = Stats(sigrun);
        Assert.Contains(stats.Spells, s => s.Spell.Id == "divine-smite" && s.FreeCastId is not null);
        Assert.Equal(19, stats.ArmorClass.Total); // Defense

        // Longsword 15 + 5 hits the zombie (AC 8): 1d8 [4] + 3, then 3d8 (Undead) [1, 1, 1].
        var fight = Start(sigrun, "zombie", CombatRange.Melee, 20, 1, /* attack */ 15, /* longsword x2 (Savage Attacker) */ 4, 1, /* smite */ 1, 1, 1);
        fight.CastSpell("châtiment divin");
        Assert.Contains("Sigrun prépare Châtiment divin", Text(fight));
        Assert.False(fight.Player.BonusActionUsed);
        fight.Attack("longsword", "zombie");
        Assert.Contains("Sigrun lance Châtiment divin (sans emplacement (une fois par Repos long)) → Zombi.", Text(fight));
        Assert.Contains("Châtiment divin 2d8 [1, 1] + 1d8 [1] = 3 radiants", Text(fight));
        Assert.True(fight.Player.BonusActionUsed);
        Assert.Equal(15 - 7 - 3, fight.Enemies[0].HitPoints);
    }

    [Fact]
    public void ASmite_IsNotSpent_OnAMiss()
    {
        var fight = Start(Sigrun(), "goblin-warrior", CombatRange.Melee, 20, 1, /* attack: miss */ 2);
        fight.CastSpell("searing-smite");
        fight.Attack("longsword", "goblin-warrior");
        Assert.DoesNotContain("lance Châtiment de fournaise", Text(fight));
        Assert.False(fight.ResultingSheet.ExpendedUses.ContainsKey(CharacterStats.SpellSlotId(1)));
    }

    [Fact]
    public void SearingSmite_BurnsTheTarget_UntilItSaves()
    {
        var fight = Start(Sigrun(), "gnoll-warrior", CombatRange.Melee, 20, 1, /* attack */ 15, 1, 1, /* 1d6 */ 1,
            /* gnoll's turn: burns 1d6 [2], Con save 15 */ 2, 15);
        fight.CastSpell("searing-smite");
        fight.Attack("longsword", "gnoll-warrior");
        Assert.Contains("Combattant gnoll brûle", Text(fight));
        fight.EndTurn();
        Assert.Contains("Châtiment de fournaise 1d6 [2]", Text(fight));
        Assert.Contains("Combattant gnoll ne brûle plus.", Text(fight));
    }

    [Fact]
    public void BlessedWarrior_GivesClericCantrips_CastWithCharisma()
    {
        var stats = Stats(Sigrun(2, "blessed-warrior"));
        var flame = Assert.Single(stats.Spells, s => s.Spell.Id == "sacred-flame");
        Assert.Equal(Ability.Charisma, flame.Ability);
    }

    [Fact]
    public void SacredWeapon_AddsCharisma_AndPaladinsHaveNoDivineSpark()
    {
        var fight = Start(Sigrun(3), "gnoll-warrior", CombatRange.Melee, 20, 1, /* attack */ 2);
        Assert.NotNull(fight.CanDivineSpark(null));
        Assert.NotNull(fight.CanTurnUndead());
        Assert.Null(fight.CanSacredWeapon());
        FightCommands.Execute(fight, "arme sacrée");
        Assert.Equal(1, fight.RemainingChannelDivinity);
        fight.Attack("longsword", "gnoll-warrior");
        Assert.Contains("+2 Arme sacrée", Text(fight));
        Assert.Contains(Stats(Sigrun(3)).Spells, s => s.Spell.Id == "protection-from-evil-and-good");
    }

    [Fact]
    public void DivineFavor_AddsRadiantDamage_ToWeaponHits()
    {
        var fight = Start(Sigrun(2), "gnoll-warrior", CombatRange.Melee, 20, 1, /* attack */ 15, 4, 1, /* 1d4 */ 3);
        fight.CastSpell("faveur divine");
        fight.Attack("longsword", "gnoll-warrior");
        Assert.Contains("Faveur divine 1d4 [3]", Text(fight));
        Assert.Equal(27 - 7 - 3, fight.Enemies[0].HitPoints);
    }

    [Fact]
    public void Level5_AttacksTwice_WithLevel2Slots_AndOathSpells()
    {
        var stats = Stats(Sigrun(5));
        Assert.Equal(2, stats.AttacksPerAction);
        Assert.Equal([4, 2], stats.SpellSlots.Select(s => s.Maximum));
        Assert.Contains(stats.Spells, s => s.Spell.Id == "find-steed" && s.FreeCastId is not null);
        Assert.Contains(stats.Spells, s => s.Spell.Id == "zone-of-truth");
        Assert.Contains(stats.Spells, s => s.Spell.Id == "shining-smite");
        Assert.Equal(25, stats.LayOnHands!.Maximum);
    }
}
