using Rpg.Localization;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// Curses laid on a character (a mummy's Rotting Fist, a lycanthrope's bite): "curse:&lt;id&gt;" entries on the sheet's clock
/// (<see cref="CharacterSheet.Effects"/>) that only a cure ends (Remove Curse, the GM's end_condition).
/// </summary>
public static class Curses
{
    /// <summary>A mummy's Rotting Fist: no Hit Points regained, the reduced maximum stays, and it decreases every 24 hours.</summary>
    public const string MummyRot = "mummy-rot";

    /// <summary>How often the Hit Point maximum of a character cursed by a mummy decreases.</summary>
    public const int MummyRotMinutes = 24 * 60;

    /// <summary>The decrease, "10 (3d6)": the stat block's fixed value, so that time passing needs no dice.</summary>
    public const int MummyRotDecrease = 10;

    /// <summary>Lycanthropy, "lycanthropy-&lt;monster id&gt;": the character becomes a lycanthrope of that kind at 0 Hit Points.</summary>
    public const string LycanthropyPrefix = "lycanthropy-";

    /// <summary>The Hit Points of a character who just became a lycanthrope: "it instead becomes a Werewolf … and has 10 Hit Points".</summary>
    public const int LycanthropeHitPoints = 10;

    /// <summary>The curse's id; <paramref name="monsterId"/> is the lycanthrope whose kind the curse passes on.</summary>
    public static string IdOf(MonsterCurse curse, string? monsterId = null) => curse switch
    {
        MonsterCurse.MummyRot => MummyRot,
        MonsterCurse.Lycanthropy => LycanthropyPrefix + (monsterId ?? throw new ArgumentNullException(nameof(monsterId))),
        _ => throw new ArgumentOutOfRangeException(nameof(curse), curse, null),
    };

    public static LocalizedText Name(string id) => id switch
    {
        MummyRot => new("malédiction du Poing putréfié", "curse of the Rotting Fist"),
        _ when Lycanthrope(id) is { } monster => LocalizedText.Create(l => l.Pick($"lycanthropie ({monster.Name[l]})", $"lycanthropy ({monster.Name[l]})")),
        _ => LocalizedText.Invariant(id),
    };

    /// <summary>The lycanthrope a lycanthropy curse id passes on, or null for another curse.</summary>
    public static MonsterDefinition? Lycanthrope(string id) =>
        id.StartsWith(LycanthropyPrefix, StringComparison.Ordinal)
        && Content.ContentLoader.LoadSrd().Monsters.TryGetValue(id[LycanthropyPrefix.Length..], out var monster) ? monster : null;

    /// <summary>The lycanthrope the character will become at 0 Hit Points, or null when no lycanthropy curse is on them.</summary>
    public static MonsterDefinition? LycanthropyOf(CharacterSheet sheet) => Of(sheet).Select(Lycanthrope).OfType<MonsterDefinition>().FirstOrDefault();

    /// <summary>The ids of the curses on <paramref name="sheet"/>.</summary>
    public static IReadOnlyList<string> Of(CharacterSheet sheet) =>
        sheet.Effects.Select(e => e.Subject(TimedEffect.CursePrefix)).OfType<string>().ToList();

    /// <summary>Whether <paramref name="curse"/> (of <paramref name="monsterId"/>'s kind) is already on the character.</summary>
    public static bool Has(CharacterSheet sheet, MonsterCurse curse, string? monsterId = null) => sheet.Effect(TimedEffect.OfCurse(IdOf(curse, monsterId))) is not null;

    /// <summary>The character is cursed with <paramref name="curse"/> (again: nothing changes if they already are).</summary>
    public static CharacterSheet Lay(CharacterSheet sheet, MonsterCurse curse, string? monsterId = null)
    {
        var id = TimedEffect.OfCurse(IdOf(curse, monsterId));
        if (sheet.Effect(id) is not null)
            return sheet;
        int? minutes = curse == MonsterCurse.MummyRot ? MummyRotMinutes : null;
        return sheet.WithEffect(new TimedEffect(id, EffectEnd.Cure, minutes));
    }

    /// <summary>Every curse on the character ends (Remove Curse); the text names them, null when there was none.</summary>
    public static (CharacterSheet Sheet, LocalizedText? Lifted) Lift(CharacterSheet sheet)
    {
        var curses = Of(sheet);
        if (curses.Count == 0)
            return (sheet, null);
        var lifted = sheet with { Effects = sheet.Effects.Where(e => e.Subject(TimedEffect.CursePrefix) is null).ToList() };
        return (lifted, LocalizedText.Create(l => l.Pick("Fin de : ", "Ended: ") + string.Join(", ", curses.Select(c => Name(c)[l])) + "."));
    }

    /// <summary>"Malédiction du Poing putréfié" — a name the GM may give to end_condition.</summary>
    public static bool Names(string text) =>
        new[] { "malédiction", "curse", "Poing putréfié", "Rotting Fist", Name(MummyRot).French, Name(MummyRot).English, "lycanthropie", "lycanthropy",
                "malédiction de lycanthropie", "curse of lycanthropy" }
            .Any(name => Text.RulesText.Normalize(name) == Text.RulesText.Normalize(text));
}
