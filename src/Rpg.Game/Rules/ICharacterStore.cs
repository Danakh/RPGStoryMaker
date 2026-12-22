using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Game.Rules;

/// <summary>A saved character, as listed when starting a game.</summary>
/// <param name="Summary">One line, e.g. "Dwarf level 1 Fighter".</param>
/// <param name="Pregenerated">Shipped with the system, listed after the player's own characters; it cannot be changed nor deleted.</param>
public sealed record CharacterSummary(string Id, string Name, LocalizedText Summary, bool Pregenerated = false);

/// <summary>The character repository of a rule system, as seen by the generic applications (web, CLI <c>play</c>).</summary>
public interface ICharacterStore
{
    IReadOnlyList<CharacterSummary> List();

    /// <summary>A copy of a saved character for a new game (playing never changes the saved character). Throws <see cref="LocalizedException"/> when not found.</summary>
    IPlayerCharacter Load(string idOrName);

    /// <summary>Creates characters into this store, or null when the system has no creation for graphical interfaces.</summary>
    ICharacterCreator? Creator => null;

    /// <summary>
    /// Ids of the companions the system suggests for the character <paramref name="heroId"/> (tests and automatic games,
    /// <c>--companions auto</c>); empty by default.
    /// </summary>
    IReadOnlyList<string> SuggestedCompanions(string heroId) => [];

    /// <summary>The portrait shipped with a pregenerated character, copied into the games it starts; null: none.</summary>
    Rpg.AI.GeneratedImage? ShippedPortrait(string id) => null;
}
