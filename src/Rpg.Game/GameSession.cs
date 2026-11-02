using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game;

/// <summary>A roll requested by the GM, waiting for the player's confirmation.</summary>
public sealed record PendingRoll(GmAction Action, LocalizedText Description);

/// <summary>Everything persisted about a game. Serialized as one JSON file by <see cref="GameRepository"/>.</summary>
public sealed class GameSession
{
    public required string Id { get; init; }
    public required string SystemId { get; init; }
    public required string Title { get; init; }
    /// <summary>Language of the story: the GM writes in it and its prompts are in it.</summary>
    public required Language Language { get; init; }
    /// <summary>Optional starting situation given by the player.</summary>
    public string? Premise { get; init; }
    public required ulong Seed { get; init; }

    /// <summary>Dice generator state, so a loaded game continues the exact same sequence.</summary>
    public required RandomState Random { get; set; }

    /// <summary>Player character, in the rule system's own format (<see cref="IPlayerCharacter.Save"/>).</summary>
    public required JsonElement Character { get; set; }

    public WorldState World { get; init; } = new();
    public StoryState Story { get; init; } = new();
    public List<GameEvent> Log { get; init; } = [];
    public List<PendingRoll> PendingRolls { get; init; } = [];

    /// <summary>Encounter in progress (a fight), in the rule system's own format (<see cref="IEncounter.Save"/>); null otherwise.</summary>
    public JsonElement? Encounter { get; set; }

    /// <summary>Written adventure followed by the GM (<see cref="IGameRules.Adventures"/>); null for free play.</summary>
    public AdventureProgress? Adventure { get; init; }

    /// <summary>
    /// What the GM's latest answer left for later in the player's last input (<see cref="GameMaster.GmResponse.Remaining"/>),
    /// offered to the player again; cleared by the next input.
    /// </summary>
    public List<string> Remaining { get; init; } = [];

    /// <summary>
    /// Short actions the GM's latest answer suggests (<see cref="GameMaster.GmResponse.Suggestions"/>, without what is already
    /// in <see cref="Remaining"/>); cleared by the next input.
    /// </summary>
    public List<string> Suggestions { get; init; } = [];

    /// <summary>Number of player inputs so far.</summary>
    public int Turn { get; set; }

    /// <summary>True once the GM has narrated the opening scene.</summary>
    public bool IsStarted => Log.OfType<GmNarrated>().Any();

    /// <param name="adventure">Written adventure to follow (one of <see cref="IGameRules.Adventures"/>); its quest is added to the world.</param>
    public static GameSession Create(string id, string title, IGameRules rules, IPlayerCharacter character, Language language, ulong seed,
        string? premise = null, Adventure? adventure = null)
    {
        var world = new WorldState();
        if (adventure?.Quest is { } quest)
        {
            world.Quests.Add(new Quest
            {
                Id = WorldState.NewId(quest.Title[language], []),
                Title = quest.Title[language],
                Notes = [quest.Goal[language]],
            });
        }
        return new GameSession
        {
            Id = id,
            SystemId = rules.SystemId,
            Title = title,
            Language = language,
            Premise = string.IsNullOrWhiteSpace(premise) ? null : premise.Trim(),
            Seed = seed,
            Random = new SeededRandomSource(seed).GetState(),
            Character = character.Save(),
            World = world,
            Adventure = adventure is null ? null : new AdventureProgress
            {
                AdventureId = adventure.Id,
                SceneId = adventure.Scenes[0].Id,
                Visited = [adventure.Scenes[0].Id],
            },
        };
    }
}
