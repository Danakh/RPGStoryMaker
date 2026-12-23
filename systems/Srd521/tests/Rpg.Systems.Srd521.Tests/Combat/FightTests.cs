using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Combat;

public class FightTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    /// <summary>Halfling Rogue: DEX 17, 10 HP, AC 14 (leather), daggers ×2, shortsword, shortbow; masteries Dagger (Nick), Shortbow (Vex).</summary>
    internal static CharacterSheet Pip()
    {
        var sheet = new CharacterSheet
        {
            Id = "pip",
            Name = "Pip",
            SpeciesId = "halfling",
            BackgroundId = "criminal",
            ClassId = "rogue",
            BaseAbilityScores = new AbilityScores(Strength: 8, Dexterity: 15, Constitution: 14, Intelligence: 12, Wisdom: 13, Charisma: 10),
            AbilityIncreases = new Dictionary<Ability, int> { [Ability.Dexterity] = 2, [Ability.Constitution] = 1 },
            Choices = new Dictionary<string, IReadOnlyList<string>>
            {
                ["creation.languages"] = ["halfling", "elvish"],
                ["class.rogue.skills"] = ["Acrobatics", "Perception", "Investigation", "Deception"],
                ["class.rogue.expertise"] = ["Stealth", "Perception"],
                ["class.rogue.language"] = ["draconic"],
                ["class.rogue.weaponMastery"] = ["dagger", "shortbow"],
            },
        };
        return CharacterCreation.WithFullHitPoints(CharacterCreation.ApplyStartingEquipment(sheet, Catalog, "A", "A"), Catalog);
    }

    /// <summary>Dwarf Fighter: STR 17, 13 HP, AC 17 (chain mail + Defense), greatsword (Graze), flail (Sap), javelins (Slow).</summary>
    internal static CharacterSheet Thorin(string fightingStyle = "fighting-style-defense")
    {
        var sheet = new CharacterSheet
        {
            Id = "thorin",
            Name = "Thorin",
            SpeciesId = "dwarf",
            BackgroundId = "soldier",
            ClassId = "fighter",
            BaseAbilityScores = new AbilityScores(Strength: 15, Dexterity: 13, Constitution: 14, Intelligence: 10, Wisdom: 12, Charisma: 8),
            AbilityIncreases = new Dictionary<Ability, int> { [Ability.Strength] = 2, [Ability.Constitution] = 1 },
            Choices = new Dictionary<string, IReadOnlyList<string>>
            {
                ["creation.languages"] = ["dwarvish", "giant"],
                ["background.soldier.gamingSet"] = ["dice-set"],
                ["class.fighter.skills"] = ["Perception", "Survival"],
                ["class.fighter.fightingStyle"] = [fightingStyle],
                ["class.fighter.weaponMastery"] = ["greatsword", "flail", "javelin"],
            },
        };
        return CharacterCreation.WithFullHitPoints(CharacterCreation.ApplyStartingEquipment(sheet, Catalog, "A", "A"), Catalog);
    }

    private static Fight Start(CharacterSheet sheet, string monster, CombatRange range, params int[] dice) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup(monster, 1, range)], new ScriptedRandomSource(dice));

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    [Fact]
    public void Initiative_RollsAreLoggedWithTheirDice()
    {
        var fight = Start(Thorin(), "goblin-warrior", CombatRange.Far, 12, 7);
        var text = Text(fight);
        Assert.Contains("Thorin, Initiative : [12] +1 Dex = 13", text);
        Assert.Contains("Combattant gobelin, Initiative : [7] +2 Initiative = 9", text);
        Assert.Contains("Ordre d’Initiative : Thorin 13, Combattant gobelin 9", text);
        Assert.DoesNotContain("Surprise", text);
    }

    [Theory]
    [InlineData(FightSurprise.Enemies, "Combattant gobelin, Initiative [Désavantage : surpris] : [(15), 3]", "les adversaires sont pris au dépourvu")]
    [InlineData(FightSurprise.Player, "Thorin, Initiative [Désavantage : surpris] : [(15), 3]", "Thorin est pris au dépourvu")]
    public void Surprise_GivesDisadvantageOnInitiative(FightSurprise surprise, string roll, string announce)
    {
        // Thorin acts first either way (the goblin, at range, would shoot).
        int[] dice = surprise == FightSurprise.Player ? [15, 3, 1] : [10, 15, 3];
        var fight = Fight.Start(Catalog, Thorin(), [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], new ScriptedRandomSource(dice), surprise);
        var text = Text(fight);
        Assert.Contains("Surprise : " + announce, text);
        Assert.Contains(roll, text);
    }

    [Fact]
    public void Monsters_AreLoadedWithTheirStatBlocks()
    {
        // Every stat block of the SRD, the Giant Fly of the Ebony Fly figurine included; milestones 2b and 2c add CR 11 and up.
        Assert.Equal(243, Catalog.Monsters.Values.Count(m => !m.Summoned && ChallengeRatings.Value(m.ChallengeRating) <= 5));
        Assert.Equal(243 + 17 + 24, Catalog.Monsters.Values.Count(m => !m.Summoned && ChallengeRatings.Value(m.ChallengeRating) <= 10)); // CR 0–5, CR 6–7, CR 8–10
        Assert.All(Catalog.Monsters.Values.Where(m => !m.Summoned), m => Assert.True(ChallengeRatings.Value(m.ChallengeRating) <= 30));
        Assert.Equal(243 + 17 + 24 + 7 + 2 + 6 + 3 + 4 + 5 + 4 + 1 + 3 + 4 + 2 + 3 + 2 + 1, Catalog.Monsters.Values.Count(m => !m.Summoned)); // CR 0–5, CR 6–7, CR 8–10, then CR 11, 12, 13, 14, 15, 16, 17, 19, 20, 21, 22, 23, 24, 30 (no CR 25–29)
        Assert.Equal(4, Catalog.Monsters.Values.Count(m => m.Summoned && m.Id.StartsWith("otherworldly-steed", StringComparison.Ordinal))); // Find Steed, spell levels 2 to 5
        // Steeds (levels 2 to 5), Giant Insects (4 to 9), Draconic Spirits (5 to 9), Animated Objects (5 to 9).
        Assert.Equal(4 + 6 + 5 + 5, Catalog.Monsters.Values.Count(m => m.Summoned));
        var goblin = Catalog.Monsters["goblin-warrior"];
        Assert.Equal(("Combattant gobelin", "Goblin Warrior"), (goblin.Name.French, goblin.Name.English));
        Assert.Equal((15, 10, 50, "1/4"), (goblin.ArmorClass, goblin.HitPoints, goblin.Experience, goblin.ChallengeRating));
        Assert.True(goblin.Has<NimbleEscapeTrait>());
        Assert.Equal(0, Catalog.Monsters["zombie"].SavingThrow(Ability.Wisdom));
        Assert.Equal(5, Catalog.Monsters["giant-rat"].SavingThrow(Ability.Dexterity));
        Assert.Equal(2, Catalog.Monsters["goblin-boss"].Traits.OfType<MultiattackTrait>().Single().Count);
    }

    [Theory]
    [InlineData(1, 1, EncounterDifficultyLevel.Low)]
    [InlineData(1, 2, EncounterDifficultyLevel.High)]
    [InlineData(1, 3, EncounterDifficultyLevel.BeyondHigh)]
    [InlineData(3, 4, EncounterDifficultyLevel.Moderate)]
    public void EncounterDifficulty_UsesTheXpBudgetOfALoneCharacter(int level, int goblins, EncounterDifficultyLevel expected)
    {
        var difficulty = EncounterDifficulty.Evaluate([level], Enumerable.Repeat(Catalog.Monsters["goblin-warrior"], goblins));
        Assert.Equal(expected, difficulty.Level);
    }

    [Fact]
    public void Encounters_ParseGroupsInEitherLanguage()
    {
        var groups = Encounters.Parse(Catalog, "2 goblin-warrior, Loup:loin, 3x squelettes");
        Assert.Equal(
            [new EnemyGroup("goblin-warrior", 2, CombatRange.Near), new EnemyGroup("wolf", 1, CombatRange.Far), new EnemyGroup("skeleton", 3, CombatRange.Near)],
            groups);
        Assert.Equal("goblin-warrior", Encounters.FindMonster(Catalog, "Combattant gobelin")!.Id);
        var error = Assert.Throws<LocalizedException>(() => Encounters.Parse(Catalog, "dragon"));
        Assert.Contains("Combattant gobelin", error.Text.French);
    }

    [Fact]
    public void AttackOptions_ComeFromTheCharactersWeapons()
    {
        var fight = Start(Pip(), "zombie", CombatRange.Near, 20, 5);
        var options = fight.AttacksOf(fight.Player).ToDictionary(o => o.Id);

        // In hand: the shortsword and a dagger (two-weapon fighting); the shortbow is put away.
        Assert.Equal(["dagger", "dagger-thrown", "shortsword", "unarmed-strike"], options.Keys);
        Assert.Empty(fight.DrawableAttacksOf(fight.Player)); // no free hand
        var archer = Start(Equipment.Equip(Pip(), Catalog, "shortbow").Sheet, "zombie", CombatRange.Near, 20, 5);
        Assert.Equal(["shortbow", "unarmed-strike"], archer.AttacksOf(archer.Player).Select(o => o.Id));
        options["shortbow"] = archer.AttacksOf(archer.Player)[0];
        var dagger = options["dagger"];
        Assert.Equal((5, 3, WeaponMastery.Nick, true, true), (dagger.BuildTest().TotalModifier, dagger.DamageBonus, dagger.Mastery, dagger.Light, dagger.FinesseOrRanged));
        Assert.Equal("Dague (+5, 1d4+3 perforants, corps à corps, Coup double)", dagger.Describe().French);
        Assert.Equal((80, 320, WeaponMastery.Vex), (options["shortbow"].RangeNormal, options["shortbow"].RangeLong, options["shortbow"].Mastery));
        Assert.Null(options["shortsword"].Mastery);
        // Unarmed Strike: Strength + Proficiency to hit, 1 + Strength damage.
        Assert.Equal((1, 0), (options["unarmed-strike"].BuildTest().TotalModifier, options["unarmed-strike"].DamageBonus));
    }

    [Fact]
    public void Archery_AddsTwoToRangedAttacksOnly()
    {
        var fight = Start(Thorin("fighting-style-archery"), "zombie", CombatRange.Near, 20, 5);
        var options = fight.AttacksOf(fight.Player).ToDictionary(o => o.Id);
        Assert.Equal(5, options["greatsword"].BuildTest().TotalModifier);       // STR +3, proficiency +2
        Assert.True(options["greatsword"].TwoHandedMelee);
        fight.Stow("greatsword");
        options = fight.DrawableAttacksOf(fight.Player).ToDictionary(o => o.Id);
        Assert.Equal(5, options["javelin-thrown"].BuildTest().TotalModifier);   // thrown melee weapon: not a Ranged weapon
    }

    [Fact]
    public void Initiative_OrdersTheTurns_AndMonstersActingFirstPlayBeforeThePlayer()
    {
        // Pip 2 + 3 = 5, zombie 20 − 2 = 18: the zombie (near, speed 20 ft) dashes into melee.
        var fight = Start(Pip(), "zombie", CombatRange.Near, 2, 20);
        Assert.Equal(["zombie", "pc"], fight.Order.Select(c => c.Id));
        Assert.Same(fight.Player, fight.Current);
        Assert.Equal(5, fight.Distance(fight.Player, fight.Enemies[0]));
        Assert.Contains("Zombi entreprend l’action Pointe.", Text(fight));
    }

    /// <summary>A hit can add damage of another type (the ghast's Bite: Piercing plus Necrotic), resisted on its own.</summary>
    [Fact]
    public void MonsterAttack_AddsItsExtraDamageOfAnotherType()
    {
        // Pip rolls Initiative with Advantage [1, 1]; the ghast (20 + 3) acts first and bites (better expected damage than its Claw): 1d8 [1] + 3 Piercing + 2d8 [1, 1] Necrotic.
        // Pip then starts their turn in its Stench: Constitution save [20], immune for 24 hours.
        var fight = Start(Pip(), "ghast", CombatRange.Melee, 1, 1, 20, /* bite */ 15, 1, 1, 1, /* Stench */ 20);
        Assert.True(10 - 6 == fight.Player.HitPoints, Text(fight));
        Assert.Contains("Blême → Pip, Morsure", Text(fight));
        Assert.Matches(@"= 4 perforants? [+] .* = 2 nécrotiques?", Text(fight));
        Assert.Contains("Pip est immunisé contre Puanteur de Blême pour 24 heures.", Text(fight));
        Assert.Equal(450, Catalog.Monsters["ghast"].Experience);
    }

    /// <summary>A flying monster moves at its fly speed (the ghost walks 5 ft but flies 40 ft).</summary>
    [Fact]
    public void FlyingMonster_UsesItsFlySpeed()
    {
        var fight = Start(Pip(), "ghost", CombatRange.Far, 20, 1);
        Assert.Equal(40, fight.Speed(fight.Enemies[0]));
    }

    [Fact]
    public void Attack_HitsAgainstArmorClass_AndRollsDamage()
    {
        var fight = Start(Pip(), "zombie", CombatRange.Melee, 20, 1, /* attack */ 10, /* 1d4 */ 3, /* zombie slam */ 15, /* 1d8 */ 4);
        fight.Attack("dagger", "zombie");
        Assert.Equal(15 - 6, fight.Enemies[0].HitPoints);
        Assert.Contains("Pip → Zombi, Dague : [10] +3 Dex +2 Maîtrise = 15 contre CA 8 → touché", Text(fight));

        fight.EndTurn();
        Assert.Equal(10 - 5, fight.Player.HitPoints);
        Assert.Same(fight.Player, fight.Current);
        Assert.Equal(2, fight.Round);
    }

    [Fact]
    public void CriticalHit_DoublesTheDamageDice()
    {
        var fight = Start(Pip(), "zombie", CombatRange.Melee, 20, 1, 20, 4, 4);
        fight.Attack("dagger", "zombie");
        Assert.Equal(15 - 11, fight.Enemies[0].HitPoints);
        Assert.Contains("Coup critique !", Text(fight));
        Assert.Contains("2d4 [4, 4] +3 = 11", Text(fight));
    }

    [Fact]
    public void Nick_MakesTheLightExtraAttackWithoutTheBonusAction_AndWithoutTheAbilityModifier()
    {
        // A dagger in each hand.
        var pip = Equipment.Unequip(Pip(), Catalog, "shortsword").Sheet;
        pip = Equipment.Equip(pip, Catalog, "dagger").Sheet;
        Assert.Equal(["dagger", "dagger"], Equipment.WeaponsInHand(pip, Catalog).Select(w => w.Id));
        var fight = Start(pip, "zombie", CombatRange.Melee, 20, 1, 10, 2, 10, 2);
        fight.Attack("dagger", "zombie");
        fight.LightExtraAttack("dagger", "zombie");

        Assert.Equal(15 - 5 - 2, fight.Enemies[0].HitPoints);
        Assert.False(fight.Player.BonusActionUsed);
        Assert.Throws<LocalizedException>(() => fight.LightExtraAttack("dagger", "zombie"));
    }

    [Fact]
    public void Vulnerability_DoublesTheDamage()
    {
        // Flail 1d8 + 3 Bludgeoning against a skeleton (vulnerable): (5 + 3) × 2 = 16.
        var fight = Start(Thorin(), "skeleton", CombatRange.Melee, 20, 1, 15, 5, /* Savage Attacker */ 1);
        fight.Stow("greatsword");                     // the free interaction
        fight.Attack("flail", "skeleton", draw: "flail"); // drawn with the attack

        Assert.True(fight.Enemies[0].Dead);
        Assert.Equal(CombatOutcome.Victory, fight.Outcome);
        Assert.Equal(50, fight.ExperienceEarned);
        Assert.Contains("vulnérabilité (contondants) → 16", Text(fight));
    }

    [Fact]
    public void SavageAttacker_RollsTheWeaponDiceTwiceOncePerTurn_AndKeepsTheHigher()
    {
        // Thorin (Soldier) hits a zombie (15 HP) with the greatsword: 2d6 [1, 2] or [5, 6] → 11 + 3 = 14.
        var fight = Start(Thorin(), "zombie", CombatRange.Melee, 20, 1, 15, 1, 2, 5, 6);
        fight.Attack("greatsword", "zombie");

        Assert.Equal(1, fight.Enemies[0].HitPoints);
        Assert.Contains("2d6 [5, 6] (Sauvagerie martiale : 2d6 [1, 2] / 2d6 [5, 6]) +3 = 14", Text(fight));
    }

    [Fact]
    public void Alert_AddsTheProficiencyBonusToInitiative()
    {
        // Pip (Criminal, Alert): DEX +3 and Proficiency Bonus +2 on Initiative.
        var stats = CharacterEvaluator.Evaluate(Pip(), Catalog).Stats!;
        Assert.Equal(5, stats.InitiativeModifier);

        var fight = Start(Pip(), "zombie", CombatRange.Far, 10, 10);
        Assert.Contains("Pip 15", Text(fight));
        Assert.Equal(5, fight.Player.InitiativeModifier);
    }

    [Fact]
    public void UndeadFortitude_KeepsTheZombieAtOneHitPointOnASuccessfulSave()
    {
        // Greatsword 2d6 [6, 6] + 3 = 15: the zombie drops to 0, then saves (17 + 3 vs DC 20).
        var fight = Start(Thorin(), "zombie", CombatRange.Melee, 20, 1, 15, 6, 6, /* Savage Attacker */ 1, 1, 17);
        fight.Attack("greatsword", "zombie");

        Assert.Equal(1, fight.Enemies[0].HitPoints);
        Assert.False(fight.Enemies[0].Dead);
        Assert.Contains("Robustesse de la non-vie", Text(fight));
    }

    [Fact]
    public void Graze_DealsTheAbilityModifierOnAMiss()
    {
        var fight = Start(Thorin(), "goblin-warrior", CombatRange.Melee, 20, 1, 2);
        fight.Attack("greatsword", "goblin-warrior");
        Assert.Equal(10 - 3, fight.Enemies[0].HitPoints);
        Assert.Contains("Écorchure : 3", Text(fight));
    }

    [Fact]
    public void Sap_GivesDisadvantageOnTheTargetsNextAttack()
    {
        var fight = Start(Thorin(), "goblin-warrior", CombatRange.Melee, 20, 1, /* flail */ 15, 1, /* Savage Attacker */ 1, /* goblin: disadvantage */ 18, 3);
        fight.Stow("greatsword");
        Assert.True(FightCommands.Execute(fight, "attaque 1 dégainer fléau"));
        fight.EndTurn();
        Assert.Contains("Combattant gobelin → Thorin, Cimeterre [Désavantage : Sape] : [(18), 3]", Text(fight));
    }

    [Fact]
    public void PackTactics_GivesAdvantage_AndTheWolfBiteKnocksProne()
    {
        var fight = Fight.Start(Catalog, Pip(), [new EnemyGroup("wolf", 2, CombatRange.Melee)],
            new ScriptedRandomSource(2, 20, 19, /* wolf 1 */ 10, 15, 3, /* wolf 2 */ 1, 1));

        var text = Text(fight);
        Assert.Contains("Loup 1 → Pip, Morsure [Avantage : Tactique de meute] : [10, (15)]", text.Replace("[(10), 15]", "[10, (15)]"));
        Assert.Contains("Pip subit l’état À terre", text);
        Assert.Equal(10 - 5, fight.Player.HitPoints);
        // Pip stood up at the start of the turn, for half the speed.
        Assert.False(fight.Player.Conditions.Has(Condition.Prone));
        Assert.Equal(15, fight.Player.MovementLeft);
    }

    [Fact]
    public void LeavingMelee_ProvokesAnOpportunityAttack_UnlessDisengaged()
    {
        var fight = Start(Pip(), "goblin-warrior", CombatRange.Melee, 20, 1, 15, 4);
        fight.Retreat();
        Assert.True(10 - 6 == fight.Player.HitPoints, Text(fight));
        Assert.Equal(30, fight.Distance(fight.Player, fight.Enemies[0]));
        Assert.Contains("(attaque d’Opportunité)", Text(fight));

        var careful = Start(Pip(), "goblin-warrior", CombatRange.Melee, 20, 1);
        careful.Disengage();
        careful.Retreat();
        Assert.Equal(10, careful.Player.HitPoints);
        Assert.Equal(30, careful.Distance(careful.Player, careful.Enemies[0]));
    }

    [Fact]
    public void Movement_IsLimitedBySpeed_AndDashDoublesIt()
    {
        var fight = Start(Pip(), "zombie", CombatRange.Far, 20, 1);
        fight.Approach("zombie");                     // far → near: 30 ft
        Assert.Throws<LocalizedException>(() => fight.Approach("zombie"));
        fight.Dash();
        fight.Approach("zombie");                     // near → melee: 25 ft
        Assert.Equal(5, fight.Distance(fight.Player, fight.Enemies[0]));
        Assert.Equal(5, fight.Player.MovementLeft);
    }

    [Fact]
    public void RetreatingWhenEveryEnemyIsFar_Escapes()
    {
        var fight = Start(Pip(), "zombie", CombatRange.Far, 20, 1);
        fight.Retreat();
        Assert.Equal(CombatOutcome.Escaped, fight.Outcome);
        Assert.Equal(0, fight.ExperienceEarned);
    }

    [Fact]
    public void Fleeing_DashesAndRunsUntilEscaping()
    {
        var fight = Start(Pip(), "zombie", CombatRange.Near, 20, 1);
        Assert.Null(fight.CanFlee());
        fight.Flee();                                 // 60 ft: near → far (30 ft), then away (30 ft)
        Assert.Equal(CombatOutcome.Escaped, fight.Outcome);
    }

    [Fact]
    public void Fleeing_FromMelee_ProvokesOpportunityAttacks_AndEndsTheTurnWhenMovementRunsOut()
    {
        var fight = Start(Pip(), "zombie", CombatRange.Melee, 20, 1, /* opportunity attack */ 1, 1, 1, 1);
        fight.Flee();                                 // 25 + 30 ft of 60: the last 30 ft are missing
        Assert.Null(fight.Outcome);
        Assert.Contains("(attaque d’Opportunité)", Text(fight));
        Assert.Contains("Pip n’a pas pu s’échapper ce tour-ci.", Text(fight));
        // The turn ended: the zombie dashed back to near, and it is the character's turn again.
        Assert.Equal(2, fight.Round);
        Assert.Equal(30, fight.Distance(fight.Player, fight.Enemies[0]));
        Assert.Same(fight.Player, fight.Current);
    }

    [Fact]
    public void Fleeing_IsImpossible_OnceTheActionIsUsed_ButRetreatingStillIs()
    {
        var fight = Start(Pip(), "zombie", CombatRange.Near, 20, 1);
        fight.Dodge();
        Assert.NotNull(fight.CanFlee());
        Assert.Throws<LocalizedException>(fight.Flee);
        fight.Retreat();
        Assert.Equal(60, fight.Distance(fight.Player, fight.Enemies[0]));
    }

    [Fact]
    public void DroppingToZero_StartsDeathSaves_AndANatural20Revives()
    {
        var hurt = Pip() with { CurrentHitPoints = 1 };
        var fight = Start(hurt, "goblin-warrior", CombatRange.Near, 2, 20, /* shortbow */ 15, 3, /* death save */ 20);

        Assert.Equal(1, fight.Player.HitPoints);
        Assert.False(fight.Player.Conditions.Has(Condition.Unconscious));
        Assert.Same(fight.Player, fight.Current);
        Assert.Contains("tombe Inconscient", Text(fight));
        Assert.Contains("20 naturel", Text(fight));
    }

    private static List<string> Highlights(Fight fight) => fight.Log.Where(e => e.Highlight is not null).Select(e => e.Highlight!.French).ToList();

    [Fact]
    public void DecisiveMoments_AreHighlightedForTheGm()
    {
        var critical = Start(Pip(), "zombie", CombatRange.Melee, 20, 1, 20, 4, 4);
        critical.Attack("dagger", "zombie");
        Assert.Equal(["Coup critique de Pip sur Zombi (Dague, 11 dégâts, 4/15 PV restants)."], Highlights(critical));
        Assert.Equal("Critical Hit by Pip on Zombie (Dagger, 11 damage, 4/15 HP left).", critical.Log.Single(e => e.Highlight is not null).Highlight!.English);

        var kill = Start(FightTests.Thorin(), "goblin-warrior", CombatRange.Melee, 20, 1, 15, 6, 6, /* Savage Attacker */ 1, 1);
        kill.Attack("greatsword", "goblin-warrior");
        Assert.Equal(["Thorin abat Combattant gobelin (Épée à deux mains, 15 dégâts)."], Highlights(kill));

        var down = Start(Pip() with { CurrentHitPoints = 1 }, "goblin-warrior", CombatRange.Near, 2, 20, /* shortbow */ 15, 3, /* death save */ 20);
        Assert.Equal(
            [
                "Combattant gobelin terrasse Pip (Arc court, 5 dégâts) : Pip tombe Inconscient à 0 point de vie.",
                "Pip, à terre, reprend connaissance avec 1 point de vie (20 naturel au jet de sauvegarde contre la mort).",
            ],
            Highlights(down));

        var dead = Start(Pip() with { CurrentHitPoints = 1 }, "goblin-warrior", CombatRange.Near, 2, 20, 15, 3, 5, 5, 5);
        Assert.Equal("Pip succombe à ses blessures.", Highlights(dead)[^1]);

        // Ordinary hits are not decisive.
        var hit = Start(Pip(), "zombie", CombatRange.Melee, 20, 1, 10, 2);
        hit.Attack("dagger", "zombie");
        Assert.Empty(Highlights(hit));
    }

    [Fact]
    public void ThreeDeathSaveFailures_Kill()
    {
        var hurt = Pip() with { CurrentHitPoints = 1 };
        var fight = Start(hurt, "goblin-warrior", CombatRange.Near, 2, 20, 15, 3, 5, 5, 5);

        Assert.True(fight.Player.Dead);
        Assert.Equal(CombatOutcome.Defeat, fight.Outcome);
        Assert.Equal(0, fight.ResultingSheet.CurrentHitPoints);
    }

    [Fact]
    public void SecondWind_HealsAndUsesABonusAction()
    {
        var fight = Start(Thorin() with { CurrentHitPoints = 3 }, "zombie", CombatRange.Far, 20, 1, 7);
        Assert.Equal(2, fight.RemainingSecondWinds);
        fight.SecondWind();

        Assert.Equal(3 + 7 + 1, fight.Player.HitPoints);
        Assert.Equal(1, fight.RemainingSecondWinds);
        Assert.Throws<LocalizedException>(fight.SecondWind);
        Assert.Equal(1, fight.ResultingSheet.ExpendedUses[CharacterStats.SecondWindId]);
    }

    [Fact]
    public void AutoResolve_IsDeterministic()
    {
        string Run() => Text(Resolve(new SeededRandomSource(42)));
        Assert.Equal(Run(), Run());
    }

    private static Fight Resolve(IRandomSource random)
    {
        var fight = Fight.Start(Catalog, Thorin(), [new EnemyGroup("goblin-warrior", 2), new EnemyGroup("wolf", 1, CombatRange.Far)], random);
        CombatTactics.AutoResolve(fight);
        Assert.True(fight.IsOver);
        return fight;
    }

    [Fact]
    public void SavedFight_ResumesExactly()
    {
        var random = new SeededRandomSource(7);
        var fight = Fight.Start(Catalog, Pip(), [new EnemyGroup("goblin-warrior", 2)], random);
        CombatTactics.PlayPlayerTurn(fight);
        Assert.False(fight.IsOver);

        var json = JsonSerializer.Serialize(fight.Save(), CharacterSheetJson.Options);
        var state = random.GetState();
        var restored = Fight.Restore(Catalog, JsonSerializer.Deserialize<FightState>(json, CharacterSheetJson.Options)!, SeededRandomSource.FromState(state));

        CombatTactics.AutoResolve(fight);
        CombatTactics.AutoResolve(restored);
        Assert.Equal(Text(fight), Text(restored));
        Assert.Equal(fight.Outcome, restored.Outcome);
    }
}
