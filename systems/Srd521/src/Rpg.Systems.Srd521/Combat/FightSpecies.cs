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

    /// <summary>Breath Weapon, in place of one attack of the Attack action: a 15-foot Cone or a 30-foot Line (<see cref="Features.FightAbilities"/>).</summary>
    public LocalizedText? CanBreathWeapon(string? shape) => CanUseAbility("breath-weapon", new Features.AbilityUse(Option: shape == "line" ? "line" : "cone"));

    public void BreathWeapon(string? shape) => UseAbility("breath-weapon", new Features.AbilityUse(Option: shape == "line" ? "line" : "cone"));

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
            || ImmuneTo(target, Condition.Prone)))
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
        // The player's own threshold replaces the engine's judgment.
        if (ReactionSettings.Setting(pc.Sheet, ReactionSettings.StonesEndurance) is null ? damage * 4 < pc.MaxHitPoints && damage < pc.HitPoints + pc.TemporaryHitPoints
            : !Reacts(pc, ReactionSettings.StonesEndurance, damage))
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
    private void StormsThunder(Combatant attacker, int damage)
    {
        var pc = Actor;
        if (attacker.Dead || attacker.IsPlayer || pc.ReactionUsed || pc.Incapacitated || pc.IsDown || IsOver)
            return;
        if (Stats().GiantBoon != "storm" || RemainingGiantAncestry == 0 || !Reacts(pc, ReactionSettings.StormsThunder, damage))
            return;
        pc.ReactionUsed = true;
        ActorSheet = ActorSheet.WithExpendedUse(CharacterStats.GiantAncestryId);
        var (value, text) = RollDamage(DiceExpression.Parse("1d8"), critical: false, greatWeapon: false);
        Say(LocalizedText.Create(l => l.Pick($"  {pc.Name[l]} — Tonnerre des cieux (Réaction) → {attacker.Name[l]}.", $"  {pc.Name[l]} — Storm’s Thunder (Reaction) → {attacker.Name[l]}.")));
        Damage(pc, BoonSource(new("Tonnerre des cieux", "Storm’s Thunder"), DamageType.Thunder), attacker, value, DamageType.Thunder, critical: false, LocalizedText.Invariant(text));
    }

    /// <summary>Cloud's Jaunt (Bonus Action): a 30-foot teleport, farther from every enemy (<see cref="Features.FightAbilities"/>).</summary>
    public LocalizedText? CanCloudsJaunt() => CanUseAbility("clouds-jaunt");

    public void CloudsJaunt() => UseAbility("clouds-jaunt");

    // ───────────── Orc ─────────────

    /// <summary>Adrenaline Rush: the Dash action as a Bonus Action, with Proficiency Bonus Temporary Hit Points (<see cref="Features.FightAbilities"/>).</summary>
    public LocalizedText? CanAdrenalineRush() => CanUseAbility("adrenaline-rush");

    public void AdrenalineRush() => UseAbility("adrenaline-rush");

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
