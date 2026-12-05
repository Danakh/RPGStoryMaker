using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Druid features in fights: Wild Shape (the Beast's Armor Class and stat block, read through `CreatureOf`; the character keeps their Hit Points
/// and gains Temporary Hit Points; no spells), Wild Resurgence and Land's Aid (Circle of the Land).
/// </summary>
public sealed partial class Fight
{
    /// <summary>Wild Shape uses left, 0 without the feature.</summary>
    public int RemainingWildShapes => Stats().WildShape is { } feature ? Stats().RemainingUses(feature) : 0;

    /// <summary>The Beast whose form the <see cref="Actor"/> has taken, or null.</summary>
    public MonsterDefinition? WildShapeBeast => Player is null ? null : WildShapeBeastOf(Actor);

    /// <summary>The Beast whose form a party character has taken, or null.</summary>
    public MonsterDefinition? WildShapeBeastOf(Combatant c) => c.WildShapeForm is { } id ? _catalog.Monsters.GetValueOrDefault(id) : null;

    /// <summary>Spends a Wild Shape use; with Wild Resurgence and none left, a spell slot gives one first (<see cref="Features.WildShapeUses"/>).</summary>
    private void SpendWildShape() => Features.WildShapeUses.Spend(new AbilityContext(this));

    private bool CanSpendWildShape() => Features.WildShapeUses.CanSpend(Stats());

    /// <summary>Wild Shape (Bonus Action): the form of <paramref name="formId"/> (<see cref="Features.FightAbilities"/>).</summary>
    public LocalizedText? CanWildShape(string formId) => CanUseAbility("wild-shape", new Features.AbilityUse(Option: formId));

    public void WildShape(string formId) => UseAbility("wild-shape", new Features.AbilityUse(Option: formId));

    /// <summary>Leaves the Wild Shape form (Bonus Action, <see cref="Features.FightAbilities"/>).</summary>
    public LocalizedText? CanLeaveWildShape() => CanUseAbility("leave-wild-shape");

    public void LeaveWildShape() => UseAbility("leave-wild-shape");

    /// <summary>The Wild Shape form of a party character ends (their choice, Incapacitated, 0 Hit Points).</summary>
    private void EndWildShape(Combatant c, LocalizedText why)
    {
        if (c.WildShapeForm is null)
            return;
        var beast = WildShapeBeastOf(c);
        c.WildShapeForm = null;
        As(c, RefreshPlayerArmorClass);
        Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} reprend sa forme ({why[l]}).", $"  {c.Name[l]} returns to their form ({why[l]}).")
            + (beast is null ? "" : "")));
    }

    /// <summary>Land's Aid (Magic action, a Wild Shape use) at <paramref name="targetId"/>, or the nearest enemy (<see cref="Features.FightAbilities"/>).</summary>
    public LocalizedText? CanLandsAid(string? targetId = null) => CanUseAbility("lands-aid", new Features.AbilityUse { EnemyId = targetId });

    public void LandsAid(string? targetId = null) => UseAbility("lands-aid", new Features.AbilityUse { EnemyId = targetId });
}
