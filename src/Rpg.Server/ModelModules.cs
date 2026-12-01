using Microsoft.AspNetCore.SignalR;
using Rpg.AI;
using Rpg.Contracts;

namespace Rpg.Server;

/// <summary>The models offered to an account and the machine running them.</summary>
public sealed record ModuleHost(string MachineName, IReadOnlyList<BridgeModuleDto> Modules);

/// <summary>
/// Where the models of an account come from: its ORACLE bridge on the public server (<see cref="BridgeModules"/>), the server's
/// own machine in local mode (<see cref="LocalModules"/>).
/// </summary>
public interface IModelModules
{
    /// <summary>The models run on the server's own machine (local mode): no bridge, no Server Test Model.</summary>
    bool Local { get; }

    /// <summary>The account's models, or null when none can be reached (no bridge connected).</summary>
    ModuleHost? Find(int accountId);

    /// <summary>The provider calling one module of the account.</summary>
    ILlmProvider Provider(int accountId, string module);

    /// <summary>The models of an account changed (argument: the account).</summary>
    event Action<int>? Changed;
}

/// <summary>The models of the account's connected ORACLE bridge.</summary>
public sealed class BridgeModules(BridgeRegistry bridges, IHubContext<BridgeHub> hub, IConfiguration configuration) : IModelModules
{
    public bool Local => false;

    /// <summary>Configuration "Bridge:CallTimeout" (default 10 minutes): longest wait for one answer of a bridge.</summary>
    private TimeSpan Timeout => configuration.GetValue("Bridge:CallTimeout", TimeSpan.FromMinutes(10));

    public ModuleHost? Find(int accountId) => bridges.Find(accountId) is { } bridge ? new(bridge.MachineName, bridge.Modules) : null;

    public ILlmProvider Provider(int accountId, string module) => new BridgeProvider(bridges, hub, accountId, module, Timeout);

    public event Action<int>? Changed
    {
        add => bridges.Changed += value;
        remove => bridges.Changed -= value;
    }
}
