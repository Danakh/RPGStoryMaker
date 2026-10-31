using System.Globalization;
using System.Text;
using Rpg.Rules.Abilities;
using Rpg.Rules.Conditions;
using Rpg.Rules.Definitions;

namespace Rpg.Rules.Text;

/// <summary>French display names for rule enums, and lenient parsing (French or English, accents and case ignored).</summary>
public static class RulesText
{
    public const string Exhaustion = "Épuisement";
    public const string ProficiencyBonus = "Maîtrise";
    public const string Expertise = "Expertise";

    public static string Name(Ability ability) => ability switch
    {
        Ability.Strength => "Force",
        Ability.Dexterity => "Dextérité",
        Ability.Constitution => "Constitution",
        Ability.Intelligence => "Intelligence",
        Ability.Wisdom => "Sagesse",
        Ability.Charisma => "Charisme",
        _ => ability.ToString(),
    };

    public static string Abbreviation(Ability ability) => ability switch
    {
        Ability.Strength => "FOR",
        Ability.Dexterity => "DEX",
        Ability.Constitution => "CON",
        Ability.Intelligence => "INT",
        Ability.Wisdom => "SAG",
        Ability.Charisma => "CHA",
        _ => ability.ToString(),
    };

    public static string Name(Skill skill) => skill switch
    {
        Skill.Acrobatics => "Acrobaties",
        Skill.AnimalHandling => "Dressage",
        Skill.Arcana => "Arcanes",
        Skill.Athletics => "Athlétisme",
        Skill.Deception => "Tromperie",
        Skill.History => "Histoire",
        Skill.Insight => "Perspicacité",
        Skill.Intimidation => "Intimidation",
        Skill.Investigation => "Investigation",
        Skill.Medicine => "Médecine",
        Skill.Nature => "Nature",
        Skill.Perception => "Perception",
        Skill.Performance => "Représentation",
        Skill.Persuasion => "Persuasion",
        Skill.Religion => "Religion",
        Skill.SleightOfHand => "Escamotage",
        Skill.Stealth => "Discrétion",
        Skill.Survival => "Survie",
        _ => skill.ToString(),
    };

    public static string Name(Condition condition) => condition switch
    {
        Condition.Blinded => "Aveuglé",
        Condition.Charmed => "Charmé",
        Condition.Deafened => "Assourdi",
        Condition.Frightened => "Effrayé",
        Condition.Grappled => "Agrippé",
        Condition.Incapacitated => "Neutralisé",
        Condition.Invisible => "Invisible",
        Condition.Paralyzed => "Paralysé",
        Condition.Petrified => "Pétrifié",
        Condition.Poisoned => "Empoisonné",
        Condition.Prone => "À terre",
        Condition.Restrained => "Entravé",
        Condition.Stunned => "Étourdi",
        Condition.Unconscious => "Inconscient",
        _ => condition.ToString(),
    };

    public static string Name(DamageType type) => type switch
    {
        DamageType.Acid => "acide",
        DamageType.Bludgeoning => "contondant",
        DamageType.Cold => "froid",
        DamageType.Fire => "feu",
        DamageType.Force => "force",
        DamageType.Lightning => "foudre",
        DamageType.Necrotic => "nécrotique",
        DamageType.Piercing => "perforant",
        DamageType.Poison => "poison",
        DamageType.Psychic => "psychique",
        DamageType.Radiant => "radiant",
        DamageType.Slashing => "tranchant",
        DamageType.Thunder => "tonnerre",
        _ => type.ToString(),
    };

    public static string Name(ArmorCategory category) => category switch
    {
        ArmorCategory.Light => "armures légères",
        ArmorCategory.Medium => "armures intermédiaires",
        ArmorCategory.Heavy => "armures lourdes",
        ArmorCategory.Shield => "boucliers",
        _ => category.ToString(),
    };

    public static string Name(WeaponCategory category) => category switch
    {
        WeaponCategory.Simple => "armes courantes",
        WeaponCategory.Martial => "armes de guerre",
        _ => category.ToString(),
    };

    public static string Name(Size size) => size switch
    {
        Size.Tiny => "Très petite",
        Size.Small => "Petite",
        Size.Medium => "Moyenne",
        Size.Large => "Grande",
        Size.Huge => "Très grande",
        Size.Gargantuan => "Gigantesque",
        _ => size.ToString(),
    };

    /// <summary>Feet to meters with the French tabletop convention (5 ft = 1.5 m).</summary>
    public static string Distance(int feet) => $"{(feet * 0.3).ToString("0.#", CultureInfo.GetCultureInfo("fr-FR"))} m";

    /// <summary>Pounds to kilograms with the French tabletop convention (1 lb = 0.5 kg).</summary>
    public static string Weight(decimal pounds) => $"{(pounds / 2).ToString("0.##", CultureInfo.GetCultureInfo("fr-FR"))} kg";

    public static string Signed(int value) => value >= 0 ? $"+{value}" : $"−{-value}";

    public static bool TryParseAbility(string? text, out Ability ability) =>
        TryParse(text, Enum.GetValues<Ability>(), a => [Name(a), Abbreviation(a), a.ToString(), a.ToString()[..3]], out ability);

    public static bool TryParseSkill(string? text, out Skill skill) =>
        TryParse(text, Skills.All, s => [Name(s), s.ToString()], out skill);

    public static bool TryParseCondition(string? text, out Condition condition) =>
        TryParse(text, Enum.GetValues<Condition>(), c => [Name(c), c.ToString()], out condition);

    private static bool TryParse<T>(string? text, IEnumerable<T> values, Func<T, string[]> names, out T result)
    {
        result = default!;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var key = Normalize(text);
        foreach (var value in values)
        {
            if (names(value).Any(n => Normalize(n) == key))
            {
                result = value;
                return true;
            }
        }
        return false;
    }

    /// <summary>Lowercase, without accents, spaces, hyphens or apostrophes.</summary>
    public static string Normalize(string text)
    {
        var sb = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;
            if (char.IsLetterOrDigit(c))
                sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }
}
