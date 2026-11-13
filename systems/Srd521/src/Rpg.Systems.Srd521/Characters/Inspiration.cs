using Rpg.Localization;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// Heroic Inspiration as the player wants it spent (SRD 5.2.1: "you can expend it to reroll any die immediately after
/// rolling it"). By default the engine spends it on the next failed check or saving throw; the player may keep it
/// (<see cref="CharacterSheet.KeepInspiration"/>, the sheet's button, in or out of fights), or be asked at each failure out
/// of fights (<see cref="CharacterSheet.AskInspiration"/>: the failed roll waits for their choice, <see cref="HeldRoll"/>).
/// </summary>
public static class Inspiration
{
    /// <summary>"garder" / "keep" / "non" = kept; anything else ("auto", nothing) = spent on the next failure.</summary>
    public static bool ParseKeep(IEnumerable<string> words) =>
        words.Select(RulesText.Normalize).Any(w => w is "garder" or "garde" or "keep" or "kept" or "non" or "off" or "jamais" or "never");

    /// <summary>"demander" / "ask" / "choisir": asked at each failure out of fights.</summary>
    public static bool ParseAsk(IEnumerable<string> words) =>
        words.Select(RulesText.Normalize).Any(w => w is "demander" or "demande" or "ask" or "choisir" or "choose" or "choix");

    public static (CharacterSheet Sheet, LocalizedText Note) Prefer(CharacterSheet sheet, bool keep, bool ask = false)
    {
        sheet = sheet with { KeepInspiration = keep && !ask, AskInspiration = ask };
        return (sheet, PreferenceNote(sheet));
    }

    /// <summary>The preference from a command's words ("garder", "auto", "demander").</summary>
    public static (CharacterSheet Sheet, LocalizedText Note) Prefer(CharacterSheet sheet, IReadOnlyList<string> words) =>
        Prefer(sheet, ParseKeep(words), ParseAsk(words));

    public static LocalizedText PreferenceNote(CharacterSheet sheet) => sheet.KeepInspiration
        ? new($"{sheet.Name} garde son Inspiration héroïque pour plus tard.", $"{sheet.Name} keeps their Heroic Inspiration for later.")
        : sheet.AskInspiration
        ? new($"Hors combat, chaque test ou jet de sauvegarde raté de {sheet.Name} attendra son choix : relancer avec l’Inspiration héroïque ou non.",
            $"Out of fights, each failed check or saving throw of {sheet.Name} will wait for their choice: reroll with Heroic Inspiration or not.")
        : new($"{sheet.Name} dépensera son Inspiration héroïque au prochain test ou jet de sauvegarde raté.", $"{sheet.Name} will expend their Heroic Inspiration on the next failed check or saving throw.");
}
