using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Bard and Warlock levels 16 to 20 in fights: the Bard's Superior Inspiration (level 18, regains Bardic Inspiration uses
/// when Initiative is rolled, like Perfect Focus and Persistent Rage). Everything else of this slice is data: bigger spell
/// slots and prepared spells (<c>spellcasting-17/18/19/20</c>), the Warlock's level 9 Mystic Arcanum and tenth Eldritch
/// Invocation, Epic Boon at level 19 (the generic <c>featChoice</c> pattern), Words of Creation (<c>alwaysPreparedSpells</c>
/// for Power Word Heal and Power Word Kill — already played by <see cref="FightLevel9Spells"/> — targeting a second creature
/// within 10 feet stays told: this engine's spellcasting always resolves against a single target). The Warlock's Eldritch
/// Master (level 20) upgrades Magical Cunning, which this engine never modeled mechanically (Jalon 2b): it stays told too.
/// </summary>
public sealed partial class Fight
{
    /// <summary>Superior Inspiration (Bard level 18): when the fight starts, Bardic Inspiration uses are regained up to 2 if fewer.</summary>
    private void SuperiorInspirationRefresh()
    {
        var stats = Stats();
        if (stats.SuperiorInspirationSource is not { } feature || stats.BardicInspiration is not { } inspiration)
            return;
        int remaining = stats.RemainingUses(inspiration);
        int target = Math.Min(2, inspiration.Maximum);
        if (target <= remaining)
            return;
        ActorSheet = ActorSheet.WithExpendedUse(inspiration.Id, remaining - target);
        Say(LocalizedText.Create(l => l.Pick($"{Actor.Name[l]} — {feature[l]} : utilisations d’Inspiration bardique {remaining} → {target}.",
            $"{Actor.Name[l]} — {feature[l]}: Bardic Inspiration uses {remaining} → {target}.")));
    }
}
