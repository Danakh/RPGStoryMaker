using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// The 7 Epic Boon feats (level 19, <c>Content/Data/feats.json</c> category "epicBoon") played by the engine. Their Ability
/// Score Increase (every boon, +1 to 30 instead of the usual 20) is data (<see cref="AbilityScoreIncreaseChoiceGrant"/>,
/// <see cref="AbilityScoreIncreaseChoiceGrant.Maximum"/>); Boon of Dimensional Travel is Misty Step cast at will
/// (<see cref="AlwaysPreparedSpellsGrant"/>, no engine code); Boon of the Night Spirit's Shadowy Form is simplified to
/// Resistance to Necrotic damage (<see cref="DamageResistanceGrant"/>, the game's rule: the SRD's broader, light-conditional
/// Resistance to everything but Psychic and Radiant is not modeled); Boon of Spell Recall's Free Casting is
/// <c>Magic/Spellcasting.Cast</c>'s own 1d4. Boon of Combat Prowess, Boon of Irresistible Offense, Boon of the Night Spirit
/// (Merge with Shadows' eligibility) and Boon of Truesight (<c>Combat/FightLight.cs</c>) are read straight from
/// <c>CharacterStats.Feats</c> by their feat id, below: they carry no other state.
/// </summary>
public sealed partial class Fight
{
    public const string BoonOfCombatProwess = "boon-of-combat-prowess";
    public const string BoonOfIrresistibleOffense = "boon-of-irresistible-offense";
    public const string BoonOfTheNightSpirit = "boon-of-the-night-spirit";
    public const string BoonOfTruesight = "boon-of-truesight";

    /// <summary>Boon of Combat Prowess, Peerless Aim: once per turn, a missed attack roll becomes a hit (resets at the start of the attacker's next turn).</summary>
    private bool PeerlessAim(Combatant attacker)
    {
        if (!attacker.IsPlayer || attacker.PeerlessAimTurn == _turnCounter || !StatsOf(attacker).Feats.Contains(BoonOfCombatProwess))
            return false;
        attacker.PeerlessAimTurn = _turnCounter;
        Say(LocalizedText.Create(l => $"  {attacker.Name[l]}" + l.Pick(" — Visée infaillible : l’attaque touche.", " — Peerless Aim: the attack hits.")));
        return true;
    }

    /// <summary>Boon of Irresistible Offense, Overcome Defenses: Bludgeoning, Piercing and Slashing damage the character deals always ignores Resistance (the exact SRD text: not Immunity).</summary>
    private bool IgnoresPhysicalResistance(Combatant attacker, DamageType type) =>
        attacker.IsPlayer && type is DamageType.Bludgeoning or DamageType.Piercing or DamageType.Slashing && StatsOf(attacker).Feats.Contains(BoonOfIrresistibleOffense);

    /// <summary>
    /// Boon of Irresistible Offense, Overwhelming Strike: when the attack roll's natural die is 20, extra damage of the
    /// attack's own type equal to the ability score <see cref="AbilityScoreIncreaseChoiceGrant.ForOverwhelmingStrike"/> raised
    /// (the current score, not the +1 alone).
    /// </summary>
    private int OverwhelmingStrike(Combatant attacker, D20TestResult result, DamageType damageType, int total, List<LocalizedText> parts)
    {
        if (result.Natural != 20 || !attacker.IsPlayer || StatsOf(attacker).IrresistibleOffenseAbility is not { } ability)
            return total;
        int extra = StatsOf(attacker).Abilities[ability];
        if (extra <= 0)
            return total;
        parts.Add(LocalizedText.Create(l => l.Pick($"+ {extra} (Frappe écrasante)", $"+ {extra} (Overwhelming Strike)")));
        return total + extra;
    }

    /// <summary>Boon of Fate, Improve Fate (the game's rule: see <see cref="BoonOfFateGrant"/>): once per fight (or Short/Long Rest), when Initiative is rolled, the use is regained.</summary>
    private void BoonOfFateRefresh()
    {
        var stats = Stats();
        if (stats.BoonOfFate is not { } feature || stats.RemainingUses(feature) > 0)
            return;
        var expended = new Dictionary<string, int>(ActorSheet.ExpendedUses);
        expended.Remove(feature.Id);
        ActorSheet = ActorSheet with { ExpendedUses = expended };
        Say(LocalizedText.Create(l => l.Pick($"{Actor.Name[l]} — {feature.Name[l]} : utilisation regagnée.", $"{Actor.Name[l]} — {feature.Name[l]}: use regained.")));
    }

    /// <summary>
    /// Boon of Fate, Improve Fate: 2d4 applied as a bonus to a party member's (<see cref="Combatant.OnPartySide"/>: the
    /// hero, a companion or an ally) failed ability check or saving throw that could turn it into a success, or as a
    /// penalty to an enemy's successful one that could turn it into a failure. Held by whichever party member still has the
    /// feat's use; spent on the first roll it can help with, regained when Initiative is rolled (<see cref="BoonOfFateRefresh"/>)
    /// or a Short or Long Rest ends. The game's rule: not on attack rolls (like every other +d-to-a-D20-Test boost already
    /// in the engine), and the SRD's 60-foot range between the user and the creature affected is not enforced.
    /// </summary>
    private D20TestResult BoostFate(Combatant c, D20TestResult result)
    {
        if (result.AutoFailed || result.Spec.Kind == D20TestKind.AttackRoll || result.Spec.Dc is not { } dc)
            return result;
        bool bonus = c.OnPartySide && result.Success == false && dc - result.Total <= 8;
        bool penalty = c.IsEnemy && result.Success == true && result.Total - dc < 8;
        if (!bonus && !penalty)
            return result;
        var holder = Party.FirstOrDefault(p => !p.Dead && !p.IsDown && StatsOf(p).BoonOfFate is { } f && StatsOf(p).RemainingUses(f) > 0);
        if (holder is null)
            return result;
        var feature = StatsOf(holder).BoonOfFate!;
        holder.Sheet = holder.Sheet.WithExpendedUse(feature.Id);
        int first = _random.NextInt(1, 4), second = _random.NextInt(1, 4);
        int roll = first + second;
        int applied = bonus ? roll : -roll;
        result.Setup.AddModifier(feature.Name, applied);
        result = result with { Total = result.Total + applied };
        bool succeeds = result.Total >= dc;
        Say(LocalizedText.Create(l => $"  {holder.Name[l]} — {feature.Name[l]}"
            + l.Pick($" ({(bonus ? "bonus" : "malus")}, pour {c.Name[l]}) : 2d4 [{first}, {second}] → {result.Total}, {(succeeds ? "réussite" : "échec")}.",
                $" ({(bonus ? "bonus" : "penalty")}, for {c.Name[l]}): 2d4 [{first}, {second}] → {result.Total}, {(succeeds ? "success" : "failure")}.")));
        return result;
    }

    /// <summary>Null when the character can become Invisible as a Bonus Action (Boon of the Night Spirit, Merge with Shadows).</summary>
    public LocalizedText? CanMergeWithShadows() => Try(() => PrepareMergeWithShadows());

    private void PrepareMergeWithShadows()
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer || !StatsOf(c).Feats.Contains(BoonOfTheNightSpirit))
            throw new LocalizedException("Vous n’avez pas la Faveur de l’esprit nocturne.", "You don’t have the Boon of the Night Spirit.");
        if (c.Conditions.Has(Condition.Invisible))
            throw new LocalizedException("Déjà Invisible.", "Already Invisible.");
        if (c.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
    }

    /// <summary>
    /// Merge with Shadows (the game's rule: Invisible until the start of the character's next turn, like Dodging; the SRD's
    /// Dim Light or Darkness prerequisite and its "ends after an action, a Bonus Action or a Reaction" are not enforced).
    /// </summary>
    public void MergeWithShadows()
    {
        PrepareMergeWithShadows();
        var c = Current;
        c.BonusActionUsed = true;
        c.NightSpiritHiding = true;
        c.Conditions = c.Conditions.With(Condition.Invisible);
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} — Fusion avec l’ombre : Invisible jusqu’au début de son prochain tour.",
            $"{c.Name[l]} — Merge with Shadows: Invisible until the start of their next turn.")));
    }
}

/// <summary>
/// Boon of Fate, Improve Fate (level 19) outside a fight: no enemy to hinder there, so only the bonus case applies
/// (<c>Combat/Fight.cs</c>'s <c>BoostFate</c> also helps other party members and hinders enemies, with the same feature).
/// </summary>
public static class EpicBoons
{
    /// <summary>
    /// Adds 2d4 to <paramref name="result"/> when it failed and the die could turn it into a success; returns the line to
    /// append to the roll (null when not used) and the sheet with the Boon of Fate use expended.
    /// </summary>
    public static LocalizedText? BoostFate(CharacterStats stats, ref CharacterSheet sheet, ref D20TestResult result, IRandomSource random)
    {
        if (stats.BoonOfFate is not { } feature || stats.RemainingUses(feature) == 0 || result.Success != false || result.AutoFailed
            || result.Spec.Kind == D20TestKind.AttackRoll || result.Spec.Dc is not { } dc || dc - result.Total > 8)
            return null;
        int first = random.NextInt(1, 4), second = random.NextInt(1, 4);
        int roll = first + second;
        result.Setup.AddModifier(feature.Name, roll);
        result = result with { Total = result.Total + roll };
        sheet = sheet.WithExpendedUse(feature.Id);
        int total = result.Total;
        bool success = total >= dc;
        return LocalizedText.Create(l => l.Pick($" ({feature.Name[l]} : 2d4 [{first}, {second}] → {total}, {(success ? "réussite" : "échec")})",
            $" ({feature.Name[l]}: 2d4 [{first}, {second}] → {total}, {(success ? "success" : "failure")})"));
    }
}
