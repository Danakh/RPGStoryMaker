using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Species traits in fights: the Dragonborn's Breath Weapon, the Goliath's Giant Ancestry, the Orc's Adrenaline Rush and
/// Relentless Endurance. The boons that answer a hit or damage (Fire's Burn, Frost's Chill, Hill's Tumble, Stone's
/// Endurance, Storm's Thunder) are used by the engine, once per turn, while uses are left.
/// </summary>
public sealed partial class Fight
{
    private static readonly LocalizedText BreathWeaponName = new("Souffle", "Breath Weapon");

    public int RemainingBreathWeapons => Stats().BreathWeapon is { } breath ? Stats().RemainingUses(breath) : 0;

    public int RemainingGiantAncestry => Stats().GiantAncestry is { } boon ? Stats().RemainingUses(boon) : 0;

    public int RemainingAdrenalineRushes => Stats().AdrenalineRush is { } rush ? Stats().RemainingUses(rush) : 0;

    /// <summary>The enemies a Breath Weapon in <paramref name="shape"/> reaches: a 15-foot Cone, the enemies in melee; a 30-foot Line, the two nearest within 30 feet.</summary>
    private List<Combatant> BreathTargets(string shape) => shape == "line"
        ? [.. Enemies.Where(e => !e.Dead && RangeOf(e) != CombatRange.Far).OrderBy(e => RangeOf(e)).Take(2)]
        : [.. Enemies.Where(e => !e.Dead && RangeOf(e) == CombatRange.Melee)];

    public LocalizedText? CanBreathWeapon(string? shape) => Try(() => PrepareBreathWeapon(shape));

    private void PrepareBreathWeapon(string? shape)
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer || Stats().BreathWeapon is null)
            throw new LocalizedException("Aucun Souffle.", "No Breath Weapon.");
        if (c.WildShapeForm is not null)
            throw new LocalizedException("Pas de Souffle sous une Forme sauvage.", "No Breath Weapon in a Wild Shape.");
        if (RemainingBreathWeapons == 0)
            throw new LocalizedException("Plus d’utilisation de Souffle (Repos long nécessaire).", "No Breath Weapon use left (Long Rest needed).");
        // In place of one attack of the Attack action.
        if (c.AttacksLeft == 0 && c.ActionUsed && !CanUseHasteAction)
            throw new LocalizedException("Le Souffle remplace une attaque de l’action Attaque : l’action de ce tour est déjà utilisée.",
                "The Breath Weapon replaces an attack of the Attack action: this turn’s action is already used.");
        if (BreathTargets(shape ?? "cone").Count == 0)
            throw new LocalizedException(shape == "line" ? new LocalizedText("Aucun adversaire à moins de 9 m.", "No enemy within 30 feet.")
                : new LocalizedText("Aucun adversaire dans le cône de 4,50 m (au contact).", "No enemy in the 15-foot Cone (in melee)."));
    }

    /// <summary>
    /// Breath Weapon, in place of one attack of the Attack action: a 15-foot Cone (the enemies in melee) or a 30-foot Line
    /// (the two nearest enemies within 30 feet); Dexterity save against 8 + Constitution + Proficiency Bonus, the damage of
    /// the Draconic Ancestry (1d10, 2d10 from level 5), half on a success.
    /// </summary>
    public void BreathWeapon(string? shape)
    {
        shape = shape == "line" ? "line" : "cone";
        PrepareBreathWeapon(shape);
        var c = Current;
        var stats = Stats();
        SpendAttack(c);
        EndHiding(c, new("souffle", "breath"));
        EndInvisibility();
        ActorSheet = ActorSheet.WithExpendedUse(CharacterStats.BreathWeaponId);
        var type = stats.BreathWeaponType;
        int dc = 8 + stats.AbilityModifier(Ability.Constitution) + stats.ProficiencyBonus;
        var (value, text) = RollDamage(DiceExpression.Parse(stats.BreathWeaponDice), critical: false, greatWeapon: false);
        var area = shape == "line" ? new LocalizedText("une Ligne de 9 m", "a 30-foot Line") : new LocalizedText("un Cône de 4,50 m", "a 15-foot Cone");
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} — Souffle ({RulesText.Name(type)[l]}) en {area[l]}, JS de Dextérité DD {dc}.",
            $"{c.Name[l]} — Breath Weapon ({RulesText.Name(type)[l]}) in {area[l]}, Dexterity save DC {dc}.")));
        var source = new AttackOption
        {
            Id = "breath-weapon",
            Name = BreathWeaponName,
            Melee = false,
            BuildTest = () => new D20TestSetup(new D20TestSpec(D20TestKind.AttackRoll, Ability.Constitution)),
            DamageBonus = 0,
            DamageType = type,
        };
        foreach (var t in BreathTargets(shape))
        {
            if (t.Dead)
                continue;
            var save = RollSave(t, Ability.Dexterity, dc, null);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(save, SaveLabel(t, Ability.Dexterity))[l]));
            bool failed = save.Success != true;
            int amount = failed ? value : value / 2;
            if (amount > 0)
                Damage(c, source, t, amount, type, critical: false, LocalizedText.Invariant(text + (failed ? "" : " / 2")));
        }
        CheckOutcome();
    }

    // ───────────── Goliath: Giant Ancestry ─────────────

    /// <summary>
    /// Fire's Burn, Frost's Chill, Hill's Tumble: after a party character's attack roll hits and deals damage, once per turn
    /// while uses are left (the engine always uses it: the SRD lets the player choose).
    /// </summary>
    private void GiantBoonOnHit(Combatant attacker, Combatant target, int dealt)
    {
        if (!attacker.IsPlayer || dealt <= 0 || target.Dead || attacker.GiantBoonTurn == _turnCounter || IsOver)
            return;
        var stats = Stats();
        if (stats.GiantBoon is not ("fire" or "frost" or "hill") || RemainingGiantAncestry == 0)
            return;
        if (stats.GiantBoon == "hill" && (Size(target) > Definitions.Size.Large || target.Conditions.Has(Condition.Prone)
            || target.Monster?.ConditionImmunities.Contains(Condition.Prone) == true))
            return;
        attacker.GiantBoonTurn = _turnCounter;
        ActorSheet = ActorSheet.WithExpendedUse(CharacterStats.GiantAncestryId);
        switch (stats.GiantBoon)
        {
            case "fire":
            {
                var (value, text) = RollDamage(DiceExpression.Parse("1d10"), critical: false, greatWeapon: false);
                Say(LocalizedText.Create(l => l.Pick($"  {attacker.Name[l]} — Brûlure ignée.", $"  {attacker.Name[l]} — Fire’s Burn.")));
                Damage(attacker, BoonSource(new("Brûlure ignée", "Fire’s Burn"), DamageType.Fire), target, value, DamageType.Fire, critical: false, LocalizedText.Invariant(text));
                break;
            }
            case "frost":
            {
                var (value, text) = RollDamage(DiceExpression.Parse("1d6"), critical: false, greatWeapon: false);
                Say(LocalizedText.Create(l => l.Pick($"  {attacker.Name[l]} — Froid mordant : Vitesse de {target.Name[l]} réduite de {RulesText.Distance(10, l)}.",
                    $"  {attacker.Name[l]} — Frost’s Chill: {target.Name[l]}’s Speed is reduced by {RulesText.Distance(10, l)}.")));
                Damage(attacker, BoonSource(new("Froid mordant", "Frost’s Chill"), DamageType.Cold), target, value, DamageType.Cold, critical: false, LocalizedText.Invariant(text));
                if (!target.Dead)
                {
                    target.SlowedBy = attacker.Id;
                    target.MovementLeft = Math.Max(0, target.MovementLeft - 10);
                }
                break;
            }
            default:
                Inflict(target, Condition.Prone, LocalizedText.Create(l => l.Pick("Renversement des coteaux", "Hill’s Tumble")));
                break;
        }
    }

    private static AttackOption BoonSource(LocalizedText name, DamageType type) => new()
    {
        Id = "giant-ancestry",
        Name = name,
        Melee = false,
        BuildTest = () => new D20TestSetup(new D20TestSpec(D20TestKind.AttackRoll, Ability.Constitution)),
        DamageBonus = 0,
        DamageType = type,
    };

    /// <summary>
    /// Stone's Endurance: a party character about to take damage (the <see cref="Actor"/>) takes a Reaction to reduce it by
    /// 1d12 + Constitution — used when the damage is a quarter of their Hit Point maximum or more, or would drop them to 0.
    /// </summary>
    private int StonesEndurance(int damage)
    {
        var pc = Actor;
        if (damage <= 0 || !pc.IsPlayer || pc.ReactionUsed || pc.Incapacitated || pc.IsDown || IsOver)
            return damage;
        var stats = Stats();
        if (stats.GiantBoon != "stone" || RemainingGiantAncestry == 0)
            return damage;
        if (damage * 4 < pc.MaxHitPoints && damage < pc.HitPoints + pc.TemporaryHitPoints)
            return damage;
        pc.ReactionUsed = true;
        ActorSheet = ActorSheet.WithExpendedUse(CharacterStats.GiantAncestryId);
        int roll = _random.NextInt(1, 12);
        int constitution = stats.AbilityModifier(Ability.Constitution);
        int reduction = Math.Clamp(roll + constitution, 0, damage);
        Say(LocalizedText.Create(l => l.Pick($"  {pc.Name[l]} — Endurance de la pierre (Réaction) : 1d12 [{roll}] {RulesText.Signed(constitution)} → −{reduction} dégâts.",
            $"  {pc.Name[l]} — Stone’s Endurance (Reaction): 1d12 [{roll}] {RulesText.Signed(constitution)} → −{reduction} damage.")));
        return damage - reduction;
    }

    /// <summary>Storm's Thunder: damaged by a creature within 60 feet, a party character (the <see cref="Actor"/>) answers with a Reaction, 1d8 Thunder damage.</summary>
    private void StormsThunder(Combatant attacker)
    {
        var pc = Actor;
        if (attacker.Dead || attacker.IsPlayer || pc.ReactionUsed || pc.Incapacitated || pc.IsDown || IsOver)
            return;
        if (Stats().GiantBoon != "storm" || RemainingGiantAncestry == 0)
            return;
        pc.ReactionUsed = true;
        ActorSheet = ActorSheet.WithExpendedUse(CharacterStats.GiantAncestryId);
        var (value, text) = RollDamage(DiceExpression.Parse("1d8"), critical: false, greatWeapon: false);
        Say(LocalizedText.Create(l => l.Pick($"  {pc.Name[l]} — Tonnerre des cieux (Réaction) → {attacker.Name[l]}.", $"  {pc.Name[l]} — Storm’s Thunder (Reaction) → {attacker.Name[l]}.")));
        Damage(pc, BoonSource(new("Tonnerre des cieux", "Storm’s Thunder"), DamageType.Thunder), attacker, value, DamageType.Thunder, critical: false, LocalizedText.Invariant(text));
    }

    public LocalizedText? CanCloudsJaunt() => Try(() =>
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer || Stats().GiantBoon != "cloud")
            throw new LocalizedException("Aucun Saut des nuées.", "No Cloud’s Jaunt.");
        if (RemainingGiantAncestry == 0)
            throw new LocalizedException("Plus d’utilisation d’Ascendance gigante (Repos long nécessaire).", "No Giant Ancestry use left (Long Rest needed).");
        if (c.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
        if (c.SwallowedBy is not null)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{c.Name[l]} est retenu.", $"{c.Name[l]} is held.")));
        if (Enemies.Where(e => !e.Dead).All(e => RangeOf(e) == CombatRange.Far))
            throw new LocalizedException("Tous les adversaires sont déjà loin.", "Every enemy is already far away.");
    });

    /// <summary>Cloud's Jaunt (Bonus Action): a 30-foot teleport, one band farther from every enemy, without Opportunity Attacks.</summary>
    public void CloudsJaunt()
    {
        if (CanCloudsJaunt() is { } error)
            throw new LocalizedException(error);
        var c = Current;
        c.BonusActionUsed = true;
        ActorSheet = ActorSheet.WithExpendedUse(CharacterStats.GiantAncestryId);
        foreach (var enemy in Enemies.Where(e => !e.Dead))
            PushAway(Actor, enemy);
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} — Saut des nuées : téléportation à {RulesText.Distance(30, l)}, plus loin de chaque adversaire (sans attaque d’Opportunité).",
            $"{c.Name[l]} — Cloud’s Jaunt: teleport up to {RulesText.Distance(30, l)}, farther from every enemy (no Opportunity Attacks).")));
    }

    // ───────────── Orc ─────────────

    public LocalizedText? CanAdrenalineRush() => Try(() =>
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer || Stats().AdrenalineRush is null)
            throw new LocalizedException("Aucune Poussée d’adrénaline.", "No Adrenaline Rush.");
        if (RemainingAdrenalineRushes == 0)
            throw new LocalizedException("Plus d’utilisation de Poussée d’adrénaline (repos nécessaire).", "No Adrenaline Rush use left (rest needed).");
        if (c.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
    });

    /// <summary>Adrenaline Rush: the Dash action as a Bonus Action, with Proficiency Bonus Temporary Hit Points.</summary>
    public void AdrenalineRush()
    {
        if (CanAdrenalineRush() is { } error)
            throw new LocalizedException(error);
        var c = Current;
        c.BonusActionUsed = true;
        ActorSheet = ActorSheet.WithExpendedUse(CharacterStats.AdrenalineRushId);
        c.MovementLeft += Speed(c);
        int temp = Stats().ProficiencyBonus;
        c.TemporaryHitPoints = Math.Max(c.TemporaryHitPoints, temp);
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} — Poussée d’adrénaline : action Pointe (action Bonus), {temp} points de vie temporaires.",
            $"{c.Name[l]} — Adrenaline Rush: Dash action (Bonus Action), {temp} Temporary Hit Points.")));
    }

    /// <summary>Relentless Endurance: a party character (the <see cref="Actor"/>) reduced to 0 Hit Points but not killed outright drops to 1 instead, once per Long Rest.</summary>
    private bool RelentlessEndurance(Combatant target)
    {
        if (!target.IsPlayer || Stats().RelentlessEndurance is not { } trait || Stats().RemainingUses(trait) == 0)
            return false;
        ActorSheet = ActorSheet.WithExpendedUse(trait.Id);
        target.HitPoints = 1;
        return true;
    }
}
