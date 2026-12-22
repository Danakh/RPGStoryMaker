using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw.Game;

/// <summary>
/// The Labyrinth Lord's Domain (docs/SECRETS.md): the labyrinth whose heart was spared. Peace and Call need the job active; the
/// heart's hunger, once it has begun, does not wait. The engine counts, the GM tells the disappearances and the overflow.
/// </summary>
public sealed partial class HitloawGameRules
{
    public const string OwnLabyrinth = "own_labyrinth";

    private static readonly LocalizedText FeedHeart = new("nourrir le cœur", "feed the heart"), HeartDestroyed = new("le cœur est détruit", "the heart is destroyed");

    /// <summary>True: feed the heart; false: it was destroyed; null: unreadable.</summary>
    public static bool? ParseHeart(string? text) => Terms.Same(text, FeedHeart) ? true : Terms.Same(text, HeartDestroyed) ? false : null;

    private static GmActionDefinition OwnLabyrinthAction(Language l) => new(OwnLabyrinth,
        new("Seulement si la fiche d'un personnage nomme un labyrinthe à lui : sur place, il verse dans le cœur les charges des pierres de mana du groupe (le moteur compte), ou quelqu'un a détruit ce cœur dans le récit.",
            "Only when a character's sheet names a labyrinth of their own: standing in it, they pour the charges of the party's mana stones into the heart (the engine counts), or someone destroyed that heart in the story."),
        [new("what", GmSchema.Enum([FeedHeart[l], HeartDestroyed[l]]), new("Ce qui arrive au cœur", "What happens to the heart"))], CompanionsMayAct: true);
}

public sealed partial class HitloawParty
{
    /// <summary>The labyrinth the party stands in belongs to one of its living members, whose job is active.</summary>
    internal bool InDomain => Lord is not null;

    private HitloawCharacter? Lord => _area is null ? null : Living.FirstOrDefault(m => m.Sheet.Domain is { SeasonEnd: not null } domain && domain.Area == _area && m.Stats.Has("domain"));

    /// <summary>The labyrinth whose heart is at the party's mercy, and its depth: here, else the last where a boss fell.</summary>
    internal (string Area, int Floors)? SparedLabyrinth =>
        (Hero.Sheet.Bosses.LastOrDefault(b => b.Area == _area) ?? Hero.Sheet.Bosses.LastOrDefault()) is not { } last ? null
            : (last.Area, _labyrinths.TryGetValue(last.Area, out var known) ? known.Labyrinth.Floors : Hero.Sheet.Bosses.Where(b => b.Area == last.Area).Max(b => b.Floor));

    internal bool StandsIn(string area) => _area == area;

    internal string? NameOf(string area) => _labyrinths.TryGetValue(area, out var known) ? known.Name : null;

    /// <summary>Counts the seasons; the first begins the day its Lord holds the job.</summary>
    private void FollowHunger()
    {
        foreach (var member in Living)
        {
            if (member.Sheet.Domain is not { } domain)
                continue;
            if (domain.SeasonEnd is null && member.Stats.Has("domain"))
                domain = domain with { SeasonEnd = _day + Domain.SeasonDays };
            domain = domain.On(_day);
            if (domain != member.Sheet.Domain)
                member.Sheet = member.Sheet with { Domain = domain };
        }
    }

    /// <summary>For the player, once: the heart went unfed for a season.</summary>
    private LocalizedText HungerNews()
    {
        var starved = Living.Where(m => m.Sheet.Domain is { News: true }).ToList();
        if (starved.Count == 0)
            return LocalizedText.Empty;
        foreach (var member in starved)
            member.Sheet = member.Sheet with { Domain = member.Sheet.Domain! with { News = false } };
        return LocalizedText.Create(l => string.Join(" ", starved.Select(m => m.Sheet.Domain!.Hunger >= 2
            ? l.Pick($"{m.Name} sent le cœur s'emballer : affamé, son labyrinthe déborde.", $"{m.Name} feels the heart race: starved, their labyrinth overflows.")
            : l.Pick($"{m.Name} sent le cœur se servir lui-même : son labyrinthe n'a pas été nourri de la saison.", $"{m.Name} feels the heart help itself: their labyrinth was not fed this season."))));
    }

    /// <summary>What answers a call here today: the strongest ordinary monster of the labyrinth, of its Lord's level at most; null: none.</summary>
    private DomainCall? OnCall
    {
        get
        {
            if (Lord is not { } lord || lord.Sheet.Domain!.CallDay == _day)
                return null;
            int floor = Math.Clamp(lord.Sheet.Level, MonsterStats.MinimumLevel, lord.Sheet.Domain.Floors);
            // A labyrinth nobody described: any species at home on that floor.
            var species = Here?.SpeciesOf(floor) ?? Catalog.Instance.Monsters.First(m => MonsterStats.IsHome(m, floor));
            return new DomainCall(species.Id, floor, _day);
        }
    }
}

public sealed partial class HitloawCharacter
{
    /// <summary>The labyrinth of theirs, for the GM and the player; null: none, or they do not know it yet.</summary>
    private LocalizedText? DescribeDomain() => Sheet.Domain is not { SeasonEnd: { } end } domain ? null : LocalizedText.Create(l =>
    {
        var name = Group?.NameOf(domain.Area) ?? l.Pick("le labyrinthe au cœur épargné", "the labyrinth whose heart was spared");
        long left = Math.Max(0, end - (Group?.Day ?? 0));
        var hunger = domain.Owed == 0 ? l.Pick($"le cœur est nourri pour cette saison (encore {left} jours)", $"the heart is fed for this season ({left} days left)")
            : l.Pick($"le cœur attend {domain.Owed} charges de pierre de mana sous {left} jours (own_labyrinth, sur place)", $"the heart awaits {domain.Owed} mana stone charges within {left} days (own_labyrinth, on the spot)");
        var state = domain.Hunger switch
        {
            0 => "",
            1 => l.Pick(" ; affamé la saison passée, il se sert : des gens disparaissent alentour (fais-le apprendre par des rumeurs, des avis, des proches) ; une saison de plus et il débordera", "; starved last season, it helps itself: people disappear nearby (let it be learned through rumors, notices, relatives); one more season and it will overflow"),
            _ => l.Pick(" ; affamé depuis des saisons, il déborde : ses monstres sortent et attaquent les environs, et l'on cherche pourquoi", "; starved for seasons, it overflows: its monsters come out and attack the surroundings, and people look for the reason"),
        };
        var powers = Stats.Has("domain")
            ? l.Pick("ses monstres et ses boss n'attaquent pas le groupe (attaqués, ils se défendent et ne laissent rien) ; la Marche du labyrinthe y mène à tout étage ; un monstre y répond à l'appel une fois par jour en combat",
                "its monsters and bosses do not attack the party (attacked, they defend themselves and leave nothing); Labyrinth Walk leads to any floor of it; a monster there answers a call once a day in a fight")
            : l.Pick("sans la classe, il ne lui obéit plus, mais sa faim continue", "without the job, it no longer obeys them, but its hunger goes on");
        return l.Pick($"Un labyrinthe à {Name} : {name}, {domain.Floors} étages ; {powers} ; {hunger}{state}. Secret : un noble qui l'apprendrait ferait détruire le cœur, et {Name} tomberait à 1 PV",
            $"A labyrinth of {Name}'s own: {name}, {domain.Floors} floors; {powers}; {hunger}{state}. Secret: a noble who learned of it would have the heart destroyed, and {Name} would drop to 1 HP");
    });

    private LocalizedText? CannotTendHeart(GmAction action)
    {
        if (HitloawGameRules.ParseHeart(action.GetText("what")) is not { } feeds)
            return Missing("what");
        if (Sheet.Domain is not { SeasonEnd: not null } domain)
            return new($"{Name} n'a pas de labyrinthe à lui.", $"{Name} has no labyrinth of their own.");
        if (!feeds)
            return null;
        return Group?.StandsIn(domain.Area) != true ? new($"{Name} doit être dans son labyrinthe pour nourrir le cœur.", $"{Name} must be in their labyrinth to feed the heart.")
            : domain.Owed == 0 ? new("Le cœur est déjà nourri pour cette saison.", "The heart is already fed for this season.")
            : Stones.Sum(m => m.Sheet.ManaStone ?? 0) == 0 ? new("Le groupe n'a aucune charge dans ses pierres de mana.", "The party has no charge in its mana stones.") : null;
    }

    /// <summary>Whose mana stones feed the heart: the Lord's first.</summary>
    private IEnumerable<HitloawCharacter> Stones => new[] { this }.Concat(Group?.Living ?? []).Distinct().Where(m => m.Sheet.ManaStone > 0);

    private GmActionApplied TendHeart(GmAction action)
    {
        if (HitloawGameRules.ParseHeart(action.GetText("what")) == false)
        {
            LoseDomain();
            return new(new($"Le cœur du labyrinthe de {Name} est détruit : {Name} s'effondre, 1 PV.", $"The heart of {Name}'s labyrinth is destroyed: {Name} collapses, 1 HP."));
        }
        int poured = 0, owed = Sheet.Domain!.Owed;
        foreach (var member in Stones.ToList())
        {
            int taken = Math.Min(owed - poured, member.Sheet.ManaStone!.Value);
            member.Sheet = member.Sheet with { ManaStone = member.Sheet.ManaStone - taken };
            poured += taken;
        }
        var domain = Sheet.Domain with { Eaten = Sheet.Domain.Eaten + poured };
        // Fed in full, it stops helping itself at once.
        Sheet = Sheet with { Domain = domain.Owed == 0 ? domain with { Hunger = 0, News = false } : domain };
        return new(domain.Owed == 0 ? new($"Le cœur boit {poured} charges : il est nourri pour la saison.", $"The heart drinks {poured} charges: it is fed for the season.")
            : new($"Le cœur boit {poured} charges : il en attend encore {domain.Owed}.", $"The heart drinks {poured} charges: it still awaits {domain.Owed}."));
    }

    /// <summary>Their labyrinth's heart is dead: no Domain any more, and 1 HP left.</summary>
    internal void LoseDomain()
    {
        Sheet = Sheet with { Domain = null };
        Sheet = Stats.WithHitPoints(Math.Min(1, Stats.HitPoints));
    }
}
