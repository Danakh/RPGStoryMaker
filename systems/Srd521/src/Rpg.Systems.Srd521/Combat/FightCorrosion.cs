using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Weapons and armor eaten away in a fight (<see cref="Corrosion"/>): an ooze's Corrosive Form (the weapon that hits it, the
/// ammunition, the Acid of a black pudding's touch) and a rust monster's Antennae (a save action that corrodes metal), also
/// used by Reaction when it is hit (<see cref="ReactionOnHitTrait"/>).
/// </summary>
public sealed partial class Fight
{
    /// <summary>
    /// Right after <paramref name="attacker"/> hit <paramref name="target"/>: a melee hit on a Corrosive Form burns the attacker
    /// (black pudding), the ammunition that dealt damage is destroyed and the nonmagical weapon that dealt damage takes -1.
    /// </summary>
    private void CorrosiveContact(Combatant attacker, AttackOption option, Combatant target, int dealt)
    {
        if (target.Monster?.Traits.OfType<CorrosiveFormTrait>().FirstOrDefault() is not { } form || attacker == target)
            return;
        if (option.Melee && form.Damage is { } dice && form.DamageType is { } type && !attacker.Dead && !IsOver)
        {
            var (value, text) = RollDamage(DiceExpression.Parse(dice), critical: false, greatWeapon: false);
            Say(LocalizedText.Create(l => $"  {target.Name[l]} — {form.Name[l]}" + l.Pick(" : ", ": ") + attacker.Name[l] + "."));
            Damage(target, MonsterActionSource("corrosive-form", form.Name, type, null), attacker, value, type, critical: false, LocalizedText.Invariant(text));
        }
        if (dealt <= 0 || !attacker.IsPlayer || attacker.Dead)
            return;
        if (option.AmmunitionId is { } ammunition && _catalog.Items.GetValueOrDefault(ammunition) is { Rarity: null } piece)
        {
            attacker.Sheet = Ammunition.Destroy(attacker.Sheet, ammunition);
            Say(LocalizedText.Create(l => l.Pick($"  {form.Name[l]} : la munition est détruite ({piece.Name[l]}).", $"  {form.Name[l]}: the ammunition is destroyed ({piece.Name[l]}).")));
        }
        else if (option.ItemId is { } id && _catalog.Items.GetValueOrDefault(id) is { } weapon && Corrosion.Corrodible(weapon, metalOnly: false))
            EatAway(attacker, weapon, form.Name);
    }

    /// <summary><paramref name="item"/> of <paramref name="owner"/> takes -1 (or is destroyed); the AC follows the armor.</summary>
    private void EatAway(Combatant owner, ItemDefinition item, LocalizedText source)
    {
        var (sheet, text, _) = Corrosion.Corrode(owner.Sheet, item);
        owner.Sheet = sheet;
        if (item is ArmorDefinition)
            As(owner, RefreshPlayerArmorClass);
        Say(LocalizedText.Create(l => $"  {source[l]}{l.Pick(" : ", ": ")}{text[l]}" + (item is ArmorDefinition ? l.Pick($" CA de {owner.Name[l]} : {owner.ArmorClass}.", $" {owner.Name[l]}’s AC: {owner.ArmorClass}.") : "")));
    }

    /// <summary>
    /// The nonmagical metal item a rust monster's Antennae aim at on <paramref name="target"/>: the armor worn, else the
    /// shield, else a weapon in hand, else one carried (the game's choice); null when there is none.
    /// </summary>
    internal ItemDefinition? MetalTarget(Combatant target)
    {
        if (!target.IsPlayer)
            return null;
        var owned = target.Sheet.Inventory.OrderByDescending(e => e.Equipped)
            .Select(e => _catalog.Items.GetValueOrDefault(e.ItemId)).OfType<ItemDefinition>()
            .Where(i => Corrosion.Corrodible(i, metalOnly: true)).ToList();
        return owned.FirstOrDefault(i => i is ArmorDefinition { Category: not ArmorCategory.Shield } && Equipped(target, i))
            ?? owned.FirstOrDefault(i => i is ArmorDefinition && Equipped(target, i))
            ?? owned.FirstOrDefault(i => i is WeaponDefinition && Equipped(target, i))
            ?? owned.FirstOrDefault();
    }

    private static bool Equipped(Combatant c, ItemDefinition item) => c.Sheet.Inventory.Any(e => e.ItemId == item.Id && e.Equipped);

    /// <summary>A failed save against a save action that corrodes metal (Antennae): the target's metal item takes -1.</summary>
    private void CorrodeMetal(Combatant target, MonsterSaveAttackDefinition action)
    {
        if (MetalTarget(target) is { } item)
            EatAway(target, item, action.Name);
    }

    /// <summary>
    /// A monster hit by an attack roll uses its Reaction (Reflexive Antennae): the save action of its
    /// <see cref="ReactionOnHitTrait"/> against the attacker within 5 feet.
    /// </summary>
    private void ReactToHit(Combatant attacker, Combatant target)
    {
        if (target.Monster?.Traits.OfType<ReactionOnHitTrait>().FirstOrDefault() is not { } reaction || target.Dead || target.ReactionUsed
            || target.Incapacitated || attacker.Dead || IsOver || RangeBetween(attacker, target) != CombatRange.Melee
            || target.Monster.SaveAttacks.FirstOrDefault(a => a.Id == reaction.Action) is not { } action)
            return;
        if (action.CorrodesMetal && MetalTarget(attacker) is null)
            return;
        target.ReactionUsed = true;
        Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} réagit ({reaction.Name[l]}, Réaction).", $"  {target.Name[l]} reacts ({reaction.Name[l]}, Reaction).")));
        MonsterSaveAttack(target, action, attacker, partOfAttack: true);
    }
}
