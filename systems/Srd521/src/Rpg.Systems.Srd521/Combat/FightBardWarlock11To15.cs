using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Bard and Warlock levels 11 to 15 in fights: Fiend Patron's Hurl Through Hell (level 14), planned ahead of a hit like Brutal
/// Strike and Cunning Strike. Peerless Skill (College of Lore level 14) is <see cref="Characters.PeerlessSkill"/>, hooked into
/// attack rolls and the field roll like Dark One's Own Luck. Mystic Arcanum and the bigger slots/prepared spells are data
/// (<c>SpellChoiceGrant</c> with <c>FreeCast</c>, like Magic Initiate).
/// </summary>
public sealed partial class Fight
{
    private static readonly LocalizedText HurlThroughHellName = new("Traversée des enfers", "Hurl Through Hell");

    /// <summary>Hurl Through Hell, planned for the next hit of this turn (<see cref="Features.ActivatedAbilities"/>).</summary>
    public LocalizedText? CanHurlThroughHell() => CanUseAbility("hurl-through-hell");

    public void HurlThroughHellPlan() => UseAbility("hurl-through-hell");

    /// <summary>
    /// Consumes a planned Hurl Through Hell on a hit: a failed Charisma save deals 8d10 Psychic damage (unless the target is a
    /// Fiend) and Incapacitates the target until the end of the Warlock's next turn.
    /// </summary>
    private void HurlThroughHell(Combatant pc, AttackOption option, Combatant target)
    {
        if (!pc.PendingHurl || !target.IsEnemy || target.Dead)
            return;
        pc.PendingHurl = false;
        pc.HurlTurn = _turnCounter;
        var stats = StatsOf(pc);
        var feature = stats.HurlThroughHell!;
        pc.Sheet = pc.Sheet.WithExpendedUse(feature.Id);
        int dc = stats.SpellSaveDc(Ability.Charisma);
        var save = RollSave(target, Ability.Charisma, dc, null, magical: true);
        Say(LocalizedText.Create(l => $"{pc.Name[l]} — {HurlThroughHellName[l]}{l.Pick(" : ", ": ")}{D20TestText.Describe(save, SaveLabel(target, Ability.Charisma))[l]}"));
        if (save.Success == true)
            return;
        if (target.Monster?.IsOfType("Fiend") != true)
        {
            var (value, text) = RollDamage(DiceExpression.Parse("8d10"), critical: false, greatWeapon: false);
            Damage(pc, option, target, value, DamageType.Psychic, critical: false, LocalizedText.Create(l => $"{HurlThroughHellName[l]} {text}"));
        }
        if (!target.Dead)
            InflictUntil(target, Condition.Incapacitated, HurlThroughHellName, ConditionEnd.SourceTurnEnd, pc);
    }
}
