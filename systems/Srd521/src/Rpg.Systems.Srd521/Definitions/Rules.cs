using Rpg.Localization;

namespace Rpg.Systems.Srd521.Definitions;

/// <summary>The family a rules term belongs to, which the SRD writes in brackets after its name ("Attack [Action]").</summary>
public enum RuleTag
{
    Action,
    AreaOfEffect,
    Attitude,
    Condition,
    Hazard,
}

/// <summary>
/// One entry of the SRD's "Rules Glossary" (<c>Data/rules.json</c>): the term and its definition in both languages, as the
/// player browses them in the compendium. Reference text only — the rules themselves live in the engine.
/// </summary>
/// <param name="Tag">The family it belongs to; null for a term that belongs to none.</param>
public sealed record RuleDefinition(string Id, LocalizedText Name, LocalizedText Description)
{
    public RuleTag? Tag { get; init; }
}
