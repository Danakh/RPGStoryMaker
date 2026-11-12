using Rpg.Localization;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// How long light sources burn (SRD 5.2.1 "Adventuring Gear"): a Torch or a Candle burns for 1 hour and is used up; a Lamp or
/// a lantern burns for 6 hours on a flask of Oil. The time left of the source that burns (or was put out half burnt) is the
/// "light:&lt;item&gt;" entry of the character's clock (<see cref="CharacterSheet.Effects"/>), counted down only while it is lit
/// (in hand or set down). A Lamp or lantern is owned full; once empty (0 minutes left) it is refilled from a flask of Oil in
/// the pack, else it gives no light.
/// </summary>
public static class LightSources
{
    /// <summary>Light sources lit right now: in hand or set down on the ground.</summary>
    public static IReadOnlyList<GearDefinition> Lit(CharacterSheet sheet, RulesCatalog catalog) => sheet.Inventory.Where(e => e.Equipped).Concat(sheet.Ground)
        .Select(e => catalog.Items.GetValueOrDefault(e.ItemId)).OfType<GearDefinition>().Where(i => i.Light is not null).Distinct().ToList();

    /// <summary>Game minutes the source still burns; null when it never runs out or was never lit (full).</summary>
    public static int? MinutesLeft(CharacterSheet sheet, GearDefinition item) =>
        item.Light?.Minutes is null ? null : sheet.MinutesLeft(TimedEffect.OfLight(item.Id));

    /// <summary>A Lamp or lantern out of oil: lit or not, it gives no light.</summary>
    public static bool IsEmpty(CharacterSheet sheet, GearDefinition item) => item.Light?.Fuel is not null && MinutesLeft(sheet, item) == 0;

    private static int FuelLeft(CharacterSheet sheet, string fuel) => sheet.Inventory.Where(e => e.ItemId == fuel && !e.Equipped).Sum(e => e.Quantity);

    /// <summary>
    /// Looks after the lit sources: one lit for the first time starts burning; an empty Lamp is refilled from the pack's Oil,
    /// else put out and stowed. Returns what the player must know.
    /// </summary>
    public static (CharacterSheet Sheet, IReadOnlyList<LocalizedText> Notes) Tend(CharacterSheet sheet, RulesCatalog catalog)
    {
        var notes = new List<LocalizedText>();
        foreach (var item in Lit(sheet, catalog))
        {
            if (item.Light!.Minutes is not { } burn)
                continue;
            var id = TimedEffect.OfLight(item.Id);
            if (sheet.Effect(id) is not { } effect)
                sheet = sheet.WithEffect(new TimedEffect(id, EffectEnd.Timer, burn));
            else if (effect.Minutes == 0)
                sheet = Refill(sheet, catalog, item, burn, notes) ?? Extinguish(sheet, item, notes);
        }
        return (sheet, notes);
    }

    /// <summary>
    /// <paramref name="minutes"/> go by for the lit sources (half of them, when <paramref name="uncertain"/>, for those lit since
    /// time last passed): a Torch burnt out is gone, a Lamp out of oil is refilled from the pack or goes out.
    /// </summary>
    public static (CharacterSheet Sheet, IReadOnlyList<LocalizedText> Notes) Burn(CharacterSheet sheet, RulesCatalog catalog, int minutes, bool uncertain)
    {
        var (tended, tendNotes) = Tend(sheet, catalog);
        sheet = tended;
        var notes = tendNotes.ToList();
        foreach (var item in Lit(sheet, catalog))
        {
            if (item.Light!.Minutes is not { } burn || sheet.Effect(TimedEffect.OfLight(item.Id)) is not { Minutes: { } left } effect)
                continue;
            int passed = uncertain && effect.Started ? minutes / 2 : minutes;
            while (passed >= left && left > 0)
            {
                passed -= left;
                if (item.Light.Fuel is null)
                {
                    // Used up; another one in the pack is not lit by itself.
                    sheet = Equipment.Remove(sheet, item.Id).WithoutEffect(effect.Id);
                    notes.Add(LocalizedText.Create(l => l.Pick($"{item.Name[l]} de {sheet.Name} : entièrement consumée, elle s’éteint.", $"{sheet.Name}’s {item.Name[l]}: burnt out, it goes dark.")));
                    left = 0;
                }
                else if (Refill(sheet with { Effects = [.. sheet.Effects.Where(e => e.Id != effect.Id), effect with { Minutes = 0 }] }, catalog, item, burn, notes) is { } refilled)
                {
                    sheet = refilled;
                    left = burn;
                }
                else
                {
                    sheet = Extinguish(sheet with { Effects = [.. sheet.Effects.Where(e => e.Id != effect.Id), effect with { Minutes = 0, Started = false }] }, item, notes);
                    left = 0;
                }
            }
            if (left > 0 && sheet.Effect(effect.Id) is { } burning)
                sheet = sheet with { Effects = [.. sheet.Effects.Where(e => e.Id != effect.Id), burning with { Minutes = left - passed, Started = false }] };
        }
        return (sheet, notes);
    }

    /// <summary>The empty source filled again with a flask of its fuel from the pack; null when there is none.</summary>
    private static CharacterSheet? Refill(CharacterSheet sheet, RulesCatalog catalog, GearDefinition item, int burn, List<LocalizedText> notes)
    {
        if (item.Light?.Fuel is not { } fuel || FuelLeft(sheet, fuel) == 0)
            return null;
        sheet = Equipment.Remove(sheet with { Inventory = sheet.Inventory.ToList() }, fuel);
        int left = FuelLeft(sheet, fuel);
        var fuelName = catalog.Items.GetValueOrDefault(fuel)?.Name ?? LocalizedText.Invariant(fuel);
        notes.Add(LocalizedText.Create(l => l.Pick(
            $"{sheet.Name} remplit {item.Name[l]} ({fuelName[l]} : {left} restante(s)).", $"{sheet.Name} refills {item.Name[l]} ({fuelName[l]}: {left} left).")));
        return sheet.WithEffect(new TimedEffect(TimedEffect.OfLight(item.Id), EffectEnd.Timer, burn));
    }

    /// <summary>An empty source without fuel: put out and stowed.</summary>
    private static CharacterSheet Extinguish(CharacterSheet sheet, GearDefinition item, List<LocalizedText> notes)
    {
        notes.Add(LocalizedText.Create(l => l.Pick(
            $"{item.Name[l]} de {sheet.Name} est vide et s’éteint : il faut de l’huile pour la rallumer.", $"{sheet.Name}’s {item.Name[l]} is empty and goes dark: it needs oil to be lit again.")));
        return Equipment.Stow(sheet, item.Id);
    }
}
