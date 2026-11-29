using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Text;

/// <summary>
/// Official rule terms of SRD 5.2.1 in English and in its French translation ("Document de Référence du Système 5.2.1"),
/// unit formatting per language (feet/pounds in English, meters/kilograms in French, as in each SRD),
/// and lenient parsing of terms typed in either language.
/// </summary>
public static class RulesText
{
    private static LocalizedText L(string french, string english) => new(french, english);

    public static readonly LocalizedText ProficiencyBonus = L("Maîtrise", "Proficiency");
    public static readonly LocalizedText Expertise = L("Expertise", "Expertise");
    public static readonly LocalizedText Exhaustion = L("Épuisement", "Exhaustion");
    public static readonly LocalizedText Unarmored = L("Sans armure", "Unarmored");

    public static LocalizedText Name(Ability ability) => ability switch
    {
        Ability.Strength => L("Force", "Strength"),
        Ability.Dexterity => L("Dextérité", "Dexterity"),
        Ability.Constitution => L("Constitution", "Constitution"),
        Ability.Intelligence => L("Intelligence", "Intelligence"),
        Ability.Wisdom => L("Sagesse", "Wisdom"),
        Ability.Charisma => L("Charisme", "Charisma"),
        _ => throw new ArgumentOutOfRangeException(nameof(ability)),
    };

    /// <summary>As written in stat blocks: For/Str, Dex, Con, Int, Sag/Wis, Cha.</summary>
    public static LocalizedText Abbreviation(Ability ability) => ability switch
    {
        Ability.Strength => L("For", "Str"),
        Ability.Dexterity => L("Dex", "Dex"),
        Ability.Constitution => L("Con", "Con"),
        Ability.Intelligence => L("Int", "Int"),
        Ability.Wisdom => L("Sag", "Wis"),
        Ability.Charisma => L("Cha", "Cha"),
        _ => throw new ArgumentOutOfRangeException(nameof(ability)),
    };

    public static LocalizedText Name(Skill skill) => skill switch
    {
        Skill.Acrobatics => L("Acrobaties", "Acrobatics"),
        Skill.AnimalHandling => L("Dressage", "Animal Handling"),
        Skill.Arcana => L("Arcanes", "Arcana"),
        Skill.Athletics => L("Athlétisme", "Athletics"),
        Skill.Deception => L("Tromperie", "Deception"),
        Skill.History => L("Histoire", "History"),
        Skill.Insight => L("Intuition", "Insight"),
        Skill.Intimidation => L("Intimidation", "Intimidation"),
        Skill.Investigation => L("Investigation", "Investigation"),
        Skill.Medicine => L("Médecine", "Medicine"),
        Skill.Nature => L("Nature", "Nature"),
        Skill.Perception => L("Perception", "Perception"),
        Skill.Performance => L("Représentation", "Performance"),
        Skill.Persuasion => L("Persuasion", "Persuasion"),
        Skill.Religion => L("Religion", "Religion"),
        Skill.SleightOfHand => L("Escamotage", "Sleight of Hand"),
        Skill.Stealth => L("Discrétion", "Stealth"),
        Skill.Survival => L("Survie", "Survival"),
        _ => throw new ArgumentOutOfRangeException(nameof(skill)),
    };

    public static LocalizedText Name(Condition condition) => condition switch
    {
        Condition.Blinded => L("Aveuglé", "Blinded"),
        Condition.Charmed => L("Charmé", "Charmed"),
        Condition.Deafened => L("Assourdi", "Deafened"),
        Condition.Frightened => L("Effrayé", "Frightened"),
        Condition.Grappled => L("Agrippé", "Grappled"),
        Condition.Incapacitated => L("Neutralisé", "Incapacitated"),
        Condition.Invisible => L("Invisible", "Invisible"),
        Condition.Paralyzed => L("Paralysé", "Paralyzed"),
        Condition.Petrified => L("Pétrifié", "Petrified"),
        Condition.Poisoned => L("Empoisonné", "Poisoned"),
        Condition.Prone => L("À terre", "Prone"),
        Condition.Restrained => L("Entravé", "Restrained"),
        Condition.Stunned => L("Étourdi", "Stunned"),
        Condition.Unconscious => L("Inconscient", "Unconscious"),
        _ => throw new ArgumentOutOfRangeException(nameof(condition)),
    };

    /// <summary>As used after a damage amount: "1d8 tranchants" / "1d8 Slashing".</summary>
    public static LocalizedText Name(DamageType type) => type switch
    {
        DamageType.Acid => L("acide", "Acid"),
        DamageType.Bludgeoning => L("contondants", "Bludgeoning"),
        DamageType.Cold => L("froid", "Cold"),
        DamageType.Fire => L("feu", "Fire"),
        DamageType.Force => L("force", "Force"),
        DamageType.Lightning => L("foudre", "Lightning"),
        DamageType.Necrotic => L("nécrotiques", "Necrotic"),
        DamageType.Piercing => L("perforants", "Piercing"),
        DamageType.Poison => L("poison", "Poison"),
        DamageType.Psychic => L("psychiques", "Psychic"),
        DamageType.Radiant => L("radiants", "Radiant"),
        DamageType.Slashing => L("tranchants", "Slashing"),
        DamageType.Thunder => L("tonnerre", "Thunder"),
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    /// <summary>
    /// The damage type as it follows « dégâts » in French: "de feu" for the nouns, "tranchants" for the adjectives (in
    /// English simply the type, as in "Slashing damage").
    /// </summary>
    public static string DamageOf(DamageType type, Language language) =>
        language == Language.English || type is DamageType.Bludgeoning or DamageType.Necrotic or DamageType.Piercing
            or DamageType.Psychic or DamageType.Radiant or DamageType.Slashing
            ? Name(type)[language]
            : "de " + Name(type)[language];

    public static LocalizedText Name(Size size) => size switch
    {
        Size.Tiny => L("Très petite (TP)", "Tiny"),
        Size.Small => L("Petite (P)", "Small"),
        Size.Medium => L("Moyenne (M)", "Medium"),
        Size.Large => L("Grande (G)", "Large"),
        Size.Huge => L("Très grande (TG)", "Huge"),
        Size.Gargantuan => L("Gigantesque (Gig)", "Gargantuan"),
        _ => throw new ArgumentOutOfRangeException(nameof(size)),
    };

    public static LocalizedText Name(ArmorCategory category) => category switch
    {
        ArmorCategory.Light => L("armures légères", "Light armor"),
        ArmorCategory.Medium => L("armures intermédiaires", "Medium armor"),
        ArmorCategory.Heavy => L("armures lourdes", "Heavy armor"),
        ArmorCategory.Shield => L("boucliers", "Shields"),
        _ => throw new ArgumentOutOfRangeException(nameof(category)),
    };

    /// <summary>A magic item's rarity ("Magic Item Rarity" / « Rareté des objets magiques »).</summary>
    public static LocalizedText Name(Rarity rarity) => rarity switch
    {
        Rarity.Common => L("courant", "Common"),
        Rarity.Uncommon => L("peu courant", "Uncommon"),
        Rarity.Rare => L("rare", "Rare"),
        Rarity.VeryRare => L("très rare", "Very Rare"),
        Rarity.Legendary => L("légendaire", "Legendary"),
        Rarity.Artifact => L("artefact", "Artifact"),
        _ => throw new ArgumentOutOfRangeException(nameof(rarity)),
    };

    public static LocalizedText Name(WeaponCategory category) => category switch
    {
        WeaponCategory.Simple => L("armes courantes", "Simple weapons"),
        WeaponCategory.Martial => L("armes de guerre", "Martial weapons"),
        _ => throw new ArgumentOutOfRangeException(nameof(category)),
    };

    public static LocalizedText Name(WeaponProperty property) => property switch
    {
        WeaponProperty.Ammunition => L("Munitions", "Ammunition"),
        WeaponProperty.Finesse => L("Finesse", "Finesse"),
        WeaponProperty.Heavy => L("Lourde", "Heavy"),
        WeaponProperty.Light => L("Légère", "Light"),
        WeaponProperty.Loading => L("Chargement", "Loading"),
        WeaponProperty.Range => L("Portée", "Range"),
        WeaponProperty.Reach => L("Allonge", "Reach"),
        WeaponProperty.Thrown => L("Lancer", "Thrown"),
        WeaponProperty.TwoHanded => L("Deux mains", "Two-Handed"),
        WeaponProperty.Versatile => L("Polyvalente", "Versatile"),
        _ => throw new ArgumentOutOfRangeException(nameof(property)),
    };

    public static LocalizedText Name(WeaponMastery mastery) => mastery switch
    {
        WeaponMastery.Cleave => L("Enchaînement", "Cleave"),
        WeaponMastery.Graze => L("Écorchure", "Graze"),
        WeaponMastery.Nick => L("Coup double", "Nick"),
        WeaponMastery.Push => L("Poussée", "Push"),
        WeaponMastery.Sap => L("Sape", "Sap"),
        WeaponMastery.Slow => L("Ralentissement", "Slow"),
        WeaponMastery.Topple => L("Renversement", "Topple"),
        WeaponMastery.Vex => L("Ouverture", "Vex"),
        _ => throw new ArgumentOutOfRangeException(nameof(mastery)),
    };

    /// <summary>"9 m", "1,50 m", "10,50 m" in French (5 ft = 1,50 m as in the French SRD), "30 ft." in English.</summary>
    public static string Distance(int feet, Language language)
    {
        if (language == Language.English)
            return $"{feet} ft.";
        var meters = feet * 0.3m;
        return $"{meters.ToString(meters == decimal.Truncate(meters) ? "0" : "0.00", language.Culture())} m";
    }

    /// <summary>"2,5 kg", "0,5 kg", "250 g" in French (1 lb = 0,5 kg as in the French SRD), "5 lb." in English.</summary>
    public static string Weight(decimal pounds, Language language)
    {
        if (language == Language.English)
            return $"{pounds.ToString("0.##", language.Culture())} lb.";
        var kilograms = pounds / 2;
        return kilograms is > 0 and < 1 && kilograms != 0.5m
            ? $"{(kilograms * 1000).ToString("0", language.Culture())} g"
            : $"{kilograms.ToString("0.##", language.Culture())} kg";
    }

    /// <summary>French "de Force", "d’Intelligence" (elision before a vowel).</summary>
    public static string OfAbility(Ability ability) =>
        Name(ability).French is var name && "AEIOUÉ".Contains(name[0]) ? $"d’{name}" : $"de {name}";

    /// <summary>
    /// French "de" before a free name: "des gobelins", "du loup", "de l’ogre", "d’Aldric", "de Grisk".
    /// </summary>
    public static string Of(string name)
    {
        name = name.Trim();
        if (name.StartsWith("les ", StringComparison.OrdinalIgnoreCase))
            return $"des {name[4..]}";
        if (name.StartsWith("le ", StringComparison.OrdinalIgnoreCase))
            return $"du {name[3..]}";
        if (name.StartsWith("la ", StringComparison.OrdinalIgnoreCase) || name.StartsWith("l'", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("l’", StringComparison.OrdinalIgnoreCase))
            return $"de {name}";
        return name.Length > 0 && "AEIOUÉÈÊÂÎÔaeiouéèêâîô".Contains(name[0]) ? $"d’{name}" : $"de {name}";
    }

    public static string Signed(int value) => value >= 0 ? $"+{value}" : $"−{-value}";

    public static bool TryParseAbility(string? text, out Ability ability) =>
        TryParse(text, AbilityScores.All, a => [Name(a), Abbreviation(a)], out ability);

    public static bool TryParseSkill(string? text, out Skill skill) =>
        TryParse(text, Skills.All, s => [Name(s)], out skill);

    public static bool TryParseCondition(string? text, out Condition condition) =>
        TryParse(text, Enum.GetValues<Condition>(), c => [Name(c)], out condition);

    public static bool TryParseDamageType(string? text, out DamageType type) =>
        TryParse(text, Enum.GetValues<DamageType>(), t => [Name(t)], out type);

    /// <summary>Matches any language's term, or the enum name, ignoring case, accents and spacing.</summary>
    private static bool TryParse<T>(string? text, IEnumerable<T> values, Func<T, LocalizedText[]> names, out T result) where T : struct, Enum
    {
        result = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var key = Normalize(text);
        foreach (var value in values)
        {
            var candidates = names(value).SelectMany(n => new[] { n.French, n.English }).Append(value.ToString());
            if (candidates.Any(c => Normalize(c) == key))
            {
                result = value;
                return true;
            }
        }
        return false;
    }

    public static string Normalize(string text) => TextKeys.Normalize(text);
}
