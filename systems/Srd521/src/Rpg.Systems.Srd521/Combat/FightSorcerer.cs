using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Sorcerer features in fights: Innate Sorcery, Font of Magic (converting spell slots and Sorcery Points), Metamagic options
/// applied to a cast, Dragon's Breath exhalations.
/// </summary>
public sealed partial class Fight
{
    /// <summary>Metamagic options: id, French and English names, Sorcery Point cost, words accepted in commands.</summary>
    public static IReadOnlyList<(string Id, LocalizedText Name, int Cost, string[] Words)> MetamagicOptions { get; } =
    [
        ("careful", new("Sort prévenant", "Careful Spell"), 1, ["prevenant", "careful"]),
        ("distant", new("Sort ample", "Distant Spell"), 1, ["ample", "distant"]),
        ("empowered", new("Sort renforcé", "Empowered Spell"), 1, ["renforce", "empowered"]),
        ("extended", new("Sort étendu", "Extended Spell"), 1, ["etendu", "extended"]),
        ("heightened", new("Sort intensifié", "Heightened Spell"), 2, ["intensifie", "heightened"]),
        ("quickened", new("Sort accéléré", "Quickened Spell"), 2, ["accelere", "quickened"]),
        ("seeking", new("Sort chercheur", "Seeking Spell"), 1, ["chercheur", "seeking"]),
        ("subtle", new("Sort subtil", "Subtle Spell"), 1, ["subtil", "subtle"]),
        ("transmuted", new("Sort transmuté", "Transmuted Spell"), 1, ["transmute", "transmuted"]),
        ("twinned", new("Sort jumeau", "Twinned Spell"), 1, ["jumeau", "twinned"]),
    ];

    /// <summary>Damage types of Chromatic Orb, Transmuted Spell and Dragon's Breath.</summary>
    private static readonly DamageType[] ElementalTypes =
        [DamageType.Acid, DamageType.Cold, DamageType.Fire, DamageType.Lightning, DamageType.Poison, DamageType.Thunder];

    // Metamagic of the spell being cast.
    private int _empowerDice;
    private bool _seeking;
    private bool _heightened;
    private bool _twinned;
    private bool _transmuted;

    /// <summary>
    /// The Metamagic option the automatic turn adds to a spell cast with a slot: Empowered Spell on a damaging spell, while at least two
    /// Sorcery Points would remain for Font of Magic or another spell (Arcane Apotheosis, level 20: this turn's free option
    /// makes it worth using even with fewer points left); null otherwise.
    /// </summary>
    internal string? AutomaticMetamagic(string spellId)
    {
        if (!Stats().Metamagic.Contains("empowered") || (RemainingSorceryPoints < 2 && !ArcaneApotheosisAvailable()) || Spellcasting.Find(_catalog, spellId) is not { } spell)
            return null;
        return spell.Effect is SpellAttackEffect or SpellSaveEffect { Damage: not null } or SpellMissilesEffect or SpellRaysEffect ? "empowered" : null;
    }

    /// <summary>Sorcery Points left, 0 without the feature.</summary>
    public int RemainingSorceryPoints => Stats().SorceryPoints is { } points ? Stats().RemainingUses(points) : 0;

    /// <summary>Checks a Metamagic option for <paramref name="spell"/>; returns it (null when none is asked).</summary>
    private (string Id, LocalizedText Name, int Cost, string[] Words)? CheckMetamagic(SpellDefinition spell, string? metamagic)
    {
        if (metamagic is null)
            return null;
        var option = MetamagicOptions.FirstOrDefault(o => o.Id == metamagic);
        if (option.Id is null)
            throw new LocalizedException($"Option de Métamagie inconnue : « {metamagic} ».", $"Unknown Metamagic option: \"{metamagic}\".");
        if (!Stats().Metamagic.Contains(option.Id))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Vous ne connaissez pas {option.Name[l]}.", $"You don’t know {option.Name[l]}.")));
        if (RemainingSorceryPoints < option.Cost)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{option.Name[l]} coûte {option.Cost} point(s) de Sorcellerie.", $"{option.Name[l]} costs {option.Cost} Sorcery Point(s).")));
        bool applies = option.Id switch
        {
            "quickened" => spell.CastingTime == SpellCastingTime.Action,
            "distant" => spell.RangeFeet is not null,
            "heightened" or "careful" => spell.Effect is SpellSaveEffect,
            "empowered" => spell.Effect is SpellAttackEffect or SpellSaveEffect { Damage: not null } or SpellMissilesEffect or SpellRaysEffect,
            "seeking" => spell.Effect is SpellAttackEffect or SpellRaysEffect,
            "twinned" => spell.Upcast?.Targets > 0,
            "transmuted" => spell.Effect is SpellAttackEffect a ? ElementalTypes.Contains(a.DamageType)
                : spell.Effect is SpellSaveEffect { DamageType: { } t } ? ElementalTypes.Contains(t)
                : spell.Effect is SpellRaysEffect r && ElementalTypes.Contains(r.DamageType),
            "extended" => !spell.Duration.English.StartsWith("Instantaneous", StringComparison.Ordinal),
            _ => true,
        };
        if (!applies)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{option.Name[l]} ne s’applique pas à {spell.Name[l]}.", $"{option.Name[l]} doesn’t apply to {spell.Name[l]}.")));
        return option;
    }

    /// <summary>Arcane Apotheosis (level 20): one Metamagic option per turn costs no Sorcery Points, while Innate Sorcery is active.</summary>
    private bool ArcaneApotheosisAvailable() =>
        Actor.InnateSorcery && Stats().ArcaneApotheosisSource is not null && Actor.ArcaneApotheosisTurn != _turnCounter;

    /// <summary>Spends the Metamagic option (free once per turn with Arcane Apotheosis) and sets what it changes for this cast.</summary>
    private void ApplyMetamagic(Combatant pc, SpellDefinition spell, (string Id, LocalizedText Name, int Cost, string[] Words) option)
    {
        bool free = ArcaneApotheosisAvailable();
        if (free)
            pc.ArcaneApotheosisTurn = _turnCounter;
        else
            ActorSheet = ActorSheet.WithExpendedUse(CharacterStats.SorceryPointsId, option.Cost);
        switch (option.Id)
        {
            case "empowered": _empowerDice = Math.Max(1, Stats().AbilityModifier(Ability.Charisma)); break;
            case "seeking": _seeking = true; break;
            case "heightened": _heightened = true; break;
            case "twinned": _twinned = true; break;
            case "transmuted": _transmuted = true; break;
            case "extended" when spell.Concentration: pc.ExtendedConcentration = true; break;
        }
        Say(LocalizedText.Create(l => l.Pick(
            $"  Métamagie : {option.Name[l]}" + (free ? " (gratuite : Apothéose arcanique)." : $" ({option.Cost} point(s) de Sorcellerie)."),
            $"  Metamagic: {option.Name[l]}" + (free ? " (free: Arcane Apotheosis)." : $" ({option.Cost} Sorcery Point(s)).") )));
    }

    private void ClearMetamagic()
    {
        _empowerDice = 0;
        _seeking = _heightened = _twinned = _transmuted = false;
    }

    /// <summary>The damage type an elemental choice deals best against <paramref name="target"/> (Chromatic Orb, Transmuted Spell).</summary>
    private DamageType BestElement(Combatant target, DamageType current) =>
        ElementalTypes.OrderByDescending(t => DefenseFactor(target, t)).ThenBy(t => t == current ? 0 : 1).First();

    /// <summary>Empowered Spell: the lowest damage dice below average are rolled again (up to the Charisma modifier).</summary>
    private List<int> Empower(List<int> values, int sides)
    {
        if (_empowerDice <= 0)
            return values;
        int left = _empowerDice;
        _empowerDice = 0;
        foreach (int i in Enumerable.Range(0, values.Count).OrderBy(i => values[i]).ToList())
        {
            if (left == 0 || values[i] > sides / 2)
                break;
            values[i] = _random.NextInt(1, sides);
            left--;
        }
        return values;
    }

    // ───────────── Innate Sorcery ─────────────

    public int RemainingInnateSorcery => Stats().InnateSorcery is { } feature ? Stats().RemainingUses(feature) : 0;

    public LocalizedText? CanInnateSorcery() => Try(() =>
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer || Stats().InnateSorcery is null)
            throw new LocalizedException("Aptitude Sorcellerie innée absente.", "No Innate Sorcery feature.");
        if (c.InnateSorcery)
            throw new LocalizedException("Sorcellerie innée est déjà active.", "Innate Sorcery is already active.");
        if (RemainingInnateSorcery == 0 && !(Stats().SorceryIncarnateSource is not null && RemainingSorceryPoints >= 2))
            throw new LocalizedException("Plus d’utilisation de Sorcellerie innée (Repos long nécessaire).", "No Innate Sorcery use left (Long Rest needed).");
        if (c.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
    });

    /// <summary>Innate Sorcery (Bonus Action, 1 minute): +1 to the save DC of Sorcerer spells, Advantage on their attack rolls.</summary>
    public void InnateSorcery()
    {
        if (CanInnateSorcery() is { } error)
            throw new LocalizedException(error);
        var c = Current;
        c.BonusActionUsed = true;
        c.InnateSorcery = true;
        // Sorcery Incarnate: with no use left, 2 Sorcery Points pay for it.
        ActorSheet = RemainingInnateSorcery == 0
            ? ActorSheet.WithExpendedUse(CharacterStats.SorceryPointsId, 2)
            : ActorSheet.WithExpendedUse(CharacterStats.InnateSorceryId);
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} — Sorcellerie innée : DD des sorts d’Ensorceleur +1, Avantage à leurs jets d’attaque (1 minute).",
            $"{c.Name[l]} — Innate Sorcery: Sorcerer spell save DC +1, Advantage on their attack rolls (1 minute).")));
    }

    /// <summary>Whether Innate Sorcery strengthens <paramref name="known"/> (a Sorcerer spell).</summary>
    private bool InnateFor(CharacterSpell known) =>
        Actor.InnateSorcery && known.Spell.Lists.Contains("sorcerer") && Stats().SpellcastingAbilities.GetValueOrDefault("sorcerer") == known.Ability
        && Stats().SpellcastingAbilities.ContainsKey("sorcerer");

    // ───────────── Font of Magic ─────────────

    /// <summary>Sorcery Point cost of creating a spell slot, by slot level, and the minimum Sorcerer level.</summary>
    private static readonly Dictionary<int, (int Cost, int Level)> SlotCreation = new() { [1] = (2, 2), [2] = (3, 3), [3] = (5, 5), [4] = (6, 7), [5] = (7, 9) };

    /// <summary>Font of Magic: expends a spell slot of <paramref name="level"/> to regain that many Sorcery Points (no action).</summary>
    public void ConvertSlot(int level)
    {
        EnsureNotOver();
        var stats = Stats();
        if (stats.SorceryPoints is not { } points)
            throw new LocalizedException("Aptitude Réserve arcanique absente.", "No Font of Magic feature.");
        if (stats.RemainingSlots(level) == 0)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Aucun emplacement du niveau {level} disponible.", $"No level {level} spell slot left.")));
        int regained = Math.Min(level, ActorSheet.ExpendedUses.GetValueOrDefault(points.Id));
        if (regained == 0)
            throw new LocalizedException("Vos points de Sorcellerie sont déjà au maximum.", "Your Sorcery Points are already at their maximum.");
        ActorSheet = ActorSheet.WithExpendedUse(CharacterStats.SpellSlotId(level)).WithExpendedUse(points.Id, -regained);
        Say(LocalizedText.Create(l => l.Pick($"{Actor.Name[l]} — Réserve arcanique : un emplacement du niveau {level} devient {regained} point(s) de Sorcellerie ({RemainingSorceryPoints}).",
            $"{Actor.Name[l]} — Font of Magic: a level {level} spell slot becomes {regained} Sorcery Point(s) ({RemainingSorceryPoints}).")));
    }

    /// <summary>Font of Magic (Bonus Action): Sorcery Points become an expended spell slot of <paramref name="level"/> again.</summary>
    public void CreateSlot(int level)
    {
        EnsureCanAct();
        var c = Current;
        var stats = Stats();
        if (!c.IsPlayer || stats.SorceryPoints is null)
            throw new LocalizedException("Aptitude Réserve arcanique absente.", "No Font of Magic feature.");
        if (!SlotCreation.TryGetValue(level, out var rule) || stats.ClassLevel("sorcerer") < rule.Level || level > stats.SpellSlots.Count)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Impossible de créer un emplacement du niveau {level}.", $"Cannot create a level {level} spell slot.")));
        if (RemainingSorceryPoints < rule.Cost)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Il faut {rule.Cost} points de Sorcellerie.", $"{rule.Cost} Sorcery Points are needed.")));
        if (ActorSheet.ExpendedUses.GetValueOrDefault(CharacterStats.SpellSlotId(level)) == 0)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Aucun emplacement du niveau {level} dépensé.", $"No level {level} spell slot is expended.")));
        if (c.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
        c.BonusActionUsed = true;
        ActorSheet = ActorSheet.WithExpendedUse(CharacterStats.SorceryPointsId, rule.Cost).WithExpendedUse(CharacterStats.SpellSlotId(level), -1);
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} — Réserve arcanique : {rule.Cost} points de Sorcellerie deviennent un emplacement du niveau {level} (action Bonus).",
            $"{c.Name[l]} — Font of Magic: {rule.Cost} Sorcery Points become a level {level} spell slot (Bonus Action).")));
    }

    // ───────────── Dragon's Breath ─────────────

    public LocalizedText? CanDragonsBreath() => Try(() =>
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer || !HasEffect("dragons-breath"))
            throw new LocalizedException("Aucun Souffle du dragon en cours.", "No Dragon’s Breath in effect.");
        if (c.ActionUsed)
            throw new LocalizedException("L’action de ce tour est déjà utilisée.", "This turn’s action is already used.");
        if (c.SurgeUsed)
            throw new LocalizedException("L’action donnée par Fougue ne peut pas être l’action Magie.", "The action given by Action Surge cannot be the Magic action.");
        if (!Enemies.Any(e => !e.Dead && RangeOf(e) == CombatRange.Melee))
            throw new LocalizedException("Aucun adversaire dans le cône de 4,50 m.", "No enemy in the 15-foot Cone.");
    });

    /// <summary>Dragon's Breath (Magic action): a 15-foot Cone (the melee band), Dexterity save, 3d6 of an elemental type, half on a success.</summary>
    public void DragonsBreath()
    {
        if (CanDragonsBreath() is { } error)
            throw new LocalizedException(error);
        var pc = Current;
        pc.ActionUsed = true;
        pc.AttacksLeft = 0;
        var known = Stats().Spells.First(s => s.Spell.Id == "dragons-breath");
        var spell = known.Spell;
        var targets = Enemies.Where(e => !e.Dead && RangeOf(e) == CombatRange.Melee).ToList();
        var type = BestElement(targets[0], DamageType.Fire);
        var dice = DiceExpression.Parse(SpellUpcast.AddDice("3d6", spell.Upcast?.Dice, Spellcasting.ExtraLevels(ActorSheet, spell)));
        var (value, text) = RollDamage(dice, critical: false, greatWeapon: false);
        int dc = Stats().SpellSaveDc(known.Ability) + (InnateFor(known) ? 1 : 0);
        Say(LocalizedText.Create(l => l.Pick($"{pc.Name[l]} exhale son Souffle du dragon ({RulesText.Name(type)[l]}).", $"{pc.Name[l]} exhales their Dragon’s Breath ({RulesText.Name(type)[l]}).")));
        foreach (var t in targets)
        {
            if (t.Dead)
                continue;
            var save = RollSave(t, Ability.Dexterity, dc, null, magical: true);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(save, SaveLabel(t, Ability.Dexterity))[l]));
            bool failed = save.Success != true;
            int amount = failed ? value : value / 2;
            if (amount > 0)
                Damage(pc, SpellSource(spell, type), t, amount, type, critical: false, LocalizedText.Invariant(text + (failed ? "" : " / 2")));
        }
        CheckOutcome();
    }
}
