using StoryMaker.Localization;
using StoryMaker.Players;

namespace StoryMaker.Games;

public class Coordinator
{
    public World World { get; }
    public Narrator Narrator { get; }
    public List<Player> Players { get; }
    public StoryContext Context { get; }
    public Scene? CurrentScene { get; private set; }

    // The player whose turn it is, or null when it's the narrator's turn.
    public Player? CurrentPlayer =>
        CurrentScene != null && !CurrentScene.IsEnded && _playerTurnIndex < Players.Count
            ? Players[_playerTurnIndex]
            : null;

    public bool IsNarratorTurn =>
        CurrentScene != null && !CurrentScene.IsEnded && _playerTurnIndex >= Players.Count;

    private readonly LocalizedStrings _localized;
    private int _playerTurnIndex;
    private readonly List<string> _pendingActions = new();

    public Coordinator(World world, Narrator narrator, List<Player> players, LocalizedStrings localized)
    {
        World = world;
        Narrator = narrator;
        Players = players;
        _localized = localized;

        Context = new StoryContext
        {
            WorldDescription = world.Description,
            PlayerDescriptions = players
                .Select(p => string.Format(localized.PlayerInfoFormat, p.Name, p.Description, p.Class))
                .ToList()
        };
    }

    // Starts a new scene: resets all player and narrator contexts, returns the narrator's opening description.
    public async Task<string> StartScene(SceneType type, string title)
    {
        CurrentScene = new Scene { Type = type, Title = title };
        _playerTurnIndex = 0;
        _pendingActions.Clear();

        foreach (var player in Players)
            player.ResetForScene(Context);

        string opening = await Narrator.StartScene(CurrentScene, Context);
        CurrentScene.AddNarration(opening);
        return opening;
    }

    // Advances one turn.
    // - Returns a player action (formatted as "Name: action") when it's a player's turn.
    // - Returns the narrator's narration after all players have acted in a round.
    public async Task<string> NextTurn()
    {
        if (CurrentScene == null || CurrentScene.IsEnded)
            throw new InvalidOperationException("No active scene. Call StartScene first.");

        if (_playerTurnIndex < Players.Count)
        {
            var player = Players[_playerTurnIndex];
            string lastNarration = CurrentScene.Turns.LastOrDefault(t => t.IsNarration)?.Content ?? "";
            string action = await player.RequestAction(lastNarration);
            CurrentScene.AddPlayerAction(player.Name, action);
            string formatted = string.Format(_localized.ActionFormat, player.Name, action);
            _pendingActions.Add(formatted);
            _playerTurnIndex++;
            return formatted;
        }
        else
        {
            string summary = string.Join(_localized.ActionsSeparator, _pendingActions);
            _pendingActions.Clear();
            _playerTurnIndex = 0;
            string narration = await Narrator.ContinueScene(summary);
            CurrentScene.AddNarration(narration);
            return narration;
        }
    }

    // Directly records a human player's action without going through RequestAction/SubmitAction.
    // Used by the web API where the action arrives as an HTTP request.
    public string SubmitHumanAction(string action)
    {
        if (CurrentScene == null || CurrentScene.IsEnded)
            throw new InvalidOperationException("No active scene.");
        if (CurrentPlayer is not HumanPlayer)
            throw new InvalidOperationException("Not a human player's turn.");

        var player = Players[_playerTurnIndex];
        CurrentScene.AddPlayerAction(player.Name, action);
        string formatted = string.Format(_localized.ActionFormat, player.Name, action);
        _pendingActions.Add(formatted);
        _playerTurnIndex++;
        return formatted;
    }

    // Narrator wraps up the scene quickly, archives a summary, and proposes the next scene.
    public async Task<(string Conclusion, SceneSuggestion NextScene)> FastEndScene()
    {
        if (CurrentScene == null || CurrentScene.IsEnded)
            throw new InvalidOperationException("No active scene.");

        string conclusion = await Narrator.FastEndScene();
        CurrentScene.AddNarration(conclusion);

        string summary = await Narrator.SummarizeScene();
        CurrentScene.Close(summary);
        Context.Archive(summary);

        var suggestion = await Narrator.SuggestNextScene();
        return (conclusion, suggestion);
    }

    // Ends the scene naturally: archives a summary.
    public async Task<string> EndScene()
    {
        if (CurrentScene == null || CurrentScene.IsEnded)
            throw new InvalidOperationException("No active scene.");

        string summary = await Narrator.SummarizeScene();
        CurrentScene.Close(summary);
        Context.Archive(summary);
        return summary;
    }
}
