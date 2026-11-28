namespace Rpg.Contracts;

// The rule system's reference content (glossary page): categories with their entries, then one article at a time.

/// <param name="Group">Heading the entry is listed under (a spell's level, a creature's strength); null when the category has none.</param>
/// <param name="Tags">Further filters (the classes whose list holds a spell).</param>
public sealed record GlossaryEntryDto(string Id, string Name, string Summary, string? Group, IReadOnlyList<string> Tags);

public sealed record GlossaryCategoryDto(string Id, string Name, IReadOnlyList<GlossaryEntryDto> Entries);

/// <param name="Facts">Key figures shown as tiles.</param>
public sealed record GlossaryArticleDto(string Category, string Id, string Name, string Subtitle, IReadOnlyList<SheetEntryDto> Facts, string? Description,
    IReadOnlyList<GlossarySectionDto> Sections);

public sealed record GlossarySectionDto(string Title, IReadOnlyList<GlossaryItemDto> Items);

/// <param name="Name">Empty for plain text.</param>
public sealed record GlossaryItemDto(string Name, string Text);
