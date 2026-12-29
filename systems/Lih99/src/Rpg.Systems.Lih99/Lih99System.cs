using Rpg.Core.Systems;
using Rpg.Localization;
using Rpg.Systems.Lih99.Definitions;
using Rpg.Systems.Lih99.Game;

namespace Rpg.Systems.Lih99;

/// <summary>LIH99: an original system whose jobs, levels and labyrinths are laws of its world (docs/RULES.md).</summary>
public sealed class Lih99System : IRuleSystem
{
    /// <summary>Stored in saves: never renamed.</summary>
    public const string SystemId = "lih99";

    public static Lih99System Instance { get; } = new();

    public string Id => SystemId;

    public LocalizedText Name { get; } = LocalizedText.Invariant("LIH99");

    public LocalizedText Description { get; } = new(
        "Classes, niveaux et labyrinthes vivants sont des lois du monde. Première version jouable : étages 1 à 99, héros natif.",
        "Jobs, levels and living labyrinths are laws of the world. First playable version: floors 1 to 99, native hero.");

    /// <summary>None: LIH99 is under the license of Soroto itself.</summary>
    public LocalizedText Attribution => LocalizedText.Empty;

    public IReadOnlyList<ReferenceDocument> Documents { get; } =
        [new(Language.English, new("Règles de LIH99 (anglais)", "LIH99 rules"), "systems/Lih99/docs/RULES.md")];

    public void Initialize()
    {
        _ = Catalog.Instance;
        _ = Lih99GameRules.Instance.Adventures;
    }
}
