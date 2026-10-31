using System.Globalization;
using System.Text;
using Rpg.Localization;
using Rpg.Rules.Text;

namespace Rpg.Rules.Dice;

/// <summary>One physical die. Dropped dice (advantage, "kh"/"kl") are kept in the result with <see cref="Kept"/> = false.</summary>
public sealed record DieResult(int Sides, int Value, bool Kept);

public sealed record TermResult(DiceExpressionTerm Term, IReadOnlyList<DieResult> Dice, int Value);

public sealed record DiceRollResult(DiceExpression Expression, RollMode Mode, IReadOnlyList<TermResult> Terms, int Total)
{
    /// <summary>Kept value of the expression's first "1d20" term, used for natural 1 / natural 20 checks.</summary>
    public int? NaturalD20 =>
        Terms.FirstOrDefault(t => t.Term is DiceTerm { IsSingleD20: true })?.Dice.First(d => d.Kept).Value;

    /// <summary>Human-readable breakdown, e.g. "1d20+5 (Avantage) : [12, (5)] + 5 = 17". Dropped dice are in parentheses.</summary>
    public string Describe(Language language)
    {
        var sb = new StringBuilder(Expression.ToString());
        if (Mode != RollMode.Normal)
            sb.Append(" (").Append(RulesText.Name(Mode)[language]).Append(')');
        sb.Append(language.Pick(" : ", ": "));

        for (int i = 0; i < Terms.Count; i++)
        {
            var term = Terms[i];
            if (term.Term.Sign < 0)
                sb.Append(i == 0 ? "-" : " - ");
            else if (i > 0)
                sb.Append(" + ");

            if (term.Term is ConstantTerm constant)
                sb.Append(constant.Value.ToString(CultureInfo.InvariantCulture));
            else
                sb.Append('[').AppendJoin(", ", term.Dice.Select(d => d.Kept ? $"{d.Value}" : $"({d.Value})")).Append(']');
        }

        return sb.Append(" = ").Append(Total.ToString(CultureInfo.InvariantCulture)).ToString();
    }
}

public sealed class DiceRoller(IRandomSource random)
{
    public DiceRollResult Roll(string expression, RollMode mode = RollMode.Normal) =>
        Roll(DiceExpression.Parse(expression), mode);

    /// <summary>
    /// Rolls every term. Advantage/disadvantage applies to the first plain "1d20" term only;
    /// it is an error to request it on an expression without one.
    /// </summary>
    public DiceRollResult Roll(DiceExpression expression, RollMode mode = RollMode.Normal)
    {
        int d20Index = -1;
        if (mode != RollMode.Normal)
        {
            d20Index = expression.Terms.ToList().FindIndex(t => t is DiceTerm { IsSingleD20: true });
            if (d20Index < 0)
                throw new LocalizedException(
                    $"L'{RulesText.Name(mode).French} nécessite un terme 1d20 (expression « {expression} »).",
                    $"{RulesText.Name(mode).English} requires a 1d20 term (expression \"{expression}\").");
        }

        var terms = new List<TermResult>(expression.Terms.Count);
        for (int i = 0; i < expression.Terms.Count; i++)
        {
            var term = expression.Terms[i];
            terms.Add(term switch
            {
                ConstantTerm c => new TermResult(c, [], c.Sign * c.Value),
                DiceTerm d when i == d20Index => RollWithAdvantage(d, mode),
                DiceTerm d => RollDice(d),
                _ => throw new NotSupportedException(term.GetType().Name),
            });
        }

        return new DiceRollResult(expression, mode, terms, terms.Sum(t => t.Value));
    }

    private TermResult RollDice(DiceTerm term)
    {
        var values = new int[term.Count];
        for (int i = 0; i < values.Length; i++)
            values[i] = random.NextInt(1, term.Sides);

        var kept = new bool[values.Length];
        if (term.Keep is null)
        {
            Array.Fill(kept, true);
        }
        else
        {
            // Stable order: among equal values, the earliest die is the one kept.
            var order = Enumerable.Range(0, values.Length);
            order = term.Keep.Kind == KeepKind.Highest
                ? order.OrderByDescending(i => values[i])
                : order.OrderBy(i => values[i]);
            foreach (int i in order.Take(term.Keep.Count))
                kept[i] = true;
        }

        var dice = values.Select((v, i) => new DieResult(term.Sides, v, kept[i])).ToList();
        return new TermResult(term, dice, term.Sign * dice.Where(d => d.Kept).Sum(d => d.Value));
    }

    private TermResult RollWithAdvantage(DiceTerm term, RollMode mode)
    {
        int first = random.NextInt(1, 20);
        int second = random.NextInt(1, 20);
        bool keepFirst = mode == RollMode.Advantage ? first >= second : first <= second;
        var dice = new List<DieResult>
        {
            new(20, first, keepFirst),
            new(20, second, !keepFirst),
        };
        return new TermResult(term, dice, term.Sign * (keepFirst ? first : second));
    }
}
