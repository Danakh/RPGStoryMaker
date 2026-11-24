using Rpg.Core.Dice;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Traits of the strongest stat blocks played by the engine (CR 8–10): Evasion (the assassin), Light Sensitivity (the cloaker)
/// and Multiple Heads (the hydra, whose Multiattack makes as many Bite attacks as it has living heads).
/// </summary>
public sealed partial class Fight
{
    // ───────────── Evasion ─────────────

    /// <summary>The Evasion of <paramref name="c"/> when it applies now (it is not Incapacitated).</summary>
    private static EvasionTrait? Evasion(Combatant c) =>
        c.Monster?.Traits.OfType<EvasionTrait>().FirstOrDefault() is { } evasion && !c.Incapacitated ? evasion : null;

    // ───────────── Light Sensitivity ─────────────

    /// <summary>Light Sensitivity: Disadvantage on the monster's attack rolls while it stands in Bright Light.</summary>
    private void AddLightSensitivity(D20TestSetup setup, Combatant c)
    {
        if (c.Monster?.Traits.OfType<LightSensitivityTrait>().FirstOrDefault() is { } sensitivity && LightAt(c) == LightLevel.Bright)
            setup.AddAdvantage(sensitivity.Name, RollMode.Disadvantage);
    }

    // ───────────── Multiple Heads ─────────────

    // The state lives in Combatant.SpellsCast (saved with the fight): the living heads, the heads lost since the hydra's last
    // turn, the damage taken this turn and whether it took Fire damage since its last turn.
    private const string HeadsKey = "trait:heads";
    private const string HeadsLostKey = "trait:heads-lost";
    private const string HeadDamageKey = "trait:head-damage";
    private const string HeadsBurnedKey = "trait:heads-burned";

    private static MultipleHeadsTrait? MultipleHeads(Combatant c) => c.Monster?.Traits.OfType<MultipleHeadsTrait>().FirstOrDefault();

    private static void SetCount(Combatant c, string key, int value) =>
        c.SpellsCast = new Dictionary<string, int>(c.SpellsCast) { [key] = value };

    /// <summary>The living heads of a monster with Multiple Heads (null: it has none of that trait).</summary>
    public static int? HeadsOf(Combatant c) =>
        MultipleHeads(c) is { } trait ? c.SpellsCast.TryGetValue(HeadsKey, out int heads) ? heads : trait.Heads : null;

    /// <summary>The number of attacks of a Multiattack: the Bite attacks of a hydra are one per living head.</summary>
    private static int? MultiattackCount(Combatant c) =>
        c.Monster?.Traits.OfType<MultiattackTrait>().FirstOrDefault() is { } multiattack ? HeadsOf(c) ?? multiattack.Count : null;

    /// <summary>Multiple Heads: the damage a hydra takes counts toward a head dying this turn; Fire damage stops its heads from growing back.</summary>
    private static void CountHeadDamage(Combatant target, string key, int amount)
    {
        if (amount > 0 && MultipleHeads(target) is not null)
            SetCount(target, key, target.SpellsCast.GetValueOrDefault(key) + amount);
    }

    private static void CountHeadDamage(Combatant target, DamageType type, int amount)
    {
        CountHeadDamage(target, HeadDamageKey, amount);
        if (amount > 0 && type == DamageType.Fire && MultipleHeads(target) is not null)
            SetCount(target, HeadsBurnedKey, 1);
    }

    /// <summary>
    /// The end of any turn: a hydra that took 25 damage or more during it loses a head (and dies with its last one). At the end
    /// of the hydra's own turn it grows two heads for each head lost since its last turn and regains Hit Points, unless Fire
    /// damage stopped it.
    /// </summary>
    private void HydraHeads(Combatant turn)
    {
        foreach (var hydra in _order.Where(c => !c.Dead && MultipleHeads(c) is not null).ToList())
        {
            var trait = MultipleHeads(hydra)!;
            int taken = hydra.SpellsCast.GetValueOrDefault(HeadDamageKey);
            SetCount(hydra, HeadDamageKey, 0);
            int heads = HeadsOf(hydra)!.Value;
            if (taken >= trait.Threshold && heads > 0)
            {
                heads--;
                SetCount(hydra, HeadsKey, heads);
                SetCount(hydra, HeadsLostKey, hydra.SpellsCast.GetValueOrDefault(HeadsLostKey) + 1);
                if (heads == 0)
                {
                    hydra.HitPoints = 0;
                    hydra.Dead = true;
                    hydra.Conditions = hydra.Conditions.Without(Condition.Unconscious);
                    Say(LocalizedText.Create(l => l.Pick($"{hydra.Name[l]} perd sa dernière tête ({taken} dégâts ce tour) : il meurt.", $"{hydra.Name[l]} loses its last head ({taken} damage this turn): it dies.")),
                        LocalizedText.Create(l => l.Pick($"La dernière tête de {hydra.Name[l]} tombe : la bête s’effondre.", $"The last head of {hydra.Name[l]} falls: the beast collapses.")));
                    CheckOutcome();
                    return;
                }
                Say(LocalizedText.Create(l => l.Pick($"{hydra.Name[l]} — {trait.Name[l]} : {taken} dégâts ce tour, une tête meurt ({heads} restantes).", $"{hydra.Name[l]} — {trait.Name[l]}: {taken} damage this turn, a head dies ({heads} left).")),
                    LocalizedText.Create(l => l.Pick($"Une tête de {hydra.Name[l]} est tranchée !", $"A head of {hydra.Name[l]} is cut off!")));
            }
            if (hydra != turn)
                continue;
            int lost = hydra.SpellsCast.GetValueOrDefault(HeadsLostKey);
            bool burned = hydra.SpellsCast.GetValueOrDefault(HeadsBurnedKey) > 0;
            SetCount(hydra, HeadsLostKey, 0);
            SetCount(hydra, HeadsBurnedKey, 0);
            if (lost == 0 || heads == 0)
                continue;
            if (burned)
            {
                Say(LocalizedText.Create(l => l.Pick($"{hydra.Name[l]} a subi du feu depuis son dernier tour : ses têtes ne repoussent pas ({trait.Name[l]}).", $"{hydra.Name[l]} took Fire damage since its last turn: its heads don’t grow back ({trait.Name[l]}).")));
                continue;
            }
            int grown = lost * trait.Regrow;
            SetCount(hydra, HeadsKey, heads + grown);
            int before = hydra.HitPoints;
            if (trait.Heal > 0)
                Heal(hydra, trait.Heal);
            Say(LocalizedText.Create(l => l.Pick($"{hydra.Name[l]} fait repousser {grown} têtes ({trait.Name[l]}) : {heads + grown} têtes, {before} → {hydra.HitPoints} PV.",
                $"{hydra.Name[l]} grows {grown} new heads ({trait.Name[l]}): {heads + grown} heads, {before} → {hydra.HitPoints} HP.")),
                LocalizedText.Create(l => l.Pick($"De nouvelles têtes jaillissent du cou de {hydra.Name[l]} !", $"New heads burst from {hydra.Name[l]}’s neck!")));
        }
    }
}
