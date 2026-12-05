using Rpg.Localization;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// The SRD's sample poisons on a character's sheet (<see cref="PoisonItemUse"/>): one "poison:&lt;item id&gt;" entry on the
/// clock per poison the character is under, kept while the character has the Poisoned condition — ending Poisoned (a cure,
/// its time running out) ends the poison and the conditions it gives "while Poisoned in this way" (<see cref="Settle"/>).
/// Midnight Tears is a "poison-delayed:" entry until midnight: only an effect ending the Poisoned condition neutralizes it.
/// </summary>
/// <remarks>
/// The game's rules: several poisons share one Poisoned condition, which lasts as long as the longest of them; a condition a
/// poison gives "while Poisoned" ends with its own poison's time. Repeated saves of a minute or less (Burnt Othur Fumes,
/// Crawler Mucus) are rolled at once outside fights.
/// </remarks>
public static class Poisons
{
    /// <summary>The clock entry of a poison the character is under.</summary>
    public static string EntryOf(string poisonId) => TimedEffect.PoisonPrefix + poisonId;

    /// <summary>The clock entry of a poison that does nothing yet (Midnight Tears).</summary>
    public static string DelayedEntryOf(string poisonId) => TimedEffect.DelayedPoisonPrefix + poisonId;

    /// <summary>The catalog poison (item and its use) of id <paramref name="id"/>, or null.</summary>
    public static (GearDefinition Item, PoisonItemUse Use)? Find(RulesCatalog catalog, string id) =>
        catalog.Items.GetValueOrDefault(id) is GearDefinition { Use: PoisonItemUse use } item ? (item, use) : null;

    /// <summary>Every poison of the catalog, in the SRD's order (by id).</summary>
    public static IReadOnlyList<GearDefinition> All(RulesCatalog catalog) =>
        catalog.Items.Values.OfType<GearDefinition>().Where(g => g.Use is PoisonItemUse).OrderBy(g => g.Id, StringComparer.Ordinal).ToList();

    /// <summary>The poisons the character is under (not the delayed ones), with their clock entries.</summary>
    public static IReadOnlyList<(GearDefinition Item, PoisonItemUse Use, TimedEffect Entry)> Active(CharacterSheet sheet, RulesCatalog catalog) =>
        sheet.Effects.Select(e => (Entry: e, Id: e.Subject(TimedEffect.PoisonPrefix)))
            .Where(p => p.Id is not null && Find(catalog, p.Id) is not null)
            .Select(p => (Find(catalog, p.Id!)!.Value.Item, Find(catalog, p.Id!)!.Value.Use, p.Entry))
            .ToList();

    /// <summary>The delayed poisons on the character (Midnight Tears), with their clock entries.</summary>
    public static IReadOnlyList<(GearDefinition Item, PoisonItemUse Use, TimedEffect Entry)> Delayed(CharacterSheet sheet, RulesCatalog catalog) =>
        sheet.Effects.Select(e => (Entry: e, Id: e.Subject(TimedEffect.DelayedPoisonPrefix)))
            .Where(p => p.Id is not null && Find(catalog, p.Id) is not null)
            .Select(p => (Find(catalog, p.Id!)!.Value.Item, Find(catalog, p.Id!)!.Value.Use, p.Entry))
            .ToList();

    /// <summary>Torpor: the Speed is halved while Poisoned in this way.</summary>
    public static GearDefinition? HalvingSpeed(CharacterSheet sheet, RulesCatalog catalog) =>
        sheet.ActiveConditions.Contains(Condition.Poisoned) ? Active(sheet, catalog).Where(p => p.Use.HalfSpeed).Select(p => p.Item).FirstOrDefault() : null;

    /// <summary>The poison the character sleeps from (Unconscious "while Poisoned in this way"), or null.</summary>
    public static (GearDefinition Item, PoisonItemUse Use)? SleepingFrom(CharacterSheet sheet, RulesCatalog catalog) =>
        sheet.ActiveConditions.Contains(Condition.Unconscious) && sheet.Effect(TimedEffect.Of(Condition.Unconscious))?.Source is { } source
            && source.StartsWith(TimedEffect.PoisonPrefix, StringComparison.Ordinal) && Find(catalog, source[TimedEffect.PoisonPrefix.Length..]) is { } poison
            ? poison : null;

    /// <summary>The character wakes up from a poison's sleep (damage, or shaken awake): Unconscious ends, the poison stays.</summary>
    public static CharacterSheet Wake(CharacterSheet sheet) =>
        (sheet with { ActiveConditions = sheet.ActiveConditions.Where(c => c != Condition.Unconscious).ToList() }).WithoutEffect(TimedEffect.Of(Condition.Unconscious));

    /// <summary>
    /// The poisons whose Poisoned condition is gone end, with the conditions they gave "while Poisoned" and the damage that
    /// could not be healed; so do the conditions held by another one that ended (<see cref="CharacterSheet.WithoutUnheldConditions"/>).
    /// Called wherever a condition ends.
    /// </summary>
    public static CharacterSheet Settle(CharacterSheet sheet)
    {
        sheet = sheet.WithoutUnheldConditions();
        if (sheet.ActiveConditions.Contains(Condition.Poisoned))
            return sheet;
        bool anyPoison = sheet.Effects.Any(e => e.Subject(TimedEffect.PoisonPrefix) is not null);
        var given = sheet.Effects.Where(e => e.Condition is not null && e.Source?.StartsWith(TimedEffect.PoisonPrefix, StringComparison.Ordinal) == true).ToList();
        if (!anyPoison && given.Count == 0 && sheet.UnhealablePoisonDamage == 0)
            return sheet;
        var ended = given.Select(e => e.Condition!.Value).ToHashSet();
        return sheet with
        {
            Effects = sheet.Effects.Where(e => e.Subject(TimedEffect.PoisonPrefix) is null && !given.Contains(e)).ToList(),
            ActiveConditions = sheet.ActiveConditions.Where(c => !ended.Contains(c)).ToList(),
            UnhealablePoisonDamage = 0,
        };
    }

    /// <summary>Midnight Tears neutralized (an effect ending the Poisoned condition on a character who is not Poisoned yet).</summary>
    public static CharacterSheet Neutralize(CharacterSheet sheet) =>
        sheet with { Effects = sheet.Effects.Where(e => e.Subject(TimedEffect.DelayedPoisonPrefix) is null).ToList() };

    /// <summary>"Sang d’assassin (ingestion)".</summary>
    public static LocalizedText Label(GearDefinition item, PoisonItemUse use) => LocalizedText.Create(l => $"{item.Name[l]} ({KindName(use.Type)[l]})");

    public static LocalizedText KindName(PoisonKind kind) => kind switch
    {
        PoisonKind.Contact => new("contact", "contact"),
        PoisonKind.Ingested => new("ingestion", "ingested"),
        PoisonKind.Inhaled => new("inhalation", "inhaled"),
        _ => new("blessure", "injury"),
    };

    /// <summary>
    /// What the poison does, in the SRD's terms: "JS de Constitution DD 10 ; échec : 1d12 dégâts de poison et Empoisonné
    /// pendant 24 heures ; réussite : moitié des dégâts".
    /// </summary>
    public static LocalizedText Effect(PoisonItemUse use) => LocalizedText.Create(l =>
    {
        var failure = new List<string>();
        if (use.Damage is not null)
            failure.Add(l.Pick($"{use.Damage} dégâts de poison", $"{use.Damage} Poison damage"));
        if (use.Poisoned)
            failure.Add(RulesText.Name(Condition.Poisoned)[l] + (use.PoisonedMinutes is { } minutes ? l.Pick(" pendant ", " for ") + Rpg.Game.World.GameTime.Duration(minutes)[l]
                : use.PoisonedHours is { } hours ? l.Pick($" pendant {hours} heures", $" for {hours} hours") : ""));
        if (use.While is { } also)
            failure.Add((use.WhileFailedBy > 0 ? l.Pick($"raté d’au moins {use.WhileFailedBy} : ", $"failed by {use.WhileFailedBy} or more: ") : "")
                + l.Pick($"{RulesText.Name(also)[l]} tant qu’il est ainsi Empoisonné", $"{RulesText.Name(also)[l]} while Poisoned in this way")
                + (also == Condition.Unconscious ? use.ShakenAwake ? l.Pick(" (réveillé par des dégâts ou secoué par une action)", " (woken by damage or shaken awake as an action)")
                    : l.Pick(" (réveillé par des dégâts)", " (woken by damage)") : ""));
        if (use.HalfSpeed)
            failure.Add(l.Pick("Vitesse réduite de moitié tant qu’il est ainsi Empoisonné", "Speed halved while Poisoned in this way"));
        if (use.NoLies)
            failure.Add(l.Pick("ne peut mentir sciemment tant qu’il est ainsi Empoisonné", "can’t knowingly communicate a lie while Poisoned in this way"));
        if (use.Repeat is { } repeat)
            failure.Add((repeat switch
            {
                PoisonRepeat.TurnStart => l.Pick("JS répété au début de chacun de ses tours", "save repeated at the start of each of its turns"),
                PoisonRepeat.TurnEnd => l.Pick("JS répété à la fin de chacun de ses tours", "save repeated at the end of each of its turns"),
                _ => l.Pick("JS répété toutes les 24 heures", "save repeated every 24 hours"),
            }) + (use.RepeatDamage is { } again ? l.Pick($" ({again} dégâts de poison à chaque échec)", $" ({again} Poison damage on each failure)") : "")
               + (use.RepeatSuccesses > 1 ? l.Pick($", fin après {use.RepeatSuccesses} réussites", $", ends after {use.RepeatSuccesses} successes") : l.Pick(", fin sur une réussite", ", ends on a success")));
        if (use.Unhealable)
            failure.Add(l.Pick("ses dégâts ne peuvent être soignés tant qu’il reste Empoisonné", "its damage can’t be healed while Poisoned"));
        var save = l.Pick($"JS de Constitution DD {use.Dc}", $"DC {use.Dc} Constitution save");
        var text = (use.Midnight ? l.Pick("aucun effet jusqu’à minuit (neutralisé par tout effet qui met fin à l’état Empoisonné), puis ", "no effect until midnight (neutralized by any effect ending the Poisoned condition), then ") : "")
            + save + l.Pick(" ; échec : ", "; failure: ") + string.Join(", ", failure);
        if (use.Damage is not null && use.HalfOnSuccess)
            text += l.Pick(" ; réussite : moitié des dégâts", "; success: half damage");
        return text;
    });
}
