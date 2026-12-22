using System.Text.Json;
using System.Text.Json.Serialization;
using Rpg.AI;
using Rpg.Game.AutoPlay;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Localization;

namespace Rpg.Game.Evaluation;

/// <summary>
/// What a bench case gave on one model: the engine's measures, the judge's grades (when a judge was asked), and what
/// labels the run — the model and the fingerprint of the GM's fixed texts (<see cref="GameEngine.PromptFingerprint"/>).
/// </summary>
public sealed record BenchResult
{
    public string Case { get; init; } = "";
    public string Title { get; init; } = "";
    public string System { get; init; } = "";
    public string Model { get; init; } = "";
    public string Fingerprint { get; init; } = "";
    public ulong Seed { get; init; }
    public DateTimeOffset Date { get; init; } = DateTimeOffset.Now;
    public BenchMetrics Metrics { get; init; } = null!;
    public string? JudgeModel { get; init; }
    public JudgeVerdict? Verdict { get; init; }
    /// <summary>Why the judge gave no grades (model failure, unreadable answers).</summary>
    public string? JudgeError { get; init; }

    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = global::System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static BenchResult FromJson(string json) =>
        JsonSerializer.Deserialize<BenchResult>(json, JsonOptions) ?? throw new InvalidDataException("Empty bench result.");
}

/// <summary>A bench case played: its result, the game (for its transcript and a later judgement) and the automatic player's report.</summary>
public sealed record BenchRun(BenchResult Result, GameSession Session, AutoPlayReport Report);

/// <summary>
/// Plays a <see cref="BenchCase"/> with the automatic player (<see cref="AutoPlayer"/> + <see cref="ReplayPolicy"/>), measures
/// it (<see cref="BenchMetrics"/>) and, given a judge model, has it graded (<see cref="GmJudge"/>). The game stays in memory:
/// nothing is written to the player's saves. No model is needed to test it (<see cref="ScriptedProvider"/>,
/// <see cref="GameMaster.WalkthroughGameMaster"/>).
/// </summary>
/// <param name="store">Where the characters and the player's content are read.</param>
public sealed class BenchRunner(IGameRules rules, IDocumentStore store)
{
    /// <summary>Called with each engine created (a game master without a model reads it).</summary>
    public Action<GameEngine>? EngineCreated { get; init; }

    /// <summary>Called after each step (to show the game as it goes).</summary>
    public Action<AutoPlayStep>? StepPlayed { get; init; }

    public GameEngineOptions EngineOptions { get; init; } = new();

    /// <param name="models">The models that play the game; the judge's (<see cref="ModelRole.Judge"/>) only when <paramref name="judge"/>.</param>
    /// <param name="modelLabel">How the result names the model ("qwen3-14b @ lmstudio").</param>
    /// <param name="judge">Has the judge model grade the game.</param>
    /// <param name="judgeLabel">How the result names the judge model.</param>
    public async Task<BenchRun> RunAsync(BenchCase bench, IModelSet models, string modelLabel, bool judge = false, string? judgeLabel = null,
        CancellationToken cancellationToken = default)
    {
        if (bench.System != rules.SystemId)
            throw new LocalizedException($"Le cas « {bench.Id} » est écrit pour le système {bench.System}, pas {rules.SystemId}.",
                $"Case \"{bench.Id}\" is written for the {bench.System} system, not {rules.SystemId}.");
        var l = bench.Language;
        var library = new SettingLibrary(rules, store);
        var (setting, adventure) = library.Setup(bench.World, bench.Campaign, bench.Adventure);
        var characters = rules.Characters(store);
        var session = GameSession.Create($"bench-{bench.Id}", bench.Title.Length > 0 ? bench.Title : bench.Id, rules, characters.Load(bench.Character), l, bench.Seed,
            bench.Premise, adventure, setting, [.. bench.Companions.Select(c => new NewCompanion(characters.Load(c)))]);

        var report = new AutoPlayReport
        {
            GameId = session.Id,
            Title = session.Title,
            SystemId = session.SystemId,
            Language = l,
            Seed = bench.Seed,
            Character = rules.LoadCharacter(session.Character).Name,
            Model = modelLabel,
            Setting = bench.Campaign ?? bench.Adventure ?? bench.World ?? "",
        };
        var options = bench.GenerateScenes ? EngineOptions with { GenerateScenes = true } : EngineOptions;
        var recorder = new AutoPlayRecorder(report, options.MaxCorrections);
        // The judge grades the game, it does not play it: what the game has judged (GameOptions.JudgeChecks) is read by its own model.
        var recorded = recorder.Record(new ModelSet(models.For(ModelRole.GameMaster), models.For(ModelRole.Summarizer), models.For(ModelRole.Author),
            keyMoments: models.For(ModelRole.KeyMoments)));
        if (bench.Setup.Count > 0)
        {
            var preparing = new GameEngine(session, rules, models, options);
            preparing.Prepare(bench.SetupActions);
        }
        // The last save, in memory: a failed turn is replayed from it.
        var save = GameRepository.Serialize(session);
        GameEngine Load()
        {
            var engine = new GameEngine(GameRepository.Deserialize(save), rules, recorded, options);
            EngineCreated?.Invoke(engine);
            return engine;
        }
        var player = new AutoPlayer(Load, s => save = GameRepository.Serialize(s),
            new ReplayPolicy(bench, new SuggestionPolicy(bench.Seed)), recorder,
            new AutoPlayerOptions { MaxInputs = bench.Inputs.Count })
        {
            StepPlayed = StepPlayed,
        };
        await player.RunAsync(cancellationToken);
        var played = GameRepository.Deserialize(save);
        var fingerprint = (player.Engine ?? Load()).PromptFingerprint;

        JudgeVerdict? verdict = null;
        string? judgeError = null;
        if (judge)
        {
            try
            {
                verdict = await GmJudge.EvaluateAsync(models.For(ModelRole.Judge), played, cancellationToken);
            }
            catch (LocalizedException ex)
            {
                judgeError = ex.Text[l];
            }
        }
        var result = new BenchResult
        {
            Case = bench.Id,
            Title = session.Title,
            System = bench.System,
            Model = modelLabel,
            Fingerprint = fingerprint,
            Seed = bench.Seed,
            Metrics = BenchMetrics.Of(report, played),
            JudgeModel = judge ? judgeLabel ?? "" : null,
            Verdict = verdict,
            JudgeError = judgeError,
        };
        return new BenchRun(result, played, report);
    }
}
