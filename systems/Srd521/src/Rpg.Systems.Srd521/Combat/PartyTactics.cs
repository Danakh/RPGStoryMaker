using Rpg.Systems.Srd521.Definitions;
using Rpg.Tactics;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// How a member of the party fights on a map when nobody commands them (a companion left to their tactics, the "Automatic turn"
/// button, the automatic player): who shoots or casts best keeps their distance under cover, who strikes best leaves the others
/// room around the enemy, whoever watches over the player character (<see cref="CompanionWho.Hero"/>) stays by them and strikes those who
/// threaten them. Everyone thinks of the others: the enemy closest to falling goes first.
/// </summary>
internal sealed class PartyTactics : MapTactics
{
    /// <summary>A bodyguard goes no farther than this from whom they guard, in squares, without an enemy to strike.</summary>
    private const int Beside = 2;

    private readonly Combatant? _guarded;

    public PartyTactics(Fight fight, Combatant member) : base(fight, member, RoleOf(fight, member), MonsterDiscipline.Trained)
    {
        if (member.IsCompanion && fight.Player is { Dead: false } hero
            && (member.Tactics ?? CompanionTactics.Default).Rules.Any(r => r.Action == CompanionAction.Heal && r.Who == CompanionWho.Hero))
            _guarded = hero;
    }

    /// <summary>What a member does best: their attacks and attack cantrips compared, whatever stands next to them now.</summary>
    public static MonsterRole RoleOf(Fight fight, Combatant member)
    {
        var options = CombatTactics.OptionsOf(fight, member, whole: true).ToList();
        double Damage(AttackOption o) => o.NoDamage ? 0 : o.AverageDamage;
        // Nor a touch cantrip (Chill Touch) a fighter.
        double melee = options.Where(o => o.Melee && o.SpellId is null).Select(Damage).DefaultIfEmpty(0).Max();
        // A dagger thrown a few squares away does not make a shooter.
        double ranged = options.Where(o => !o.Melee && o.RangeNormal >= 60).Select(Damage).DefaultIfEmpty(0).Max();
        return ranged > 0 && ranged >= melee ? MonsterRole.Shooter : MonsterRole.Pack;
    }

    /// <summary>Whom to strike first when nothing else decides: who is closest to falling, so that everyone strikes the same one.</summary>
    public Combatant? Preferred(IReadOnlyList<Combatant> targets) => targets.OrderBy(e => e.HitPoints).ThenBy(e => _fight.Distance(_self, e)).FirstOrDefault();

    /// <summary>The enemy nearest to whom they guard; null for whoever guards nobody.</summary>
    public Combatant? Threat(IReadOnlyList<Combatant> targets) => _guarded is not { IsDown: false } hero ? null
        : targets.OrderBy(e => _fight.Distance(e, hero)).ThenBy(e => e.HitPoints).FirstOrDefault();

    public override void Withdraw()
    {
        if (_guarded is { IsDown: false } hero && !KeepsAway)
        {
            StandBy(hero);
            return;
        }
        base.Withdraw();
    }

    /// <summary>
    /// With nobody left in melee, back beside whom they guard, on the side of the nearest enemy; never at the price of an Opportunity Attack.
    /// </summary>
    private void StandBy(Combatant hero)
    {
        if (!CanWalk || Foes() is not { Count: > 0 } foes || foes.Any(o => _fight.InMelee(_self, o)))
            return;
        var post = _grid.Space(hero);
        if (_grid.Space(_self).Distance(post) <= Beside)
            return;
        var threat = _grid.Space(foes.MinBy(o => _fight.Distance(o, hero))!);
        var reach = _fight.Reachable(_self);
        var spot = Squares(reach).Where(s => Space(s.Cell).Distance(post) <= Beside && !Harmed(s.Cell) && _fight.Provoked(_self, s.Cost, reach.PathTo(s.Cell)).Count == 0)
            .OrderBy(s => Space(s.Cell).Distance(threat)).ThenBy(s => s.Cost).Select(s => (Cell?)s.Cell).FirstOrDefault();
        if (spot is { } cell)
            _fight.MoveTo(cell);
    }
}
