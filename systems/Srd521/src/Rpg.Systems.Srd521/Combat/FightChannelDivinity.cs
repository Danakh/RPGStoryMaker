using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Cleric's Channel Divinity (level 2), a Magic action with a limited use: Divine Spark (1d8 + Wisdom modifier, healing for
/// the player character or Radiant damage to an enemy within 30 feet, Constitution save for half) and Turn Undead (each
/// Undead within 30 feet saves on Wisdom or is Frightened and Incapacitated for 1 minute and flees, until it takes damage).
/// </summary>
public sealed partial class Fight
{
    /// <summary>Uses of Channel Divinity left, 0 without the feature.</summary>
    public int RemainingChannelDivinity => Stats().ChannelDivinity is { } feature ? Stats().RemainingUses(feature) : 0;

    private static readonly LocalizedText DivineSparkName = new("Étincelle divine", "Divine Spark");
    private static readonly LocalizedText TurnUndeadName = new("Renvoi des morts-vivants", "Turn Undead");

    /// <summary>Null when Divine Spark can be used now: at the enemy <paramref name="targetId"/>, or to heal the character when null.</summary>
    public LocalizedText? CanDivineSpark(string? targetId) => Try(() => PrepareChannel(targetId, spark: true, effect: "divineSpark"));

    private static readonly LocalizedText PreserveLifeName = new("Survivance", "Preserve Life");

    /// <summary>Null when Preserve Life can be used now (the character is Bloodied and below half their Hit Points).</summary>
    public LocalizedText? CanPreserveLife() => Try(() => PreparePreserveLife());

    private Characters.LimitedUse PreparePreserveLife()
    {
        var (feature, _) = PrepareChannel(null, spark: true, healing: false);
        var pc = Current;
        if (Stats().PreserveLifeSource is null)
            throw new LocalizedException("Aptitude Survivance absente.", "No Preserve Life feature.");
        if (pc.HitPoints >= pc.MaxHitPoints / 2)
            throw new LocalizedException("Survivance ne soigne qu’une créature En péril, jusqu’à la moitié de ses points de vie.",
                "Preserve Life only heals a Bloodied creature, up to half its Hit Points.");
        return feature;
    }

    /// <summary>
    /// Preserve Life (Channel Divinity, Magic action): up to 5 × the Cleric level in Hit Points, without going above half the
    /// character's maximum (the only Bloodied creature of a solo fight).
    /// </summary>
    public void PreserveLife()
    {
        var feature = PreparePreserveLife();
        var pc = Current;
        pc.ActionUsed = true;
        pc.AttacksLeft = 0;
        ActorSheet = ActorSheet.WithExpendedUse(feature.Id);
        int pool = 5 * ActorSheet.Level;
        int healed = Heal(pc, Math.Min(pool, pc.MaxHitPoints / 2 - pc.HitPoints));
        Say(LocalizedText.Create(l => $"{pc.Name[l]} — {feature.Name[l]}, {PreserveLifeName[l]}"
            + l.Pick($" : +{healed} PV ({pc.HitPoints}/{pc.MaxHitPoints}, au plus la moitié du maximum).", $": +{healed} HP ({pc.HitPoints}/{pc.MaxHitPoints}, at most half the maximum).")));
    }

    /// <summary>Null when Turn Undead can be used now (an Undead enemy within 30 feet).</summary>
    public LocalizedText? CanTurnUndead() => Try(() => PrepareChannel(null, spark: false, effect: "turnUndead"));


    /// <summary>Within 30 feet of the player character: in melee or near.</summary>
    private static bool Within30Feet(Combatant enemy) => enemy.Range is CombatRange.Melee or CombatRange.Near;

    private static bool IsUndead(Combatant c) => c.Monster?.IsOfType("Undead") == true;

    /// <param name="healing">Divine Spark without a target heals the character: it must be missing Hit Points.</param>
    /// <param name="effect">The Channel Divinity effect the character must have ("divineSpark", "turnUndead"), if any.</param>
    private (Characters.LimitedUse Feature, Combatant? Target) PrepareChannel(string? targetId, bool spark, bool healing = true, string? effect = null)
    {
        EnsureCanAct();
        var pc = Current;
        if (!pc.IsPlayer || Stats().ChannelDivinity is not { } feature || (effect is not null && !Stats().ChannelDivinityEffects.Contains(effect)))
            throw new LocalizedException("Aptitude Conduit divin absente.", "No Channel Divinity feature.");
        if (Stats().RemainingUses(feature) == 0)
            throw new LocalizedException("Plus d’utilisation de Conduit divin (repos nécessaire).", "No Channel Divinity use left (rest needed).");
        if (pc.ActionUsed)
            throw new LocalizedException("L’action de ce tour est déjà utilisée.", "This turn’s action is already used.");
        if (pc.SurgeUsed)
            throw new LocalizedException("L’action donnée par Fougue ne peut pas être l’action Magie.", "The action given by Action Surge cannot be the Magic action.");
        if (!spark)
        {
            if (!Enemies.Any(e => !e.Dead && IsUndead(e) && Within30Feet(e) && e.TurnedUntilRound == 0))
                throw new LocalizedException("Aucun Mort-vivant à 9 m ou moins (non encore renvoyé).", "No Undead within 30 feet (not turned yet).");
            return (feature, null);
        }
        if (targetId is null)
            return !healing || pc.HitPoints < pc.MaxHitPoints
                ? (feature, null)
                : throw new LocalizedException("Vous avez déjà tous vos points de vie.", "You already have all your Hit Points.");
        var target = Find(targetId);
        if (target.Dead || target.IsPlayer)
            throw new LocalizedException("Cible invalide.", "Invalid target.");
        if (!Within30Feet(target))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{target.Name[l]} est à plus de 9 m.", $"{target.Name[l]} is more than 30 feet away.")));
        return (feature, target);
    }

    /// <summary>Divine Spark: Radiant damage to the enemy <paramref name="targetId"/> (Constitution save for half), or healing for the character when null.</summary>
    public void DivineSpark(string? targetId)
    {
        var (feature, target) = PrepareChannel(targetId, spark: true, effect: "divineSpark");
        var pc = Current;
        pc.ActionUsed = true;
        pc.AttacksLeft = 0;
        ActorSheet = ActorSheet.WithExpendedUse(feature.Id);
        int wisdom = Stats().AbilityModifier(Ability.Wisdom);
        int roll = _random.NextInt(1, 8);
        int total = Math.Max(0, roll + wisdom);
        var dice = $"1d8 [{roll}] {Text.RulesText.Signed(wisdom)}";
        if (target is null)
        {
            int healed = Heal(pc, total);
            Say(LocalizedText.Create(l => $"{pc.Name[l]} — {feature.Name[l]}, {DivineSparkName[l]} : {dice} = {total}"
                + l.Pick($" → +{healed} PV ({pc.HitPoints}/{pc.MaxHitPoints}).", $" → +{healed} HP ({pc.HitPoints}/{pc.MaxHitPoints}).")));
            return;
        }

        EndSanctuary(pc);
        Say(LocalizedText.Create(l => $"{pc.Name[l]} — {feature.Name[l]}, {DivineSparkName[l]} → {target.Name[l]}."));
        var save = RollSave(target, Ability.Constitution, Stats().SpellSaveDc(Ability.Wisdom), null);
        Say(LocalizedText.Create(l => "  " + D20TestText.Describe(save, SaveLabel(target, Ability.Constitution))[l]));
        bool failed = save.Success != true;
        int amount = failed ? total : total / 2;
        if (amount > 0)
            Damage(pc, ChannelSource(DivineSparkName), target, amount, DamageType.Radiant, critical: false,
                LocalizedText.Invariant(dice + (failed ? "" : " / 2")));
        CheckOutcome();
    }

    /// <summary>Turn Undead: each Undead within 30 feet makes a Wisdom save or is turned (Frightened and Incapacitated, it flees) for 1 minute.</summary>
    public void TurnUndead()
    {
        var (feature, _) = PrepareChannel(null, spark: false, effect: "turnUndead");
        var pc = Current;
        pc.ActionUsed = true;
        pc.AttacksLeft = 0;
        ActorSheet = ActorSheet.WithExpendedUse(feature.Id);
        int dc = Stats().SpellSaveDc(Ability.Wisdom);
        Say(LocalizedText.Create(l => $"{pc.Name[l]} — {feature.Name[l]}, {TurnUndeadName[l]}."));
        // Sear Undead: one roll of (Wisdom modifier, minimum 1)d8, Radiant damage to each Undead that fails.
        (int Value, string Text)? sear = null;
        foreach (var undead in Enemies.Where(e => !e.Dead && IsUndead(e) && Within30Feet(e) && e.TurnedUntilRound == 0).ToList())
        {
            var save = RollSave(undead, Ability.Wisdom, dc, Condition.Frightened);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(save, SaveLabel(undead, Ability.Wisdom))[l]));
            if (save.Success == true)
                continue;
            Inflict(undead, Condition.Frightened, TurnUndeadName);
            Inflict(undead, Condition.Incapacitated, TurnUndeadName);
            if (Stats().SearUndeadSource is { } searName)
            {
                sear ??= RollDamage(Rpg.Core.Dice.DiceExpression.Parse($"{Math.Max(1, Stats().AbilityModifier(Ability.Wisdom))}d8"), critical: false, greatWeapon: false);
                // The turn effect is set afterwards: this damage doesn't end it.
                var searText = sear.Value.Text;
                Damage(pc, ChannelSource(searName), undead, sear.Value.Value, DamageType.Radiant, critical: false, LocalizedText.Create(l => $"{searName[l]} {searText}"));
                if (undead.Dead || IsOver)
                    continue;
            }
            // 1 minute = 10 rounds.
            undead.TurnedUntilRound = Round + 10;
        }
    }

    /// <summary>A turned Undead's turn: it moves as far as it can from the player character.</summary>
    private void Flee(Combatant c)
    {
        if (c.Range == CombatRange.Far)
        {
            Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]}, renvoyé, se terre au loin.", $"{c.Name[l]}, turned, cowers far away.")));
            return;
        }
        c.Range += 1;
        var to = c.Range;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]}, renvoyé, s’enfuit ({to.Name()[l]}).", $"{c.Name[l]}, turned, flees ({to.Name()[l]}).")));
    }

    /// <summary>Turn Undead ends: after 1 minute, or when the creature takes damage.</summary>
    private void EndTurned(Combatant c, LocalizedText why)
    {
        c.TurnedUntilRound = 0;
        c.Conditions = c.Conditions.Without(Condition.Frightened).Without(Condition.Incapacitated);
        Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} n’est plus renvoyé ({why[l]}).", $"  {c.Name[l]} is no longer turned ({why[l]}).")));
    }

    /// <summary>An option standing for a Channel Divinity effect in damage logs (no attack roll).</summary>
    private static AttackOption ChannelSource(LocalizedText name) => new()
    {
        Id = "channel-divinity",
        Name = name,
        Melee = false,
        BuildTest = () => new D20TestSetup(new D20TestSpec(D20TestKind.AttackRoll, Ability.Wisdom)),
        DamageBonus = 0,
        DamageType = DamageType.Radiant,
    };
}
