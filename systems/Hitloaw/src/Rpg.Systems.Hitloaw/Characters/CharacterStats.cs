using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw.Characters;

/// <summary>
/// Every derived number of a character (RULES.md, 2 and 4.1), with the party effects of <paramref name="Party"/>: the living
/// members, themselves included, of whom only the best effect counts for each attribute.
/// </summary>
public sealed class CharacterStats
{
    private readonly Dictionary<Stat, int> _attributes = [];

    public CharacterStats(CharacterSheet sheet, IEnumerable<CharacterSheet>? party = null)
    {
        Sheet = sheet;
        List<CharacterSheet> members = [sheet, .. party ?? []];
        int Effect(string key) => members.Max(m => m.Job.Effects.TryGetValue(key, out var size) ? Ranks.Effect(size, Ranks.Of(m.Level)) : 0);
        foreach (var stat in Enum.GetValues<Stat>())
        {
            int value = sheet.Attributes[stat] + Effect(stat.ToString().ToLowerInvariant());
            if (sheet.Job.Growth[0] == stat)
                value += Rank - 1;
            if (sheet.Job.Growth[1] == stat)
                value += (Rank - 1) / 2;
            _attributes[stat] = value;
        }
        MaxHitPoints = 10 + 3 * this[Stat.Vit] + 2 * sheet.Level + 5 * Effect("hp");
        MaxMagicPoints = Math.Max(1, 5 + 2 * this[Stat.Spi] + sheet.Level + 5 * Effect("mp"));
    }

    public CharacterSheet Sheet { get; }

    public int this[Stat stat] => _attributes[stat];

    public int Rank => Ranks.Of(Sheet.Level);

    /// <summary>The Rank, or half of it rounded up in a civilian job.</summary>
    public int CombatRank => Sheet.Job.Civilian ? (Rank + 1) / 2 : Rank;

    public int MaxHitPoints { get; }
    public int MaxMagicPoints { get; }

    /// <summary>At least 1 outside a fight, for a living character: someone brought down is put back on their feet when it ends.</summary>
    public int HitPoints => Sheet.Dead ? 0 : Math.Max(1, MaxHitPoints - Sheet.MissingHitPoints);
    public int MagicPoints => Math.Max(0, MaxMagicPoints - Sheet.MissingMagicPoints);

    /// <summary>Black despair: at exactly 0 MP, every attack and check is unfavorable.</summary>
    public bool Despairs => MagicPoints == 0;

    public int Accuracy => this[Stat.Dex] + CombatRank + (Sheet.Weapon?.Accuracy ?? 0);

    public int Evasion => 8 + this[Stat.Agi] + CombatRank + (Sheet.Worn(Slots.OffHand) is { Kind: ItemKind.Shield } ? 1 : 0)
        - (Sheet.Worn(Slots.Body)?.Weight switch { ArmorWeight.Medium => 1, ArmorWeight.Heavy => 3, _ => 0 });

    public int Defense => (Sheet.Worn(Slots.Body) is { } armor ? armor.Tier * (1 + (int)armor.Weight) : 0)
        + (new[] { Slots.Head, Slots.Hands, Slots.Feet }.Any(s => Sheet.Worn(s) is not null) ? 1 : 0)
        + (Sheet.Worn(Slots.OffHand) is { Tower: true } tower ? tower.Tier : 0);

    /// <summary>Natural total from which a weapon attack is a critical hit.</summary>
    public int CriticalFrom => Has("killer-instinct") ? 17 : 18;

    /// <summary>
    /// Weapon dice: the Combat Rank, and half as many again for each of the <paramref name="halves"/> a skill adds, rounded up. A
    /// hunter's passive skill adds one against their prey.
    /// </summary>
    public int WeaponDice(int halves, MonsterKind prey) => (CombatRank * (2 + halves
        + (Has("sea-hunter") && prey == MonsterKind.Aquatic ? 1 : 0) + (Has("forest-hunter") && prey is (MonsterKind.Plant or MonsterKind.Insect) ? 1 : 0)) + 1) / 2;

    /// <summary>The second two-handed weapon of a Double Grip, as if it were in the first hand; null: none.</summary>
    public CharacterStats? OffHandWeapon(IEnumerable<CharacterSheet>? party) => Sheet.Worn(Slots.OffHand) is { Kind: ItemKind.Weapon } second
        ? new(Sheet with { Equipped = new Dictionary<string, string> { [Slots.Weapon] = second.Id } }, party) : null;

    /// <summary>Weapon die: bare hands are worth a d4.</summary>
    public int WeaponDie => Sheet.Weapon?.Die ?? 4;

    public int DamageBonus => this[Sheet.Weapon is { Ranged: true } ? Stat.Dex : Stat.Str] + 2 * (Sheet.Weapon?.Tier ?? 0);

    /// <summary>What a staff adds to spells and healing.</summary>
    public int StaffTier => Sheet.Weapon is { Weapon: "staff" } staff ? staff.Tier : 0;

    /// <summary>Rank + 2 when the active job covers the field (or a Villager's own trade does).</summary>
    public int Aptitude(string? field) => field is not null && (Sheet.Job.Fields.Contains(field) || (Sheet.ActiveJob == "villager" && Sheet.Trade == field)) ? Rank + 2 : 0;

    public bool Has(string skill) => Sheet.Job.Skills.Contains(skill);

    public CharacterSheet WithHitPoints(int value) => Sheet with { MissingHitPoints = Math.Max(0, MaxHitPoints - value) };
}
