using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Bard and Warlock levels 6 to 10 in fights: Countercharm, Dark One's Own Luck (Fiend Patron), Lifedrinker (Pact of the Blade).
/// Magical Discoveries, Magical Secrets, Contact Patron and the bigger slots are data (grants, spell choices).
/// </summary>
public sealed partial class Fight
{
    /// <summary>
    /// Countercharm (Bard level 7): a party character failing a saving throw against an effect that applies Charmed or Frightened
    /// gets the roll rerolled with Advantage by the Reaction of a Bard of the party within 30 feet (or the character itself).
    /// </summary>
    private D20TestResult Countercharm(Combatant c, D20TestSetup setup, Condition? against, D20TestResult result)
    {
        if (against is not (Condition.Charmed or Condition.Frightened) || !c.OnPartySide || result.Success != false || result.AutoFailed)
            return result;
        var bard = Party.FirstOrDefault(p => !p.Dead && !p.IsDown && !p.Incapacitated && !p.ReactionUsed
            && Distance(p, c) <= 30 && StatsOf(p).CountercharmSource is not null && Reacts(p, ReactionSettings.Countercharm));
        if (bard is null)
            return result;
        bard.ReactionUsed = true;
        var source = StatsOf(bard).CountercharmSource!;
        var first = Dice(result);
        setup.AddAdvantage(source, RollMode.Advantage);
        Say(LocalizedText.Create(l => l.Pick($"  {bard.Name[l]} — {source[l]} (Réaction) : le jet de sauvegarde raté de {c.Name[l]} {first} est relancé avec l’Avantage.",
            $"  {bard.Name[l]} — {source[l]} (Reaction): {c.Name[l]}’s failed saving throw {first} is rerolled with Advantage.")));
        return D20TestResolver.Resolve(setup, _random);
    }

    /// <summary>Dark One's Own Luck: a failed save of a party character that 1d10 can turn gets it (after the other rerolls).</summary>
    private D20TestResult DarkLuck(Combatant c, D20TestResult result)
    {
        if (!c.IsPlayer || result.Success != false)
            return result;
        var sheet = ActorSheet;
        if (Characters.DarkOnesOwnLuck.Boost(Stats(), ref sheet, ref result, _random) is { } luck)
        {
            ActorSheet = sheet;
            Say(LocalizedText.Create(l => $"  {c.Name[l]}{luck[l]}"));
        }
        return result;
    }

    /// <summary>
    /// Lifedrinker (Pact of the Blade, Warlock level 9): once per turn, a hit with the pact weapon deals 1d6 more Necrotic damage
    /// (the engine always picks Necrotic, the type most creatures bear) and the Warlock may spend a Hit Point Die to regain
    /// the roll plus the Constitution modifier (minimum 1).
    /// </summary>
    private void Lifedrinker(Combatant pc, AttackOption option, Combatant target, bool critical)
    {
        var stats = StatsOf(pc);
        if (stats.LifedrinkerSource is not { } source || pc.IsDown || option.ItemId is null || !PactWeapon.IsPactWeapon(stats, option.ItemId)
            || pc.LifedrinkerTurn == _turnCounter)
            return;
        pc.LifedrinkerTurn = _turnCounter;
        var (value, text) = RollDamage(DiceExpression.Parse("1d6"), critical, greatWeapon: false);
        Damage(pc, option, target, value, DamageType.Necrotic, critical, LocalizedText.Create(l => $"{source[l]} {text}"));
        if (pc.HitPoints >= pc.MaxHitPoints || stats.RemainingHitDice == 0 || pc.Sheet.CannotRegainHitPoints)
            return;
        int roll = _random.NextInt(1, stats.HitDie);
        int con = stats.AbilityModifier(Ability.Constitution);
        pc.Sheet = pc.Sheet with { ExpendedHitDice = pc.Sheet.ExpendedHitDice + 1 };
        int healed = Heal(pc, Math.Max(1, roll + con));
        Say(LocalizedText.Create(l => l.Pick($"  {source[l]} : {pc.Name[l]} dépense un dé de vie 1d{stats.HitDie} [{roll}] et récupère {healed} PV ({pc.HitPoints}/{pc.MaxHitPoints}).",
            $"  {source[l]}: {pc.Name[l]} spends a Hit Point Die 1d{stats.HitDie} [{roll}] and regains {healed} HP ({pc.HitPoints}/{pc.MaxHitPoints}).")));
    }
}
