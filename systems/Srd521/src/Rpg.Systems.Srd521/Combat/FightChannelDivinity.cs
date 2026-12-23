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

    /// <summary>Null when Divine Spark can be used now: at the enemy <paramref name="targetId"/>, or to heal the character when null.</summary>
    public LocalizedText? CanDivineSpark(string? targetId) =>
        CanUseAbility(Features.ActivatedAbilities.DivineSpark, new Features.AbilityUse(Option: "heal") { EnemyId = targetId });

    private static readonly LocalizedText PreserveLifeName = new("Survivance", "Preserve Life");

    /// <summary>Null when Preserve Life can be used now (the character is Bloodied and below half their Hit Points).</summary>
    public LocalizedText? CanPreserveLife() => CanUseAbility(Features.ActivatedAbilities.PreserveLife);

    /// <summary>
    /// Preserve Life (Channel Divinity, Magic action): 5 × the Cleric level in Hit Points divided among the Bloodied members
    /// of the party, none going above half their maximum (<see cref="Features.ActivatedAbilities"/>).
    /// </summary>
    public void PreserveLife() => UseAbility(Features.ActivatedAbilities.PreserveLife);

    /// <summary>Null when Turn Undead can be used now (an Undead enemy within 30 feet).</summary>
    public LocalizedText? CanTurnUndead() => CanUseAbility("turn-undead");


    /// <summary>
    /// Divine Spark: Radiant damage to the enemy <paramref name="targetId"/> (Constitution save for half), or healing for the
    /// character when null — its rules are the registry's (<see cref="Features.ActivatedAbilities.DivineSpark"/>).
    /// </summary>
    public void DivineSpark(string? targetId) =>
        UseAbility(Features.ActivatedAbilities.DivineSpark, new Features.AbilityUse(Option: "heal") { EnemyId = targetId });

    /// <summary>Turn Undead: each Undead within 30 feet makes a Wisdom save or is turned (<see cref="Features.FightAbilities"/>).</summary>
    public void TurnUndead() => UseAbility("turn-undead");

    /// <summary>A turned Undead's turn: it moves as far as it can from the player character.</summary>
    private void Flee(Combatant c)
    {
        if (Distance(Player, c) >= Far)
        {
            Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]}, renvoyé, se terre au loin.", $"{c.Name[l]}, turned, cowers far away.")));
            return;
        }
        Field.StepAway(c, [Player]);
        var distance = Field.Describe(Player, c);
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]}, renvoyé, s’enfuit ({distance[l]}).", $"{c.Name[l]}, turned, flees ({distance[l]}).")));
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
