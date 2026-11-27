using Rpg.Localization;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Text;

/// <summary>Display of spells in both languages, with the official terms of each SRD.</summary>
public static class SpellText
{
    public static LocalizedText Name(SpellSchool school) => school switch
    {
        SpellSchool.Abjuration => new("Abjuration", "Abjuration"),
        SpellSchool.Conjuration => new("Invocation", "Conjuration"),
        SpellSchool.Divination => new("Divination", "Divination"),
        SpellSchool.Enchantment => new("Enchantement", "Enchantment"),
        SpellSchool.Evocation => new("Évocation", "Evocation"),
        SpellSchool.Illusion => new("Illusion", "Illusion"),
        SpellSchool.Necromancy => new("Nécromancie", "Necromancy"),
        SpellSchool.Transmutation => new("Transmutation", "Transmutation"),
        _ => throw new ArgumentOutOfRangeException(nameof(school)),
    };

    public static LocalizedText Name(SpellCastingTime time) => time switch
    {
        SpellCastingTime.Action => new("action", "Action"),
        SpellCastingTime.BonusAction => new("action Bonus", "Bonus Action"),
        SpellCastingTime.Reaction => new("Réaction", "Reaction"),
        SpellCastingTime.Minute => new("1 minute", "1 minute"),
        SpellCastingTime.TenMinutes => new("10 minutes", "10 minutes"),
        SpellCastingTime.Hour => new("1 heure", "1 hour"),
        SpellCastingTime.EightHours => new("8 heures", "8 hours"),
        SpellCastingTime.TwelveHours => new("12 heures", "12 hours"),
        SpellCastingTime.TwentyFourHours => new("24 heures", "24 hours"),
        _ => throw new ArgumentOutOfRangeException(nameof(time)),
    };

    /// <summary>"Évocation, sort mineur" / "Level 1 Evocation".</summary>
    public static LocalizedText Kind(SpellDefinition spell) => LocalizedText.Create(l => spell.IsCantrip
        ? l.Pick($"{Name(spell.School)[l]}, sort mineur", $"{Name(spell.School)[l]} cantrip")
        : l.Pick($"{Name(spell.School)[l]} de niveau {spell.Level}", $"Level {spell.Level} {Name(spell.School)[l]}"));

    public static LocalizedText Range(SpellDefinition spell) => LocalizedText.Create(l => spell.RangeFeet switch
    {
        null => l.Pick("personnelle", "Self"),
        0 => l.Pick("contact", "Touch"),
        var feet => RulesText.Distance(feet.Value, l),
    });

    /// <summary>One line for menus: kind, casting time, range, duration, then the description.</summary>
    public static LocalizedText Summary(SpellDefinition spell) => LocalizedText.Create(l =>
        $"{Kind(spell)[l]} — {Name(spell.CastingTime)[l]}{(spell.Ritual ? l.Pick(" ou rituel", " or Ritual") : "")}, "
        + $"{l.Pick("portée", "range")} {Range(spell)[l]}, {spell.Duration[l]}. {spell.Description[l]}");
}
