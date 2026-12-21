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
        int Effect(string key) => members.Max(m => m.Job.Effects.TryGetValue(key, out var size) ? Ranks.Effect(size, Ranks.Of(m.Level)) : ChosenEffect(m, key));
        int growth = sheet.Job.NoGrowth ? 0 : Ranks.Of(sheet.EarnedLevel) - 1;
        foreach (var stat in Enum.GetValues<Stat>())
        {
            int value = sheet.Attributes[stat] + Effect(stat.ToString().ToLowerInvariant());
            if (sheet.Job.Growth[0] == stat)
                value += growth;
            if (sheet.Job.Growth[1] == stat)
                value += growth / 2;
            if (stat == Stat.Int)
                value += 2 * Power("runaway-goat");
            if (sheet.Hungry && stat is Stat.Str or Stat.Vit)
                value -= 2;
            value += sheet.Level(Isekai.AttributePrefix + stat.ToString().ToLowerInvariant());
            if (stat == Stat.Str && sheet.Worn(Slots.Accessory)?.Id == Isekai.BonusRing)
                value++;
            _attributes[stat] = value;
        }
        MaxHitPoints = 10 + 3 * this[Stat.Vit] + 2 * sheet.EarnedLevel + 5 * Effect("hp") + 5 * sheet.Level(Isekai.ReserveHp);
        MaxMagicPoints = Math.Max(1, 5 + 2 * this[Stat.Spi] + sheet.EarnedLevel + 5 * Effect("mp") + 5 * sheet.Level(Isekai.ReserveMp));
    }

    public CharacterSheet Sheet { get; }

    /// <summary>
    /// The power of a monster card worn: 0 none, 1 the card, 2 with a Kobold card. The same power twice does not add up.
    /// </summary>
    /// <param name="weapon">True: in the weapon; false: in armor or an accessory; null: anywhere.</param>
    public int Power(string card, bool? weapon = null) => Sheet.Equipped.Values.Select(Catalog.Instance.Item)
        .Where(i => weapon is null || (i.Kind == ItemKind.Weapon) == weapon).SelectMany(i => i.Powers).Where(p => p.Card.Id == card).Select(p => p.Great ? 2 : 1).DefaultIfEmpty(0).Max();

    /// <summary>The element the weapon's card gives for 2 MP; null: none.</summary>
    public (Element Element, int Power)? WeaponElement => Sheet.Weapon?.Powers.Where(p => p.Card.Element is not null).Select(p => ((Element, int)?)(p.Card.Element!.Value, p.Great ? 2 : 1)).FirstOrDefault();

    /// <summary>Taken off the damage of an element by armor: 2 per Rank, twice as much with a Kobold card.</summary>
    public int Shelter(Element element) => Catalog.Instance.Cards.Where(c => c.Element == element).Select(c => 2 * Rank * Power(c.Id, weapon: false)).DefaultIfEmpty(0).Max();

    /// <summary>The accessory that breaks in its wearer's place; null: none.</summary>
    public ItemDefinition? SacrificeCharm => Sheet.Worn(Slots.Accessory) is { } worn && worn.Powers.Any(p => p.Card.Id == "green-caterpillar") ? worn : null;

    /// <summary>Added to the initiative roll.</summary>
    public int Swiftness => this[Stat.Agi] + 2 * Power("shaggy-ox");

    /// <summary>Half the Rank rounded up, or a whole multiple of it with a Kobold card: what a hit gives back.</summary>
    public int Drained(string card, int great) => Power(card, weapon: true) switch { 0 => 0, 1 => (Rank + 1) / 2, _ => great * Rank };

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

    public int Evasion => 8 + this[Stat.Agi] + CombatRank + (Sheet.Worn(Slots.OffHand) is { Kind: ItemKind.Shield } ? 1 : 0) + Power("cave-bat") + (Power("shaggy-ox") == 2 ? 1 : 0)
        - (Sheet.Worn(Slots.Body)?.Weight switch { ArmorWeight.Medium => 1, ArmorWeight.Heavy => 3, _ => 0 })
        + (Sheet.Worn(Slots.Feet) is { } boots && Sheet.BonusItems.Contains(boots.Id) && Sheet.Level(Isekai.EquipmentOption(Slots.Feet)) == 3 ? 2 : 0);

    public int Defense => (Sheet.Worn(Slots.Body) is { } armor ? armor.Tier * (1 + (int)armor.Weight) : 0)
        + (new[] { Slots.Head, Slots.Hands, Slots.Feet }.Any(s => Sheet.Worn(s) is not null) ? 1 : 0)
        + (Sheet.Worn(Slots.OffHand) is { Tower: true } tower ? tower.Tier : 0);

    /// <summary>Natural total from which a weapon attack is a critical hit.</summary>
    public int CriticalFrom => Math.Min(Has("killer-instinct") ? 17 : 18, Sheet.Level(Isekai.CriticalEdge) is > 0 and var edge ? 18 - edge : 18);

    /// <summary>
    /// Weapon dice: the Combat Rank, and half as many again for each of the <paramref name="halves"/> a skill adds, rounded up. A
    /// hunter's passive skill adds one against their prey.
    /// </summary>
    public int WeaponDice(int halves, MonsterKind? prey) => (CombatRank * (2 + halves
        + (Has("sea-hunter") && prey == MonsterKind.Aquatic ? 1 : 0) + (Has("forest-hunter") && prey is (MonsterKind.Plant or MonsterKind.Insect) ? 1 : 0)) + 1) / 2;

    /// <summary>The second two-handed weapon of a Double Grip, as if it were in the first hand; null: none.</summary>
    public CharacterStats? OffHandWeapon(IEnumerable<CharacterSheet>? party) => Sheet.Worn(Slots.OffHand) is { Kind: ItemKind.Weapon } second
        ? new(Sheet with { Equipped = new Dictionary<string, string> { [Slots.Weapon] = second.Id } }, party) : null;

    /// <summary>Weapon die: bare hands are worth a d4.</summary>
    public int WeaponDie => Sheet.Weapon?.Die ?? 4;

    public int DamageBonus => this[Sheet.Weapon is { Ranged: true } ? Stat.Dex : Stat.Str] + 2 * (Sheet.Weapon?.Tier ?? 0) + Rank * Power("cyclops")
        + (Sheet.Worn(Slots.Accessory)?.Id == Isekai.BonusRing ? Rank : 0);

    /// <summary>Taken off a weapon's or a monster's blow by a Slime card: 1 per 2 Ranks, rounded up, twice as much with a Kobold card.</summary>
    public int Cushion => (Rank + 1) / 2 * Power("moss-slime");

    /// <summary>What a staff adds to spells and healing.</summary>
    public int StaffTier => Sheet.Weapon is { Weapon: "staff" } staff ? staff.Tier : 0;

    /// <summary>Rank + 2 when the active job covers the field (or a Villager's own trade does).</summary>
    public int Aptitude(string? field) => field is not null && (Sheet.Job.Fields.Contains(field) || (Sheet.ActiveJob == "villager" && Sheet.Trade == field)) ? Rank + 2 : 0;

    public bool Has(string skill) => Sheet.Job.Skills.Contains(skill) || (Sheet.ChosenSkill == skill && Sheet.Job.Skills.Contains("skill-setting"));

    /// <summary>The Jobless's Effect Setting: one effect of an unlocked job, at the Rank of that job.</summary>
    private static int ChosenEffect(CharacterSheet member, string key)
    {
        if (!member.Job.Skills.Contains("effect-setting") || member.ChosenEffect?.Split(':') is not [var job, var effect] || effect != key
            || Catalog.Instance.Jobs.FirstOrDefault(j => j.Id == job) is not { } source || !source.Effects.TryGetValue(key, out var size))
            return 0;
        return Ranks.Effect(size, Ranks.Of(member.Jobs.TryGetValue(job, out var held) ? held.Level : 1));
    }

    /// <summary>Without an Item Box, what a bag holds (ours): so many kinds of item, so many of each.</summary>
    public const int BagBoxes = 5, BagPerBox = 10;

    /// <summary>
    /// Where the character keeps what they carry (RULES.md, 4.6): an Explorer of level N has N boxes of N identical items, the other
    /// jobs with an Item Box its fixed size, the others a bag.
    /// </summary>
    public (int Boxes, int PerBox) ItemBox => !Has("item-box") ? (BagBoxes, BagPerBox)
        : Sheet.Job.ItemBox is { } size ? (size, size) : (Sheet.Level, Sheet.Level);

    /// <summary>Boxes taken by what the character carries and does not wear.</summary>
    public int BoxesUsed => Carried.Sum(i => (i.Value + ItemBox.PerBox - 1) / ItemBox.PerBox);

    private IEnumerable<KeyValuePair<string, int>> Carried => Sheet.Items.Select(i => KeyValuePair.Create(i.Key, i.Value - Sheet.CountWorn(i.Key))).Where(i => i.Value > 0);

    /// <summary>How many more of this item fit.</summary>
    public int Room(string item)
    {
        var (boxes, perBox) = ItemBox;
        int had = Carried.Where(i => i.Key == item).Sum(i => i.Value), others = BoxesUsed - (had + perBox - 1) / perBox;
        return Math.Max(0, (boxes - others) * perBox - had);
    }

    public CharacterSheet WithHitPoints(int value) => Sheet with { MissingHitPoints = Math.Max(0, MaxHitPoints - value) };
}
