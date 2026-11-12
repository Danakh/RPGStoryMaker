using Rpg.Core.Dice;
using Rpg.Localization;

namespace Rpg.Core.Tables;

/// <summary>
/// One line of a <see cref="RandomTable{T}"/>: what it gives (<see cref="Value"/>, <see cref="Text"/>) or the sub-table
/// drawn in its place (<see cref="Table"/>), and when it comes up — its <see cref="Weight"/> in a weighted table, the die
/// results <see cref="From"/>..<see cref="To"/> in a table rolled with dice.
/// </summary>
public sealed record TableEntry<T>
{
    /// <summary>Chances of the line in a weighted table (a line of weight 3 comes up three times as often as one of weight 1).</summary>
    public int Weight { get; init; } = 1;

    /// <summary>Lowest die result giving the line, in a table rolled with <see cref="RandomTable{T}.Dice"/>.</summary>
    public int? From { get; init; }

    /// <summary>Highest die result giving the line; missing = <see cref="From"/> alone.</summary>
    public int? To { get; init; }

    /// <summary>What the line gives; its meaning belongs to whoever owns the table (a foe group, a loot, an event…).</summary>
    public T? Value { get; init; }

    /// <summary>What the line says, in both languages (a description for the GM, a name).</summary>
    public LocalizedText? Text { get; init; }

    /// <summary>Id of the table drawn in place of this line ("roll on the Forest table"); its result is the line's.</summary>
    public string? Table { get; init; }
}

/// <summary>
/// A random table from the content: weighted lines, or lines by die result when <see cref="Dice"/> is set ("1d100",
/// "2d6"); a line may send to another table. Drawn through <see cref="RandomTableSet{T}"/> with the game's
/// <see cref="IRandomSource"/>, so that a draw is reproducible from the seed.
/// </summary>
public sealed record RandomTable<T>
{
    public required string Id { get; init; }

    public LocalizedText? Name { get; init; }

    /// <summary>Dice rolled to pick a line by its <see cref="TableEntry{T}.From"/>..<see cref="TableEntry{T}.To"/>; null: a weighted table.</summary>
    public string? Dice { get; init; }

    public IReadOnlyList<TableEntry<T>> Entries { get; init; } = [];
}

/// <summary>One table rolled during a draw: its id and the number that came up (the dice total, or 1..total weight).</summary>
public sealed record TableRoll(string Table, int Roll);

/// <summary>What a draw gave: the final line's value and text, and every table rolled on the way (sub-tables last).</summary>
public sealed record TableResult<T>(T? Value, LocalizedText? Text, IReadOnlyList<TableRoll> Rolls);

/// <summary>
/// The random tables of one kind (same <typeparamref name="T"/>), by id. Checked once when built: unique ids, at least one
/// line per table, positive weights, die results covered exactly once, known sub-tables, no table sending back to itself.
/// </summary>
public sealed class RandomTableSet<T>
{
    /// <summary>Sub-tables followed in one draw at most (validated tables never get there).</summary>
    private const int MaxDepth = 16;

    private readonly Dictionary<string, RandomTable<T>> _tables = new(StringComparer.Ordinal);

    /// <exception cref="InvalidDataException">The tables are invalid (content error: every problem is listed).</exception>
    public RandomTableSet(IEnumerable<RandomTable<T>> tables)
    {
        var errors = new List<string>();
        foreach (var table in tables)
            if (!_tables.TryAdd(table.Id, table))
                errors.Add($"Random table \"{table.Id}\" is defined twice.");
        foreach (var table in _tables.Values)
            Check(table, errors);
        foreach (var table in _tables.Values)
            if (Loops(table, []))
                errors.Add($"Random table \"{table.Id}\" sends back to itself through its sub-tables.");
        if (errors.Count > 0)
            throw new InvalidDataException(string.Join(Environment.NewLine, errors));
    }

    public IReadOnlyCollection<RandomTable<T>> Tables => _tables.Values;

    public RandomTable<T>? Find(string id) => _tables.GetValueOrDefault(id);

    /// <summary>Draws a line of the table <paramref name="id"/>, following sub-tables.</summary>
    /// <exception cref="KeyNotFoundException">Unknown table (a programming or content error).</exception>
    public TableResult<T> Draw(string id, IRandomSource random)
    {
        var rolls = new List<TableRoll>();
        TableEntry<T>? entry = null;
        var next = id;
        for (int depth = 0; next is not null && depth < MaxDepth; depth++)
        {
            var table = Find(next) ?? throw new KeyNotFoundException($"Unknown random table \"{next}\".");
            (entry, int roll) = Pick(table, random);
            rolls.Add(new TableRoll(table.Id, roll));
            next = entry.Table;
        }
        return new TableResult<T>(entry is null ? default : entry.Value, entry?.Text, rolls);
    }

    private static (TableEntry<T> Entry, int Roll) Pick(RandomTable<T> table, IRandomSource random)
    {
        if (table.Dice is { } dice)
        {
            int total = new DiceRoller(random).Roll(dice).Total;
            return (table.Entries.First(e => e.From <= total && total <= (e.To ?? e.From)), total);
        }
        int roll = random.NextInt(1, table.Entries.Sum(e => e.Weight));
        int left = roll;
        foreach (var entry in table.Entries)
        {
            if (left <= entry.Weight)
                return (entry, roll);
            left -= entry.Weight;
        }
        return (table.Entries[^1], roll);
    }

    private void Check(RandomTable<T> table, List<string> errors)
    {
        if (table.Entries.Count == 0)
        {
            errors.Add($"Random table \"{table.Id}\" has no entry.");
            return;
        }
        foreach (var entry in table.Entries)
            if (entry.Table is { } sub && !_tables.ContainsKey(sub))
                errors.Add($"Random table \"{table.Id}\": unknown sub-table \"{sub}\".");

        if (table.Dice is null)
        {
            if (table.Entries.Any(e => e.Weight < 1))
                errors.Add($"Random table \"{table.Id}\": every weight must be at least 1.");
            if (table.Entries.Any(e => e.From is not null || e.To is not null))
                errors.Add($"Random table \"{table.Id}\": \"from\"/\"to\" need the table's \"dice\".");
            return;
        }

        if (!DiceExpression.TryParse(table.Dice, out var expression, out _))
        {
            errors.Add($"Random table \"{table.Id}\": invalid dice \"{table.Dice}\".");
            return;
        }
        if (table.Entries.Any(e => e.From is null || e.To < e.From))
        {
            errors.Add($"Random table \"{table.Id}\": every entry needs \"from\" (and \"to\" not below it).");
            return;
        }
        var (minimum, maximum) = (expression.Minimum, expression.Maximum);
        for (int result = minimum; result <= maximum; result++)
        {
            int count = table.Entries.Count(e => e.From <= result && result <= (e.To ?? e.From));
            if (count != 1)
                errors.Add($"Random table \"{table.Id}\": result {result} of {table.Dice} is given by {count} entries.");
        }
        if (table.Entries.Any(e => e.From < minimum || (e.To ?? e.From) > maximum))
            errors.Add($"Random table \"{table.Id}\": entries outside {minimum}–{maximum}, the results of {table.Dice}.");
    }

    private bool Loops(RandomTable<T> table, HashSet<string> seen)
    {
        if (!seen.Add(table.Id))
            return true;
        foreach (var sub in table.Entries.Select(e => e.Table).OfType<string>().Distinct())
            if (_tables.TryGetValue(sub, out var next) && Loops(next, seen))
                return true;
        seen.Remove(table.Id);
        return false;
    }
}
