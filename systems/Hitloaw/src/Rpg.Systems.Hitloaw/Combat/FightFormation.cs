using Rpg.Localization;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Combat;

/// <summary>
/// The fight in formation (RULES.md, 6.7; game option "formation-fights"): two rows of <see cref="RowSize"/> places a side, a
/// reserve that waits for a free place, each fighter in turn by their own initiative, every member commanded by the player.
/// Attacks, skills, spells and conditions are those of any fight: only places, turns and who decides change.
/// </summary>
public sealed partial class Fight
{
    /// <summary>Places in each row.</summary>
    public const int RowSize = 3;

    public bool Formation => _state.Formation;

    /// <summary>The member whose turn it is, for the player to decide: always the hero outside formation.</summary>
    public Fighter Actor => AwaitsHero ? _state.Fighters.First(f => f.Id == _state.Queue[0]) : Hero;

    /// <summary>Those who still act this round, in order, whoever plays now first.</summary>
    public IReadOnlyList<Fighter> Upcoming => [.. _state.Queue.Select(id => _state.Fighters.First(f => f.Id == id)).Where(f => f.Stands)];

    /// <summary>The foes neither defeated nor gone, those in reserve included.</summary>
    public IReadOnlyList<Fighter> Remaining => [.. Foes.Where(f => !f.Gone && !f.Down)];

    /// <summary>Whether the player plays this one's turn: the hero, and in formation the members not left to their tactics.</summary>
    private bool Commanded(Fighter fighter) => fighter == Hero || (Formation && fighter.Member is not null && !fighter.Delegated);

    private string? TacticsOf(Fighter fighter) => _members.FirstOrDefault(m => m.Id == fighter.Member)?.Tactics;

    // ───── Places ─────

    /// <summary>Free places in a row for this fighter, not counting the one they may hold. Those down leave theirs.</summary>
    private int Room(Fighter fighter, bool back) => RowSize - _state.Fighters.Count(f => f != fighter && f.IsFoe == fighter.IsFoe && f.Stands && f.Back == back);

    /// <summary>Puts a fighter in the row they prefer, else the other, else in reserve; false: in reserve.</summary>
    private bool Place(Fighter fighter, bool back)
    {
        bool preferred = Room(fighter, back) > 0;
        fighter.Reserve = !preferred && Room(fighter, !back) <= 0;
        fighter.Back = preferred ? back : !back;
        return !fighter.Reserve;
    }

    /// <summary>Everyone takes their place: those who strike from afar behind, the others in front, bosses first.</summary>
    private void Deploy()
    {
        var wishes = _state.Fighters.Where(f => !f.Gone).Select(f => (Fighter: f, Back: PrefersBack(f))).ToList();
        foreach (var (fighter, _) in wishes)
            fighter.Reserve = true;
        foreach (var (fighter, back) in wishes.OrderBy(w => w.Back).ThenBy(w => w.Fighter is not { IsMonster: true, Monster.Boss: true }))
            Place(fighter, back);
        if (Remaining.Where(f => f.Reserve).ToList() is { Count: > 0 } waiting)
            Say(LocalizedText.Create(l => l.Pick("En réserve, faute de place : ", "In reserve, for lack of room: ") + string.Join(", ", waiting.Select(f => f.Name[l])) + "."));
    }

    private bool PrefersBack(Fighter fighter) => fighter.IsMonster ? !fighter.Monster.Boss && fighter.Monster.Skill is { } skill && FromAfar(skill.Kind) : FightsFromTheBack(StatsOf(fighter));

    /// <summary>A monster's skill that works from the back row.</summary>
    private static bool FromAfar(MonsterSkillKind kind) => kind != MonsterSkillKind.PoisonStrike;

    /// <summary>Those in reserve take the places left; they act from the next round.</summary>
    private void CallReserve()
    {
        foreach (var fighter in _state.Fighters.Where(f => f is { Reserve: true, Gone: false, Down: false }).ToList())
            if (Place(fighter, PrefersBack(fighter)))
                Say(LocalizedText.Create(l => l.Pick($"{fighter.Name[l]} sort de la réserve et prend place à {(fighter.Back ? "l'arrière" : "l'avant")}.", $"{fighter.Name[l]} comes out of the reserve and takes a place in the {(fighter.Back ? "back" : "front")} row.")));
    }

    /// <summary>Why this one cannot go to a row now; null when they can. Outside formation, rows have no limit.</summary>
    public LocalizedText? CannotMove(Fighter fighter, bool back) => !Formation || fighter.Back == back ? null
        : fighter.Moved ? LocalizedText.Create(l => l.Pick($"{fighter.Name[l]} s'est déjà déplacé ce tour.", $"{fighter.Name[l]} has already moved this turn."))
        : Room(fighter, back) <= 0 ? LocalizedText.Create(l => l.Pick($"La rangée {(back ? "arrière" : "avant")} est pleine : nommez avec qui échanger (« {(back ? "arrière" : "avant")} <nom> »).", $"The {(back ? "back" : "front")} row is full: name whom to swap with (\"{(back ? "back" : "front")} <name>\")."))
        : null;

    /// <summary>Those a fighter may swap places with to reach a full row.</summary>
    public IReadOnlyList<Fighter> SwapsFor(Fighter fighter, bool back) => !Formation || fighter.Moved || fighter.Back == back || Room(fighter, back) > 0 ? []
        : [.. SideOf(fighter).Where(f => f.Stands && f.Back == back)];

    /// <summary>Two of the same side trade places: the move of whoever asks.</summary>
    private void Swap(Fighter member, Fighter other)
    {
        if (member.Moved)
            Refuse(CannotMove(member, !member.Back));
        if (other == member || !other.Stands || other.Back == member.Back)
            throw new LocalizedException("On n'échange sa place qu'avec un allié debout de l'autre rangée.", "One only swaps places with an ally on their feet in the other row.");
        (member.Back, other.Back) = (other.Back, member.Back);
        Step(member);
        Say(LocalizedText.Create(l => l.Pick($"{member.Name[l]} échange sa place avec {other.Name[l]} et passe à {(member.Back ? "l'arrière" : "l'avant")}.", $"{member.Name[l]} swaps places with {other.Name[l]} and moves to the {(member.Back ? "back" : "front")} row.")));
    }

    /// <summary>One change of row used; the Ox card and bonus boots leave a second.</summary>
    private static void Step(Fighter fighter) => (fighter.Moved, fighter.SecondMove) = (!fighter.SecondMove, false);

    // ───── Turns ─────

    /// <summary>Each fighter's own initiative, kept for the whole fight; those in reserve have theirs for when they come in.</summary>
    private void RollOrder()
    {
        foreach (var fighter in _state.Fighters.Where(f => !f.Gone))
            fighter.Initiative = CheckRoll.Roll(_random, SwiftnessOf(fighter)).Total;
        var order = InOrder(_state.Fighters.Where(f => f.Stands)).ToList();
        Say(LocalizedText.Create(l => l.Pick("Ordre des tours : ", "Turn order: ") + string.Join(", ", order.Select(f => $"{f.Name[l]} ({f.Initiative})")) + "."));
    }

    /// <summary>The fastest first; on a tie, the party.</summary>
    private static IEnumerable<Fighter> InOrder(IEnumerable<Fighter> fighters) => fighters.OrderByDescending(f => f.Initiative).ThenBy(f => f.IsFoe);

    /// <summary>
    /// What a monster behind others does when it has rolled no skill: the one it has when it works from afar, else a step to the front if
    /// there is room, else nothing. False: its turn is over.
    /// </summary>
    private bool ActsFromBehind(Fighter monster, ref MonsterSkill? used)
    {
        var stats = monster.Monster;
        if (!Formation || InFront(monster) || stats.Species.TargetsBack || used is { } rolled && FromAfar(rolled.Kind))
            return true;
        if (stats.Skill is { } own && FromAfar(own.Kind))
        {
            used = own;
            return true;
        }
        if (Room(monster, back: false) > 0)
        {
            ChangeRow(monster, back: false);
            return true;
        }
        monster.Defending = true;
        Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} attend derrière les autres.", $"{monster.Name[l]} waits behind the others.")));
        return false;
    }

    // ───── Commands ─────

    /// <summary>Leaves a companion to their tactics for the rest of the fight, or takes them back.</summary>
    private void Delegate(Fighter member)
    {
        if (!Formation || member == Hero)
            throw new LocalizedException("Seul un compagnon, dans un combat en formation, peut suivre sa tactique tout le combat.", "Only a companion, in a fight in formation, can follow their tactics for the whole fight.");
        member.Delegated = true;
        Say(LocalizedText.Create(l => l.Pick($"{member.Name[l]} suit désormais sa tactique.", $"{member.Name[l]} now follows their tactics.")));
    }

    private void TakeBack(Fighter? named)
    {
        var members = Members.Where(m => m.Delegated && (named is null || m == named)).ToList();
        if (members.Count == 0)
            throw new LocalizedException("Aucun compagnon à reprendre en main.", "No companion to take back.");
        foreach (var member in members)
            member.Delegated = false;
        Say(LocalizedText.Create(l => l.Pick("Vous reprenez en main : ", "You take back: ") + string.Join(", ", members.Select(m => m.Name[l])) + "."));
    }

    public static readonly LocalizedText FormationHelp = new(
        """

        Combat en formation : trois places par rangée, chacun agit à son tour, et ces commandes valent pour le membre dont c'est le tour.
        avant <nom>, arrière <nom> : échanger sa place quand la rangée est pleine (un déplacement par tour)
        fuir : une tentative par round ; un échec coûte leur tour à tous ceux qui n'ont pas encore agi
        auto : ce membre joue ce tour selon sa tactique ; déléguer : il la suit tout le combat ; reprendre [nom] : le reprendre en main
        """,
        """

        Fight in formation: three places a row, everyone acts in turn, and these commands are for the member whose turn it is.
        front <name>, back <name>: swap places when the row is full (one move a turn)
        flee: one attempt a round; a failure costs their turn to all those who have not acted yet
        auto: this member plays this turn by their tactics; delegate: they follow them for the whole fight; resume [name]: take them back
        """);
}
