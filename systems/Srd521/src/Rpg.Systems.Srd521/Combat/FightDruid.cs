using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Druid features in fights: Wild Shape (the Beast's Armor Class and stat block, read through `CreatureOf`; the character keeps their Hit Points
/// and gains Temporary Hit Points; no spells), Wild Resurgence and Land's Aid (Circle of the Land).
/// </summary>
public sealed partial class Fight
{
    /// <summary>Wild Shape uses left, 0 without the feature.</summary>
    public int RemainingWildShapes => Stats().WildShape is { } feature ? Stats().RemainingUses(feature) : 0;

    /// <summary>The Beast whose form the <see cref="Actor"/> has taken, or null.</summary>
    public MonsterDefinition? WildShapeBeast => Player is null ? null : WildShapeBeastOf(Actor);

    /// <summary>The Beast whose form a party character has taken, or null.</summary>
    public MonsterDefinition? WildShapeBeastOf(Combatant c) => c.WildShapeForm is { } id ? _catalog.Monsters.GetValueOrDefault(id) : null;

    /// <summary>Spends a Wild Shape use; with Wild Resurgence and none left, a spell slot gives one first. Throws when impossible.</summary>
    private void SpendWildShape()
    {
        var stats = Stats();
        if (stats.WildShape is not { } feature)
            throw new LocalizedException("Aptitude Forme sauvage absente.", "No Wild Shape feature.");
        if (stats.RemainingUses(feature) == 0)
        {
            int slot = Enumerable.Range(1, stats.SpellSlots.Count).FirstOrDefault(level => stats.RemainingSlots(level) > 0);
            if (!stats.WildResurgence || slot == 0)
                throw new LocalizedException("Plus d’utilisation de Forme sauvage (repos nécessaire).", "No Wild Shape use left (rest needed).");
            ActorSheet = ActorSheet.WithExpendedUse(CharacterStats.SpellSlotId(slot)).WithExpendedUse(feature.Id, -1);
            Say(LocalizedText.Create(l => l.Pick($"  Regain sauvage : un emplacement du niveau {slot} redonne une utilisation de Forme sauvage.",
                $"  Wild Resurgence: a level {slot} spell slot gives back a use of Wild Shape.")));
        }
        ActorSheet = ActorSheet.WithExpendedUse(feature.Id);
    }

    private bool CanSpendWildShape()
    {
        var stats = Stats();
        return stats.WildShape is { } feature
            && (stats.RemainingUses(feature) > 0 || (stats.WildResurgence && Enumerable.Range(1, stats.SpellSlots.Count).Any(level => stats.RemainingSlots(level) > 0)));
    }

    /// <summary>Null when the player character can take the form of <paramref name="formId"/> now (Bonus Action).</summary>
    public LocalizedText? CanWildShape(string formId) => Try(() => PrepareWildShape(formId));

    private MonsterDefinition PrepareWildShape(string formId)
    {
        EnsureCanAct();
        var c = Current;
        var stats = Stats();
        if (!c.IsPlayer || stats.WildShape is null)
            throw new LocalizedException("Aptitude Forme sauvage absente.", "No Wild Shape feature.");
        var key = RulesText.Normalize(formId);
        var beast = stats.WildShapeForms.Select(id => _catalog.Monsters[id])
            .FirstOrDefault(m => m.Id == formId || RulesText.Normalize(m.Name.French) == key || RulesText.Normalize(m.Name.English) == key)
            ?? throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Forme inconnue : « {formId} ». Formes connues : {string.Join(", ", stats.WildShapeForms.Select(id => _catalog.Monsters[id].Name[l]))}.",
                $"Unknown form: \"{formId}\". Known forms: {string.Join(", ", stats.WildShapeForms.Select(id => _catalog.Monsters[id].Name[l]))}.")));
        if (c.WildShapeForm == beast.Id)
            throw new LocalizedException("Vous avez déjà cette forme.", "You already have this form.");
        if (c.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
        if (!CanSpendWildShape())
            throw new LocalizedException("Plus d’utilisation de Forme sauvage (repos nécessaire).", "No Wild Shape use left (rest needed).");
        return beast;
    }

    /// <summary>Wild Shape (Bonus Action): the Beast's Armor Class, Speed and attacks; Temporary Hit Points equal to the Druid level.</summary>
    public void WildShape(string formId)
    {
        var beast = PrepareWildShape(formId);
        var c = Current;
        c.BonusActionUsed = true;
        SpendWildShape();
        int speedBefore = Speed(c);
        c.WildShapeForm = beast.Id;
        c.MovementLeft = Math.Max(0, c.MovementLeft + Speed(c) - speedBefore);
        c.TemporaryHitPoints = Math.Max(c.TemporaryHitPoints, Math.Max(1, Stats().ClassLevel("druid")));
        RefreshPlayerArmorClass();
        Say(LocalizedText.Create(l => l.Pick(
            $"{c.Name[l]} prend la forme d’un {beast.Name[l]} (Forme sauvage) : CA {c.ArmorClass}, Vitesse {RulesText.Distance(beast.Speed, l)}, {c.TemporaryHitPoints} PV temporaires ; pas de sorts.",
            $"{c.Name[l]} takes the form of a {beast.Name[l]} (Wild Shape): AC {c.ArmorClass}, Speed {RulesText.Distance(beast.Speed, l)}, {c.TemporaryHitPoints} Temporary Hit Points; no spells.")));
    }

    /// <summary>Null when the player character can leave their Wild Shape form (Bonus Action).</summary>
    public LocalizedText? CanLeaveWildShape() => Try(() =>
    {
        EnsureCanAct();
        if (!Current.IsPlayer || Current.WildShapeForm is null)
            throw new LocalizedException("Aucune Forme sauvage en cours.", "No Wild Shape form.");
        if (Current.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
    });

    /// <summary>Leaves the Wild Shape form (Bonus Action).</summary>
    public void LeaveWildShape()
    {
        if (CanLeaveWildShape() is { } error)
            throw new LocalizedException(error);
        Current.BonusActionUsed = true;
        EndWildShape(Current, new("action Bonus", "Bonus Action"));
    }

    /// <summary>The Wild Shape form of a party character ends (their choice, Incapacitated, 0 Hit Points).</summary>
    private void EndWildShape(Combatant c, LocalizedText why)
    {
        if (c.WildShapeForm is null)
            return;
        var beast = WildShapeBeastOf(c);
        c.WildShapeForm = null;
        As(c, RefreshPlayerArmorClass);
        Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} reprend sa forme ({why[l]}).", $"  {c.Name[l]} returns to their form ({why[l]}).")
            + (beast is null ? "" : "")));
    }

    /// <summary>Null when Land's Aid can be used now at <paramref name="targetId"/> (Magic action, a Wild Shape use).</summary>
    public LocalizedText? CanLandsAid(string? targetId) => Try(() => PrepareLandsAid(targetId));

    private Combatant PrepareLandsAid(string? targetId)
    {
        EnsureCanAct();
        var pc = Current;
        if (!pc.IsPlayer || Stats().LandsAidSource is null)
            throw new LocalizedException("Aptitude Aval de la terre absente.", "No Land’s Aid feature.");
        if (pc.ActionUsed)
            throw new LocalizedException("L’action de ce tour est déjà utilisée.", "This turn’s action is already used.");
        if (pc.SurgeUsed)
            throw new LocalizedException("L’action donnée par Fougue ne peut pas être l’action Magie.", "The action given by Action Surge cannot be the Magic action.");
        if (!CanSpendWildShape())
            throw new LocalizedException("Plus d’utilisation de Forme sauvage (repos nécessaire).", "No Wild Shape use left (rest needed).");
        var target = targetId is null ? Enemies.Where(e => !e.Dead).OrderBy(e => RangeOf(e)).FirstOrDefault() : Find(targetId);
        if (target is null || target.Dead || target.IsPlayer)
            throw new LocalizedException("Cible invalide.", "Invalid target.");
        if (RangeOf(target).Feet() > 60)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{target.Name[l]} est à plus de 18 m.", $"{target.Name[l]} is more than 60 feet away.")));
        return target;
    }

    /// <summary>
    /// Land's Aid: the enemies at the target's distance make a Constitution save (2d6 Necrotic damage, half on a success); the
    /// character regains 2d6 Hit Points when the Sphere is in melee (where they stand).
    /// </summary>
    public void LandsAid(string? targetId = null)
    {
        var target = PrepareLandsAid(targetId);
        var pc = Current;
        pc.ActionUsed = true;
        pc.AttacksLeft = 0;
        SpendWildShape();
        var source = Stats().LandsAidSource!;
        int dc = Stats().SpellSaveDc(Ability.Wisdom);
        Say(LocalizedText.Create(l => l.Pick($"{pc.Name[l]} — {source[l]} (une utilisation de Forme sauvage).", $"{pc.Name[l]} — {source[l]} (a use of Wild Shape).")));
        var (value, text) = RollDamage(DiceExpression.Parse(LandsAidDice()), critical: false, greatWeapon: false);
        bool includesPc = RangeOf(target) == CombatRange.Melee;
        foreach (var t in Enemies.Where(e => !e.Dead && RangeOf(e) == RangeOf(target)).ToList())
        {
            var save = RollSave(t, Ability.Constitution, dc, null, magical: true);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(save, SaveLabel(t, Ability.Constitution))[l]));
            bool failed = save.Success != true;
            int amount = failed ? value : value / 2;
            if (amount > 0)
                Damage(pc, ChannelSource(source) with { DamageType = DamageType.Necrotic }, t, amount, DamageType.Necrotic, critical: false,
                    LocalizedText.Invariant(text + (failed ? "" : " / 2")));
        }
        if (includesPc && !pc.Dead)
        {
            var (heal, healText) = RollDamage(DiceExpression.Parse(LandsAidDice()), critical: false, greatWeapon: false);
            int healed = Heal(pc, heal);
            Say(LocalizedText.Create(l => l.Pick($"  {healText} → +{healed} PV ({pc.HitPoints}/{pc.MaxHitPoints}).", $"  {healText} → +{healed} HP ({pc.HitPoints}/{pc.MaxHitPoints}).")));
        }
        CheckOutcome();
    }
}
