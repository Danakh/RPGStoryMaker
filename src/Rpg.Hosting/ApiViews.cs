using Rpg.Contracts;
using Rpg.Core.Dice;
using Rpg.Core.Systems;
using Rpg.Localization;

namespace Rpg.Hosting;

/// <summary>Answers of the API that need no player: shared by the server's endpoints and <see cref="InProcessApi"/>.</summary>
public static class ApiViews
{
    /// <summary>The rule systems of this build, with their attribution (shown on every page).</summary>
    public static IReadOnlyList<RuleSystemDto> Systems(RuleSystemRegistry systems, Language language) =>
        [.. systems.All.Select(s => new RuleSystemDto(
            s.Id,
            s.Name[language],
            s.Description[language],
            s.Attribution[language],
            s == systems.Default,
            [.. s.Documents.Select(d => new ReferenceDocumentDto(d.Language.Code(), d.Title[language], d.Path))]))];

    /// <summary>A roll of the dice roller (Tools page).</summary>
    /// <exception cref="LocalizedException">Unreadable expression or mode.</exception>
    public static DiceRollResponse Roll(DiceRollRequest request, Language language)
    {
        if (!DiceExpression.TryParse(request.Expression, out var expression, out var error))
            throw new LocalizedException(error!);
        if (!RollModes.TryParse(request.Mode, out var mode))
            throw new LocalizedException($"Mode de jet inconnu : {request.Mode}.", $"Unknown roll mode: {request.Mode}.");
        var random = request.Seed is { } seed ? new SeededRandomSource(seed) : SeededRandomSource.CreateRandom();
        var result = new DiceRoller(random).Roll(expression, mode);
        return new DiceRollResponse(
            result.Expression.ToString(),
            result.Mode.ToString().ToLowerInvariant(),
            result.Total,
            result.NaturalD20,
            result.Describe(language),
            [.. result.Terms.Select(t => new DiceTermDto(
                t.Term.ToString()!,
                t.Term.Sign,
                [.. t.Dice.Select(d => new DieDto(d.Sides, d.Value, d.Kept))],
                t.Value))]);
    }
}
