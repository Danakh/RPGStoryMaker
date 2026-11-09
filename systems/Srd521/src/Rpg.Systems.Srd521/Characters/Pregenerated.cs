using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// The characters shipped with the system, ready to play (level 1): a Fighter, a Wizard, a Rogue and a Cleric. Listed after
/// the player's own characters (<see cref="CharacterRepository.All"/>), they cannot be changed nor deleted; a game plays a
/// copy, like any character. Their ids start with <see cref="IdPrefix"/>.
/// </summary>
public static class Pregenerated
{
    public const string IdPrefix = "pregen-";

    public const string FighterId = IdPrefix + "thorin";
    public const string WizardId = IdPrefix + "elora";
    public const string RogueId = IdPrefix + "pip";
    public const string ClericId = IdPrefix + "mira";

    private static readonly Lazy<IReadOnlyList<CharacterSheet>> Sheets = new(() =>
    {
        var catalog = ContentLoader.LoadSrd();
        CharacterSheet Ready(CharacterSheet sheet) =>
            CharacterCreation.WithFullHitPoints(CharacterCreation.ApplyStartingEquipment(sheet, catalog, "A", "A"), catalog);
        return
        [
            // Dwarf Fighter (Soldier): STR 17, AC 17 (chain mail, Defense), greatsword, flail, javelins.
            Ready(new CharacterSheet
            {
                Id = FighterId,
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
                    ["class.fighter.fightingStyle"] = ["fighting-style-defense"],
                    ["class.fighter.weaponMastery"] = ["greatsword", "flail", "javelin"],
                },
            }),
            // High Elf Wizard (Sage): INT 17, Magic Missile, Sleep, Burning Hands, Shield.
            Ready(new CharacterSheet
            {
                Id = WizardId,
                Name = "Elora",
                SpeciesId = "elf",
                BackgroundId = "sage",
                ClassId = "wizard",
                BaseAbilityScores = new AbilityScores(Strength: 8, Dexterity: 14, Constitution: 13, Intelligence: 15, Wisdom: 12, Charisma: 10),
                AbilityIncreases = new Dictionary<Ability, int> { [Ability.Intelligence] = 2, [Ability.Constitution] = 1 },
                Choices = new Dictionary<string, IReadOnlyList<string>>
                {
                    ["creation.languages"] = ["elvish", "draconic"],
                    ["species.elf.lineage"] = ["high-elf"],
                    ["species.elf.spellcastingAbility"] = ["Intelligence"],
                    ["species.elf.keenSenses"] = ["Perception"],
                    ["class.wizard.skills"] = ["Investigation", "Medicine"],
                    ["feat.magicInitiateWizard.ability"] = ["Intelligence"],
                    ["feat.magicInitiateWizard.cantrips"] = ["light", "mage-hand"],
                    ["feat.magicInitiateWizard.spell"] = ["shield"],
                    ["class.wizard.cantrips"] = ["fire-bolt", "ray-of-frost", "shocking-grasp"],
                    ["class.wizard.spellbook"] = ["magic-missile", "sleep", "mage-armor", "detect-magic", "thunderwave", "burning-hands"],
                    ["class.wizard.prepared"] = ["magic-missile", "sleep", "mage-armor", "burning-hands"],
                },
            }),
            // Halfling Rogue (Criminal): DEX 17, daggers, shortsword, shortbow; Stealth and Perception expertise.
            Ready(new CharacterSheet
            {
                Id = RogueId,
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
            }),
            // Human Cleric (Acolyte): WIS 17, Cure Wounds, Healing Word, Guiding Bolt, Bless, Spare the Dying.
            Ready(new CharacterSheet
            {
                Id = ClericId,
                Name = "Mira",
                SpeciesId = "human",
                BackgroundId = "acolyte",
                ClassId = "cleric",
                Size = Size.Medium,
                BaseAbilityScores = new AbilityScores(Strength: 10, Dexterity: 12, Constitution: 14, Intelligence: 8, Wisdom: 15, Charisma: 13),
                AbilityIncreases = new Dictionary<Ability, int> { [Ability.Wisdom] = 2, [Ability.Charisma] = 1 },
                Choices = new Dictionary<string, IReadOnlyList<string>>
                {
                    ["creation.languages"] = ["dwarvish", "elvish"],
                    ["species.human.skillful"] = ["Perception"],
                    ["species.human.versatile"] = ["skilled"],
                    ["feat.skilled.skills"] = ["Athletics", "Stealth", "Arcana"],
                    ["class.cleric.skills"] = ["History", "Persuasion"],
                    ["class.cleric.divineOrder"] = ["protector"],
                    ["feat.magicInitiateCleric.ability"] = ["Wisdom"],
                    ["feat.magicInitiateCleric.cantrips"] = ["guidance", "spare-the-dying"],
                    ["feat.magicInitiateCleric.spell"] = ["bless"],
                    ["class.cleric.cantrips"] = ["sacred-flame", "light", "thaumaturgy"],
                    ["class.cleric.prepared"] = ["cure-wounds", "guiding-bolt", "healing-word", "shield-of-faith"],
                },
            }),
        ];
    });

    /// <summary>The pregenerated characters: Fighter, Wizard, Rogue, Cleric.</summary>
    public static IReadOnlyList<CharacterSheet> All => Sheets.Value;

    public static bool IsPregenerated(string id) => id.StartsWith(IdPrefix, StringComparison.Ordinal);

    /// <summary>Classes that rely on their spells (full casters); the others fight first.</summary>
    private static readonly HashSet<string> Spellcasters = ["bard", "cleric", "druid", "sorcerer", "warlock", "wizard"];

    /// <summary>
    /// The companion given to <paramref name="hero"/> for tests and automatic games: the Cleric for a character who fights
    /// first (Fighter, Rogue, Barbarian…), the Fighter for a spellcaster.
    /// </summary>
    public static CharacterSheet CompanionFor(CharacterSheet hero) =>
        All.First(p => p.Id == (Spellcasters.Contains(hero.ClassId) ? FighterId : ClericId));

    internal static LocalizedException ReadOnly(CharacterSheet sheet) => new(
        $"{sheet.Name} est un personnage prétiré : il ne se modifie ni ne se supprime (une partie en joue une copie).",
        $"{sheet.Name} is a pregenerated character: it cannot be changed nor deleted (a game plays a copy).");
}
