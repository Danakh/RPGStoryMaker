using Rpg.Contracts;

namespace Rpg.Web;

/// <summary>
/// The faces of a fight, in formation or on a map: the portrait of whoever has one (the game's people, the library's characters in a
/// practice fight), found by name, else the picture of their kind, shipped with the rule system.
/// </summary>
public sealed class FightFaces(ApiClient api)
{
    /// <summary>What an <c>img</c> shows, by name; null: no portrait, or not there yet.</summary>
    private readonly Dictionary<string, string?> _portraits = [];

    /// <summary>The address of each portrait of the game, by its owner's name.</summary>
    private Task<Dictionary<string, string>>? _owners;
    private string? _ownersOf;

    /// <summary>The face of <paramref name="name"/>; <paramref name="picture"/>: that of their kind. Null: none.</summary>
    public string? Of(string name, string? picture) => _portraits.GetValueOrDefault(name) ?? picture;

    /// <summary>Reads the portraits not read yet.</summary>
    /// <param name="gameId">The game whose people fight: their portraits are those they have in it.</param>
    /// <param name="characters">Characters of the library who may fight, by name.</param>
    public async Task LoadAsync(string systemId, string? gameId, IReadOnlyDictionary<string, string>? characters, IEnumerable<string> names)
    {
        var of = $"{systemId}/{gameId}";
        if (_owners is null || _ownersOf != of)
        {
            _portraits.Clear();
            (_ownersOf, _owners) = (of, OwnersAsync(systemId, gameId));
        }
        var unread = names.Where(name => _portraits.TryAdd(name, null)).ToList();
        if (unread.Count == 0)
            return;
        var owners = await _owners;
        foreach (var name in unread)
        {
            var url = owners.GetValueOrDefault(name)
                ?? (characters?.GetValueOrDefault(name) is { } id ? $"api/systems/{systemId}/characters/{Uri.EscapeDataString(id)}/portrait" : null);
            if (url is null)
                continue;
            try
            {
                var portrait = await api.GetAsync<PortraitDto?>(url);
                if (_ownersOf == of)
                    _portraits[name] = portrait?.Source;
            }
            catch (ApiException)
            {
                // Only a picture: their kind's, or their initial, stays.
            }
        }
    }

    private async Task<Dictionary<string, string>> OwnersAsync(string systemId, string? gameId)
    {
        if (string.IsNullOrEmpty(gameId))
            return [];
        var game = $"api/systems/{systemId}/games/{Uri.EscapeDataString(gameId)}";
        try
        {
            var portraits = await api.GetAsync<GamePortraitsDto>($"{game}/portraits");
            return portraits.Owners.GroupBy(o => o.Name).ToDictionary(g => g.Key,
                g => $"{game}/portrait" + (g.First().Npc is { } npc ? $"?npc={Uri.EscapeDataString(npc)}" : ""));
        }
        catch (ApiException)
        {
            return [];
        }
    }
}
