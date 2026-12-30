using Rpg.AI;
using Rpg.Game.Engine;
using Rpg.Game.GameMaster;
using Rpg.Localization;

namespace Rpg.Game.AutoPlay;

public sealed record AutoPlayerOptions
{
    /// <summary>Player inputs to the GM in this run, at most (rolls, fight commands and choices are not inputs).</summary>
    public int MaxInputs { get; init; } = 400;
    /// <summary>Consecutive failed model calls (server down, timeouts…) before giving up; each failed turn is replayed from the save.</summary>
    public int MaxConsecutiveFailures { get; init; } = 3;
    /// <summary>Automatic turns in one encounter, at most (an endless fight stops the game).</summary>
    public int MaxEncounterCommands { get; init; } = 300;
    /// <summary>
    /// Inputs in one adventure scene past which the player has the engine move the story on (<see cref="GameEngine.ProgressOptions"/>,
    /// the first one: a planned fight not fought yet, the conclusion, then an exit), like a player tired of a GM going round in
    /// circles, as soon as the engine offers it (<see cref="AdventureActions.ForcedProgressAfter"/>, which a lower value waits for);
    /// 0: never. Well above what Claude Haiku needs (a scene past 30 inputs in a few games, mostly final scenes), far
    /// below the endless scenes of Qwen3-14B (up to ~600).
    /// </summary>
    public int ForceProgressAfter { get; init; } = 30;

    /// <summary>
    /// In the town of an open-world campaign (<see cref="GameEngine.InTown"/>): inputs of slice of life past which the player takes
    /// the first of the town's choices through the engine (the dungeon's floor of their level, else a quest of the board), if the
    /// GM has not started one on its own.
    /// </summary>
    public int TownInputs { get; init; } = 3;

    /// <summary>In a free game, the quests (<see cref="GameEngine.QuestOffers"/>) after whose completion the player stops.</summary>
    public int Quests { get; init; } = 1;
}

/// <summary>What one step of an automatic game was, for a display following the game.</summary>
/// <param name="Kind">"start", "input", "progress" (forced by the engine), "roll", "encounter", "choices".</param>
/// <param name="Input">The input sent (input steps), the encounter command, or null.</param>
/// <param name="Outcome">Null when the step failed (<paramref name="Error"/>).</param>
public sealed record AutoPlayStep(string Kind, AutoPlayerInput? Input, TurnOutcome? Outcome, LocalizedText? Error);

/// <summary>
/// Plays a game without a human, through <see cref="GameEngine"/> like a player would: confirms pending rolls, plays encounters
/// with their automatic turn (<see cref="Rules.IEncounter.AutoCommand"/>), answers the character's pending choices and otherwise
/// sends the input chosen by its <see cref="IAutoPlayerPolicy"/>. The game is saved after every step; a failed model call
/// replays the turn from the save. Stops when the adventure (or campaign) is completed, the character dies, the input budget is
/// spent, the model keeps failing, or nothing moves. Everything is recorded in the <see cref="AutoPlayRecorder"/>'s report.
/// </summary>
/// <param name="load">The game from its last save, with an engine whose models are wrapped by the recorder.</param>
/// <param name="save">Saves the game (after each successful step).</param>
public sealed class AutoPlayer(Func<GameEngine> load, Action<GameSession> save, IAutoPlayerPolicy policy, AutoPlayRecorder recorder, AutoPlayerOptions? options = null)
{
    private readonly AutoPlayerOptions _options = options ?? new AutoPlayerOptions();
    private int _failures;

    /// <summary>The engine playing (replaced by a fresh one from the save after a failed turn).</summary>
    public GameEngine? Engine { get; private set; }

    /// <summary>Called after each step (to show the game as it goes).</summary>
    public Action<AutoPlayStep>? StepPlayed { get; set; }

    /// <summary>Called whenever the report changed (to write it as the game goes, so a crash still leaves one).</summary>
    public Action? ReportChanged { get; set; }

    public AutoPlayReport Report => recorder.Report;

    public async Task<AutoPlayStop> RunAsync(CancellationToken cancellationToken = default)
    {
        Report.Runs++;
        Report.Stop = null;
        int inputs = 0, encounterCommands = 0, unchanged = 0, choicesInARow = 0;
        string? refusedChoices = null;
        try
        {
            Engine = load();
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_failures >= _options.MaxConsecutiveFailures)
                    return Stop(AutoPlayStopReason.ModelFailures, Report.Events.LastOrDefault(e => e.Kind == AutoPlayEventKind.ModelFailure)?.Text ?? "");
                var engine = Engine;
                var session = engine.Session;
                var l = session.Language;

                if (!session.IsStarted)
                {
                    await StepAsync("start", null, () => engine.StartAsync(cancellationToken));
                    continue;
                }
                if (engine.IsOver)
                    return Stop(AutoPlayStopReason.Died, engine.Character.Name);
                if (session.PendingRolls.Count > 0)
                {
                    if (await StepAsync("roll", null, () => engine.RollAsync(cancellationToken)))
                        Report.Rolls++;
                    continue;
                }
                if (engine.Encounter is { } encounter)
                {
                    if (encounter.AutoCommand is not { } command)
                        return Stop(AutoPlayStopReason.Stuck, l.Pick("La rencontre ne sait pas jouer un tour automatique.", "The encounter cannot play an automatic turn."));
                    if (++encounterCommands > _options.MaxEncounterCommands)
                        return Stop(AutoPlayStopReason.Stuck, l.Pick($"Combat interminable ({_options.MaxEncounterCommands} tours automatiques).",
                            $"Endless fight ({_options.MaxEncounterCommands} automatic turns)."));
                    int before = session.Log.Count;
                    if (await StepAsync("encounter", new AutoPlayerInput(command, "encounter"), () => engine.ActAsync(command, cancellationToken)))
                    {
                        Report.EncounterCommands++;
                        // An automatic turn the encounter refuses changes nothing: give up after a few.
                        unchanged = Engine.Session.Log.Count == before ? unchanged + 1 : 0;
                        if (unchanged >= 3)
                            return Stop(AutoPlayStopReason.Stuck, l.Pick("Le tour automatique ne change rien à la rencontre.", "The automatic turn changes nothing in the encounter."));
                    }
                    continue;
                }
                encounterCommands = 0;
                unchanged = 0;

                if (engine.Character.PendingChoices is { Optional: false } choices && choices.Title[l] != refusedChoices)
                {
                    if (++choicesInARow > 10 || policy.AnswerChoices(engine, choices) is not { } answers)
                    {
                        refusedChoices = choices.Title[l];
                        recorder.Event(AutoPlayEventKind.ChoicesFailed, choices.Title[l]);
                        ReportChanged?.Invoke();
                        continue;
                    }
                    int logFrom = session.Log.Count;
                    int? levelBefore = engine.Character.Level;
                    try
                    {
                        var outcome = engine.Choose(answers);
                        Report.ChoicesMade++;
                        recorder.EndStep(engine, Report.Calls.Count, logFrom, levelBefore, succeeded: true);
                        save(session);
                        StepPlayed?.Invoke(new AutoPlayStep("choices", null, outcome, null));
                    }
                    catch (LocalizedException ex)
                    {
                        refusedChoices = choices.Title[l];
                        recorder.Event(AutoPlayEventKind.ChoicesFailed, choices.Title[l] + l.Pick(" : ", ": ") + ex.Text[l]);
                    }
                    ReportChanged?.Invoke();
                    continue;
                }
                choicesInARow = 0;

                if (Completed(session))
                    return Stop(AutoPlayStopReason.Completed, engine.Adventure?.Title[l] ?? "");
                if (inputs >= _options.MaxInputs)
                    return Stop(AutoPlayStopReason.MaxInputs, inputs.ToString(System.Globalization.CultureInfo.InvariantCulture));

                // A scene that never ends: the engine moves the story on, as the play page offers it to a player; in town, after a
                // little slice of life, the player sets off.
                if ((engine.QuestOffers.Count > 0 || engine.PersonalGoal is not null ? session.Log.SinceAdventureEnd().Count(e => e is PlayerActed) >= _options.TownInputs + 1 : engine.InTown ? engine.TownInputs >= _options.TownInputs
                        : _options.ForceProgressAfter > 0 && engine.SceneInputs >= _options.ForceProgressAfter)
                    && engine.ProgressOptions.FirstOrDefault(o => !o.GivesUp) is { } option)
                {
                    inputs++;
                    Report.Inputs.Add(new AutoPlayInputRecord(Report.Inputs.Count + 1, option.Label[l], AutoPlayInputSource.Progress, DateTimeOffset.Now));
                    recorder.Input = Report.Inputs.Count;
                    await StepAsync("progress", new AutoPlayerInput(option.Label[l], AutoPlayInputSource.Progress), () => engine.ForceProgressAsync(option.Id, cancellationToken));
                    continue;
                }

                var input = await policy.ChooseInputAsync(engine, cancellationToken);
                if (input is null)
                    return Stop(AutoPlayStopReason.NothingToSay, "");
                inputs++;
                Report.Inputs.Add(new AutoPlayInputRecord(Report.Inputs.Count + 1, input.Text, input.Source, DateTimeOffset.Now));
                recorder.Input = Report.Inputs.Count;
                await StepAsync("input", input, () => engine.PlayAsync(input.Text, cancellationToken));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Stop(AutoPlayStopReason.Cancelled, "");
        }
        catch (Exception ex)
        {
            return Stop(AutoPlayStopReason.Error, $"{ex.GetType().Name}: {(ex is LocalizedException localized ? localized.Text[Report.Language] : ex.Message)}");
        }
    }

    /// <summary>
    /// The adventure is completed and the campaign has no other adventure to play; in an open world, the character is back in town
    /// with the last floor of the dungeon delved (or nothing left to take). The written adventure a game began with is what it was
    /// played for: the player stops there, though quests are offered from then on.
    /// </summary>
    private bool Completed(GameSession session) =>
        Engine!.OpenWorldDone && Engine.AwaitsPlayer
        || session.Setting?.Campaign?.OpenWorld is null && session.Adventure is null && Engine.AwaitsPlayer
        && (Engine.QuestsCompleted >= _options.Quests || session.Quests.Taken.Count == 0 && session.CompletedAdventures.Count + session.FailedAdventures.Count > 0)
        || session.Setting?.Campaign?.OpenWorld is null && session.Adventure is { Completed: true } progress && Engine!.AwaitsPlayer
        && session.Setting?.NextAdventure(progress.AdventureId, session.CompletedAdventures) is null;

    /// <summary>Runs an engine call, records it and saves the game; after a model failure, the game is reloaded from its save.</summary>
    private async Task<bool> StepAsync(string kind, AutoPlayerInput? input, Func<Task<TurnOutcome>> step)
    {
        var engine = Engine!;
        int callFrom = Report.Calls.Count, logFrom = engine.Session.Log.Count;
        int? level = engine.Character.Level;
        TurnOutcome outcome;
        try
        {
            outcome = await step();
        }
        catch (LlmException ex)
        {
            recorder.EndStep(engine, callFrom, logFrom, level, succeeded: false);
            // An input the model declined is remembered instead of replayed: the same text is declined again. Only then is the
            // next turn sure to differ, so only then does the failure not count — a refusal on a call carrying no input of the
            // player's (the opening, a roll, forced progress) is a failure like any other, or the game would retry it forever.
            bool declined = ex.Failure == LlmFailure.Refused && input is not null;
            recorder.Event(declined ? AutoPlayEventKind.Refusal : AutoPlayEventKind.ModelFailure, ex.Text[engine.Session.Language]);
            // A usage limit reached does not lift by replaying the turn: stop at once.
            _failures = ex.Failure == LlmFailure.RateLimited ? _options.MaxConsecutiveFailures : declined ? _failures : _failures + 1;
            ReportChanged?.Invoke();
            StepPlayed?.Invoke(new AutoPlayStep(kind, input, null, ex.Text));
            // Reloaded from the save, the failed turn having changed nothing.
            Engine = load();
            if (declined)
            {
                Engine.RecordRefusedInput(input!.Text);
                save(Engine.Session);
            }
            return false;
        }
        catch
        {
            recorder.EndStep(engine, callFrom, logFrom, level, succeeded: false);
            throw;
        }
        _failures = 0;
        // The adventure the game starts with (the next ones of a campaign are logged by the engine).
        if (kind == "start" && engine.Adventure is { } adventure)
            recorder.Event(AutoPlayEventKind.Adventure, adventure.Title[engine.Session.Language]);
        recorder.EndStep(engine, callFrom, logFrom, level, succeeded: true);
        save(engine.Session);
        ReportChanged?.Invoke();
        StepPlayed?.Invoke(new AutoPlayStep(kind, input, outcome, null));
        return true;
    }

    private AutoPlayStop Stop(string reason, string detail)
    {
        var session = Engine?.Session;
        var l = Report.Language;
        string? scene = null;
        if (Engine?.Adventure is { } adventure && session?.Adventure is { } progress)
            scene = adventure.FindScene(progress.SceneId)?.Title[l];
        Report.Stop = new AutoPlayStop(reason, detail, Report.Inputs.Count, Engine?.Adventure?.Title[l], scene,
            session?.World.CurrentLocation?.Name, DateTimeOffset.Now);
        Report.Updated = DateTimeOffset.Now;
        ReportChanged?.Invoke();
        return Report.Stop;
    }
}
