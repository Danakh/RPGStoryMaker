using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Characters;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Cleric and Druid features of levels 16 to 20 in fights: Supreme Healing (Life Domain, level 17 — the heal dice of a
/// spell or Channel Divinity use their maximum instead of being rolled, read by <c>FightSpells.cs</c> and Divine Spark's
/// registry ability).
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
}
