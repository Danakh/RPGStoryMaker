using Microsoft.JSInterop;
using Rpg.Contracts;

namespace Rpg.Web;

/// <summary>
/// The rule system the whole interface works with, chosen in the header and kept in the browser. An address that names a system
/// (a game, a page of the library, a glossary link) makes it the active one.
/// </summary>
public sealed class ActiveSystem(ApiClient api, IJSRuntime js)
{
    /// <summary>Where the browser keeps the choice.</summary>
    public const string StorageKey = "soroto-system";

    private Task? _loading;
    /// <summary>The player chose the system (now or on an earlier visit); false: it is only the default one.</summary>
    private bool _chosen;

    /// <summary>The systems offered, texts in the interface's language; empty until loaded.</summary>
    public IReadOnlyList<RuleSystemDto> All { get; private set; } = [];

    /// <summary>Id of the active system; empty until loaded.</summary>
    public string Id { get; private set; } = "";

    public RuleSystemDto? Current => All.FirstOrDefault(s => s.Id == Id);

    /// <summary>Another system is active.</summary>
    public event Action? Changed;

    /// <summary>Loads the systems and the choice kept, once; tried again after a failure (<see cref="ApiException"/>).</summary>
    public Task EnsureLoadedAsync()
    {
        if (_loading is null or { IsFaulted: true })
            _loading = LoadAsync();
        return _loading;
    }

    private async Task LoadAsync()
    {
        var systems = await api.GetAsync<List<RuleSystemDto>>("api/systems");
        var kept = await ReadAsync();
        _chosen = systems.Any(s => s.Id == kept);
        All = systems;
        Id = (_chosen ? kept : (systems.FirstOrDefault(s => s.IsDefault) ?? systems.FirstOrDefault())?.Id) ?? "";
    }

    /// <summary>The systems' texts in the interface's new language.</summary>
    public async Task ReloadAsync()
    {
        await EnsureLoadedAsync();
        All = await api.GetAsync<List<RuleSystemDto>>("api/systems");
    }

    /// <summary>Makes this system the active one and keeps the choice; null or unknown: nothing changes. Returns the active system's id.</summary>
    public async Task<string> UseAsync(string? id)
    {
        await EnsureLoadedAsync();
        if (All.All(s => s.Id != id) || (_chosen && id == Id))
            return Id;
        var changed = id != Id;
        (Id, _chosen) = (id!, true);
        await KeepAsync();
        if (changed)
            Changed?.Invoke();
        return Id;
    }

    /// <summary>
    /// The page Soroto opens on: the game last played with the active system (with any, when none was ever chosen), else the list
    /// when the games are of another system, else the introduction.
    /// </summary>
    public async Task<string> StartPageAsync()
    {
        try
        {
            await EnsureLoadedAsync();
            var games = new List<(string System, GameSummaryDto Game)>();
            foreach (var system in All)
                games.AddRange((await api.GetAsync<List<GameSummaryDto>>($"api/systems/{system.Id}/games")).Select(g => (system.Id, g)));
            if (games.Count == 0)
                return "about";
            var last = games.Where(g => !_chosen || g.System == Id).OrderByDescending(g => g.Game.LastPlayed).FirstOrDefault();
            return last.Game is null ? "games" : $"play/{last.System}/{Uri.EscapeDataString(last.Game.Id)}";
        }
        catch (ApiException)
        {
            // The games page shows the error.
            return "games";
        }
    }

    /// <summary>What an address of the interface (relative to its base) names as its system; null: none. It may not be a system's id.</summary>
    public static string? InAddress(string address)
    {
        var parts = address.Split('#')[0].Split('?', 2);
        if (parts.Length == 2 && System.Web.HttpUtility.ParseQueryString(parts[1])["system"] is { Length: > 0 } query)
            return query;
        return parts[0].Split('/') switch
        {
            ["play", var system, _, ..] => Uri.UnescapeDataString(system),
            ["library", var system, _, _, ..] => Uri.UnescapeDataString(system),
            ["characters", _, var system, ..] => Uri.UnescapeDataString(system),
            _ => null,
        };
    }

    /// <summary>Where to go when the player changes the system on this page: what it shows belongs to the previous one. Null: the page stays.</summary>
    public static string? PageAfterChange(string address) => address.Split('?', '#')[0].Split('/')[0] switch
    {
        "play" or "games" => "games",
        "library" or "content" or "characters" => "library",
        "glossary" => "glossary",
        _ => null,
    };

    private async Task<string?> ReadAsync()
    {
        try
        {
            return await js.InvokeAsync<string?>("localStorage.getItem", StorageKey);
        }
        catch (JSException)
        {
            return null;
        }
    }

    private async Task KeepAsync()
    {
        try
        {
            await js.InvokeVoidAsync("localStorage.setItem", StorageKey, Id);
        }
        catch (JSException)
        {
            // Storage refused: the choice holds for this visit only.
        }
    }
}
