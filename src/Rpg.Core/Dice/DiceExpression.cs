using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Rpg.Localization;

namespace Rpg.Core.Dice;

public enum KeepKind
{
    Highest,
    Lowest,
}

/// <summary>"kh3" / "kl1" suffix: keep only the N highest or lowest dice of a term.</summary>
public sealed record KeepRule(KeepKind Kind, int Count)
{
    public override string ToString() => (Kind == KeepKind.Highest ? "kh" : "kl") + Count.ToString(CultureInfo.InvariantCulture);
}

/// <summary>One signed term of a dice expression. <see cref="Sign"/> is +1 or -1.</summary>
public abstract record DiceExpressionTerm(int Sign);

/// <summary>A group of identical dice, e.g. "2d6" or "4d6kh3".</summary>
public sealed record DiceTerm(int Sign, int Count, int Sides, KeepRule? Keep = null) : DiceExpressionTerm(Sign)
{
    /// <summary>True for a plain "1d20", the only term affected by advantage/disadvantage.</summary>
    public bool IsSingleD20 => Count == 1 && Sides == 20 && Keep is null;

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Count}d{Sides}{Keep}");
}

/// <summary>A flat modifier, e.g. "+5".</summary>
public sealed record ConstantTerm(int Sign, int Value) : DiceExpressionTerm(Sign)
{
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Parsed dice notation: terms separated by + or -, each term being either a constant ("5")
/// or dice ("d20", "2d6", "4d6kh3", "2d20kl1"). Case- and whitespace-insensitive.
/// </summary>
public sealed class DiceExpression
{
    public const int MaxDiceCount = 100;
    public const int MaxSides = 1000;
    public const int MaxConstant = 10_000;
    public const int MaxTerms = 20;

    public IReadOnlyList<DiceExpressionTerm> Terms { get; }

    private DiceExpression(IReadOnlyList<DiceExpressionTerm> terms) => Terms = terms;

    public static DiceExpression Parse(string text)
    {
        if (!TryParse(text, out var expression, out var error))
            throw new LocalizedException(error!);
        return expression;
    }

    public static bool TryParse(string? text, [NotNullWhen(true)] out DiceExpression? expression) =>
        TryParse(text, out expression, out _);

    public static bool TryParse(string? text, [NotNullWhen(true)] out DiceExpression? expression, out LocalizedText? error)
    {
        expression = null;
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = new LocalizedText("Expression de dés vide.", "Empty dice expression.");
            return false;
        }

        // Whitespace is allowed around operators only: "1d20 + 5" is fine, "1d20 5" must not become "1d205".
        var trimmed = text.Trim();
        for (int i = 1; i < trimmed.Length - 1; i++)
        {
            if (char.IsWhiteSpace(trimmed[i]) && char.IsAsciiLetterOrDigit(trimmed[i - 1]))
            {
                int next = i;
                while (char.IsWhiteSpace(trimmed[next]))
                    next++;
                if (char.IsAsciiLetterOrDigit(trimmed[next]))
                {
                    error = Invalid(text, L($"espace inattendu à la position {i + 1}", $"unexpected space at position {i + 1}"));
                    return false;
                }
            }
        }

        var normalized = new string(trimmed.Where(c => !char.IsWhiteSpace(c)).Select(char.ToLowerInvariant).ToArray());
        var terms = new List<DiceExpressionTerm>();
        int pos = 0;

        while (pos < normalized.Length)
        {
            int sign = 1;
            if (normalized[pos] is '+' or '-')
            {
                sign = normalized[pos] == '-' ? -1 : 1;
                pos++;
            }
            else if (terms.Count > 0)
            {
                error = Invalid(text, L($"opérateur + ou - attendu à la position {pos + 1}", $"+ or - operator expected at position {pos + 1}"));
                return false;
            }

            if (!TryParseTerm(normalized, ref pos, sign, out var term, out var termError))
            {
                error = Invalid(text, termError);
                return false;
            }

            terms.Add(term);
            if (terms.Count > MaxTerms)
            {
                error = Invalid(text, L($"pas plus de {MaxTerms} termes", $"no more than {MaxTerms} terms"));
                return false;
            }
        }

        expression = new DiceExpression(terms);
        return true;
    }

    private static bool TryParseTerm(string s, ref int pos, int sign, [NotNullWhen(true)] out DiceExpressionTerm? term, out LocalizedText error)
    {
        term = null;
        error = LocalizedText.Empty;
        int? leading = ReadNumber(s, ref pos);

        if (pos >= s.Length || s[pos] != 'd')
        {
            if (leading is null)
            {
                error = L($"nombre ou dé attendu à la position {pos + 1}", $"number or die expected at position {pos + 1}");
                return false;
            }
            if (leading > MaxConstant)
            {
                error = L($"constante supérieure à {MaxConstant}", $"constant greater than {MaxConstant}");
                return false;
            }
            term = new ConstantTerm(sign, leading.Value);
            return true;
        }

        pos++; // 'd'
        int count = leading ?? 1;
        int? sides = ReadNumber(s, ref pos);
        if (sides is null)
        {
            error = L($"nombre de faces attendu après 'd' à la position {pos + 1}", $"number of sides expected after 'd' at position {pos + 1}");
            return false;
        }
        if (count < 1 || count > MaxDiceCount)
        {
            error = L($"le nombre de dés doit être entre 1 et {MaxDiceCount}", $"the number of dice must be between 1 and {MaxDiceCount}");
            return false;
        }
        if (sides < 1 || sides > MaxSides)
        {
            error = L($"le nombre de faces doit être entre 1 et {MaxSides}", $"the number of sides must be between 1 and {MaxSides}");
            return false;
        }

        KeepRule? keep = null;
        if (pos + 1 < s.Length && s[pos] == 'k' && s[pos + 1] is 'h' or 'l')
        {
            var kind = s[pos + 1] == 'h' ? KeepKind.Highest : KeepKind.Lowest;
            pos += 2;
            int? keepCount = ReadNumber(s, ref pos);
            if (keepCount is null || keepCount < 1 || keepCount > count)
            {
                error = L($"le nombre de dés gardés doit être entre 1 et {count}", $"the number of kept dice must be between 1 and {count}");
                return false;
            }
            keep = new KeepRule(kind, keepCount.Value);
        }

        term = new DiceTerm(sign, count, sides.Value, keep);
        return true;
    }

    private static int? ReadNumber(string s, ref int pos)
    {
        int start = pos;
        while (pos < s.Length && char.IsAsciiDigit(s[pos]))
            pos++;
        if (pos == start)
            return null;
        // Cap the digit count so huge inputs fail the range checks instead of overflowing.
        var digits = s.AsSpan(start, Math.Min(pos - start, 9));
        return int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
    }

    private static LocalizedText Invalid(string text, LocalizedText reason) => new(
        $"Expression de dés invalide « {text} » : {reason.French}.",
        $"Invalid dice expression \"{text}\": {reason.English}.");

    private static LocalizedText L(string french, string english) => new(french, english);

    /// <summary>Canonical notation, e.g. "1d20+5" or "2d6-1".</summary>
    /// <summary>Lowest total the expression can give.</summary>
    public int Minimum => Terms.Sum(t => Extreme(t, low: true));

    /// <summary>Highest total the expression can give.</summary>
    public int Maximum => Terms.Sum(t => Extreme(t, low: false));

    private static int Extreme(DiceExpressionTerm term, bool low) => term switch
    {
        DiceTerm dice => dice.Sign * (dice.Keep?.Count ?? dice.Count) * (low == dice.Sign > 0 ? 1 : dice.Sides),
        ConstantTerm constant => constant.Sign * constant.Value,
        _ => 0,
    };

    public override string ToString()
    {
        var sb = new StringBuilder();
        for (int i = 0; i < Terms.Count; i++)
        {
            var term = Terms[i];
            if (term.Sign < 0)
                sb.Append('-');
            else if (i > 0)
                sb.Append('+');
            sb.Append(term);
        }
        return sb.ToString();
    }
}
