using Rpg.Localization;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// The extra damage a magic weapon deals on a hit (<see cref="WeaponExtraDamage"/>): Flame Tongue, Frost Brand, Vicious
/// Weapon, Thunderous Greatclub, Dragon Slayer, Giant Slayer, Holy Avenger, Mace of Disruption, Sun Blade, Dwarven Thrower.
/// </summary>
public sealed partial class Fight
{
    /// <summary>
    /// The entry of the magic weapon used by <paramref name="option"/> that applies against <paramref name="target"/> (the
    /// first one whose creature types and ranged condition hold), with its damage type; null when none does.
    /// </summary>
    private (WeaponDefinition Weapon, WeaponExtraDamage Entry, DamageType Type)? MagicWeaponExtra(AttackOption option, Combatant target)
    {
        if (option.ItemId is null || option.SpellId is not null
            || _catalog.Items.GetValueOrDefault(option.ItemId) is not WeaponDefinition { ExtraDamage.Count: > 0 } weapon)
            return null;
        var entry = weapon.ExtraDamage.FirstOrDefault(e => (!e.Ranged || !option.Melee)
            && (e.CreatureTypes.Count == 0 || e.CreatureTypes.Any(type => target.Monster?.IsOfType(type) == true)));
        return entry is null ? null : (weapon, entry, entry.Type ?? option.DamageType);
    }

    /// <summary>The extra damage of the magic weapon on a hit, rolled apart from the weapon's damage and resisted on its own.</summary>
    private void MagicWeaponDamage(Combatant attacker, AttackOption option, Combatant target, bool critical)
    {
        if (MagicWeaponExtra(option, target) is not { } extra)
            return;
        var (amount, text) = RollDamage(extra.Entry.Expression, critical, greatWeapon: false);
        Damage(attacker, option, target, amount, extra.Type, critical, LocalizedText.Create(l => $"{extra.Weapon.Name[l]} {text}"));
    }
}
