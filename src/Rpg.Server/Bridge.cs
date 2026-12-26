using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Localization;

namespace Rpg.Server;

/// <summary>A bridge connected for an account: its connection and the modules it announced.</summary>
public sealed record ConnectedBridge(int AccountId, string ConnectionId, string MachineName, string BridgeVersion,
    IReadOnlyList<BridgeModuleDto> Modules, DateTimeOffset ConnectedAt);

/// <summary>
/// The Soroto bridges connected to the server, one per account (the last one connected replaces the other), and the calls
/// waiting for their answer. In memory only.
/// </summary>
public sealed class BridgeRegistry
{
    private readonly ConcurrentDictionary<int, ConnectedBridge> _bridges = new();
    private readonly ConcurrentDictionary<string, PendingCall> _calls = new();

    /// <summary>Model calls sent to bridges and not answered yet.</summary>
    public int PendingCalls => _calls.Count;

    /// <summary>A bridge connected, disconnected or changed its modules (argument: the account).</summary>
    public event Action<int>? Changed;

    public ConnectedBridge? Find(int accountId) => _bridges.GetValueOrDefault(accountId);

    public IReadOnlyCollection<ConnectedBridge> All => [.. _bridges.Values];

    /// <summary>Registers the account's bridge; returns the one it replaces, if any.</summary>
    public ConnectedBridge? Register(ConnectedBridge bridge)
    {
        ConnectedBridge? previous = null;
        _bridges.AddOrUpdate(bridge.AccountId, bridge, (_, old) =>
        {
            previous = old.ConnectionId == bridge.ConnectionId ? null : old;
            return bridge;
        });
        Changed?.Invoke(bridge.AccountId);
        return previous;
    }

    public void UpdateModules(int accountId, string connectionId, IReadOnlyList<BridgeModuleDto> modules)
    {
        if (_bridges.TryGetValue(accountId, out var bridge) && bridge.ConnectionId == connectionId
            && _bridges.TryUpdate(accountId, bridge with { Modules = modules }, bridge))
            Changed?.Invoke(accountId);
    }

    /// <summary>Forgets the connection (if it is still the account's bridge) and fails its pending calls.</summary>
    public void Disconnected(int accountId, string connectionId)
    {
        if (_bridges.TryGetValue(accountId, out var bridge) && bridge.ConnectionId == connectionId
            && _bridges.TryRemove(new KeyValuePair<int, ConnectedBridge>(accountId, bridge)))
            Changed?.Invoke(accountId);
        foreach (var call in _calls.Values.Where(c => c.ConnectionId == connectionId))
            call.Chunks.Writer.TryComplete();
    }

    internal PendingCall Begin(string connectionId)
    {
        var call = new PendingCall(Guid.NewGuid().ToString("N"), connectionId);
        _calls[call.Id] = call;
        return call;
    }

    internal void End(PendingCall call)
    {
        _calls.TryRemove(call.Id, out _);
        call.Chunks.Writer.TryComplete();
    }

    /// <summary>A chunk of a streamed answer, accepted only from the connection the call was sent to.</summary>
    public void Chunk(string connectionId, string callId, string text)
    {
        if (_calls.TryGetValue(callId, out var call) && call.ConnectionId == connectionId)
            call.Chunks.Writer.TryWrite(text);
    }

    internal sealed record PendingCall(string Id, string ConnectionId)
    {
        public Channel<string> Chunks { get; } = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
    }
}

/// <summary>
/// Hub of the Soroto bridges (<see cref="BridgeProtocol.HubPath"/>, bridge token required). The bridge calls
/// <see cref="Hello"/>, then answers the server's <see cref="BridgeProtocol.Complete"/> calls; while streaming it sends
/// <see cref="StreamChunk"/>. Its modules can change at any time (<see cref="UpdateModules"/>).
/// </summary>
public sealed class BridgeHub(BridgeRegistry registry, ILogger<BridgeHub> logger) : Hub
{
    private int AccountId => Accounts.AccountIdOf(Context.User) ?? throw new HubException("No account.");

    public async Task<BridgeWelcomeDto> Hello(BridgeHelloDto hello)
    {
        var language = Languages.TryParse(hello.Language, out var l) ? l : Languages.Default;
        if (hello.ProtocolVersion < BridgeProtocol.MinimumVersion)
            throw new HubException(language.Pick(
                $"Pont Soroto trop ancien (protocole {hello.ProtocolVersion}, minimum {BridgeProtocol.MinimumVersion}) : mettez le pont à jour.",
                $"Soroto bridge too old (protocol {hello.ProtocolVersion}, minimum {BridgeProtocol.MinimumVersion}): update the bridge."));
        if (hello.ProtocolVersion > BridgeProtocol.Version)
            throw new HubException(language.Pick(
                $"Pont Soroto plus récent que le serveur (protocole {hello.ProtocolVersion}, serveur {BridgeProtocol.Version}) : le serveur doit être mis à jour.",
                $"Soroto bridge newer than the server (protocol {hello.ProtocolVersion}, server {BridgeProtocol.Version}): the server must be updated."));
        var previous = registry.Register(new ConnectedBridge(AccountId, Context.ConnectionId, Trim(hello.MachineName), Trim(hello.BridgeVersion),
            Valid(hello.Modules), DateTimeOffset.UtcNow));
        logger.LogInformation("Bridge {Version} connected for account {Account} from {Machine} ({Modules} module(s))", hello.BridgeVersion, AccountId, hello.MachineName, hello.Modules.Count);
        if (previous is not null)
            await Clients.Client(previous.ConnectionId).SendAsync(BridgeProtocol.Replaced);
        return new BridgeWelcomeDto(Context.User?.FindFirstValue(ClaimTypes.Email) ?? "", BridgeProtocol.Version);
    }

    public void UpdateModules(IReadOnlyList<BridgeModuleDto> modules) => registry.UpdateModules(AccountId, Context.ConnectionId, Valid(modules));

    public void StreamChunk(string callId, string text) => registry.Chunk(Context.ConnectionId, callId, text);

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        if (Accounts.AccountIdOf(Context.User) is { } account)
        {
            registry.Disconnected(account, Context.ConnectionId);
            logger.LogInformation("Bridge disconnected for account {Account}", account);
        }
        return base.OnDisconnectedAsync(exception);
    }

    private static string Trim(string? text) => (text ?? "").Trim() is var t && t.Length > 100 ? t[..100] : t;

    /// <summary>At most 50 modules with distinct ids, texts trimmed.</summary>
    private static IReadOnlyList<BridgeModuleDto> Valid(IReadOnlyList<BridgeModuleDto>? modules) =>
        [.. (modules ?? []).Where(m => !string.IsNullOrWhiteSpace(m.Id)).DistinctBy(m => m.Id).Take(50)
            .Select(m => m with { Id = Trim(m.Id), Name = Trim(m.Name), Kind = Trim(m.Kind), Model = Trim(m.Model), Problem = m.Problem is null ? null : Trim(m.Problem) })];
}

/// <summary>
/// A model of the player's bridge: each call is sent to the account's connected bridge for the module, and its answer (or
/// its streamed chunks) comes back. No bridge, unknown module, disconnection or timeout → a localized <see cref="LlmException"/>.
/// </summary>
public sealed class BridgeProvider(BridgeRegistry registry, IHubContext<BridgeHub> hub, int accountId, string moduleId, TimeSpan timeout) : ILlmProvider
{
    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
    {
        var bridge = Bridge();
        var call = registry.Begin(bridge.ConnectionId);
        try
        {
            var response = BridgeConversion.ToResponse(await InvokeAsync(bridge, call, request, stream: false, cancellationToken));
            if (response.Usage is { } usage)
                request.OnUsage?.Invoke(usage);
            return response;
        }
        finally
        {
            registry.End(call);
        }
    }

    public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var bridge = Bridge();
        var call = registry.Begin(bridge.ConnectionId);
        try
        {
            var result = InvokeAsync(bridge, call, request, stream: true, cancellationToken);
            // The chunks end with the call: the result completes the channel.
            _ = result.ContinueWith(_ => call.Chunks.Writer.TryComplete(), TaskScheduler.Default);
            bool streamed = false;
            await foreach (var chunk in call.Chunks.Reader.ReadAllAsync(cancellationToken))
            {
                streamed = true;
                yield return chunk;
            }
            var response = BridgeConversion.ToResponse(await result);
            if (response.Usage is { } usage)
                request.OnUsage?.Invoke(usage);
            // A bridge whose model cannot stream sends the whole answer at the end.
            if (!streamed && response.Content.Length > 0)
                yield return response.Content;
        }
        finally
        {
            registry.End(call);
        }
    }

    public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>([Module(Bridge()).Model]);

    /// <summary>The context the bridge declared for the module (set by the player or found on its server).</summary>
    public Task<int?> ContextTokensAsync(CancellationToken cancellationToken = default) => Task.FromResult(Module(Bridge()).ContextTokens);

    private ConnectedBridge Bridge() => registry.Find(accountId) ?? throw new LlmException(
        "Le pont Soroto de votre compte n’est pas connecté : lancez-le sur votre ordinateur et connectez-le à ce serveur.",
        "Your account's Soroto bridge is not connected: start it on your computer and connect it to this server.",
        failure: LlmFailure.Unreachable);

    private BridgeModuleDto Module(ConnectedBridge bridge) => bridge.Modules.FirstOrDefault(m => m.Id == moduleId) ?? throw new LlmException(
        $"Le modèle « {moduleId} » n’est plus déclaré par votre pont Soroto : choisissez-en un autre dans la page LLM.",
        $"The model \"{moduleId}\" is no longer declared by your Soroto bridge: choose another one on the LLM page.",
        failure: LlmFailure.NotFound);

    private async Task<BridgeResultDto> InvokeAsync(ConnectedBridge bridge, BridgeRegistry.PendingCall call, LlmRequest request, bool stream,
        CancellationToken cancellationToken)
    {
        var module = Module(bridge);
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        var dto = new BridgeCallDto(call.Id, module.Id, BridgeConversion.ToDto(request), stream && module.Streaming);
        try
        {
            return await hub.Clients.Client(bridge.ConnectionId).InvokeAsync<BridgeResultDto>(BridgeProtocol.Complete, dto, timeoutSource.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new LlmException(
                $"Votre pont Soroto n’a pas répondu en {timeout.TotalMinutes:0} min.", $"Your Soroto bridge did not answer within {timeout.TotalMinutes:0} min.",
                failure: LlmFailure.Timeout);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not LlmException)
        {
            throw new LlmException(
                "Votre pont Soroto s’est déconnecté pendant l’appel au modèle : rien n’a été enregistré, réessayez une fois le pont reconnecté.",
                "Your Soroto bridge disconnected during the model call: nothing was saved, try again once the bridge is back.",
                ex, LlmFailure.Unreachable);
        }
    }
}
