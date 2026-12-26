using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>Bard features in fights: Cutting Words (College of Lore). Bardic Inspiration itself is given to other creatures: none in solo fights.</summary>
public sealed partial class Fight
{
    /// <summary>Bardic Inspiration uses left, 0 without the feature.</summary>
    public int RemainingBardicInspiration => Stats().BardicInspiration is { } feature ? Stats().RemainingUses(feature) : 0;

    /// <summary>
    /// Cutting Words: a monster's attack roll hits the player character; when the Bardic Inspiration die can turn it into a miss,
    /// the Reaction subtracts it. Returns the new total, or null when not used.
    /// </summary>
    private int? CuttingWords(int attackTotal)
    {
        var pc = Actor;
        var stats = Stats();
        if (stats.CuttingWordsSource is not { } source || stats.BardicInspirationDie is not { } die || pc.ReactionUsed || pc.Incapacitated
            || RemainingBardicInspiration == 0)
            return null;
        var dice = DiceExpression.Parse(die);
        int sides = dice.Terms.OfType<DiceTerm>().First().Sides;
        // Worth it when the average roll would make the attack miss.
        if (attackTotal - (sides + 1) / 2 >= pc.ArmorClass || !Reacts(pc, ReactionSettings.CuttingWords))
            return null;
        pc.ReactionUsed = true;
        ActorSheet = ActorSheet.WithExpendedUse(CharacterStats.BardicInspirationId);
        int roll = _random.NextInt(1, sides);
        int total = attackTotal - roll;
        Say(LocalizedText.Create(l => l.Pick($"  {pc.Name[l]} — {source[l]} (Réaction) : {die} [{roll}], le jet d’attaque passe à {total} contre CA {pc.ArmorClass}.",
            $"  {pc.Name[l]} — {source[l]} (Reaction): {die} [{roll}], the attack roll becomes {total} vs AC {pc.ArmorClass}.")));
        return total;
    }
}
