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
        "Classes, niveaux et labyrinthes vivants sont des lois du monde. Première version jouable : étages 1 à 99, héros né dans ce monde ou venu du nôtre.",
        "Jobs, levels and living labyrinths are laws of the world. First playable version: floors 1 to 99, a hero born in this world or come from ours.");

    /// <summary>None: LIH99 is under the license of Soroto itself.</summary>
    public LocalizedText Attribution => LocalizedText.Empty;

    public LocalizedText ContentWarning { get; } = new(
        "Thèmes durs : dans ce monde, l’esclavage est légal et ordinaire. Il apparaît dans les règles, les quêtes et la campagne, et un compagnon peut être un esclave. Les règles le décrivent sans le juger. Tous les personnages sont adultes.\nLa session zéro, à la création d’une partie, sert à dire au MJ ce que vous ne voulez pas voir.",
        "Harsh themes: in this world, slavery is legal and ordinary. It appears in the rules, the quests and the campaign, and a companion may be a slave. The rules describe it without judging it. Every character is an adult.\nSession zero, when creating a game, is where you tell the GM what you do not want to see.");

    public IReadOnlyList<ReferenceDocument> Documents { get; } =
        [new(Language.English, new("Règles de LIH99 (anglais)", "LIH99 rules"), "systems/Lih99/docs/RULES.md")];

    public void Initialize()
    {
        _ = Catalog.Instance;
        _ = Lih99GameRules.Instance.Adventures;
    }
}
