using Rpg.Localization;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Reversible death in a fight: a party character who died stays on the field (dead, <see cref="Combatant.DeadRounds"/> counting
/// the rounds) and Revivify, cast by a companion (<see cref="CompanionTactics"/>) or by the hero, brings them back with 1 Hit
/// Point within one minute (10 rounds). Raise Dead and Reincarnate take an hour: outside fights only (<c>Magic.Resurrection</c>).
/// </summary>
public sealed partial class Fight
{
    /// <summary>Rounds in the minute Revivify allows.</summary>
    public const int RevivifyRounds = 10;

    /// <summary>The party characters dead in this fight that Revivify can still bring back.</summary>
    public IEnumerable<Combatant> Fallen => Party.Where(p => p.Dead && p.IsPlayer && p.BecameMonster is null && p.Sheet.BecameMonster is null && p.DeadRounds < RevivifyRounds);

    /// <summary>Whether the party's purses cover <paramref name="costGp"/> (the game's rule: costly components are paid in coins).</summary>
    public bool CanPayComponent(int costGp) => Resurrection.Pay([.. Party.Select(p => p.Sheet.Purse)], costGp) is not null;

    /// <summary>Pays a costly component from the party's purses, <paramref name="caster"/>'s first.</summary>
    private void PayComponent(Combatant caster, int costGp)
    {
        var members = Party.OrderByDescending(p => p == caster).ToList();
        var left = Resurrection.Pay([.. members.Select(p => p.Sheet.Purse)], costGp)!;
        for (int i = 0; i < members.Count; i++)
            members[i].Sheet = members[i].Sheet with { Purse = left[i] };
    }

    internal static IReadOnlyList<SpecialSpell> ResurrectionSpecials { get; } =
    [
        new(Resurrection.ReviveEffect)
        {
            TargetsAlly = true,
            TargetsDead = true,
            Offered = fight => fight.Fallen.Any(),
            Cast = (fight, cast) =>
            {
                var back = cast.Target!;
                if (cast.Spell.MaterialCostGp is { } gp && cast.Plan.Cost != CastCost.Scroll) // a Spell Scroll needs no Material component
                    fight.PayComponent(cast.Caster, gp);
                back.Dead = false;
                back.HitPoints = 1;
                back.Stable = false;
                back.DeathSaveSuccesses = back.DeathSaveFailures = 0;
                back.DeadRounds = 0;
                back.Conditions = back.Conditions.Without(Condition.Unconscious);
                fight.Say(cast.Line($"{back.Name[Language.French]} revient à la vie avec 1 point de vie.", $"{back.Name[Language.English]} returns to life with 1 Hit Point."));
            },
        },
        new(Resurrection.RaiseDeadEffect) { NoUseInFights = true, Cast = (_, _) => { } },
        new(Resurrection.ReincarnateEffect) { NoUseInFights = true, Cast = (_, _) => { } },
        new(Resurrection.GentleReposeEffect) { NoUseInFights = true, Cast = (_, _) => { } },
        // True Resurrection (1 hour): like Raise Dead and Reincarnate, outside fights only (the GM's resurrect action).
        new(Resurrection.TrueResurrectionEffect) { NoUseInFights = true, Cast = (_, _) => { } },
    ];
}
