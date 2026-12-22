using System.Text.Json;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw.Game;

/// <summary>
/// A labyrinth as the content describes it (a place's <c>"rules": { "labyrinth": … }</c>, RULES.md 10): the species of its
/// floors, its depth, and the deepest floor anyone ever reached. Labyrinths are never balanced to the party: the player finds
/// out where they can go (the guild's maps, what people say) and changes labyrinth while the floors are too hard.
/// </summary>
/// <param name="Species">The species that gives its name to each floor from the first, one band of eleven after another (33 at most: from floor 34 they come back in the same order, evolved).</param>
/// <param name="Floors">How deep it is now, its heart on the last floor. For the GM only.</param>
/// <param name="Reached">The deepest floor anyone ever reached: the guild's board. The bosses above it have all been defeated.</param>
public sealed record Labyrinth(IReadOnlyList<string> Species, int Floors, int Reached)
{
    private const string Key = "labyrinth";

    /// <summary>The labyrinth a place's data describes; null when it describes none.</summary>
    public static Labyrinth? Read(JsonElement data) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(Key, out var labyrinth) && labyrinth.ValueKind == JsonValueKind.Object
            ? labyrinth.Deserialize<Labyrinth>(CharacterSheet.JsonOptions) : null;

    /// <summary>What is wrong with a place's data (developer-facing); null when it is a valid labyrinth.</summary>
    public static string? Error(JsonElement data)
    {
        Labyrinth? labyrinth;
        try
        {
            labyrinth = Read(data);
        }
        catch (JsonException e)
        {
            return $"\"rules\": {e.Message}";
        }
        if (labyrinth is null)
            return "\"rules\" must be { \"labyrinth\": { \"species\": [...], \"floors\": N, \"reached\": N } }.";
        if (labyrinth.Floors is < MonsterStats.MinimumLevel or > MonsterStats.DeepestFloor)
            return $"a labyrinth has 1 to {MonsterStats.DeepestFloor} floors.";
        if (labyrinth.Reached < 0 || labyrinth.Reached > labyrinth.Floors)
            return "\"reached\" goes from 0 (nobody went in) to the number of floors.";
        int needed = Math.Min(labyrinth.Floors, Period);
        if (labyrinth.Species is null || labyrinth.Species.Count < needed || labyrinth.Species.Count > Period)
            return $"\"species\" names the species of floors 1 to {needed} at least, {Period} at most.";
        for (int floor = 1; floor <= labyrinth.Species.Count; floor++)
        {
            var id = labyrinth.Species[floor - 1];
            if (Catalog.Instance.Monsters.FirstOrDefault(m => m.Id == id) is not { } species)
                return $"unknown species \"{id}\" (floor {floor}).";
            if (!MonsterStats.IsHome(species, floor))
                return $"\"{id}\" does not live on floor {floor}: its band begins on floor {species.FirstFloor}.";
        }
        if (labyrinth.Species.GroupBy(s => s).FirstOrDefault(g => g.Count() > 1) is { } twice)
            return $"\"{twice.Key}\" names two floors.";
        return null;
    }

    private const int Period = MonsterStats.FloorsPerBand * MonsterStats.Bands;

    /// <summary>The species giving its name to a floor (from 34, the same order again).</summary>
    public MonsterSpecies SpeciesOf(int floor) => Catalog.Instance.Monsters.First(m => m.Id == Species[(floor - 1) % Period]);

    /// <summary>The species met on a floor: its own and those of the three floors above (RULES.md, 10.2).</summary>
    public IEnumerable<MonsterSpecies> SpeciesMetOn(int floor) => Enumerable.Range(Math.Max(1, floor - 3), Math.Min(floor, 4)).Select(SpeciesOf);

    /// <summary>What waits in the boss room of a floor: the heart's guardian on the last one.</summary>
    public MonsterStats Boss(int floor) => new(SpeciesOf(floor), floor, true, floor == Floors);

    /// <summary>The last floor whose maps are on sale, <paramref name="reached"/> being the deepest floor anyone reached: the deepest tenth is known only to the few who went there.</summary>
    public static int OnSale(int reached) => reached * 9 / 10;

    /// <summary>A guild map of one floor, in copper.</summary>
    public static int MapPrice(int floor) => 10 * floor;

    /// <summary>The lord's bounty to the first to defeat the boss of a floor, in copper: 1 gold × the floor × its Rank.</summary>
    public static int Bounty(int floor) => floor * Ranks.Of(floor) * Terms.CopperPerGold;
}


public sealed partial class HitloawGameRules
{
    public const string BuyLabyrinthMap = "buy_labyrinth_map", ClaimFloorReward = "claim_floor_reward";

    public LocalizedText? ValidatePlace(JsonElement data) => Labyrinth.Error(data) is { } error ? new(error, error) : null;

    private static IEnumerable<GmActionDefinition> LabyrinthActions(Language l) =>
    [
        new(BuyLabyrinthMap, new("Chez les Explorateurs (ou qui vend leurs cartes) : le moteur fait payer les cartes d'un labyrinthe jusqu'à un étage (10 cuivres × l'étage, pour chaque étage pas encore acheté) et dit quelles espèces y vivent. Le dixième le plus profond de ce qu'on a atteint ne se vend pas.",
                "At the Explorers' (or whoever sells their maps): the engine charges for the maps of a labyrinth down to a floor (10 copper × the floor, for each floor not bought yet) and tells which species live there. The deepest tenth of what anyone reached is not for sale."),
            [
                new("labyrinth", GmSchema.String(), new("Le nom du labyrinthe", "The labyrinth's name")),
                new("to_floor", GmSchema.Integer(MonsterStats.MinimumLevel, MonsterStats.DeepestFloor), new("Le dernier étage des cartes", "The last floor of the maps")),
            ]),
        new(ClaimFloorReward, new("Chez les gens du seigneur du lieu (son intendant, la guilde) : le moteur paie les primes dues pour les boss que le groupe a vaincus le premier, à des étages que personne n'avait atteints.",
                "With the people of the local lord (their steward, the guild): the engine pays the bounties due for the bosses the party defeated first, on floors nobody had reached."), []),
    ];
}

public sealed partial class HitloawParty
{
    private readonly Dictionary<string, (string Name, Labyrinth Labyrinth)> _labyrinths = [];

    public void Survey(IReadOnlyList<RuledPlace> places)
    {
        _labyrinths.Clear();
        foreach (var place in places)
            if (Labyrinth.Read(place.Data) is { } labyrinth)
                _labyrinths[place.Id] = (place.Name, labyrinth);
    }

    /// <summary>The labyrinth the party stands in, when the content describes it.</summary>
    private Labyrinth? Here => _area is not null && _labyrinths.TryGetValue(_area, out var here) ? here.Labyrinth : null;

    /// <summary>A labyrinth of the game by its name or id.</summary>
    private (string Area, string Name, Labyrinth Labyrinth)? FindLabyrinth(string? name) =>
        name is null ? null : _labyrinths.Where(p => p.Key == name || TextKeys.Same(p.Value.Name, name)).Select(p => (p.Key, p.Value.Name, p.Value.Labyrinth)).Cast<(string, string, Labyrinth)?>().FirstOrDefault();

    /// <summary>The deepest floor anyone reached there: the board's, or where this party went.</summary>
    private int Reached(string area, Labyrinth labyrinth) => Math.Min(labyrinth.Floors, new[]
    {
        labyrinth.Reached,
        Hero.Sheet.Floors.Where(f => f.Area == area).Select(f => f.Floor).DefaultIfEmpty().Max(),
        Hero.Sheet.Bosses.Where(b => b.Area == area).Select(b => b.Floor + 1).DefaultIfEmpty().Max(),
    }.Max());

    /// <summary>The floors whose species the party knows there: on its maps, or where it went.</summary>
    private IReadOnlyList<int> Known(string area) =>
    [
        .. Enumerable.Range(1, Hero.Sheet.Maps.FirstOrDefault(m => m.Area == area)?.ToFloor ?? 0)
            .Union(Hero.Sheet.Floors.Where(f => f.Area == area).Select(f => f.Floor)).Order(),
    ];

    /// <summary>The party has the guild's map of this floor here: exploring it is favorable.</summary>
    internal bool HasMap(int floor) => _area is not null && Hero.Sheet.Maps.Any(m => m.Area == _area && m.ToFloor >= floor);

    /// <summary>The bosses defeated first that the lord still owes.</summary>
    private IEnumerable<(BossRecord Record, string Name)> Owed => Hero.Sheet.Bosses
        .Where(b => !b.Claimed && _labyrinths.TryGetValue(b.Area, out var place) && b.Floor >= place.Labyrinth.Reached)
        .Select(b => (b, _labyrinths[b.Area].Name));

    /// <summary>"floors 1–5, 7": runs of consecutive floors.</summary>
    private static string Runs(IReadOnlyList<int> floors)
    {
        var runs = new List<string>();
        for (int i = 0; i < floors.Count;)
        {
            int j = i;
            while (j + 1 < floors.Count && floors[j + 1] == floors[j] + 1)
                j++;
            runs.Add(i == j ? $"{floors[i]}" : $"{floors[i]}–{floors[j]}");
            i = j + 1;
        }
        return string.Join(", ", runs);
    }

    /// <summary>For the GM: what the party knows of the labyrinth it stands in, and the bounties it is owed.</summary>
    private LocalizedText DescribeLabyrinth() => LocalizedText.Create(l =>
    {
        var lines = new List<string>();
        if (Here is { } labyrinth)
        {
            var known = Known(_area!);
            lines.Add(l.Pick($"Ce labyrinthe : l'étage le plus profond jamais atteint est le {Reached(_area!, labyrinth)}", $"This labyrinth: the deepest floor ever reached is the {Reached(_area!, labyrinth)}")
                + (known.Count == 0 ? l.Pick(" ; le groupe ne sait pas quelles espèces vivent à quels étages", "; the party does not know which species live on which floors")
                    : l.Pick($" ; le groupe connaît les espèces des étages {Runs(known)} : ", $"; the party knows the species of floors {Runs(known)}: ")
                        + string.Join(", ", known.Take(12).Select(f => $"{f} {labyrinth.SpeciesOf(f).Name[l]}")) + (known.Count > 12 ? "…" : ""))
                + l.Pick(". Ne dis jamais ce qui vit à un autre étage avant qu'il le rencontre. Le premier à vaincre le boss d'un étage que personne n'a atteint touche une prime du seigneur.",
                    ". Never tell what lives on another floor before they meet it. The first to defeat the boss of a floor nobody reached earns a bounty from the lord."));
        }
        if (Owed.ToList() is { Count: > 0 } owed)
            lines.Add(l.Pick("Primes dues par le seigneur (claim_floor_reward chez ses gens) : ", "Bounties owed by the lord (claim_floor_reward with their people): ")
                + string.Join(", ", owed.Select(o => $"{o.Name} {l.Pick("étage", "floor")} {o.Record.Floor} ({Terms.Money(Labyrinth.Bounty(o.Record.Floor))[l]})")) + ".");
        return string.Join("\n", lines);
    });

    internal LocalizedText? CannotBuyMap(GmAction action, HitloawCharacter buyer)
    {
        if (FindLabyrinth(action.GetText("labyrinth")) is not var (area, name, labyrinth))
            return LocalizedText.Create(l => l.Pick("Labyrinthe inconnu : ", "Unknown labyrinth: ") + (_labyrinths.Count == 0 ? l.Pick("aucun n'est cartographié dans ce monde.", "none is mapped in this world.") : string.Join(", ", _labyrinths.Values.Select(v => v.Name)) + "."));
        int to = action.GetInt("to_floor") ?? 0, sold = Labyrinth.OnSale(Reached(area, labyrinth));
        if (to > sold)
            return sold == 0 ? new($"{name} : personne n'a encore exploré assez loin pour qu'on en vende les cartes ; ceux qui y sont allés en parlent peut-être.", $"{name}: nobody has explored far enough yet for its maps to be sold; those who went may talk about it.")
                : new($"{name} : les cartes s'arrêtent à l'étage {sold}. Les plus profonds ne sont connus que des rares qui y sont allés ; ils en parlent peut-être.", $"{name}: the maps stop at floor {sold}. The deepest ones are known only to the few who went there; they may talk about it.");
        int price = MapCost(area, to);
        if (price == 0)
            return new($"Le groupe a déjà les cartes de {name} jusqu'à l'étage {to}.", $"The party already has the maps of {name} down to floor {to}.");
        return buyer.Sheet.Money < price ? LocalizedText.Create(l => l.Pick($"Ces cartes coûtent {Terms.Money(price)[l]} ; {buyer.Name} n'a que {Terms.Money(buyer.Sheet.Money)[l]}.", $"These maps cost {Terms.Money(price)[l]}; {buyer.Name} only has {Terms.Money(buyer.Sheet.Money)[l]}.")) : null;
    }

    private int MapCost(string area, int to)
    {
        int held = Hero.Sheet.Maps.FirstOrDefault(m => m.Area == area)?.ToFloor ?? 0;
        return Enumerable.Range(held + 1, Math.Max(0, to - held)).Sum(Labyrinth.MapPrice);
    }

    internal GmActionApplied BuyMap(GmAction action, HitloawCharacter buyer)
    {
        var (area, name, labyrinth) = FindLabyrinth(action.GetText("labyrinth"))!.Value;
        int to = action.GetInt("to_floor")!.Value, from = (Hero.Sheet.Maps.FirstOrDefault(m => m.Area == area)?.ToFloor ?? 0) + 1, price = MapCost(area, to);
        buyer.Sheet = buyer.Sheet with { Money = buyer.Sheet.Money - price };
        Hero.Sheet = Hero.Sheet with { Maps = [.. Hero.Sheet.Maps.Where(m => m.Area != area), new LabyrinthMap(area, to)] };
        return new GmActionApplied(LocalizedText.Create(l => l.Pick($"Cartes de {name}, étages {from} à {to} ({Terms.Money(price)[l]}) : ", $"Maps of {name}, floors {from} to {to} ({Terms.Money(price)[l]}): ")
            + string.Join(", ", Enumerable.Range(from, to - from + 1).Select(f => $"{f} {labyrinth.SpeciesOf(f).Name[l]}")) + "."));
    }

    internal LocalizedText? CannotClaimFloorReward() => Owed.Any() ? null
        : new("Le seigneur ne doit rien au groupe : aucun boss vaincu le premier, à un étage que personne n'avait atteint, n'attend sa prime.", "The lord owes the party nothing: no boss defeated first, on a floor nobody had reached, awaits its bounty.");

    internal GmActionApplied ClaimFloorReward()
    {
        var owed = Owed.ToList();
        int total = owed.Sum(o => Labyrinth.Bounty(o.Record.Floor));
        Hero.Sheet = Hero.Sheet with { Money = Hero.Sheet.Money + total, Bosses = [.. Hero.Sheet.Bosses.Select(b => owed.Any(o => o.Record == b) ? b with { Claimed = true } : b)] };
        return new GmActionApplied(LocalizedText.Create(l => l.Pick("Primes du seigneur : ", "The lord's bounties: ")
            + string.Join(", ", owed.Select(o => $"{o.Name} {l.Pick("étage", "floor")} {o.Record.Floor}")) + $" — {Terms.Money(total)[l]}."),
            new("Le nom du groupe s'inscrit au tableau de la guilde, à l'étage atteint : on en parlera.", "The party's name goes up on the guild's board, at the floor reached: people will talk about it."));
    }
}
