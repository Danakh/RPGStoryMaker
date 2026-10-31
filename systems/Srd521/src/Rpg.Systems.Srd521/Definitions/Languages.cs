using Rpg.Localization;

namespace Rpg.Systems.Srd521.Definitions;

public sealed record LanguageDefinition(string Id, LocalizedText Name, bool Rare = false);

/// <summary>Grants fixed languages (e.g. Common, Thieves' Cant).</summary>
public sealed record LanguagesGrant(IReadOnlyList<string> Languages) : Grant;

/// <summary>Choose languages; <see cref="StandardOnly"/> restricts to the Standard Languages table.</summary>
public sealed record LanguageChoiceGrant(string ChoiceId, LocalizedText Prompt, int Count, bool StandardOnly) : ChoiceGrant(ChoiceId, Prompt, Count);

/// <summary>Weapon Mastery: choose kinds of weapons (with a mastery property) the character is proficient with.</summary>
public sealed record WeaponMasteryChoiceGrant(string ChoiceId, LocalizedText Prompt, int Count) : ChoiceGrant(ChoiceId, Prompt, Count);
