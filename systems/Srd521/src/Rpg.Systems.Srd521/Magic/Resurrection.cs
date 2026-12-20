using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Magic;

/// <summary>
/// Bringing the dead back (reversible death, milestone 2a): the windows of Revivify, Raise Dead, Reincarnate and the level 7
/// Resurrection, what they do to a dead sheet, the time a body has been dead on the game clock, and the cost of the costly
/// components.
/// <para>
/// The game's rules where the SRD says nothing: the death of a character is not final while the party can bring them back
/// (<see cref="Game.Srd521Party.IsOver"/>); the costly material component is paid in coins from the party's purses (the caster's
/// first), not as a gem; Reincarnate and Resurrection give the new/revived body full Hit Points; Gentle Repose stops the clock of
/// the body for its 10 days (<see cref="CharacterSheet.PreservedMinutes"/>); a body dead before the clock was kept
/// (<see cref="CharacterSheet.MinutesDead"/> null) is too old to be brought back; the Reincarnate table is the English one for
/// both languages (the French table lists the species in another order); Resurrection's own tax on the caster (no spells and
/// Disadvantage on D20 Tests until a Long Rest, when the body has been dead 365 days or more) is not modeled; an NPC priest
/// (<see cref="Game.Srd521Party.BringBackOptions"/>) casts Raise Dead, Reincarnate, Resurrection and True Resurrection at the
/// "Spellcasting Services" price (<see cref="Game.Srd521Party.PriestCostGp"/>).
/// </para>
/// </summary>
public static class Resurrection
{
    public const string ReviveEffect = "revive", RaiseDeadEffect = "raise-dead", ReincarnateEffect = "reincarnate", GentleReposeEffect = "gentle-repose",
        ResurrectionEffect = "resurrection", TrueResurrectionEffect = "true-resurrection";

    public const int DayMinutes = 24 * 60;

    /// <summary>"Died within the last minute" (Revivify).</summary>
    public const int RevivifyMinutes = 1;

    /// <summary>"Dead no longer than 10 days" (Raise Dead, Reincarnate), and the length of Gentle Repose.</summary>
    public const int TenDaysMinutes = 10 * DayMinutes;

    /// <summary>"Dead no longer than a century" (Resurrection), the game's rule: 100 years of 365 days, no leap years.</summary>
    public const int CenturyMinutes = 100 * 365 * DayMinutes;

    /// <summary>"Dead no longer than 200 years" (True Resurrection), same rule: years of 365 days.</summary>
    public const int TwoHundredYearsMinutes = 200 * 365 * DayMinutes;

    /// <summary>Raise Dead and Resurrection: −4 to D20 Tests, 1 less per Long Rest (True Resurrection has no penalty).</summary>
    public const int RaiseDeadPenalty = 4;

    /// <summary>The species of Reincarnate's 1d10 (1: roll again).</summary>
    public static readonly IReadOnlyList<string> ReincarnateSpecies = ["dragonborn", "dwarf", "elf", "gnome", "goliath", "halfling", "human", "orc", "tiefling"];

    /// <summary>The spells that bring a dead character back to life.</summary>
    public static bool IsResurrection(SpellDefinition spell) => spell.Effect is SpellSpecialEffect { Id: ReviveEffect or RaiseDeadEffect or ReincarnateEffect or ResurrectionEffect or TrueResurrectionEffect };

    /// <summary>The spells that act on a dead body, whether they revive it or not.</summary>
    public static bool TargetsDead(SpellDefinition spell) => IsResurrection(spell) || spell.Effect is SpellSpecialEffect { Id: GentleReposeEffect };

    /// <summary>How long after death the spell still works, in minutes of game time.</summary>
    public static int WindowMinutes(SpellDefinition spell) => spell.Effect switch
    {
        SpellSpecialEffect { Id: ReviveEffect } => RevivifyMinutes,
        SpellSpecialEffect { Id: ResurrectionEffect } => CenturyMinutes,
        SpellSpecialEffect { Id: TrueResurrectionEffect } => TwoHundredYearsMinutes,
        _ => TenDaysMinutes,
    };

    /// <summary>Why <paramref name="spell"/> cannot act on <paramref name="dead"/>; null when it can.</summary>
    public static LocalizedText? Cannot(CharacterSheet dead, SpellDefinition spell)
    {
        if (!dead.Dead)
            return LocalizedText.Create(l => l.Pick($"{dead.Name} n’est pas mort.", $"{dead.Name} is not dead."));
        if (dead.BecameMonster is not null)
            return LocalizedText.Create(l => l.Pick($"{dead.Name} n’est plus lui-même : aucun sort ne le ramène.", $"{dead.Name} is no longer themself: no spell brings them back."));
        if (spell.Effect is SpellSpecialEffect { Id: GentleReposeEffect })
            return null;
        if (dead.MinutesDead is not { } minutes)
            return LocalizedText.Create(l => l.Pick($"{dead.Name} est mort depuis trop longtemps.", $"{dead.Name} has been dead for too long."));
        if (minutes >= WindowMinutes(spell))
            return LocalizedText.Create(l => l.Pick(
                $"{dead.Name} est mort depuis trop longtemps pour {spell.Name[l]} ({Window(spell)[l]} au plus).",
                $"{dead.Name} has been dead for too long for {spell.Name[l]} ({Window(spell)[l]} at most)."));
        return null;
    }

    private static LocalizedText Window(SpellDefinition spell) => spell.Effect switch
    {
        SpellSpecialEffect { Id: ReviveEffect } => new("1 minute", "1 minute"),
        SpellSpecialEffect { Id: ResurrectionEffect } => new("100 ans", "100 years"),
        SpellSpecialEffect { Id: TrueResurrectionEffect } => new("200 ans", "200 years"),
        _ => new("10 jours", "10 days"),
    };

    /// <summary>The time a body has been dead goes on with the game clock, except under Gentle Repose.</summary>
    public static CharacterSheet Age(CharacterSheet dead, int minutes)
    {
        if (!dead.Dead || minutes <= 0 || dead.MinutesDead is not { } already)
            return dead;
        int preserved = Math.Min(dead.PreservedMinutes, minutes);
        return dead with { MinutesDead = already + (minutes - preserved), PreservedMinutes = dead.PreservedMinutes - preserved };
    }

    /// <summary>Gentle Repose on a body: its time stops for 10 days.</summary>
    public static CharacterSheet Preserve(CharacterSheet dead) => dead with { PreservedMinutes = TenDaysMinutes };

    /// <summary>
    /// The sheet of <paramref name="dead"/> brought back by <paramref name="spell"/>: alive with 1 Hit Point (Reincarnate and
    /// Resurrection: set to the maximum by the caller, Reincarnate once the new species is known), one Exhaustion level less,
    /// poison neutralized (Raise Dead, Reincarnate, Resurrection), the −4 of Raise Dead and Resurrection; Reincarnate rolls the
    /// new species (<paramref name="random"/>, 1d10, a 1 rolls again).
    /// </summary>
    public static (CharacterSheet Sheet, LocalizedText Note) Revive(CharacterSheet dead, SpellDefinition spell, RulesCatalog catalog, IRandomSource random)
    {
        var sheet = dead with
        {
            Dead = false,
            MinutesDead = null,
            PreservedMinutes = 0,
            CurrentHitPoints = 1,
            TemporaryHitPoints = 0,
            ExhaustionLevel = Math.Max(0, dead.ExhaustionLevel - 1),
            ActiveConditions = dead.ActiveConditions.Where(c => c is not (Condition.Unconscious or Condition.Prone)).ToList(),
        };
        // Resurrection and True Resurrection ("the creature returns to life with all its Hit Points"): the caller
        // (Game.Srd521Party.Resurrect) also raises Current Hit Points to the maximum, as it already does for Reincarnate.
        var note = spell.Effect is SpellSpecialEffect { Id: ResurrectionEffect or TrueResurrectionEffect }
            ? LocalizedText.Create(l => l.Pick($"{dead.Name} revient à la vie avec tous ses points de vie", $"{dead.Name} returns to life with all its Hit Points"))
            : LocalizedText.Create(l => l.Pick($"{dead.Name} revient à la vie avec 1 point de vie", $"{dead.Name} returns to life with 1 Hit Point"));
        if (spell.Effect is SpellSpecialEffect { Id: RaiseDeadEffect or ReincarnateEffect or ResurrectionEffect or TrueResurrectionEffect })
            sheet = sheet.WithoutCondition(Condition.Poisoned);
        if (spell.Effect is SpellSpecialEffect { Id: RaiseDeadEffect or ResurrectionEffect })
        {
            sheet = sheet with { D20Penalty = RaiseDeadPenalty };
            var first = note;
            note = LocalizedText.Create(l => first[l] + l.Pick($", malus de −{RaiseDeadPenalty} aux Tests d20 (réduit de 1 à chaque Repos long)", $", −{RaiseDeadPenalty} penalty to D20 Tests (reduced by 1 per Long Rest)"));
        }
        else if (spell.Effect is SpellSpecialEffect { Id: ReincarnateEffect })
        {
            int roll;
            do
                roll = random.NextInt(1, 10);
            while (roll == 1);
            var species = catalog.Species[ReincarnateSpecies[roll - 2]];
            var kept = sheet.Choices.Where(c => !c.Key.StartsWith($"species.{dead.SpeciesId}.", StringComparison.Ordinal)).ToDictionary(c => c.Key, c => c.Value);
            sheet = sheet with { SpeciesId = species.Id, Size = null, Choices = kept };
            note = LocalizedText.Create(l => l.Pick(
                $"{dead.Name} revient dans un nouveau corps (1d10 : {roll}) : {species.Name[l]} ; ses choix d’espèce restent à faire",
                $"{dead.Name} returns in a new body (1d10: {roll}): {species.Name[l]}; the species choices are still to make"));
        }
        return (sheet, note);
    }

    /// <summary>The purses after paying <paramref name="costGp"/> GP, the first purse first; null when they do not cover it.</summary>
    public static IReadOnlyList<Money>? Pay(IReadOnlyList<Money> purses, int costGp)
    {
        long owed = Money.Gp(costGp).CopperPieces;
        if (purses.Sum(p => p.CopperPieces) < owed)
            return null;
        var left = new List<Money>();
        foreach (var purse in purses)
        {
            long taken = Math.Min(owed, purse.CopperPieces);
            left.Add(new Money(purse.CopperPieces - taken));
            owed -= taken;
        }
        return left;
    }
}
