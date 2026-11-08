using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Localization;

namespace Rpg.Server;

/// <summary>
/// Administration is only for the machine running the server: a request is local when it comes from a loopback address
/// and was not forwarded by a proxy (a local reverse proxy would make every remote user look local).
/// </summary>
public static class AdminAccess
{
    public static bool IsLocal(HttpContext context) =>
        context.Connection.RemoteIpAddress is { } address
        && IPAddress.IsLoopback(address)
        && !context.Request.Headers.ContainsKey("X-Forwarded-For")
        && !context.Request.Headers.ContainsKey("Forwarded");
}

/// <summary>
/// Administration settings, persisted to data/admin-settings.json (configuration "AdminSettingsFile" overrides the path:
/// tests use it).
/// </summary>
public sealed class AdminSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _filePath;
    private readonly Lock _lock = new();
    private AdminSettingsDto _settings = new(ShowLlmTrace: false);

    public AdminSettingsStore(IConfiguration configuration, IWebHostEnvironment environment)
    {
        _filePath = configuration["AdminSettingsFile"] ?? Path.Combine(environment.ContentRootPath, "data", "admin-settings.json");
        if (File.Exists(_filePath))
            _settings = JsonSerializer.Deserialize<AdminSettingsDto>(File.ReadAllText(_filePath), JsonOptions) ?? _settings;
    }

    public AdminSettingsDto Current
    {
        get
        {
            lock (_lock)
                return _settings;
        }
    }

    public void Update(AdminSettingsDto settings)
    {
        lock (_lock)
        {
            _settings = settings;
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            File.WriteAllText(_filePath, JsonSerializer.Serialize(settings, JsonOptions));
        }
    }
}

/// <summary>The model calls of one turn of a game, recorded while <see cref="AdminSettingsDto.ShowLlmTrace"/> is on.</summary>
public sealed class LlmTraceTurn(long id, string kind, string? input)
{
    private readonly List<LlmCallRecord> _calls = [];

    public long Id { get; } = id;
    public string Kind { get; } = kind;
    public string? Input { get; } = input;
    public DateTimeOffset Time { get; } = DateTimeOffset.Now;
    public Exception? Error { get; set; }

    public IReadOnlyList<LlmCallRecord> Calls
    {
        get
        {
            lock (_calls)
                return [.. _calls];
        }
    }

    public void Add(LlmCallRecord call)
    {
        lock (_calls)
            _calls.Add(call);
    }

    /// <summary>Wraps a model so that its calls are recorded in this turn.</summary>
    public ILlmProvider Record(ILlmProvider model, string source) => new RecordingProvider(model, source, Add);

    public LlmTraceTurnDto ToDto(Language language)
    {
        var calls = Calls;
        var dtos = new List<LlmTraceCallDto>(calls.Count);
        for (int i = 0; i < calls.Count; i++)
        {
            var call = calls[i];
            var messages = call.Request.Messages;
            // A correction resends the previous call's messages, its answer, then the engine's errors.
            var previous = calls.Take(i).LastOrDefault(c => c.Source == call.Source && IsContinuation(c.Request.Messages, messages));
            bool correction = previous is not null;
            var shown = correction ? messages.Skip(previous!.Request.Messages.Count + 1) : messages;
            dtos.Add(new LlmTraceCallDto(
                call.Source,
                correction,
                call.Request.JsonSchema?.Name,
                shown.Select(m => new LlmTraceMessageDto(m.Role.ToString().ToLowerInvariant(), m.Content)).ToList(),
                call.Response,
                call.Error is null ? null : Describe(call.Error, language),
                call.Streamed,
                Math.Round(call.Duration.TotalSeconds, 1)));
        }
        return new LlmTraceTurnDto(Id, Kind, Input, Time, dtos, Error is null ? null : Describe(Error, language));
    }

    private static bool IsContinuation(IReadOnlyList<LlmMessage> previous, IReadOnlyList<LlmMessage> messages) =>
        messages.Count > previous.Count + 1
        && messages[previous.Count].Role == LlmRole.Assistant
        && previous.Select((m, i) => m == messages[i]).All(same => same);

    private static string Describe(Exception error, Language language) => error switch
    {
        LocalizedException localized => localized.Text[language],
        OperationCanceledException => language.Pick("Interrompu.", "Interrupted."),
        _ => $"{error.GetType().Name}: {error.Message}",
    };
}

/// <summary>
/// The last <see cref="MaxTurns"/> recorded turns of each game, in memory only (lost when the server stops: prompts are big
/// and may hold the whole story).
/// </summary>
public sealed class LlmTraceStore
{
    public const int MaxTurns = 100;

    private readonly ConcurrentDictionary<string, List<LlmTraceTurn>> _games = new();
    private long _nextId;

    private static string Key(string systemId, string gameId) => $"{systemId}/{gameId}";

    /// <summary>Starts recording a turn of the game.</summary>
    public LlmTraceTurn Begin(string systemId, string gameId, string kind, string? input)
    {
        var turn = new LlmTraceTurn(Interlocked.Increment(ref _nextId), kind, input);
        var turns = _games.GetOrAdd(Key(systemId, gameId), _ => []);
        lock (turns)
        {
            turns.Add(turn);
            if (turns.Count > MaxTurns)
                turns.RemoveRange(0, turns.Count - MaxTurns);
        }
        return turn;
    }

    /// <summary>Drops a turn that called no model (encounter command, character command…).</summary>
    public void DropIfEmpty(string systemId, string gameId, LlmTraceTurn turn)
    {
        if (turn.Calls.Count > 0 || turn.Error is not null || !_games.TryGetValue(Key(systemId, gameId), out var turns))
            return;
        lock (turns)
            turns.Remove(turn);
    }

    /// <summary>The game's recorded turns, oldest first.</summary>
    public IReadOnlyList<LlmTraceTurn> Turns(string systemId, string gameId)
    {
        if (!_games.TryGetValue(Key(systemId, gameId), out var turns))
            return [];
        lock (turns)
            return [.. turns];
    }

    public void Clear(string systemId, string gameId) => _games.TryRemove(Key(systemId, gameId), out _);

    /// <summary>The last recorded turns of every game, newest first, with their key ("account/system/game").</summary>
    public IReadOnlyList<(string Key, LlmTraceTurn Turn)> Recent(int count) =>
        [.. _games.SelectMany(g => { lock (g.Value) return g.Value.Select(t => (g.Key, t)).ToList(); })
            .OrderByDescending(e => e.t.Id).Take(count)];
}

/// <summary>Open play pages (connections to the game hub), counted for ORACLE Server.</summary>
public sealed class PlayerConnections
{
    private int _count;

    public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;

    public int Count => Volatile.Read(ref _count);

    public void Opened() => Interlocked.Increment(ref _count);

    public void Closed() => Interlocked.Decrement(ref _count);
}

/// <summary>
/// Routes for ORACLE Server, on the server's machine only and with the management key of the database
/// (header <see cref="Header"/>, <see cref="Rpg.Server.Data.ServerSettingsService.ManagementKey"/>); elsewhere 404 like an unknown route.
/// </summary>
public static class ManagerAccess
{
    public const string Header = "X-Oracle-Manager";

    public static bool IsManager(HttpContext context)
    {
        if (!AdminAccess.IsLocal(context) || context.Request.Headers[Header].ToString() is not { Length: > 0 } sent)
            return false;
        var expected = context.RequestServices.GetRequiredService<Rpg.Server.Data.ServerSettingsService>().ManagementKey();
        return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(sent), System.Text.Encoding.UTF8.GetBytes(expected));
    }
}

/// <summary>The last errors of the server (model failures, unexpected errors), for ORACLE Server; in memory only.</summary>
public sealed class RecentErrors
{
    public const int Kept = 50;
    private readonly LinkedList<Contracts.ManagerErrorDto> _errors = new();

    public void Add(int accountId, Exception error)
    {
        var message = error switch
        {
            LlmException model => model.Text.English,
            LocalizedException => null, // the player's own mistakes (unknown game, invalid input…)
            OperationCanceledException => null,
            _ => $"{error.GetType().Name}: {error.Message}",
        };
        if (message is null)
            return;
        lock (_errors)
        {
            _errors.AddFirst(new Contracts.ManagerErrorDto(DateTimeOffset.UtcNow, accountId, message));
            while (_errors.Count > Kept)
                _errors.RemoveLast();
        }
    }

    public IReadOnlyList<Contracts.ManagerErrorDto> All
    {
        get
        {
            lock (_errors)
                return [.. _errors];
        }
    }
}
