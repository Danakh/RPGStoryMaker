using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Characters;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>Level 5 features: Extra Attack, Tactical Shift, Cunning Strike, Uncanny Dodge, Sear Undead, Memorize Spell.</summary>
public class Level5Tests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    /// <summary>Thorin at level 5: Champion, STR 19 (Ability Score Improvement +2), a fourth mastery (longbow).</summary>
    internal static CharacterSheet Thorin5() => CharacterCreation.WithFullHitPoints(Level4Tests.Level4(FightTests.Thorin(), "champion")
        .WithChoice("class.fighter.weaponMastery4", ["longbow"])
        .WithChoice("class.fighter.feat4", ["ability-score-improvement"])
        .WithChoice("class.fighter.feat4/feat.abilityScoreImprovement.increases", ["Strength", "Strength"]) with { Level = 5, Experience = 6500 }, Catalog);

    /// <summary>Pip at level 5: Thief, DEX 19 (Ability Score Improvement +2), Sneak Attack 3d6.</summary>
    internal static CharacterSheet Pip5() => CharacterCreation.WithFullHitPoints(Level4Tests.Level4(FightTests.Pip(), "thief")
        .WithChoice("class.rogue.feat4", ["ability-score-improvement"])
        .WithChoice("class.rogue.feat4/feat.abilityScoreImprovement.increases", ["Dexterity", "Dexterity"]) with { Level = 5, Experience = 6500 }, Catalog);

    private static Fight Start(CharacterSheet sheet, string monster, CombatRange range, params int[] dice) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup(monster, 1, range)], new ThenTen(dice));

    /// <summary>The scripted dice, then 10 (or the die's maximum when lower) for every later roll.</summary>
    private sealed class ThenTen(int[] dice) : IRandomSource
    {
        private readonly ScriptedRandomSource _scripted = new(dice);
        private int _used;

        public int NextInt(int minInclusive, int maxInclusive) =>
            _used++ < dice.Length ? _scripted.NextInt(minInclusive, maxInclusive) : Math.Clamp(10, minInclusive, maxInclusive);
    }

    private static string Text(Fight fight)
    {
        var text = string.Join("\n", fight.Log.Select(e => e.Text.French));
        return text;
    }

    private static CharacterStats Stats(CharacterSheet sheet)
    {
        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);
        Assert.True(evaluation.IsComplete, string.Join(" ", evaluation.Errors.Select(e => e.English).Concat(evaluation.PendingChoices.Select(c => c.ChoiceId))));
        return evaluation.Stats!;
    }

    [Fact]
    public void Advancement_ReachesLevel5_WithItsFeatures_AndAProficiencyBonusOf3()
    {
        var (sheet, note) = Advancement.Apply(Level4Tests.Level4(FightTests.Thorin(), "champion") with { Experience = 6500 }, Catalog);
        Assert.Equal(5, sheet.Level);
        Assert.Contains("Attaque supplémentaire, Décalage tactique", note!.French);
        Assert.Equal(Advancement.LevelCap(Catalog.Classes["fighter"]), Advancement.Apply(sheet with { Experience = 1000000 }, Catalog).Sheet.Level);

        var stats = Stats(Thorin5());
        Assert.Equal(3, stats.ProficiencyBonus);
        Assert.Equal(2, stats.AttacksPerAction);
        Assert.Equal(3, Stats(Pip5()).SneakAttack!.Count);
    }

    [Fact]
    public void ExtraAttack_GivesTwoAttacksPerAttackAction()
    {
        var fight = Start(Thorin5(), "gnoll-warrior", CombatRange.Melee, /* initiative with Advantage */ 20, 20, /* gnoll */ 1, /* attack: miss */ 2);
        fight.Attack("greatsword", "gnoll-warrior");
        Assert.True(fight.Player.ActionUsed);
        Assert.Equal(1, fight.Player.AttacksLeft);
        fight.Attack("greatsword", "gnoll-warrior");
        Assert.Equal(0, fight.Player.AttacksLeft);
        Assert.Equal(2, fight.Log.Count(e => e.Text.French.StartsWith("Thorin → Combattant gnoll, Épée à deux mains")));
        Assert.Throws<Rpg.Localization.LocalizedException>(() => fight.Attack("greatsword", "gnoll-warrior"));
    }

    [Fact]
    public void TacticalShift_LetsTheFighterRetreatWithoutOpportunityAttacks()
    {
        var thorin = Thorin5() with { CurrentHitPoints = 10 };
        var fight = Start(thorin, "gnoll-warrior", CombatRange.Melee, 20, 20, 1, /* Second Wind */ 5);
        int movement = fight.Player.MovementLeft;
        fight.SecondWind();
        Assert.Contains("Décalage tactique : Thorin peut reculer hors d’allonge sans dépenser de déplacement ni provoquer d’attaque d’Opportunité", Text(fight));

        fight.Retreat();
        Assert.Equal(movement, fight.Player.MovementLeft);
        Assert.Contains("Thorin se dégage sans provoquer d’attaque d’Opportunité.", Text(fight));
        Assert.DoesNotContain("attaque d’Opportunité)", Text(fight));
        Assert.Equal(30, fight.Distance(fight.Player, fight.Enemies[0]));
    }

    [Fact]
    public void RemarkableAthlete_GivesAFreeMove_AfterACriticalHit()
    {
        var fight = Start(Thorin5(), "gnoll-warrior", CombatRange.Melee, 20, 20, 1, /* attack */ 19, /* 4d6 twice (Savage Attacker) */ 1, 1, 1, 1, 1, 1, 1, 1);
        fight.Attack("greatsword", "gnoll-warrior");
        Assert.Contains("Coup critique !", Text(fight));
        Assert.Contains("Athlète accompli : Thorin peut reculer hors d’allonge", Text(fight));
        fight.Retreat();
        Assert.Contains("Thorin se dégage sans provoquer d’attaque d’Opportunité.", Text(fight));
    }

    [Fact]
    public void UncannyDodge_HalvesTheDamageOfTheFirstHit()
    {
        var pip = Pip5();
        int max = Stats(pip).MaxHitPoints;
        // The goblin acts first: scimitar 19 + 4 hits AC 15, 1d6 [6] + 2 = 8, halved.
        // Pip: 2 + DEX 4 + Alert 3 = 9; the goblin 20 + 2.
        var fight = Start(pip, "goblin-warrior", CombatRange.Melee, /* Pip */ 2, /* goblin */ 20, /* attack */ 19, /* damage */ 6);
        Assert.Contains("÷ 2 (Esquive instinctive)", Text(fight));
        Assert.Equal(max - 4, fight.Player.HitPoints);
        Assert.True(fight.Player.ReactionUsed || fight.Current == fight.Player);
    }

    [Fact]
    public void CunningStrike_Trip_CostsASneakAttackDie_AndKnocksTheTargetProne()
    {
        var fight = Start(Pip5(), "gnoll-warrior", CombatRange.Melee, /* Pip */ 20, /* gnoll */ 1,
            /* attack with Advantage */ 15, 15, /* dagger */ 1, /* Sneak Attack 2d6 */ 1, 1, /* Dexterity save */ 2);
        fight.SteadyAim();
        Assert.Null(fight.CanCunningStrike("trip"));
        FightCommands.Execute(fight, "frappe croc-en-jambe");
        Assert.NotNull(fight.CanCunningStrike("trip"));
        fight.Attack("dagger", "gnoll-warrior");

        Assert.Contains("Attaque sournoise 2d6 [1, 1]", Text(fight));
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Prone));
        Assert.Contains("Frappe malicieuse, Croc-en-jambe : Combattant gnoll, jet de sauvegarde de Dextérité", Text(fight));
        Assert.NotNull(fight.CanCunningStrike("withdraw")); // the Sneak Attack of the turn is done
    }

    [Fact]
    public void CunningStrike_Withdraw_LetsTheRogueRetreatFreely()
    {
        // Invisible, Pip has Advantage without Steady Aim (whose Speed 0 forbids Withdraw).
        var fight = Start(Pip5() with { ActiveSpells = ["invisibility"] }, "gnoll-warrior", CombatRange.Melee, 20, 1, /* attack */ 15, 15, /* dagger */ 1, /* 2d6 */ 1, 1);
        Assert.Null(fight.CanCunningStrike("withdraw"));
        FightCommands.Execute(fight, "strike withdraw");
        fight.Attack("dagger", "gnoll-warrior");
        Assert.Contains("Frappe malicieuse, Repli : Pip peut reculer hors d’allonge", Text(fight));
        int movement = fight.Player.MovementLeft;
        fight.Retreat();
        Assert.Contains("Pip se dégage sans provoquer d’attaque d’Opportunité.", Text(fight));
        Assert.Equal(movement, fight.Player.MovementLeft);

        // With Steady Aim, the Speed is 0: no Withdraw.
        var aiming = Start(Pip5(), "gnoll-warrior", CombatRange.Melee, 20, 1);
        aiming.SteadyAim();
        Assert.Equal("Repli impossible avec une Vitesse de 0.", aiming.CanCunningStrike("withdraw")!.French);
    }

    [Fact]
    public void SearUndead_BurnsTheTurnedUndead_WithoutEndingTheTurn()
    {
        var fight = Start(Level3SpellTests.Mira5(), "zombie", CombatRange.Near, /* Mira */ 20, /* zombie */ 1, /* save */ 2, /* 4d8 */ 1, 2, 3, 4);
        fight.TurnUndead();
        var zombie = fight.Enemies[0];
        Assert.Equal(15 - 10, zombie.HitPoints);
        Assert.True(zombie.Conditions.Has(Condition.Frightened));
        Assert.DoesNotContain("n’est plus renvoyé", Text(fight));
        Assert.Contains("Calcination de Mort-vivant", Text(fight));
    }

    [Fact]
    public void MemorizeSpell_ReplacesAPreparedSpell_AfterAShortRest()
    {
        // A Wood Elf: a High Elf knows Detect Magic by her lineage from level 3, and it would no longer be offered.
        var elora = Level3SpellTests.Elora5().WithChoice("species.elf.lineage", ["wood-elf"]);
        var stats = Stats(elora);
        var rested = Rests.ShortRest(stats, new ScriptedRandomSource([]), maxHitDice: 0).Sheet;
        Assert.True(rested.MemorizeSpellReady);

        var pc = (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(rested);
        var choices = pc.PendingChoices!;
        Assert.Equal("Mémorisation de sort (après le Repos court)", choices.Title.French);
        var first = choices.Next([]).Question!;
        Assert.Equal("keep", first.Options[0].Id);
        Assert.Contains(first.Options, o => o.Id == "magic-missile");
        var second = choices.Next([["magic-missile"]]).Question!;
        Assert.Equal(["detect-magic"], second.Options.Select(o => o.Id)); // among the level 1 spellbook choice
        Assert.NotNull(choices.Next([["magic-missile"], ["fireball"]]).Error);

        var note = choices.Apply([["magic-missile"], ["detect-magic"]]);
        Assert.Equal("Mémorisation de sort : Détection de la magie est préparé à la place de Projectile magique.", note.French);
        Assert.Null(pc.PendingChoices);
        var after = Stats(pc.Sheet);
        Assert.Contains(after.Spells, s => s.Spell.Id == "detect-magic");
        Assert.DoesNotContain(after.Spells, s => s.Spell.Id == "magic-missile");

        // Keeping the spells also ends the choice; a Long Rest ends it too.
        var keep = (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(rested);
        keep.PendingChoices!.Apply([["keep"]]);
        Assert.Null(keep.PendingChoices);
        Assert.False(Rests.LongRest(Stats(rested)).Sheet.MemorizeSpellReady);
    }
}
