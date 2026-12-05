using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Cleric and Druid features of levels 16 to 20 in fights: Supreme Healing (Life Domain, level 17 — the heal dice of a
/// spell or Channel Divinity use their maximum instead of being rolled, read by <c>FightSpells.cs</c> and Divine Spark's
/// registry ability), Beast Spells (Druid level 18 — lifts the "no spells in Wild Shape" restriction in
/// <c>FightSpells.cs</c>'s <c>PrepareCast</c>), Evergreen Wild Shape (Archdruid, level 20 — a free Wild Shape use at the
/// start of a fight with none left, applied when Initiative is rolled) and Nature Magician (Archdruid, level 20 — converts
/// Wild Shape uses into one spell slot, no action required; left out of the automatic turn, a strategic trade-off for the
/// player alone).
/// <para>
/// Greater Divine Intervention (Cleric level 20, "Intervention divine suprême") is purely narrated: it only adds Wish as an
/// option of the unchanged Divine Intervention feature (already in the registry, capped at Cleric spells of level 5 or
/// lower) with a 2d4-Long-Rest cooldown instead of one. The engine has no multi-Long-Rest cooldown mechanism, and Wish's
/// "reshape reality" use already requires the GM's narration (<see cref="FightLevel9Spells.AlterReality"/>) like a plain
/// "cast wish" — adding a second, free-casting path for it through Divine Intervention would duplicate that narrated flow
/// rather than reuse it.
/// </para>
/// </summary>
public sealed partial class Fight
{
    // ───────────── Supreme Healing (Life Domain, level 17) ─────────────

    /// <summary>
    /// The total of a healing dice expression, and its displayed breakdown: the expression's maximum with Supreme Healing
    /// (no roll), else rolled normally.
    /// </summary>
    internal (int Total, string Display) HealRoll(DiceExpression dice)
    {
        if (Stats().SupremeHealingSource is not null)
            return (dice.Maximum, "(max)");
        var roll = new DiceRoller(_random).Roll(dice);
        return (roll.Total, $"[{string.Join(", ", roll.Terms.SelectMany(t => t.Dice).Select(d => d.Value))}]");
    }

    // ───────────── Evergreen Wild Shape (Archdruid, level 20) ─────────────

    /// <summary>Evergreen Wild Shape: at the start of a fight, a party character with no Wild Shape use left regains one.</summary>
    internal void ApplyEvergreenWildShape(Combatant member) => As(member, () =>
    {
        var stats = Stats();
        if (stats.EvergreenWildShapeSource is not { } source || stats.WildShape is not { } feature || stats.RemainingUses(feature) > 0)
            return;
        ActorSheet = ActorSheet.WithExpendedUse(feature.Id, -1);
        Say(LocalizedText.Create(l => l.Pick($"  {member.Name[l]} — {source[l]} : une utilisation de Forme sauvage regagnée.",
            $"  {member.Name[l]} — {source[l]}: a Wild Shape use regained.")));
    });

    // ───────────── Nature Magician (Archdruid, level 20) ─────────────

    /// <summary>Nature Magician (no action, once per Long Rest): Wild Shape uses into one spell slot (<see cref="Features.ActivatedAbilities"/>).</summary>
    public LocalizedText? CanNatureMagician(string? option) => CanUseAbility("nature-magician", new Features.AbilityUse(Option: option));

    public void NatureMagician(string? option) => UseAbility("nature-magician", new Features.AbilityUse(Option: option));
}
