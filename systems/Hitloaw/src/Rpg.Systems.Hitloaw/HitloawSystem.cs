using Rpg.Core.Systems;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw;

/// <summary>Hitloaw: an original system whose jobs, levels and labyrinths are laws of its world (docs/RULES.md).</summary>
public sealed class HitloawSystem : IRuleSystem
{
    /// <summary>Stored in saves: never renamed.</summary>
    public const string SystemId = "hitloaw";

    public static HitloawSystem Instance { get; } = new();

    public string Id => SystemId;

    public LocalizedText Name { get; } = LocalizedText.Invariant("Hitloaw");

    public LocalizedText Description { get; } = new(
        "Classes, niveaux et labyrinthes vivants sont des lois du monde. Première version jouable : étages 1 à 99, héros natif.",
        "Jobs, levels and living labyrinths are laws of the world. First playable version: floors 1 to 99, native hero.");

    /// <summary>None: Hitloaw is under the license of Soroto itself.</summary>
    public LocalizedText Attribution => LocalizedText.Empty;

    public IReadOnlyList<ReferenceDocument> Documents { get; } =
        [new(Language.English, new("Règles de Hitloaw (anglais)", "Hitloaw rules"), "systems/Hitloaw/docs/RULES.md")];

    public void Initialize()
    {
        _ = Catalog.Instance;
        _ = HitloawGameRules.Instance.Adventures;
    }
}
