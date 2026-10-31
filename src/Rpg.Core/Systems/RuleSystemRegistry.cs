using Rpg.Localization;

namespace Rpg.Core.Systems;

/// <summary>The rule systems available to an application. Applications register each system project they reference.</summary>
public sealed class RuleSystemRegistry
{
    private readonly List<IRuleSystem> _systems = [];

    public IReadOnlyList<IRuleSystem> All => _systems;

    /// <summary>The first registered system, used when none is specified.</summary>
    public IRuleSystem Default => _systems.Count > 0
        ? _systems[0]
        : throw new InvalidOperationException("No rule system registered.");

    public RuleSystemRegistry Register(IRuleSystem system)
    {
        if (_systems.Any(s => s.Id == system.Id))
            throw new InvalidOperationException($"Rule system \"{system.Id}\" is already registered.");
        _systems.Add(system);
        return this;
    }

    public bool TryGet(string id, out IRuleSystem system)
    {
        system = _systems.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase))!;
        return system is not null;
    }

    /// <summary>The system with this id, or the default one when <paramref name="id"/> is null.</summary>
    public IRuleSystem Get(string? id)
    {
        if (id is null)
            return Default;
        return TryGet(id, out var system)
            ? system
            : throw new LocalizedException(
                $"Système de règles inconnu : « {id} ». Systèmes disponibles : {string.Join(", ", _systems.Select(s => s.Id))}.",
                $"Unknown rule system: \"{id}\". Available systems: {string.Join(", ", _systems.Select(s => s.Id))}.");
    }
}
