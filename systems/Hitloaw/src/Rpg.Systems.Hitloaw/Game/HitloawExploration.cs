using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw.Game;

/// <summary>
/// Labyrinths explored by stretches, then hunted (RULES.md, 10.2 and 10.4). The engine draws what happens; the species of a floor
/// belong to the world, so the GM is told how many monsters and of which floor, and starts the fight.
/// </summary>
public sealed partial class HitloawParty
{
    public const int StretchMinutes = 30, HuntMinutes = 240, HuntsPerDay = 2;
    /// <summary>How many levels below its weakest member a floor must be to be hunted.</summary>
    public const int HuntMargin = 5;

    internal static readonly LocalizedText NotInLabyrinth = new("Le groupe n'est pas dans un labyrinthe : d'abord change_location vers l'étage (milieu « labyrinthe »).",
        "The party is not in a labyrinth: first change_location to the floor (terrain \"labyrinth\").");

    /// <summary>The track of a floor here; nothing explored yet: no box.</summary>
    private FloorTrack TrackOf(int floor) => Hero.Sheet.Floors.FirstOrDefault(f => f.Area == _area && f.Floor == floor) ?? new FloorTrack(_area ?? "", floor, 0);

    private LocalizedText DescribeFloor()
    {
        var here = Hero.Sheet.Floors.Where(f => f.Area == _area).ToList();
        return here.Count == 0 ? LocalizedText.Empty : LocalizedText.Create(l => l.Pick("Exploration ici : ", "Explored here: ") + string.Join(" ; ", here.Select(f => l.Pick($"étage {f.Floor}, {f.Boxes}/{FloorTrack.Complete}", $"floor {f.Floor}, {f.Boxes}/{FloorTrack.Complete}")
            + (f.Mapped ? l.Pick(" (en entier, salle du boss trouvée)", " (in full, boss room found)") : f.Boxes >= FloorTrack.CalmRoom ? l.Pick(" (salle calme trouvée)", " (calm room found)") : ""))) + ".");
    }

    // ───── Exploring ─────

    internal LocalizedText? CannotExplore(int floor) => _area is null ? NotInLabyrinth
        : Here is { } labyrinth && floor > labyrinth.Floors ? new($"Ce labyrinthe n'a pas d'étage {floor} : il s'arrête au {labyrinth.Floors}, celui du cœur.", $"This labyrinth has no floor {floor}: it stops at the {labyrinth.Floors}th, the heart's.")
        : TrackOf(floor).Mapped ? new($"L'étage {floor} est exploré en entier : la salle du boss est trouvée, il n'y a plus rien à chercher.", $"Floor {floor} is explored in full: the boss room is found, there is nothing left to look for.") : null;

    /// <summary>One stretch, led by <paramref name="guide"/>.</summary>
    internal GmRollResolution Explore(HitloawCharacter guide, int floor, IRandomSource random)
    {
        var before = TrackOf(floor);
        var (roll, success, difficulty) = guide.FindTheWay(floor, random, HasMap(floor));
        int gained = roll.IsCriticalSuccess ? 3 : !success ? 0 : roll.Total >= difficulty + 5 ? 2 : 1;
        var after = before with { Boxes = Math.Min(FloorTrack.Complete, before.Boxes + gained) };
        Hero.Sheet = Hero.Sheet with { Floors = [.. Hero.Sheet.Floors.Where(f => f != before), after] };

        // What the player sees, and what the GM is asked to do about it.
        var seen = new List<LocalizedText> { new($"étage {floor} exploré : {after.Boxes}/{FloorTrack.Complete}", $"floor {floor} explored: {after.Boxes}/{FloorTrack.Complete}") };
        var told = new List<LocalizedText>();
        // In the labyrinth of a member, no monster attacks.
        bool peace = InDomain;
        // People met take the place of the monsters of this stretch.
        var meeting = DrawMeeting(floor, after.Boxes - before.Boxes, random);
        if (roll.IsCriticalSuccess && meeting is null && !peace && random.NextInt(1, 10) == 1)
        {
            seen.Add(new("un coffre… qui bouge", "a chest… that moves"));
            told.Add(Encounter(floor, 1, surprise: false, random));
        }
        else if (roll.IsCriticalSuccess)
        {
            seen.Add(new("un coffre", "a chest"));
            told.Add(new($"Le groupe trouve un coffre, avec ce que des morts portaient : give_item ou give_money, {5 * floor} d'argent de valeur au plus.",
                $"The party finds a chest, with what the dead carried: give_item or give_money, worth {5 * floor} silver at most."));
        }
        if (before.Boxes < FloorTrack.CalmRoom && after.Boxes >= FloorTrack.CalmRoom)
        {
            seen.Add(new("la salle calme", "the calm room"));
            told.Add(new("Le groupe trouve la salle calme : aucun monstre n'y entre, on peut s'y reposer.", "The party finds the calm room: no monster enters it, one can rest there."));
        }
        if (after.Mapped)
        {
            seen.Add(new("la porte du boss", "the boss's door"));
            told.Add(LocalizedText.Create(l => l.Pick("Le groupe trouve la porte de la salle du boss : l'étage est exploré en entier. Il décide d'entrer ou non.", "The party finds the door of the boss room: the floor is explored in full. They decide whether to go in.") + BossRoom(floor)[l] + (peace ? l.Pick(" Le boss les laisse passer.", " The boss lets them pass.") : "")));
        }
        if (meeting is { } met)
        {
            var (sight, order) = Meet(met, floor, random);
            seen.Add(sight);
            told.Add(order);
        }
        else if (roll.IsCriticalFailure)
        {
            switch (peace ? 1 : random.NextInt(1, 3))
            {
                case 1:
                    seen.Add(new("un piège", "a trap"));
                    told.Add(new($"Un piège se referme : hazard maintenant ({1 + Ranks.Of(floor)}d6, Agilité, Normal).", $"A trap springs: hazard now ({1 + Ranks.Of(floor)}d6, Agility, Normal)."));
                    break;
                case 2:
                    seen.Add(new("une embuscade", "an ambush"));
                    told.Add(Encounter(floor, Drawn(floor, random), surprise: true, random));
                    break;
                default:
                    seen.Add(new("une salle aux monstres", "a monster room"));
                    told.Add(Encounter(floor, MonsterStats.MaximumInFight(floor), surprise: false, random));
                    break;
            }
        }
        else if (!peace && !roll.IsCriticalSuccess && (!success || random.NextInt(1, 10) <= 4))
        {
            seen.Add(new("une rencontre", "an encounter"));
            told.Add(Encounter(floor, Drawn(floor, random), surprise: false, random));
        }
        if (told.Count == 0 && peace)
            told.Add(new("Les monstres s'écartent sur le passage du groupe, aucun ne l'attaque : décris l'étage et laisse le joueur décider.", "The monsters draw aside as the party passes, none attacks: describe the floor and let the player decide."));
        if (told.Count == 0)
            told.Add(new("Rien ne se montre : décris l'étage et laisse le joueur décider.", "Nothing shows up: describe the floor and let the player decide."));

        var detail = LocalizedText.Create(l => $"{guide.Name} : {roll} {l.Pick("contre", "against")} {difficulty}, {HitloawCharacter.Result(roll, success)[l]} — {string.Join(", ", seen.Select(s => s[l]))}");
        return new GmRollResolution(detail, LocalizedText.Create(l => $"{detail[l]}. {string.Join(" ", told.Select(t => t[l]))}"), success) { Elapsed = StretchMinutes };
    }

    private static int Drawn(int floor, IRandomSource random) => random.NextInt(1, MonsterStats.MaximumInFight(floor));

    /// <summary>
    /// A group of the floor, each monster drawn on its own: the floor's species on 1–6, those of the floors above on 7–10. A
    /// group may thus mix several species (one start_combat action for each).
    /// </summary>
    private LocalizedText Encounter(int floor, int count, bool surprise, IRandomSource random)
    {
        var homes = Enumerable.Range(0, count).Select(_ => Math.Max(1, floor - random.NextInt(1, 10) switch { <= 6 => 0, <= 8 => 1, 9 => 2, _ => 3 }))
            .GroupBy(h => h).OrderBy(g => -g.Key).Select(g => (Home: g.Key, Count: g.Count())).ToList();
        var surprised = new LocalizedText(surprise ? ", le groupe est surpris." : ".", surprise ? ", the party is surprised." : ".");
        // A labyrinth the content describes names its monsters; otherwise the GM finds the species in the world.
        var labyrinth = Here;
        return LocalizedText.Create(l => l.Pick("start_combat maintenant : ", "start_combat now: ")
            + (homes.Count > 1 ? l.Pick("une action par espèce, ", "one action per species, ") : "")
            + string.Join(" ; ", homes.Select(h => labyrinth is not null
                ? $"monster {labyrinth.SpeciesOf(h.Home).Name[l]}, level {floor}, count {h.Count}"
                : l.Pick($"count {h.Count}, level {floor}, l'espèce qui vit à l'étage {h.Home} de ce labyrinthe", $"count {h.Count}, level {floor}, the species living on floor {h.Home} of this labyrinth")))
            + surprised[l]);
    }

    /// <summary>What waits behind the boss's door, when the content describes the labyrinth.</summary>
    private LocalizedText BossRoom(int floor) => Here is not { } labyrinth ? LocalizedText.Empty : LocalizedText.Create(l =>
    {
        var boss = labyrinth.Boss(floor);
        string name = boss.Species.Name[l];
        string escort = floor switch
        {
            >= MonsterStats.ElderFloor => l.Pick(", deux boss", ", two bosses"),
            > 2 * MonsterStats.FloorsPerBand => l.Pick($", avec 2 {name} ordinaires", $", with 2 ordinary {name}"),
            > MonsterStats.FloorsPerBand => l.Pick($", avec 1 {name} ordinaire", $", with 1 ordinary {name}"),
            _ => "",
        };
        return l.Pick($" Derrière : {name}, level {floor}, kind {(boss.Guardian ? "gardien du cœur" : "boss")}{escort}.", $" Behind it: {name}, level {floor}, kind {(boss.Guardian ? "heart guardian" : "boss")}{escort}.")
            + (boss.Guardian ? l.Pick(" C'est le dernier étage : le cœur bat derrière son gardien.", " It is the last floor: the heart beats behind its guardian.") : "");
    });

    // ───── Hunting ─────

    internal LocalizedText? CannotHunt(int floor, MonsterSpecies prey)
    {
        if (_area is null)
            return NotInLabyrinth;
        if (InDomain)
            return new("Les monstres de ce labyrinthe ne laissent rien à qui le possède : ni PX, ni butin, ni charge. On n'y chasse pas.", "The monsters of this labyrinth leave nothing to whoever owns it: neither XP, loot nor charges. No hunting there.");
        if (!TrackOf(floor).Mapped)
            return new($"L'étage {floor} n'est pas exploré en entier : on n'y chasse pas encore (explore_labyrinth).", $"Floor {floor} is not explored in full: no hunting there yet (explore_labyrinth).");
        if (Here is { } labyrinth && !labyrinth.SpeciesMetOn(floor).Contains(prey))
            return LocalizedText.Create(l => l.Pick($"{prey.Name[l]} ne vit pas à l'étage {floor} de ce labyrinthe : ", $"{prey.Name[l]} does not live on floor {floor} of this labyrinth: ")
                + string.Join(", ", labyrinth.SpeciesMetOn(floor).Select(s => s.Name[l])) + ".");
        if (MonsterStats.CycleOf(prey, floor) is null)
            return LocalizedText.Create(l => l.Pick($"{prey.Name[l]} : étages {prey.FirstFloor} à {prey.LastFloor}.", $"{prey.Name[l]}: floors {prey.FirstFloor} to {prey.LastFloor}."));
        if (Living.FirstOrDefault(c => c.Sheet.Level < floor + HuntMargin) is { } weak)
            return new($"{weak.Name} n'est pas assez aguerri pour chasser à cet étage : chaque rencontre s'y joue.", $"{weak.Name} is not seasoned enough to hunt on this floor: each encounter there is played.");
        if (Living.FirstOrDefault(c => c.Stats.HitPoints * 2 <= c.Stats.MaxHitPoints) is { } hurt)
            return new($"{hurt.Name} est trop blessé pour partir en chasse.", $"{hurt.Name} is too badly hurt to go hunting.");
        return Hero.Sheet.HuntDay == _day && Hero.Sheet.Hunts >= HuntsPerDay
            ? new("Deux chasses par jour au plus : le groupe a déjà fait les siennes aujourd'hui.", "Two hunts a day at most: the party already made theirs today.") : null;
    }

    /// <summary>Half a day of hunting, solved in one check.</summary>
    internal GmRollResolution Hunt(HitloawCharacter guide, int floor, MonsterSpecies prey, IRandomSource random)
    {
        var (roll, success, difficulty) = guide.FindTheWay(floor, random);
        int kills = !success ? 5 : roll.IsCriticalSuccess || roll.Total >= difficulty + 5 ? 15 : 10;
        var defeated = Enumerable.Repeat(new MonsterStats(prey, floor, false), kills).ToList();
        var living = Living.ToList();
        var lines = new List<LocalizedText>();
        foreach (var member in living)
        {
            var stats = member.Stats;
            // Everyone had more than half: nobody falls.
            member.Sheet = stats.WithHitPoints(Math.Max(1, stats.HitPoints - stats.MaxHitPoints / (success ? 4 : 2)));
            int level = member.Sheet.Level, share = Isekai.Gain(member.Sheet, Hero.Sheet, Spoils.Share(level, defeated, living.Count));
            member.Sheet = member.Sheet.Earn(share).With(Deeds.LabyrinthKill);
            lines.Add(LocalizedText.Create(l => $"{member.Name} +{share} {l.Pick("PX", "XP")}, {member.Stats.HitPoints}/{member.Stats.MaxHitPoints} {l.Pick("PV", "HP")}"
                + (member.Sheet.Level > level ? l.Pick($", niveau {member.Sheet.Level} !", $", level {member.Sheet.Level}!") : "")));
        }
        Hero.Sheet = Spoils.Charge(Hero.Sheet with { HuntDay = _day, Hunts = Hero.Sheet.HuntDay == _day ? Hero.Sheet.Hunts + 1 : 1 }, defeated);
        // Crystallization: the hero finishes off their share of the prey.
        if (Hero.Sheet.ManaStone is { } stone && Isekai.CrystalFactor(Hero.Sheet) is > 1 and var crystal)
            Hero.Sheet = Hero.Sheet with { ManaStone = stone + defeated.Sum(m => m.Charges) / living.Count * (crystal - 1) };
        var found = Spoils.Draw(defeated, random, living.Any(m => m.Stats.Has("fine-butchery")));
        var left = Spoils.Stow(living, found);
        var loot = found.Select(f => (f.Item, Quantity: f.Quantity - left.Where(x => x.Item == f.Item).Sum(x => x.Quantity))).Where(f => f.Quantity > 0).ToList();

        var detail = LocalizedText.Create(l => $"{guide.Name} : {roll} {l.Pick("contre", "against")} {difficulty}, {HitloawCharacter.Result(roll, success)[l]} — {kills} × {prey.Name[l]} ; {string.Join(" ; ", lines.Select(x => x[l]))}"
            + (loot.Count > 0 ? l.Pick(" ; butin : ", "; loot: ") + Spoils.Text(loot, l) : "")
            + (left.Count > 0 ? l.Pick(" ; laissé faute de place : ", "; left behind for lack of room: ") + Spoils.Text(left, l) : ""));
        var after = roll.IsCriticalFailure ? Encounter(floor, Drawn(floor, random), surprise: true, random)
            : new LocalizedText("PX et butin sont déjà donnés par le moteur.", "The engine already gave the XP and the loot.");
        return new GmRollResolution(detail, LocalizedText.Create(l => $"{detail[l]}. {after[l]}"), success) { Elapsed = HuntMinutes };
    }
}
