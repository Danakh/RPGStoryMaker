using Rpg.Localization;
using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw.Characters;

/// <summary>An option bought with bonus points (RULES.md, 13): on the scale of levels (1, 3, 7, 15, 31, 63) or at a fixed cost per point.</summary>
/// <param name="Levels">Highest level on the scale; 0 for a fixed cost.</param>
/// <param name="Cost">Fixed cost of one point (or of the option when <paramref name="Most"/> is 1).</param>
/// <param name="Most">Most points of a fixed-cost option.</param>
public sealed record IsekaiOption(string Id, LocalizedText Name, int Levels = 0, int Cost = 1, int Most = 1, string? Requires = null)
{
    public int CostOf(int level) => Levels > 0 ? (1 << level) - 1 : Cost * level;
    public int Maximum => Levels > 0 ? Levels : Most;
}

/// <summary>Part II, isekai mode (RULES.md, 12 to 14): only for the hero, only when they come from our world.</summary>
public static class Isekai
{
    public const int ResetCost = 1, RumorQuestions = 3, RumorWanted = 6, RumorTemple = 10;

    public const string AdditionalJobs = "additional-jobs", GreaterGain = "greater-gain", LowerNeed = "lower-need", ManaFlow = "mana-flow", CriticalEdge = "critical-edge",
        BuyingDiscount = "buying-discount", SellingBonus = "selling-bonus", Crystallization = "crystallization",
        Appraisal = "appraisal", JobSetting = "job-setting", PartySharing = "party-sharing", PartyJobSetting = "party-job-setting", ShortChant = "short-chant",
        SilentCasting = "silent-casting", ReserveHp = "reserve-hp", ReserveMp = "reserve-mp", Warp = "warp", AttributePrefix = "attribute-",
        Starfall = "starfall", StellarBurst = "stellar-burst", TotalRelease = "total-release", LawOf99 = "law-of-99", EquipmentPrefix = "bonus-", BonusRing = "bonus-ring";

    /// <summary>Bonus equipment: one option per slot, on the scale of levels; the item is of a Tier equal to its level.</summary>
    public static string EquipmentOption(string slot) => EquipmentPrefix + slot switch { Slots.OffHand => "off-hand", _ => slot };
    public static string? SlotOf(string option) => Slots.All.Select(s => s.Id).FirstOrDefault(s => EquipmentOption(s) == option);

    /// <summary>The item a bonus slot makes appear: the weapon of the shape asked ("long-sword" by default), the ring at accessory level 2, else the first of that Tier.</summary>
    public static ItemDefinition? EquipmentItem(string slot, int level, string? shape)
    {
        if (slot == Slots.Accessory && level == 2)
            return Catalog.Instance.Item(BonusRing);
        var fitting = Catalog.Instance.Items.Where(i => i.BodySlot == slot && i.Tier == level && i.Id != BonusRing).ToList();
        return slot == Slots.Weapon ? fitting.FirstOrDefault(i => i.Id.EndsWith("-" + (string.IsNullOrWhiteSpace(shape) ? "long-sword" : shape.Trim().ToLowerInvariant().Replace(' ', '-')), StringComparison.Ordinal))
            : fitting.FirstOrDefault();
    }

    /// <summary>The bonus weapon of level 5 or 6: five or nine times the dice, Defense and level gap ignored, HP (and MP) back on each hit.</summary>
    public static int MightyWeapon(CharacterSheet sheet) => sheet.Weapon is { } weapon && sheet.BonusItems.Contains(weapon.Id) && sheet.Level(EquipmentOption(Slots.Weapon)) is >= 5 and var level ? level : 0;

    /// <summary>MP of a bonus spell at this Rank; null: all of it (Total Release).</summary>
    public static int? SpellCost(string spell, int rank) => spell switch { Starfall => 20 + 5 * rank, StellarBurst => 40 + 10 * rank, LawOf99 => 10, _ => null };

    private static readonly int[] Factors = [1, 2, 3, 5, 10, 20, 40], FlowPerTurn = [0, 1, 2, 3, 5, 10, 20], Percent = [0, 10, 15, 20, 25, 30, 35];

    public static IReadOnlyList<IsekaiOption> Options { get; } =
    [
        new(AdditionalJobs, new("Classes supplémentaires", "Additional Jobs"), Levels: 6, Requires: JobSetting),
        new(GreaterGain, new("Gain accru", "Greater Gain"), Levels: 6),
        new(LowerNeed, new("Besoin réduit", "Lower Need"), Levels: 6),
        new(ManaFlow, new("Flux de mana", "Mana Flow"), Levels: 6),
        new(CriticalEdge, new("Tranchant critique", "Critical Edge"), Levels: 5),
        new(BuyingDiscount, new("Remise à l'achat", "Buying Discount"), Levels: 6),
        new(SellingBonus, new("Prime à la vente", "Selling Bonus"), Levels: 6),
        new(Crystallization, new("Cristallisation", "Crystallization"), Levels: 6),
        new(Appraisal, new("Évaluation", "Appraisal")),
        new(JobSetting, new("Réglage de classe", "Job Setting")),
        new(PartySharing, new("Partage au groupe", "Party Sharing")),
        new(PartyJobSetting, new("Réglage de classe du groupe", "Party Job Setting"), Cost: 2, Requires: PartySharing),
        new(ShortChant, new("Incantation courte", "Short Chant")),
        new(SilentCasting, new("Incantation silencieuse", "Silent Casting"), Cost: 2, Requires: ShortChant),
        .. Enum.GetValues<Stat>().Select(s => new IsekaiOption(AttributePrefix + s.ToString().ToLowerInvariant(), LocalizedText.Create(l => l.Pick("Attribut ", "Attribute ") + Terms.Name(s)[l]), Most: 5)),
        new(ReserveHp, new("Réserve de PV", "Reserve HP"), Most: 99),
        new(ReserveMp, new("Réserve de PM", "Reserve MP"), Most: 99),
        new(Warp, new("Téléportation", "Warp")),
        new(Starfall, new("Chute d'étoiles", "Starfall")),
        new(StellarBurst, new("Éclat stellaire", "Stellar Burst")),
        new(TotalRelease, new("Libération totale", "Total Release")),
        new(LawOf99, new("Loi des 99", "Law of 99")),
        .. Slots.All.Select(s => new IsekaiOption(EquipmentOption(s.Id), LocalizedText.Create(l => l.Pick("Équipement bonus : ", "Bonus equipment: ") + s.Name[l]), Levels: 6)),
    ];

    /// <summary>What the options cost, as the status shows it: one scale for those with levels, then the others by price.</summary>
    public static LocalizedText Prices { get; } = LocalizedText.Create(l =>
    {
        var levelled = Options.Where(o => o.Levels > 0).ToList();
        var scale = string.Join(", ", Enumerable.Range(1, levelled.Max(o => o.Levels)).Select(n => $"{levelled[0].CostOf(n)}"));
        return l.Pick($"Options à niveaux, {scale} points en tout pour un niveau 1, 2, 3… : ", $"Options with levels, {scale} points in all for level 1, 2, 3…: ")
            + string.Join(", ", levelled.Select(o => $"{o.Name[l]} (max. {o.Levels})"))
            + string.Concat(Options.Where(o => o.Levels == 0).GroupBy(o => o.Cost).OrderBy(g => g.Key).Select(g => l.Pick($"; à {g.Key} par niveau : ", $"; at {g.Key} per level: ") + string.Join(", ", g.Select(o => o.Name[l]))));
    });

    public static IsekaiOption? Find(string? id) => Options.FirstOrDefault(o => o.Id == id?.Trim().ToLowerInvariant() || Terms.Same(id, o.Name));

    /// <summary>The points of a hero from our world: the same at every level.</summary>
    public const int Points = 40;

    /// <summary>Points left; never below 0, since an old save may hold more options than the points now pay for.</summary>
    public static int Free(CharacterSheet sheet) => Math.Max(0, Points - Spent(sheet.Bonus));

    public static int Spent(IReadOnlyDictionary<string, int> options) => ResetCost + options.Sum(o => Find(o.Key) is { } option ? option.CostOf(o.Value) : 0);

    /// <summary>The level of an option the hero holds, 0 for anyone else than a hero from our world.</summary>
    public static int Level(this CharacterSheet sheet, string option) => sheet.Isekai && sheet.Bonus.TryGetValue(option, out int level) ? level : 0;

    public static int GainFactor(CharacterSheet sheet) => Factors[sheet.Level(GreaterGain)];

    /// <summary>The XP a member receives: Greater Gain for the hero, and for the others with Party Sharing.</summary>
    public static int Gain(CharacterSheet member, CharacterSheet? hero, int experience) =>
        experience * (member.Isekai ? GainFactor(member) : hero is not null && hero.Level(PartySharing) > 0 ? GainFactor(hero) : 1);
    public static int NeedDivisor(CharacterSheet sheet) => Factors[sheet.Level(LowerNeed)];
    public static int FlowFactor(CharacterSheet sheet) => Factors[sheet.Level(ManaFlow)];
    public static int FlowEachTurn(CharacterSheet sheet) => FlowPerTurn[sheet.Level(ManaFlow)];
    public static int CrystalFactor(CharacterSheet sheet) => 1 << sheet.Level(Crystallization);
    public static int Discount(CharacterSheet sheet) => Percent[sheet.Level(BuyingDiscount)];
    public static int SellingPercent(CharacterSheet sheet) => Percent[sheet.Level(SellingBonus)];

    /// <summary>What a level of an option on the scale is worth, for the glossary; null: nothing (no item of that Tier for the slot).</summary>
    public static LocalizedText? EffectAt(IsekaiOption option, int level) => option.Id switch
    {
        AdditionalJobs => new($"{level + 1} classes actives", $"{level + 1} active jobs"),
        GreaterGain => new($"PX reçus × {Factors[level]}", $"XP received × {Factors[level]}"),
        LowerNeed => new($"PX demandés ÷ {Factors[level]}", $"XP needed ÷ {Factors[level]}"),
        ManaFlow => new($"PM d'une pause × {Factors[level]} ; {FlowPerTurn[level]} PM à la fin de chacun de vos tours de combat", $"MP of a pause × {Factors[level]}; {FlowPerTurn[level]} MP at the end of each of your turns in a fight"),
        CriticalEdge => new($"Coup critique à partir de {18 - level}", $"Critical hit on {18 - level} or more"),
        BuyingDiscount or SellingBonus => new($"{Percent[level]} %", $"{Percent[level]}%"),
        Crystallization => LocalizedText.Invariant($"Charges × {1 << level}"),
        _ when SlotOf(option.Id) is { } slot => (slot, level) switch
        {
            (Slots.Weapon, <= 4) => new($"Une arme de Palier {level}, de la forme voulue", $"A weapon of Tier {level}, of the shape you want"),
            (Slots.Weapon, 5) => new("Une arme de Palier 5, cinq fois plus de dés d'arme ; ignore la Défense et l'écart de niveau ; chaque coup rend 1 PV par Rang et interrompt les incantations", "A weapon of Tier 5, five times the weapon dice; ignores Defense and the level gap; each hit recovers 1 HP per Rank and interrupts chants"),
            (Slots.Weapon, _) => new("La même, de Palier 6, avec neuf fois plus de dés ; chaque coup rend aussi 1 PM par Rang", "The same, of Tier 6, with nine times the dice; each hit also recovers 1 MP per Rank"),
            (Slots.Accessory, 2) => LocalizedText.Create(l => Catalog.Instance.Item(BonusRing).Name[l] + l.Pick(" : + Rang aux dégâts, +1 en Force", ": + Rank to damage, +1 Strength")),
            (Slots.Feet, 3) => LocalizedText.Create(l => EquipmentItem(slot, level, null)!.Name[l] + l.Pick(" : +2 en Esquive et deux mouvements par tour, en combat seulement", ": +2 Evasion and two moves per turn, in a fight only")),
            _ => EquipmentItem(slot, level, null)?.Name,
        },
        _ => null,
    };

    /// <summary>"greater-gain 4, appraisal, attribute-str 2": the options and their levels, or why not.</summary>
    public static (IReadOnlyDictionary<string, int>? Options, LocalizedText? Error) Parse(string? text, int points)
    {
        var options = new Dictionary<string, int>();
        foreach (var part in (text ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var words = part.Split([' ', ':', '='], StringSplitOptions.RemoveEmptyEntries);
            int level = words.Length > 1 && int.TryParse(words[^1], out int n) ? n : 1;
            string name = string.Join(' ', words.Length > 1 && int.TryParse(words[^1], out _) ? words[..^1] : words);
            if (Find(name) is not { } option)
                return (null, LocalizedText.Create(l => l.Pick($"Option inconnue : « {name} ». Options : ", $"Unknown option: \"{name}\". Options: ") + string.Join(", ", Options.Select(o => o.Id))));
            if (level < 1 || level > option.Maximum)
                return (null, LocalizedText.Create(l => l.Pick($"{option.Name[l]} : de 1 à {option.Maximum}.", $"{option.Name[l]}: from 1 to {option.Maximum}.")));
            options[option.Id] = level;
        }
        foreach (var option in options.Keys.Select(Find).Where(o => o!.Requires is not null && !options.ContainsKey(o.Requires)))
            return (null, LocalizedText.Create(l => l.Pick($"{option!.Name[l]} demande {Find(option.Requires)!.Name[l]}.", $"{option!.Name[l]} requires {Find(option.Requires)!.Name[l]}.")));
        int spent = Spent(options);
        return spent > points ? (null, new($"{spent} points pour {points} (la Remise à zéro en coûte 1).", $"{spent} points for {points} (Character Reset costs 1).")) : (options, null);
    }

    public static LocalizedText Describe(IReadOnlyDictionary<string, int> options) => LocalizedText.Create(l => options.Count == 0 ? l.Pick("aucune option", "no option")
        : string.Join(", ", options.Select(o => Find(o.Key) is { } option ? option.Maximum > 1 ? $"{option.Name[l]} {o.Value}" : option.Name[l] : o.Key)));
}
