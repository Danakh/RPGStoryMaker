using Rpg.Localization;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// Heroic Inspiration as the player wants it spent (SRD 5.2.1: "you can expend it to reroll any die immediately after
/// rolling it"). The engine never stops a resolution to ask: it spends it on the next failed check or saving throw, unless
/// the player chose to keep it (<see cref="CharacterSheet.KeepInspiration"/>, the sheet's button, in or out of fights).
/// </summary>
public static class Inspiration
{
    /// <summary>"garder" / "keep" / "non" = kept; anything else ("auto", nothing) = spent on the next failure.</summary>
    public static bool ParseKeep(IEnumerable<string> words) =>
        words.Select(RulesText.Normalize).Any(w => w is "garder" or "garde" or "keep" or "kept" or "non" or "off" or "jamais" or "never");

    public static (CharacterSheet Sheet, LocalizedText Note) Prefer(CharacterSheet sheet, bool keep)
    {
        sheet = sheet with { KeepInspiration = keep };
        return (sheet, PreferenceNote(sheet));
    }

    public static LocalizedText PreferenceNote(CharacterSheet sheet) => sheet.KeepInspiration
        ? new($"{sheet.Name} garde son Inspiration héroïque pour plus tard.", $"{sheet.Name} keeps their Heroic Inspiration for later.")
        : new($"{sheet.Name} dépensera son Inspiration héroïque au prochain test ou jet de sauvegarde raté.", $"{sheet.Name} will expend their Heroic Inspiration on the next failed check or saving throw.");
}
