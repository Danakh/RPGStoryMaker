using Rpg.Hosting;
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

/// <summary>Open play pages (connections to the game hub), counted for Soroto Server.</summary>
public sealed class PlayerConnections
{
    private int _count;

    public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;

    public int Count => Volatile.Read(ref _count);

    public void Opened() => Interlocked.Increment(ref _count);

    public void Closed() => Interlocked.Decrement(ref _count);
}

/// <summary>
/// Routes for Soroto Server, on the server's machine only and with the management key of the database
/// (header <see cref="Header"/>, <see cref="Rpg.Server.Data.ServerSettingsService.ManagementKey"/>); elsewhere 404 like an unknown route.
/// </summary>
public static class ManagerAccess
{
    public const string Header = "X-Soroto-Manager";

    public static bool IsManager(HttpContext context)
    {
        if (!AdminAccess.IsLocal(context) || context.Request.Headers[Header].ToString() is not { Length: > 0 } sent)
            return false;
        var expected = context.RequestServices.GetRequiredService<Rpg.Server.Data.ServerSettingsService>().ManagementKey();
        return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(sent), System.Text.Encoding.UTF8.GetBytes(expected));
    }
}

/// <summary>The last errors of the server (model failures, unexpected errors), for Soroto Server; in memory only.</summary>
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
