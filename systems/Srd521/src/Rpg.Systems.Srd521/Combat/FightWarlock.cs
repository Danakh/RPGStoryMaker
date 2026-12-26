using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>Warlock features in fights: Hellish Rebuke as an automatic Reaction (Eldritch Blast, Hex and invocations are in the spell code).</summary>
public sealed partial class Fight
{
    /// <summary>Hellish Rebuke: when a creature damages the player character, the Reaction answers with fire (Dexterity save, half on a success), unless the creature is immune to it.</summary>
    private void HellishRebuke(Combatant attacker, int damage)
    {
        var pc = Actor;
        if (attacker.Dead || pc.ReactionUsed || pc.Incapacitated || pc.IsDown || pc.Raging || IsOver)
            return;
        if (Stats().Spells.FirstOrDefault(s => s.Spell.Id == "hellish-rebuke") is not { } known || known.Spell.Effect is not SpellSaveEffect save)
            return;
        // Not wasted (a slot and the Reaction) on a creature immune to its fire (a Fire Elemental, a red dragon).
        if (save.DamageType is { } type && DefenseFactor(attacker, type) == 0)
            return;
        CastPlan plan;
        try
        {
            plan = Spellcasting.Plan(Stats(), known.Spell, ritual: false);
        }
        catch (LocalizedException)
        {
            return;
        }
        if (!Reacts(pc, ReactionSettings.HellishRebuke, damage))
            return;
        pc.ReactionUsed = true;
        ActorSheet = Spellcasting.Cast(ActorSheet, plan, Stats(), _random);
        var spell = known.Spell;
        Say(LocalizedText.Create(l => l.Pick($"  {pc.Name[l]} lance {spell.Name[l]} en Réaction ({plan.CostText[l]}) → {attacker.Name[l]}.",
            $"  {pc.Name[l]} casts {spell.Name[l]} as a Reaction ({plan.CostText[l]}) → {attacker.Name[l]}.")));
        int dc = Stats().SpellSaveDc(known.Ability);
        var result = RollSave(attacker, save.Ability, dc, null, magical: true);
        Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(attacker, save.Ability))[l]));
        var (value, text) = RollDamage(DiceExpression.Parse(plan.Dice(save.Damage!)), critical: false, greatWeapon: false);
        bool failed = result.Success != true;
        int amount = failed ? value : value / 2;
        if (amount > 0)
            Damage(pc, SpellSource(spell, save.DamageType!.Value), attacker, amount, save.DamageType!.Value, critical: false,
                LocalizedText.Invariant(text + (failed ? "" : " / 2")));
    }
}
