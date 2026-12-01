using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Protective Magic (<see cref="ProtectiveMagicTrait"/>: the mage, the archmage, the lich), a Reaction shared by two spells,
/// with a daily limit counted in <see cref="Combatant.SpellsCast"/>:
/// <list type="bullet">
/// <item>Shield, when an attack roll hits the monster and 5 more AC turns it into a miss. The game's simplification: the +5
/// counts against that attack only (like Parry), not until the start of the monster's next turn, and Magic Missile is not
/// blocked.</item>
/// <item>Counterspell, when a creature of the party's side it can see within 60 feet casts a spell of level 1 or more: the
/// caster's Constitution save against the monster's DC; on a failure the spell dissipates with no effect, the action used
/// to cast it is wasted and its spell slot is not expended (SRD "Counterspell"). Cantrips are let through.</item>
/// </list>
/// </summary>
public sealed partial class Fight
{
    private const string ProtectiveMagicKey = "trait:protective-magic";
    private const string ShieldSpellId = "shield";
    private const int ShieldBonus = 5;
    private const int CounterspellRangeFeet = 60;

    /// <summary>The monster's Protective Magic, when it can use it now (its Reaction, a use left, able to act).</summary>
    private static ProtectiveMagicTrait? ProtectiveMagic(Combatant monster) =>
        !monster.IsPlayer && !monster.IsDown && !monster.Incapacitated && !monster.ReactionUsed
        && monster.Monster?.Traits.OfType<ProtectiveMagicTrait>().FirstOrDefault() is { } trait
        && (trait.PerDay is not { } perDay || monster.SpellsCast.GetValueOrDefault(ProtectiveMagicKey) < perDay)
            ? trait : null;

    private static void SpendProtectiveMagic(Combatant monster, ProtectiveMagicTrait trait)
    {
        monster.ReactionUsed = true;
        if (trait.PerDay is not null)
            monster.SpellsCast = new Dictionary<string, int>(monster.SpellsCast) { [ProtectiveMagicKey] = monster.SpellsCast.GetValueOrDefault(ProtectiveMagicKey) + 1 };
    }

    /// <summary>Shield cast by a monster hit by an attack roll of <paramref name="total"/>, when it turns the hit into a miss. Whether it did.</summary>
    private bool MonsterShield(Combatant target, int total, bool naturalCritical)
    {
        if (naturalCritical || total >= target.ArmorClass + ShieldBonus || ProtectiveMagic(target) is not { } trait)
            return false;
        SpendProtectiveMagic(target, trait);
        var shield = _catalog.Spells[ShieldSpellId].Name;
        Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} lance {shield[l]} ({trait.Name[l]}, Réaction) : CA {target.ArmorClass + ShieldBonus} contre cette attaque → raté.",
            $"  {target.Name[l]} casts {shield[l]} ({trait.Name[l]}, Reaction): AC {target.ArmorClass + ShieldBonus} against this attack → miss.")));
        return true;
    }

    /// <summary>
    /// The first monster able to Counterspell <paramref name="spell"/>, cast by <paramref name="caster"/> (a creature of the
    /// party's side), does: whether the spell is countered.
    /// </summary>
    private bool MonsterCounterspell(Combatant caster, SpellDefinition spell)
    {
        if (spell.IsCantrip || !caster.OnPartySide)
            return false;
        foreach (var monster in Enemies.Where(e => !e.Dead && !Absent(e) && RangeBetween(e, caster).Feet() <= CounterspellRangeFeet && CanSee(e, caster)).ToList())
        {
            if (ProtectiveMagic(monster) is not { } trait)
                continue;
            SpendProtectiveMagic(monster, trait);
            var counterspell = _catalog.Spells[CounterspellId].Name;
            Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} lance {counterspell[l]} contre {spell.Name[l]} de {caster.Name[l]} ({trait.Name[l]}, Réaction).",
                $"{monster.Name[l]} casts {counterspell[l]} against {caster.Name[l]}’s {spell.Name[l]} ({trait.Name[l]}, Reaction).")));
            var save = RollSave(caster, Ability.Constitution, trait.Dc, null, magical: true);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(save, SaveLabel(caster, Ability.Constitution))[l]));
            if (save.Success == true)
                return false;
            Say(LocalizedText.Create(l => l.Pick($"  {spell.Name[l]} se dissipe sans effet ; l’emplacement de sort n’est pas dépensé.",
                $"  {spell.Name[l]} dissipates with no effect; the spell slot isn’t expended.")));
            return true;
        }
        return false;
    }
}
