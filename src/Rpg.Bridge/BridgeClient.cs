using Rpg.AI.Configuration;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Desktop;
using Rpg.Localization;

namespace Rpg.Bridge;

public enum BridgeState
{
    /// <summary>No token: the player has to sign in.</summary>
    SignedOut,
    Connecting,
    Connected,
    /// <summary>Connected and answering at least one model call.</summary>
    Calling,
    /// <summary>Signed in but the connection is lost (reconnecting on its own).</summary>
    Disconnected,
}

/// <summary>
/// The bridge's connection to an Soroto server: exchanges the e-mail and password for a bridge token, connects to the bridge
/// hub (outgoing connection, reconnected on its own), announces the modules and answers the server's model calls with the
/// providers of <see cref="Rpg.AI"/>. Prompts are never shown nor kept.
/// </summary>
public sealed class BridgeClient : IAsyncDisposable
{
    public static string ApplicationVersion => SorotoVersion.Current;

    private readonly JsonFile<BridgeSettings> _file;
    private readonly SecretProtector _secrets;
    private readonly Func<HttpMessageHandler>? _handler;
    private readonly HttpTransportType _transports;
    private readonly Func<LlmProviderOptions, HttpClient, ILlmProvider> _providers;
    private readonly Dictionary<string, (bool Ready, string? Problem)> _readiness = [];
    /// <summary>The context each module's model is loaded with, found by the last test (null: unknown).</summary>
    private readonly Dictionary<string, int?> _contexts = [];
    private HubConnection? _connection;
    private bool _stopping;
    private int _calls;

    public BridgeClient(JsonFile<BridgeSettings> file, SecretProtector secrets, Func<HttpMessageHandler>? handler = null,
        HttpTransportType transports = HttpTransportType.WebSockets | HttpTransportType.LongPolling,
        Func<LlmProviderOptions, HttpClient, ILlmProvider>? providers = null)
    {
        (_file, _secrets, _handler, _transports) = (file, secrets, handler, transports);
        _providers = providers ?? LlmProviderFactory.Create;
        Settings = file.Load();
        if (Languages.TryParse(Settings.Language, out var language))
            Language = language;
    }

    public BridgeSettings Settings { get; }

    public Language Language { get; set; } = Languages.Default;

    public BridgeState State { get; private set; } = BridgeState.SignedOut;

    /// <summary>The last problem (sign-in refused, server unreachable, bridge replaced…), null when all is well.</summary>
    public LocalizedText? Error { get; private set; }

    public TimeSpan? LastCallDuration { get; private set; }

    public bool HasToken => _secrets.Unprotect(Settings.ProtectedToken) is not null;

    /// <summary>The key of Soroto in the browser (<see cref="PageServer"/>), made on first use or when <paramref name="renew"/>.</summary>
    public string PageKey(bool renew = false)
    {
        var key = renew ? null : _secrets.Unprotect(Settings.ProtectedPageKey);
        if (key is null)
        {
            key = PageServer.NewKey();
            Settings.ProtectedPageKey = _secrets.Protect(key);
            Save();
        }
        return key;
    }

    public event Action? Changed;

    private void Set(BridgeState state, LocalizedText? error = null)
    {
        (State, Error) = (state, error);
        Changed?.Invoke();
    }

    public void Save() => _file.Save(Settings);

    private static string Normalize(string url)
    {
        url = url.Trim().TrimEnd('/');
        return url.Length > 0 && !url.Contains("://", StringComparison.Ordinal) ? "http://" + url : url;
    }

    private HttpClient Http()
    {
        var http = _handler is null ? new HttpClient() : new HttpClient(_handler(), disposeHandler: true);
        http.BaseAddress = new Uri(Normalize(Settings.ServerUrl) + "/");
        http.Timeout = TimeSpan.FromSeconds(30);
        http.DefaultRequestHeaders.AcceptLanguage.Add(new StringWithQualityHeaderValue(Language.Code()));
        return http;
    }

    /// <summary>Signs in with the e-mail and password (exchanged for a bridge token), then connects. Returns the error, or null.</summary>
    public async Task<LocalizedText?> SignInAsync(string serverUrl, string email, string password, bool remember)
    {
        Settings.ServerUrl = Normalize(serverUrl);
        Settings.Email = email.Trim();
        Settings.Remember = remember;
        Settings.ProtectedPassword = "";
        Settings.ProtectedToken = "";
        Save();
        var error = await ExchangeAsync(password);
        if (error is not null)
        {
            Set(BridgeState.SignedOut, error);
            return error;
        }
        // Remembered only once the server accepted it.
        if (remember)
        {
            Settings.ProtectedPassword = _secrets.Protect(password);
            Save();
        }
        return await ConnectAsync();
    }

    /// <summary>E-mail + password → a token kept encrypted. Null when it worked.</summary>
    private async Task<LocalizedText?> ExchangeAsync(string password)
    {
        try
        {
            using var http = Http();
            var info = await http.GetFromJsonAsync<BridgeServerInfoDto>("api/bridge/version");
            if (info is null || BridgeProtocol.Version < info.MinimumProtocolVersion)
                return new LocalizedText(
                    $"Ce pont est trop ancien pour ce serveur : téléchargez la nouvelle version depuis la page web du serveur (page LLM) ou sur {UpdateCheck.ReleasesUrl(Program.Repository)}",
                    $"This bridge is too old for this server: download the new version from the server's web page (LLM page) or at {UpdateCheck.ReleasesUrl(Program.Repository)}");
            using var response = await http.PostAsJsonAsync("api/auth/bridge-token", new BridgeTokenRequest(Settings.Email, password, Environment.MachineName));
            if (!response.IsSuccessStatusCode)
            {
                var message = (await ReadErrorAsync(response)) ?? $"HTTP {(int)response.StatusCode}";
                return LocalizedText.Invariant(message);
            }
            var token = (await response.Content.ReadFromJsonAsync<BridgeTokenDto>())!;
            Settings.ProtectedToken = _secrets.Protect(token.Token);
            Save();
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or UriFormatException or InvalidOperationException
            or System.Text.Json.JsonException or NotSupportedException)
        {
            return Unreachable(ex);
        }
    }

    private LocalizedText Unreachable(Exception ex) => LocalizedText.Create(l => l.Pick(
        $"Serveur injoignable ({Settings.ServerUrl}) : vérifiez l’adresse et le port. ({ex.Message})",
        $"Server unreachable ({Settings.ServerUrl}): check the address and the port. ({ex.Message})"));

    private static async Task<string?> ReadErrorAsync(HttpResponseMessage response)
    {
        try
        {
            return (await response.Content.ReadFromJsonAsync<ErrorResponse>())?.Error;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Connects with the saved token; a token refused (revoked, expired) is replaced with the remembered e-mail and password
    /// when there are some, else the player is asked to sign in again. Returns the error, or null.
    /// </summary>
    public async Task<LocalizedText?> ConnectAsync()
    {
        if (_secrets.Unprotect(Settings.ProtectedToken) is null)
        {
            var remembered = _secrets.Unprotect(Settings.ProtectedPassword);
            if (remembered is null)
            {
                Set(BridgeState.SignedOut);
                return null;
            }
            if (await ExchangeAsync(remembered) is { } exchange)
                return Refused(exchange);
        }
        await StopConnectionAsync();
        Set(BridgeState.Connecting);
        for (int attempt = 0; ; attempt++)
        {
            var connection = Build();
            try
            {
                await connection.StartAsync();
                _connection = connection;
                await HelloAsync(connection);
                return null;
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
            {
                await connection.DisposeAsync();
                Settings.ProtectedToken = "";
                Save();
                var remembered = _secrets.Unprotect(Settings.ProtectedPassword);
                if (remembered is null)
                    return Refused(new LocalizedText("Le jeton du pont a expiré ou a été révoqué : reconnectez-vous.",
                        "The bridge token has expired or was revoked: sign in again."));
                if (await ExchangeAsync(remembered) is { } exchange)
                    return Refused(exchange);
            }
            catch (Microsoft.AspNetCore.SignalR.HubException ex)
            {
                await connection.DisposeAsync();
                _connection = null;
                var error = LocalizedText.Invariant(HubMessage(ex));
                Set(BridgeState.Disconnected, error);
                return error;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or IOException)
            {
                await connection.DisposeAsync();
                var error = Unreachable(ex);
                Set(BridgeState.Disconnected, error);
                return error;
            }
        }
    }

    /// <summary>The server's message in a hub error ("An unexpected error occurred invoking 'Hello' on the server. HubException: …").</summary>
    private static string HubMessage(Exception ex)
    {
        const string marker = "HubException: ";
        int index = ex.Message.IndexOf(marker, StringComparison.Ordinal);
        return index >= 0 ? ex.Message[(index + marker.Length)..] : ex.Message;
    }

    /// <summary>The server refused the credentials: the remembered password is forgotten and the player signs in again.</summary>
    private LocalizedText Refused(LocalizedText error)
    {
        Settings.ProtectedPassword = "";
        Settings.ProtectedToken = "";
        Save();
        Set(BridgeState.SignedOut, error);
        return error;
    }

    private HubConnection Build()
    {
        var connection = new HubConnectionBuilder()
            .WithUrl(Normalize(Settings.ServerUrl) + BridgeProtocol.HubPath, options =>
            {
                options.AccessTokenProvider = () => Task.FromResult(_secrets.Unprotect(Settings.ProtectedToken));
                options.Transports = _transports;
                if (_handler is not null)
                    options.HttpMessageHandlerFactory = _ => _handler();
            })
            .WithAutomaticReconnect(new ForeverRetry())
            .Build();
        connection.On<BridgeCallDto, BridgeResultDto>(BridgeProtocol.Complete, call => CompleteAsync(connection, call));
        connection.On(BridgeProtocol.Replaced, () =>
        {
            _stopping = true;
            Set(BridgeState.Disconnected, new LocalizedText(
                "Un autre pont s’est connecté avec ce compte : celui-ci est déconnecté.", "Another bridge connected with this account: this one is disconnected."));
            _ = connection.StopAsync();
        });
        connection.Reconnecting += _ =>
        {
            Set(BridgeState.Disconnected, new LocalizedText("Connexion perdue : reconnexion…", "Connection lost: reconnecting…"));
            return Task.CompletedTask;
        };
        connection.Reconnected += async _ => await HelloAsync(connection);
        connection.Closed += _ =>
        {
            if (!_stopping && ReferenceEquals(connection, _connection))
                Set(BridgeState.Disconnected, Error);
            return Task.CompletedTask;
        };
        return connection;
    }

    private async Task HelloAsync(HubConnection connection)
    {
        await connection.InvokeAsync<BridgeWelcomeDto>("Hello", new BridgeHelloDto(BridgeProtocol.Version, ApplicationVersion,
            Environment.MachineName, Modules(), Language.Code()));
        Set(_calls > 0 ? BridgeState.Calling : BridgeState.Connected);
        _ = CheckModulesAsync();
    }

    /// <summary>The modules as the server and the page see them (state found by the last test).</summary>
    public List<BridgeModuleDto> ModuleDtos() => Modules();

    private List<BridgeModuleDto> Modules() => [.. Settings.Modules.Select(m =>
    {
        var (ready, problem) = _readiness.GetValueOrDefault(m.Id, (true, null));
        return new BridgeModuleDto(m.Id, m.DisplayName, m.Preset, m.Model, Ready: ready, Problem: problem,
            ContextTokens: m.ContextTokens ?? _contexts.GetValueOrDefault(m.Id), AdultContent: m.AdultContent);
    })];

    /// <summary>Saves the modules and tells the server (no reconnection needed).</summary>
    public async Task SaveModulesAsync(IReadOnlyList<ModelSettings> modules)
    {
        Settings.Modules = [.. modules];
        Save();
        if (_connection is { State: HubConnectionState.Connected } connection)
        {
            await connection.InvokeAsync("UpdateModules", Modules());
            _ = CheckModulesAsync();
        }
    }

    /// <summary>Tests every module (detection: server running, model loaded, Claude Code logged in…) and tells the server.</summary>
    public async Task CheckModulesAsync()
    {
        var checks = Settings.Modules.Select(async m =>
        {
            var diagnosis = await LlmDiagnostics.CheckAsync(m.ToOptions(_secrets), () => _handler is null ? new HttpClient() : new HttpClient(), factory: _providers);
            int? context = null;
            if (diagnosis.Ok && m.ContextTokens is null)
            {
                // The context the model is loaded with (LM Studio says it), for the engine's prompt size budget.
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
                try
                {
                    context = await _providers(m.ToOptions(_secrets), http).ContextTokensAsync();
                }
                catch (Exception ex) when (ex is LlmException or HttpRequestException or TaskCanceledException)
                {
                }
            }
            return (m.Id, diagnosis.Ok, Problem: diagnosis.Error?[Language], Context: context);
        }).ToList();
        foreach (var (id, ok, problem, context) in await Task.WhenAll(checks))
        {
            _readiness[id] = (ok, problem);
            _contexts[id] = context;
        }
        if (_connection is { State: HubConnectionState.Connected } connection)
        {
            try
            {
                await connection.InvokeAsync("UpdateModules", Modules());
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or Microsoft.AspNetCore.SignalR.HubException)
            {
                // Disconnected meanwhile: the next Hello sends them.
            }
        }
        Changed?.Invoke();
    }

    /// <summary>The state found by the last test of a module (null: not tested yet).</summary>
    public (bool Ready, string? Problem)? Readiness(string moduleId) => _readiness.TryGetValue(moduleId, out var r) ? r : null;

    /// <summary>Runs one model call of the server with the module's provider; streamed chunks go back as they come.</summary>
    internal Task<BridgeResultDto> CompleteAsync(HubConnection connection, BridgeCallDto call) =>
        RunAsync(call, chunk => connection.SendAsync("StreamChunk", call.CallId, chunk), fromServer: true);

    /// <summary>Runs one model call of Soroto in the browser (<see cref="PageServer"/>), not streamed.</summary>
    public Task<BridgeResultDto> RunAsync(BridgeCallDto call) => RunAsync(call with { Stream = false }, null, fromServer: false);

    /// <summary>Runs one model call of Soroto in the browser, streamed: each chunk goes to <paramref name="sendChunk"/> as it comes.</summary>
    public Task<BridgeResultDto> RunStreamedAsync(BridgeCallDto call, Func<string, Task> sendChunk) =>
        RunAsync(call with { Stream = true }, sendChunk, fromServer: false);

    private async Task<BridgeResultDto> RunAsync(BridgeCallDto call, Func<string, Task>? sendChunk, bool fromServer)
    {
        var module = Settings.Modules.FirstOrDefault(m => m.Id == call.Module);
        if (module is null)
            return BridgeConversion.ToDto(new LlmException(
                $"Le pont ne connaît pas le modèle « {call.Module} ».", $"The bridge does not know the model \"{call.Module}\".", failure: LlmFailure.NotFound));
        if (fromServer)
        {
            Interlocked.Increment(ref _calls);
            Set(BridgeState.Calling);
        }
        var clock = Stopwatch.StartNew();
        try
        {
            using var http = new HttpClient();
            var provider = _providers(module.ToOptions(_secrets), http);
            var request = BridgeConversion.ToRequest(call.Request);
            if (!call.Stream || sendChunk is null)
                return BridgeConversion.ToDto(await provider.CompleteAsync(request));
            var answer = new StringBuilder();
            LlmUsage? usage = null;
            await foreach (var chunk in provider.StreamAsync(request with { OnUsage = u => usage = u }))
            {
                answer.Append(chunk);
                await sendChunk(chunk);
            }
            return new BridgeResultDto(answer.ToString(), "stop", usage?.PromptTokens, usage?.CompletionTokens);
        }
        catch (LlmException ex)
        {
            return BridgeConversion.ToDto(ex);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return BridgeConversion.ToDto(new LlmException($"Erreur du pont : {ex.Message}", $"Bridge error: {ex.Message}", ex));
        }
        finally
        {
            LastCallDuration = clock.Elapsed;
            if (fromServer)
                Set(Interlocked.Decrement(ref _calls) > 0 ? BridgeState.Calling : BridgeState.Connected);
            else
                Changed?.Invoke();
        }
    }

    /// <summary>Disconnects and forgets the token and the remembered credentials.</summary>
    public async Task SignOutAsync()
    {
        await StopConnectionAsync();
        Settings.ProtectedToken = "";
        Settings.ProtectedPassword = "";
        Settings.Remember = false;
        Save();
        Set(BridgeState.SignedOut);
    }

    private async Task StopConnectionAsync()
    {
        if (_connection is { } connection)
        {
            _stopping = true;
            _connection = null;
            await connection.DisposeAsync();
        }
        _stopping = false;
    }

    public async ValueTask DisposeAsync() => await StopConnectionAsync();

    /// <summary>Reconnects forever: after 0, 2, 5, 10 seconds, then every 30 seconds.</summary>
    private sealed class ForeverRetry : IRetryPolicy
    {
        public TimeSpan? NextRetryDelay(RetryContext context) => context.PreviousRetryCount switch
        {
            0 => TimeSpan.Zero,
            1 => TimeSpan.FromSeconds(2),
            2 => TimeSpan.FromSeconds(5),
            3 => TimeSpan.FromSeconds(10),
            _ => TimeSpan.FromSeconds(30),
        };
    }
}
