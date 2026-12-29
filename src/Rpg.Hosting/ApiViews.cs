using Rpg.Contracts;
using Rpg.Core.Systems;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Hosting;

/// <summary>Answers of the API that need no player: shared by the server's endpoints and <see cref="InProcessApi"/>.</summary>
public static class ApiViews
{
    /// <summary>The rule systems of this build, with their attribution (shown on every page).</summary>
    public static IReadOnlyList<RuleSystemDto> Systems(RuleSystemRegistry systems, IEnumerable<IGameRules> rules, Language language) =>
        [.. systems.All.Select(s => new RuleSystemDto(
            s.Id,
            s.Name[language],
            s.Description[language],
            s.Attribution[language],
            s == systems.Default,
            [.. s.Documents.Select(d => new ReferenceDocumentDto(d.Language.Code(), d.Title[language], d.Path))],
            rules.FirstOrDefault(r => r.SystemId == s.Id)?.StartsWithCompanions ?? true,
            s.ContentWarning[language]))];
}
