using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// Water on journeys (SRD "Dehydration"): each member needs a day's water by size; drinking less than half of it gives 1
/// Exhaustion level at the day's end, which no rest removes until the member drinks the full amount
/// (<see cref="CharacterSheet.DehydrationExhaustion"/>).
/// </summary>
/// <remarks>
/// The game's rules (the SRD leaves where water is found to the GM): every land has streams, springs or wells enough on the
/// way except a desert; aboard a vessel, a day the party lives off the land (foraging finds "food and water"), or with a
/// Decanter of Endless Water, everyone drinks their fill. In a desert, the members share the water of their Waterskins
/// (4 pints, 2 liters each), filled when the journey sets off: first half a day's water each, then the rest. The day's water
/// is counted at the evening meal.
/// </remarks>
public sealed partial class Srd521Party
{
    /// <summary>The catalog id of the Waterskin: 4 pints of water ("A Waterskin holds up to 4 pints").</summary>
    private const string WaterskinId = "waterskin";

    /// <summary>Pints of water a full Waterskin holds.</summary>
    public const int WaterskinPints = 4;

    /// <summary>The Decanter of Endless Water: as much water as the party needs.</summary>
    private const string DecanterId = "decanter-of-endless-water";

    /// <summary>Lands where the way gives no water (the game's rule).</summary>
    public static IReadOnlySet<string> DryTerrains { get; } = new HashSet<string> { "desert" };

    /// <summary>Pints of water a creature needs per day ("Water Needs per Day": 1 gallon for Small and Medium, 4 for Large…).</summary>
    public static int WaterNeed(Size size) => size switch
    {
        Size.Tiny => 2,
        Size.Small or Size.Medium => 8,
        Size.Large => 32,
        Size.Huge => 128,
        _ => 512,
    };

    /// <summary>"6 L" / "12 pints".</summary>
    public static string Water(int pints, Language l) =>
        l.Pick($"{(pints / 2m).ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"))} L", $"{pints} pint{(pints > 1 ? "s" : "")}");

    /// <summary>
    /// The day's water of the night <paramref name="night"/> on the way. <paramref name="supplied"/>: the party found water
    /// (aboard, foraged); <paramref name="drawn"/>: pints already drunk from the Waterskins since the journey set off.
    /// </summary>
    private static LocalizedText Drink(Journey journey, int night, List<Srd521PlayerCharacter> members, bool supplied, ref int drawn)
    {
        int evening = night * Rpg.Game.World.GameTime.MinutesPerDay;
        var stage = journey.Stages.LastOrDefault(s => s.Start < evening);
        bool decanter = members.Any(m => m.Sheet.Inventory.Any(e => e.ItemId == DecanterId));
        var lines = new List<LocalizedText>();
        if (supplied || stage is null || stage.Aboard || stage.Terrain is not { } terrain || !DryTerrains.Contains(terrain) || decanter)
        {
            // Water enough on the way: everyone drinks their fill, and the Waterskins are filled again.
            drawn = 0;
            foreach (var member in members.Where(m => m.Sheet.DehydrationExhaustion > 0 && !m.Sheet.Dead))
                lines.Add(member.Quench());
            return Srd521PlayerCharacter.Lines(lines);
        }
        int held = Math.Max(0, members.Sum(m => m.Sheet.Inventory.Where(e => e.ItemId == WaterskinId).Sum(e => e.Quantity)) * WaterskinPints - drawn);
        var needs = members.ToDictionary(m => m, m => WaterNeed(m.Stats().Size));
        var drunk = members.ToDictionary(m => m, _ => 0);
        // Half a day's water each first (enough to stave off Exhaustion), then the rest.
        foreach (var share in new Func<Srd521PlayerCharacter, int>[] { m => needs[m] / 2, m => needs[m] })
            foreach (var member in members)
            {
                int sip = Math.Min(held, Math.Max(0, share(member) - drunk[member]));
                drunk[member] += sip;
                held -= sip;
                drawn += sip;
            }
        int total = drunk.Values.Sum(), wanted = needs.Values.Sum();
        lines.Add(LocalizedText.Create(l => l.Pick($"Eau des outres : {Water(total, l)} bus sur {Water(wanted, l)}, {Water(held, l)} restants.",
            $"Water from the Waterskins: {Water(total, l)} drunk of {Water(wanted, l)}, {Water(held, l)} left.")));
        foreach (var member in members)
        {
            if (drunk[member] >= needs[member])
            {
                if (member.Sheet.DehydrationExhaustion > 0)
                    lines.Add(member.Quench());
            }
            else if (drunk[member] * 2 < needs[member])
                lines.Add(member.Dehydrate(drunk[member], needs[member]));
        }
        return Srd521PlayerCharacter.Lines(lines);
    }
}
