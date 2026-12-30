using System.Net;
using System.Net.Http.Json;
using Rpg.Contracts;
using Rpg.Localization;
using Rpg.Web;

namespace Rpg.Server.Tests;

/// <summary>
/// A game open in the web interface, without engine nor browser: what the play page shows during a turn, and what is left after
/// one that fails, is interrupted, or goes on without the page. The turns through the real hub: <see cref="GameApiTests"/>.
/// </summary>
public class OpenGameTests
{
    [Fact]
    public async Task ANewGame_IsStartedWhenItOpens_AnotherIsOnlyRead()
    {
        var api = new FakeGame();
        var game = await api.OpenAsync();
        Assert.Equal([GameTurnKind.Start], api.Turns.Select(t => t.Kind));
        Assert.Equal((1, 1), (game.Revision, game.Played));
        await api.Games.LeaveAsync(game);

        game = await api.OpenAsync();
        Assert.Single(api.Turns);
        Assert.Equal((1, 0), (game.Revision, game.Played));
        Assert.False(game.Busy);
    }

    [Fact]
    public async Task DuringATurn_TheTextAndTheNarrationShow_ThenTheGameHasThem()
    {
        var api = new FakeGame(started: true);
        var game = await api.OpenAsync();
        var end = new TaskCompletionSource();
        api.Next = async (events, _) =>
        {
            events.NarrationDelta("The door ");
            events.NarrationDelta("opens.");
            await end.Task;
            return api.Save("> I push the door.", "The door opens.");
        };
        game.Draft = " I push the door. ";

        var turn = game.SendAsync(game.Draft);

        Assert.True(game is { Busy: true, Playing: true, Interrupting: false });
        Assert.Equal(("", "I push the door.", "The door opens."), (game.Draft, game.PendingInput, game.Turn.Narration));
        // Nothing else is asked meanwhile.
        await game.RollAsync();
        await game.SetOptionAsync(("oracle", "on", false));
        await game.ReloadAsync();
        Assert.Equal([(GameTurnKind.Input, "I push the door.")], api.Turns);
        Assert.Equal(["GET"], api.Requests);

        end.SetResult();
        await turn;
        Assert.True(game is { Busy: false, Playing: false, PendingInput: null, Error: null, Revision: 3, Played: 1 });
        Assert.Equal("", game.Turn.Narration);
    }

    [Fact]
    public async Task AJourneyOfTheMap_IsATurnOfItsOwn_AndItsTextComesBackWhenItFails()
    {
        var api = new FakeGame(started: true);
        var game = await api.OpenAsync();
        api.Next = (_, _) =>
        {
            Assert.Equal("I travel to Mistmere.", game.PendingInput);
            throw new LocalizedException("Modèle injoignable.", "Model unreachable.");
        };

        await game.TravelAsync("mistmere@normal", "I travel to Mistmere.");

        Assert.Equal([(GameTurnKind.Travel, "mistmere@normal")], api.Turns);
        Assert.Equal(("Model unreachable.", "I travel to Mistmere."), (game.Error, game.Draft));
    }

    /// <summary>A goal is no action of the character: nothing goes through the input, and its own field learns whether to keep the text.</summary>
    [Fact]
    public async Task AGoal_IsATurnOfItsOwn_AndSaysWhetherItWasTaken()
    {
        var api = new FakeGame(started: true);
        var game = await api.OpenAsync();
        game.Draft = "I look around.";
        Assert.True(await game.SetGoalAsync(" Find my brother. "));
        api.Next = (_, _) => throw new LocalizedException("Modèle injoignable.", "Model unreachable.");
        Assert.False(await game.SetGoalAsync("Find my sister."));

        Assert.Equal([(GameTurnKind.Goal, "Find my brother."), (GameTurnKind.Goal, "Find my sister.")], api.Turns);
        Assert.Equal(("Model unreachable.", "I look around."), (game.Error, game.Draft));
    }

    [Fact]
    public async Task AFailedTurn_GivesTheTextBack_AndTheFightItShowedDidNotHappen()
    {
        var api = new FakeGame(started: true);
        api.Saved = api.Saved with { Encounter = Fight("Two goblins") };
        var game = await api.OpenAsync();
        api.Next = (events, _) =>
        {
            Assert.Null(game.PendingInput); // the fight's lines will say what was done
            events.EncounterUpdated(new EncounterUpdateDto(Fight("One goblin"), api.Saved.Sheet));
            Assert.Equal(("One goblin", true), (game.State!.Encounter!.Status, game.Turn.FightResolved));
            throw new LocalizedException("Modèle injoignable.", "Model unreachable.");
        };

        await game.SendAsync("attack 1");

        Assert.Equal(("Model unreachable.", "attack 1", "Two goblins"), (game.Error, game.Draft, game.State!.Encounter!.Status));
        Assert.False(game.Busy);

        // A button's command is not the player's text; a text being typed is not overwritten.
        game.Draft = "";
        await game.CommandAsync("attack 1");
        Assert.Equal("", game.Draft);
        api.Next = (_, _) => throw new InvalidOperationException();
        game.Draft = "attack 2";
        var turn = game.CommandAsync("attack 1");
        await turn;
        Assert.Equal(("Connection to the server lost. Reload the page.", "attack 2"), (game.Error, game.Draft));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // the GM had just finished: the turn counts
    public async Task AnInterruptedTurn_LeavesTheGameAsSaved(bool saved)
    {
        var api = new FakeGame(started: true);
        var game = await api.OpenAsync();
        api.Next = async (events, ct) =>
        {
            events.NarrationDelta("The door");
            if (saved)
                api.Save("> I push the door.", "The door opens.");
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("Never reached.");
        };

        var turn = game.SendAsync("I push the door.");
        game.Interrupt();
        Assert.True(game.Interrupting);
        await turn;

        Assert.False(game.Playing);
        if (saved)
            Assert.Equal((null, "", 3), (game.Error, game.Draft, game.Revision));
        else
            Assert.Equal(("GM interrupted: the turn is cancelled, the game is as before it.", "I push the door.", 1), (game.Error, game.Draft, game.Revision));
    }

    [Fact]
    public async Task AGameLeftDuringItsTurn_IsFoundAgainAsItIs_AndForgottenAfterwards()
    {
        var api = new FakeGame(started: true);
        var game = await api.OpenAsync();
        var end = new TaskCompletionSource();
        api.Next = async (events, _) =>
        {
            events.NarrationDelta("The door");
            await end.Task;
            return api.Save("> I push the door.", "The door opens.");
        };
        var turn = game.SendAsync("I push the door.");

        var left = api.Games.LeaveAsync(game);
        Assert.False(left.IsCompleted);
        Assert.Same(game, api.Games.Open("system", "walk"));
        Assert.Equal(("I push the door.", "The door"), (game.PendingInput, game.Turn.Narration));
        end.SetResult();
        await turn;
        await left;
        Assert.Same(game, api.Games.Open("system", "walk")); // the player had come back
        Assert.NotSame(game, api.Games.Open("system", "other"));

        // Left again, without a turn: read again the next time.
        await api.Games.LeaveAsync(game);
        Assert.Null(api.Games.Open("system", "walk").State);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RollsAskedFor_AreMadeByThemselves_OnlyWithTheOption(bool automatic)
    {
        var api = new FakeGame(started: true);
        api.AutoRolls(automatic);
        var game = await api.OpenAsync();
        int rolls = 2; // the first roll's answer asks for another one
        api.Next = (_, _) =>
        {
            api.Saved = api.Saved with { PendingRolls = rolls-- > 0 ? ["Strength check"] : [] };
            return Task.FromResult(api.Save("The door resists."));
        };

        await game.SendAsync("I push the door.");

        Assert.Equal(automatic ? [GameTurnKind.Input, GameTurnKind.Roll, GameTurnKind.Roll] : [GameTurnKind.Input], api.Turns.Select(t => t.Kind));
        Assert.Equal(automatic ? 0 : 1, game.State!.PendingRolls.Count);
        Assert.False(game.Busy);
    }

    [Fact]
    public async Task AutomaticRolls_StopAfterAFailure_AnInterruptionAnUndo_OrThePageLeft()
    {
        var api = new FakeGame(started: true);
        api.AutoRolls(true);
        var game = await api.OpenAsync();
        GameTurnResponse Asks()
        {
            api.Saved = api.Saved with { PendingRolls = ["Strength check"] };
            return api.Save("The door resists.");
        }

        // The roll fails: it waits for the player's click.
        api.Next = (_, _) => api.Turns[^1].Kind == GameTurnKind.Roll
            ? throw new LocalizedException("Modèle injoignable.", "Model unreachable.")
            : Task.FromResult(Asks());
        await game.SendAsync("I push the door.");
        Assert.Equal([GameTurnKind.Input, GameTurnKind.Roll], api.Turns.Select(t => t.Kind));
        Assert.Equal(("Model unreachable.", 1), (game.Error, game.State!.PendingRolls.Count));

        // An undo that comes back to a roll does not make it again.
        await game.UndoAsync();
        Assert.Equal(2, api.Turns.Count);

        // Interrupted when the turn had just been saved.
        api.Next = async (_, ct) =>
        {
            Asks();
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("Never reached.");
        };
        var turn = game.SendAsync("I push again.");
        game.Interrupt();
        await turn;
        Assert.Equal(3, api.Turns.Count);

        // The page left during the turn: the roll is made when the game opens again.
        var end = new TaskCompletionSource();
        api.Next = async (_, _) =>
        {
            await end.Task;
            return Asks();
        };
        turn = game.SendAsync("Once more.");
        var left = api.Games.LeaveAsync(game);
        end.SetResult();
        await turn;
        await left;
        Assert.Equal(4, api.Turns.Count);
        api.Next = (_, _) =>
        {
            api.Saved = api.Saved with { PendingRolls = [] };
            return Task.FromResult(api.Save("It opens."));
        };
        game = await api.OpenAsync();
        Assert.Equal((GameTurnKind.Roll, 5), (api.Turns[^1].Kind, api.Turns.Count));
        Assert.Empty(game.State!.PendingRolls);
    }

    [Fact]
    public async Task UndoingATurn_BringsTheTextBack()
    {
        var api = new FakeGame(started: true);
        var game = await api.OpenAsync();
        await game.UndoAsync();
        Assert.Equal((FakeGame.Undone, 1, 0), (game.Draft, game.Undone, game.Played));

        // A refused request is said, and changes nothing else.
        api.Refusal = "No.";
        await game.UndoAsync();
        Assert.Equal(("No.", 1, false), (game.Error, game.Undone, game.Busy));
        Assert.Null(await game.NextChoiceAsync([]));
        Assert.False(await game.MakeChoicesAsync([]));
    }

    [Fact]
    public void ANarrationToldAgain_StaysWhileTheNewOneIsItsBeginning()
    {
        var turn = new TurnProgress(_ => { });
        int changes = 0;
        turn.Changed += () => changes++;
        turn.Begin();
        turn.NarrationDelta("The door opens.");
        turn.NarrationRetried();
        turn.NarrationDelta("The door");
        Assert.Equal("The door opens.", turn.Narration);
        turn.NarrationDelta(" stays shut.");
        Assert.Equal("The door stays shut.", turn.Narration);

        // The narration kept comes as an output; a roll announced hides what was being told.
        turn.Output(new GameOutputDto("narration", "The door stays shut."));
        Assert.Equal(("", 1), (turn.Narration, turn.Outputs.Count));
        turn.NarrationDelta("You search");
        turn.NarrationWithheld();
        Assert.Equal(("", true), (turn.Narration, turn.Withheld));
        turn.Output(new GameOutputDto("roll", "14"));
        Assert.False(turn.Withheld);
        Assert.Equal(8, changes);

        // Over: what still arrives is ignored.
        turn.End();
        turn.NarrationDelta("Late");
        turn.Output(new GameOutputDto("note", "Late"));
        Assert.Equal(("", 0, 8), (turn.Narration, turn.Outputs.Count, changes));
    }

    private static EncounterDto Fight(string status) => new(status, "", "Fight", [], [], []);

    /// <summary>A game without an engine: the API gives it as saved, its turns do what the test says.</summary>
    private sealed class FakeGame : HttpMessageHandler, IGameTurns
    {
        public const string Undone = "I listen at the door.";

        public FakeGame(bool started = false)
        {
            Saved = new GameStateDto("system", "walk", "Walk", "en", started, "Thorin", "", new CharacterViewDto("", [], [], []), null, [], [], null);
            if (started)
                Save("You stand before a door.");
            Next = (_, _) => Task.FromResult(Save("You stand before a door."));
            var http = new HttpClient(this) { BaseAddress = new Uri("http://localhost/") };
            var language = new UiLanguage(http);
            var api = new ApiClient(http, language);
            Games = new OpenGames(api, language, new GameTurnClient(api, language, inPage: this), new RunningTurns());
        }

        public OpenGames Games { get; }

        public GameStateDto Saved { get; set; }

        /// <summary>What the next turns do, the events they send included.</summary>
        public Func<IGameTurnEvents, CancellationToken, Task<GameTurnResponse>> Next { get; set; }

        /// <summary>The API refuses what is asked, with this message.</summary>
        public string? Refusal { get; set; }

        public List<(GameTurnKind Kind, string? Argument)> Turns { get; } = [];

        public List<string> Requests { get; } = [];

        public void AutoRolls(bool on) => Saved = Saved with { Options = [new GameOptionDto("auto-rolls", "Automatic dice", "", on)] };

        public async Task<OpenGame> OpenAsync()
        {
            Requests.Clear();
            var game = Games.Open("system", "walk");
            await game.LoadAsync();
            return game;
        }

        /// <summary>The end of a turn: the lines added to the game (">" = the player's).</summary>
        public GameTurnResponse Save(params string[] lines)
        {
            var added = lines.Select(l => new GameOutputDto(l.StartsWith('>') ? "player" : "narration", l)).ToList();
            Saved = Saved with { IsStarted = true, History = [.. Saved.History, .. added] };
            return new GameTurnResponse(added, Saved);
        }

        public Task<GameTurnResponse> PlayAsync(GameTurnKind kind, string systemId, string gameId, string? argument, Language language,
            IGameTurnEvents events, CancellationToken ct = default)
        {
            Turns.Add((kind, argument));
            return Next(events, ct);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Requests.Add(request.Method.Method);
            if (Refusal is { } refusal)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new ErrorResponse(refusal)) });
            return Task.FromResult(new HttpResponseMessage
            {
                Content = path.EndsWith("/undo", StringComparison.Ordinal) ? JsonContent.Create(new UndoResponse(Saved, Undone)) : JsonContent.Create(Saved),
            });
        }
    }
}
