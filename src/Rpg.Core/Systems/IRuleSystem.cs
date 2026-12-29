using Rpg.Localization;

namespace Rpg.Core.Systems;

/// <summary>An official document a rule system is based on, in one language.</summary>
/// <param name="Path">Path relative to the repository root, e.g. "systems/Srd521/docs/SRD_CC_v5.2.1.pdf".</param>
public sealed record ReferenceDocument(Language Language, LocalizedText Title, string Path);

/// <summary>
/// A game rule system (e.g. SRD 5.2.1). Everything system-specific — rules, content, character sheets, terminology,
/// reference documents, licensing — lives in the system's own projects under <c>systems/&lt;Name&gt;/</c>;
/// the core and the applications only know systems through this interface.
/// </summary>
/// <remarks>
/// Deliberately small for now: it grows with the generic features that need it
/// (game master prompts and tool catalog in phase 2, combat in phase 3…), each system implementing them its own way.
/// </remarks>
public interface IRuleSystem
{
    /// <summary>Stable identifier stored in saves, e.g. "srd-5.2.1". Never change it once released.</summary>
    string Id { get; }

    LocalizedText Name { get; }

    /// <summary>Short description shown when choosing a system.</summary>
    LocalizedText Description { get; }

    /// <summary>License statement that must be displayed wherever the system's content is used; empty when it is under Soroto's own license.</summary>
    LocalizedText Attribution { get; }

    /// <summary>What a player should know of the system's themes before choosing it (shown as a warning sign beside its name); empty: nothing.</summary>
    LocalizedText ContentWarning => LocalizedText.Empty;

    IReadOnlyList<ReferenceDocument> Documents { get; }

    /// <summary>Loads and validates the system's content. Throws if the content is invalid; called once at startup.</summary>
    void Initialize();
}
