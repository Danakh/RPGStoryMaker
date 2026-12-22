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
        // Each active job brings its own effects, at its own Rank (RULES.md, 4.1 and 13.6).
        int Effect(string key) => members.Max(m => m.ActiveJobIds.Select(id => Catalog.Instance.Job(id).Effects.TryGetValue(key, out var size) ? Ranks.Effect(size, Ranks.Of(m.Jobs[id].Level)) : 0)
            .Append(ChosenEffect(m, key)).Max());
        foreach (var stat in Enum.GetValues<Stat>())
        {
            int value = sheet.Attributes[stat] + Effect(stat.ToString().ToLowerInvariant());
            // Only the best growth among the active jobs counts.
            value += sheet.ActiveJobIds.Select(id => Growth(sheet, id, stat)).Max();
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

    /// <summary>Two changes of row a turn (in formation, the only fights where moves are counted): the Ox card, bonus boots of level 3.</summary>
    public bool MovesTwice => Power("shaggy-ox") > 0 || BonusBoots;

    private bool BonusBoots => Sheet.Worn(Slots.Feet) is { } boots && Sheet.BonusItems.Contains(boots.Id) && Sheet.Level(Isekai.EquipmentOption(Slots.Feet)) == 3;

    /// <summary>Added to the initiative roll.</summary>
    public int Swiftness => this[Stat.Agi] + 2 * Power("shaggy-ox");

    /// <summary>Half the Rank rounded up, or a whole multiple of it with a Kobold card: what a hit gives back.</summary>
    public int Drained(string card, int great) => Power(card, weapon: true) switch { 0 => 0, 1 => (Rank + 1) / 2, _ => great * Rank };

    public int this[Stat stat] => _attributes[stat];

    public int Rank => Ranks.Of(Sheet.Level);

    /// <summary>The Rank, or half of it rounded up in a civilian job.</summary>
    public int CombatRank => Sheet.ActiveJobIds.Select(id => Ranks.Of(Sheet.Jobs[id].Level) is var rank && Catalog.Instance.Job(id).Civilian ? (rank + 1) / 2 : rank).Max();

    public int MaxHitPoints { get; }
    public int MaxMagicPoints { get; }

    /// <summary>At least 1 outside a fight, for a living character: someone brought down is put back on their feet when it ends.</summary>
    public int HitPoints => Sheet.Dead ? 0 : Math.Max(1, MaxHitPoints - Sheet.MissingHitPoints);
    public int MagicPoints => Math.Max(0, MaxMagicPoints - Sheet.MissingMagicPoints);

    /// <summary>Black despair: at exactly 0 MP, every attack and check is unfavorable, but for a Hermit's Serenity.</summary>
    public bool Despairs => MagicPoints == 0 && !Has("serenity");

    public int Accuracy => this[Stat.Dex] + CombatRank + (Sheet.Weapon?.Accuracy ?? 0);

    public int Evasion => 8 + this[Stat.Agi] + CombatRank + (Sheet.Worn(Slots.OffHand) is { Kind: ItemKind.Shield } ? 1 : 0) + Power("cave-bat") + (Power("shaggy-ox") == 2 ? 1 : 0)
        - (Sheet.Worn(Slots.Body)?.Weight switch { ArmorWeight.Medium => 1, ArmorWeight.Heavy => 3, _ => 0 })
        + (BonusBoots ? 2 : 0);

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

    /// <summary>A Hermit's Empty Hand: bare hands are a weapon.</summary>
    private bool EmptyHand => Sheet.Weapon is null && Has("empty-hand");

    /// <summary>Weapon die: bare hands are worth a d4, a d8 with Empty Hand.</summary>
    public int WeaponDie => Sheet.Weapon?.Die ?? (EmptyHand ? 8 : 4);

    private int WeaponTier => Sheet.Weapon?.Tier ?? (EmptyHand ? (Rank + 1) / 2 : 0);

    public int DamageBonus => this[Sheet.Weapon is { Ranged: true } ? Stat.Dex : Stat.Str] + 2 * WeaponTier + Rank * Power("cyclops")
        + (Sheet.Worn(Slots.Accessory)?.Id == Isekai.BonusRing ? Rank : 0);

    /// <summary>Taken off a weapon's or a monster's blow by a Slime card: 1 per 2 Ranks, rounded up, twice as much with a Kobold card.</summary>
    public int Cushion => (Rank + 1) / 2 * Power("moss-slime");

    /// <summary>What a staff adds to spells and healing.</summary>
    public int StaffTier => Sheet.Weapon is { Weapon: "staff" } staff ? staff.Tier : 0;

    /// <summary>What a job's growth gives to an attribute: +1 a Rank after the first for the first attribute, half as much for the second.</summary>
    private static int Growth(CharacterSheet sheet, string id, Stat stat)
    {
        var job = Catalog.Instance.Job(id);
        int growth = job.NoGrowth ? 0 : Ranks.Of(Math.Max(1, sheet.Jobs[id].Level - sheet.Jobs[id].Drugged)) - 1;
        return job.Growth[0] == stat ? growth : job.Growth[1] == stat ? growth / 2 : 0;
    }

    /// <summary>Rank + 2 when an active job covers the field (or a Villager's own trade does), at the Rank of that job.</summary>
    public int Aptitude(string? field) => field is null ? 0
        : Sheet.ActiveJobIds.Where(id => Catalog.Instance.Job(id).Fields.Contains(field) || (id == "villager" && Sheet.Trade == field)).Select(id => Ranks.Of(Sheet.Jobs[id].Level) + 2).DefaultIfEmpty(0).Max();

    public bool Has(string skill) => (Sheet.ExtraJobs.Count == 0 ? Sheet.Job.Skills.Contains(skill) : Sheet.ActiveJobs.Any(j => j.Skills.Contains(skill))) || (Sheet.ChosenSkill == skill && skill != "skill-setting" && Has("skill-setting"));

    /// <summary>The skills of every active job.</summary>
    public IEnumerable<string> Skills => Sheet.ActiveJobs.SelectMany(j => j.Skills).Distinct();

    /// <summary>The Jobless's Effect Setting: one effect of an unlocked job, at the Rank of that job.</summary>
    private static int ChosenEffect(CharacterSheet member, string key)
    {
        if (!member.ActiveJobs.Any(j => j.Skills.Contains("effect-setting")) || member.ChosenEffect?.Split(':') is not [var job, var effect] || effect != key
            || Catalog.Instance.Jobs.FirstOrDefault(j => j.Id == job) is not { } source || !source.Effects.TryGetValue(key, out var size))
            return 0;
        return Ranks.Effect(size, Ranks.Of(member.Jobs.TryGetValue(job, out var held) ? held.Level : 1));
    }

    /// <summary>What everyone's bag holds (ours): so many kinds of item, so many of each.</summary>
    public const int BagBoxes = 5, BagPerBox = 10;

    /// <summary>
    /// The Item Box, on top of the bag (RULES.md, 4.6): an Explorer of level N has N boxes of N identical items, the other jobs
    /// with an Item Box its fixed size, the others none (0, 0).
    /// </summary>
    public (int Boxes, int PerBox) ItemBox => !Has("item-box") ? (0, 0)
        : Sheet.ActiveJobIds.Where(id => Catalog.Instance.Job(id).Skills.Contains("item-box")).Select(id => Catalog.Instance.Job(id).ItemBoxAt(Sheet.Jobs[id].Level)).Max() is var size ? (size, size) : default;

    /// <summary>
    /// Places taken in the bag and in the Item Box by what the character carries and does not wear. More than <see cref="BagBoxes"/>
    /// in the bag: too loaded (gifts and purchases are never refused).
    /// </summary>
    public (int Bag, int Box) PlacesUsed => Pack(Carried.Select(i => i.Value));

    /// <summary>
    /// Fills the bag first, then moves to the Item Box, box by box, what frees the most of the bag (as much as possible of a pile
    /// when no box frees a place).
    /// </summary>
    private (int Bag, int Box) Pack(IEnumerable<int> quantities)
    {
        var (boxes, perBox) = ItemBox;
        var piles = quantities.ToList();
        static int Places(int quantity) => (quantity + BagPerBox - 1) / BagPerBox;
        int used = 0;
        while (used < boxes && piles.Sum(Places) > BagBoxes)
        {
            // The boxes it takes to free one place of the bag, the fewest first.
            var best = piles.Select((quantity, i) => (i, Boxes: (quantity - (Places(quantity) - 1) * BagPerBox + perBox - 1) / perBox, Quantity: quantity)).Where(p => p.Quantity > 0).MinBy(p => p.Boxes);
            int taken = Math.Min(best.Boxes, boxes - used);
            piles[best.i] = Math.Max(0, piles[best.i] - taken * perBox);
            used += taken;
        }
        return (piles.Sum(Places), used);
    }

    private IEnumerable<KeyValuePair<string, int>> Carried => Sheet.Items.Select(i => KeyValuePair.Create(i.Key, i.Value - Sheet.CountWorn(i.Key))).Where(i => i.Value > 0);

    /// <summary>How many more of this item fit.</summary>
    public int Room(string item)
    {
        var (boxes, perBox) = ItemBox;
        int had = Carried.Where(i => i.Key == item).Sum(i => i.Value);
        var others = Carried.Where(i => i.Key != item).Select(i => i.Value).ToList();
        // The more of it, the more places it takes: the largest quantity that still fits.
        int low = 0, high = BagBoxes * BagPerBox + boxes * perBox;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (Pack([.. others, had + middle]).Bag <= BagBoxes)
                low = middle;
            else
                high = middle - 1;
        }
        return low;
    }

    public CharacterSheet WithHitPoints(int value) => Sheet with { MissingHitPoints = Math.Max(0, MaxHitPoints - value) };
}
