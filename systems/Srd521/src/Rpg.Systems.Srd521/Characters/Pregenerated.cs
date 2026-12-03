using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// The characters shipped with the system, ready to play (level 1), one per class: first the Fighter, the Wizard, the Rogue
/// and the Cleric, then the eight other classes. Listed after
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
    public const string BarbarianId = IdPrefix + "korga";
    public const string BardId = IdPrefix + "lirien";
    public const string DruidId = IdPrefix + "brin";
    public const string MonkId = IdPrefix + "shen";
    public const string PaladinId = IdPrefix + "sigrun";
    public const string RangerId = IdPrefix + "lyra";
    public const string SorcererId = IdPrefix + "vesper";
    public const string WarlockId = IdPrefix + "morwen";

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
                Pronouns = Pronouns.He,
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
                Pronouns = Pronouns.She,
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
                Pronouns = Pronouns.He,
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
                Pronouns = Pronouns.She,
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
            // Dwarf Barbarian (Soldier): STR 17, no armor, greataxe, handaxes.
            Ready(new CharacterSheet
            {
                Id = BarbarianId, Name = "Korga", Pronouns = Pronouns.He, SpeciesId = "dwarf", BackgroundId = "soldier", ClassId = "barbarian",
                BaseAbilityScores = new AbilityScores(Strength: 15, Dexterity: 13, Constitution: 14, Intelligence: 8, Wisdom: 12, Charisma: 10),
                AbilityIncreases = new Dictionary<Ability, int> { [Ability.Strength] = 2, [Ability.Constitution] = 1 },
                Choices = new Dictionary<string, IReadOnlyList<string>>
                {
                    ["creation.languages"] = ["dwarvish", "giant"],
                    ["background.soldier.gamingSet"] = ["dice-set"],
                    ["class.barbarian.skills"] = ["Perception", "Survival"],
                    ["class.barbarian.weaponMastery"] = ["greataxe", "handaxe"],
                },
            }),
            // Halfling Bard (Criminal): CHA 15, Vicious Mockery, Healing Word, Sleep.
            Ready(new CharacterSheet
            {
                Id = BardId, Name = "Lirien", Pronouns = Pronouns.She, SpeciesId = "halfling", BackgroundId = "criminal", ClassId = "bard",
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
            }),
            // Halfling Druid (Criminal), Warden: WIS 15, Cure Wounds, Entangle, Thunderwave.
            Ready(new CharacterSheet
            {
                Id = DruidId, Name = "Brin", Pronouns = Pronouns.He, SpeciesId = "halfling", BackgroundId = "criminal", ClassId = "druid",
                BaseAbilityScores = new AbilityScores(Strength: 8, Dexterity: 14, Constitution: 13, Intelligence: 10, Wisdom: 15, Charisma: 12),
                AbilityIncreases = new Dictionary<Ability, int> { [Ability.Dexterity] = 1, [Ability.Constitution] = 1, [Ability.Intelligence] = 1 },
                Choices = new Dictionary<string, IReadOnlyList<string>>
                {
                    ["creation.languages"] = ["halfling", "elvish"],
                    ["class.druid.skills"] = ["Nature", "Perception"],
                    ["class.druid.cantrips"] = ["starry-wisp", "guidance"],
                    ["class.druid.prepared"] = ["cure-wounds", "faerie-fire", "entangle", "thunderwave"],
                    ["class.druid.primalOrder"] = ["warden"],
                },
            }),
            // Halfling Monk (Criminal): DEX 17, WIS 14, Unarmored Defense.
            Ready(new CharacterSheet
            {
                Id = MonkId, Name = "Shen", Pronouns = Pronouns.He, SpeciesId = "halfling", BackgroundId = "criminal", ClassId = "monk",
                BaseAbilityScores = new AbilityScores(Strength: 10, Dexterity: 15, Constitution: 13, Intelligence: 8, Wisdom: 14, Charisma: 12),
                AbilityIncreases = new Dictionary<Ability, int> { [Ability.Dexterity] = 2, [Ability.Constitution] = 1 },
                Choices = new Dictionary<string, IReadOnlyList<string>>
                {
                    ["creation.languages"] = ["halfling", "elvish"],
                    ["class.monk.skills"] = ["Acrobatics", "Insight"],
                    ["class.monk.tool"] = ["flute"],
                },
            }),
            // Dwarf Paladin (Soldier): STR 17, CHA 14, chain mail, longsword and shield.
            Ready(new CharacterSheet
            {
                Id = PaladinId, Name = "Sigrun", Pronouns = Pronouns.She, SpeciesId = "dwarf", BackgroundId = "soldier", ClassId = "paladin",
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
            }),
            // Halfling Ranger (Criminal): DEX 17, longbow, scimitar.
            Ready(new CharacterSheet
            {
                Id = RangerId, Name = "Lyra", Pronouns = Pronouns.She, SpeciesId = "halfling", BackgroundId = "criminal", ClassId = "ranger",
                BaseAbilityScores = new AbilityScores(Strength: 10, Dexterity: 15, Constitution: 13, Intelligence: 8, Wisdom: 14, Charisma: 12),
                AbilityIncreases = new Dictionary<Ability, int> { [Ability.Dexterity] = 2, [Ability.Constitution] = 1 },
                Choices = new Dictionary<string, IReadOnlyList<string>>
                {
                    ["creation.languages"] = ["halfling", "elvish"],
                    ["class.ranger.skills"] = ["Nature", "Survival", "Perception"],
                    ["class.ranger.weaponMastery"] = ["longbow", "scimitar"],
                    ["class.ranger.prepared"] = ["ensnaring-strike", "cure-wounds"],
                },
            }),
            // Halfling Sorcerer (Criminal): CHA 15, Fire Bolt, Magic Missile, Shield.
            Ready(new CharacterSheet
            {
                Id = SorcererId, Name = "Vesper", Pronouns = Pronouns.He, SpeciesId = "halfling", BackgroundId = "criminal", ClassId = "sorcerer",
                BaseAbilityScores = new AbilityScores(Strength: 8, Dexterity: 14, Constitution: 13, Intelligence: 10, Wisdom: 12, Charisma: 15),
                AbilityIncreases = new Dictionary<Ability, int> { [Ability.Dexterity] = 1, [Ability.Constitution] = 1, [Ability.Intelligence] = 1 },
                Choices = new Dictionary<string, IReadOnlyList<string>>
                {
                    ["creation.languages"] = ["halfling", "elvish"],
                    ["class.sorcerer.skills"] = ["Arcana", "Persuasion"],
                    ["class.sorcerer.cantrips"] = ["fire-bolt", "sorcerous-burst", "light", "prestidigitation"],
                    ["class.sorcerer.prepared"] = ["magic-missile", "shield"],
                },
            }),
            // Halfling Warlock (Criminal), Pact of the Tome: CHA 15, Eldritch Blast, Hex, Hellish Rebuke.
            Ready(new CharacterSheet
            {
                Id = WarlockId, Name = "Morwen", Pronouns = Pronouns.She, SpeciesId = "halfling", BackgroundId = "criminal", ClassId = "warlock",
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
            }),
        ];
    });

    /// <summary>The pregenerated characters: Fighter, Wizard, Rogue, Cleric.</summary>
    public static IReadOnlyList<CharacterSheet> All => Sheets.Value;

    public static bool IsPregenerated(string id) => id.StartsWith(IdPrefix, StringComparison.Ordinal);

    /// <summary>
    /// The companion suggested to <paramref name="hero"/> (new games, tests and automatic games): the Fighter, or the
    /// Barbarian for a Fighter. Measured with <c>rpg simulate</c> on the campaigns of levels 6 to 20 (2026-12-03): a martial
    /// companion who holds the front wins far more often than the Cleric for every class, the Cleric companion losing most
    /// fights from level 9 on (its tactics heal with its lowest slots).
    /// </summary>
    public static CharacterSheet CompanionFor(CharacterSheet hero) =>
        All.First(p => p.Id == (hero.ClassId == "fighter" ? BarbarianId : FighterId));

    /// <summary>The pregenerated character of a class (by class id), or null.</summary>
    public static CharacterSheet? OfClass(string classId) => All.FirstOrDefault(p => p.ClassId == classId);

    internal static LocalizedException ReadOnly(CharacterSheet sheet) => new(
        $"{sheet.Name} est un personnage prétiré : il ne se modifie ni ne se supprime (une partie en joue une copie).",
        $"{sheet.Name} is a pregenerated character: it cannot be changed nor deleted (a game plays a copy).");
}
