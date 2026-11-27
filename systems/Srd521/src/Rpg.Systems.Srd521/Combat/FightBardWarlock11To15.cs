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

    /// <summary>Null when the player character can plan Hurl Through Hell for the next hit of this turn.</summary>
    public LocalizedText? CanHurlThroughHell() => Try(PrepareHurl);

    private void PrepareHurl()
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer || StatsOf(c).HurlThroughHell is not { } feature)
            throw new LocalizedException("Aptitude Traversée des enfers absente.", "No Hurl Through Hell feature.");
        if (StatsOf(c).RemainingUses(feature) == 0)
            throw new LocalizedException("Plus d’utilisation de Traversée des enfers (Repos long nécessaire).", "No Hurl Through Hell use left (Long Rest needed).");
        if (c.HurlTurn == _turnCounter)
            throw new LocalizedException("Traversée des enfers est déjà utilisée à ce tour.", "Hurl Through Hell is already used this turn.");
        if (c.PendingHurl)
            throw new LocalizedException("Traversée des enfers est déjà prévue.", "Hurl Through Hell is already planned.");
    }

    /// <summary>Plans Hurl Through Hell for the next hit of this turn (no action, no cost until it connects).</summary>
    public void HurlThroughHellPlan()
    {
        PrepareHurl();
        var c = Current;
        c.PendingHurl = true;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} — {HurlThroughHellName[l]} : prévue pour la prochaine attaque touchée de ce tour.",
            $"{c.Name[l]} — {HurlThroughHellName[l]}: planned for the next hit of this turn.")));
    }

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
