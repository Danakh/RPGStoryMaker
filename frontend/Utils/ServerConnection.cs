using System.Net.Http.Json;
using System.Text.Json;

namespace Frontend.Utils;

public class ServerConnection
{
    private readonly HttpClient _http;

    public ServerConnection(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    public async Task<string> GetInitialStatusAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var resp = await _http.GetAsync("/api/llm/diagnostics", cancellationToken);
            var body = await TryReadBody(resp, cancellationToken);
            if (resp.Content.Headers.ContentType?.MediaType?.Contains("application/json") == true)
            {
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                if (TryProp(root, "available", out var avail) && avail.ValueKind == JsonValueKind.True)
                    return "OK — Backend disponible, LLM initialisé.";
                if (TryProp(root, "error", out var err))
                    return $"Backend disponible, LLM non prêt : {err.GetString()}";
            }
            return resp.IsSuccessStatusCode
                ? "Backend joignable."
                : $"Erreur {(int)resp.StatusCode}.";
        }
        catch (OperationCanceledException) { return "Vérification annulée (timeout)."; }
        catch (Exception ex) { return "Impossible de joindre le backend : " + ex.Message; }
    }

    // ── Game API ──────────────────────────────────────────────────────────────

    public async Task<GameTurnResponse?> StartGameAsync(GameStartRequest req, CancellationToken ct = default)
    {
        var resp = await _http.PostAsJsonAsync("/api/game/start", req, ct);
        return await ReadJson<GameTurnResponse>(resp, ct);
    }

    public async Task<GameTurnResponse?> AdvanceTurnAsync(CancellationToken ct = default)
    {
        var resp = await _http.PostAsync("/api/game/advance", null, ct);
        return await ReadJson<GameTurnResponse>(resp, ct);
    }

    public async Task<GameTurnResponse?> SubmitActionAsync(string action, CancellationToken ct = default)
    {
        var resp = await _http.PostAsJsonAsync("/api/game/action", new HumanActionRequest { Action = action }, ct);
        return await ReadJson<GameTurnResponse>(resp, ct);
    }

    public async Task<FastEndResponse?> FastEndSceneAsync(CancellationToken ct = default)
    {
        var resp = await _http.PostAsync("/api/game/fast-end", null, ct);
        return await ReadJson<FastEndResponse>(resp, ct);
    }

    public async Task<GameTurnResponse?> StartNextSceneAsync(string sceneType, string sceneTitle, CancellationToken ct = default)
    {
        var resp = await _http.PostAsJsonAsync("/api/game/next-scene",
            new NextSceneRequest { SceneType = sceneType, SceneTitle = sceneTitle }, ct);
        return await ReadJson<GameTurnResponse>(resp, ct);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static async Task<T?> ReadJson<T>(HttpResponseMessage resp, CancellationToken ct)
    {
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<T>(cancellationToken: ct);
    }

    private static async Task<string> TryReadBody(HttpResponseMessage resp, CancellationToken ct)
    {
        try { return await resp.Content.ReadAsStringAsync(ct); } catch { return ""; }
    }

    private static bool TryProp(JsonElement el, string name, out JsonElement value)
    {
        if (el.TryGetProperty(name, out value)) return true;
        var pascal = char.ToUpperInvariant(name[0]) + name[1..];
        return el.TryGetProperty(pascal, out value);
    }
}

// ── DTOs (mirror of backend GameSession.cs) ───────────────────────────────────

public class GameStartRequest
{
    public WorldRequest World { get; set; } = new();
    public List<CharacterRequest> Characters { get; set; } = new();
    public string FirstSceneType { get; set; } = "Exploration";
    public string FirstSceneTitle { get; set; } = "Le début de l'aventure";
}

public class WorldRequest { public string Name { get; set; } = ""; public string Description { get; set; } = ""; }

public class CharacterRequest
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Class { get; set; } = "";
    public bool IsHuman { get; set; }
}

public class GameTurnResponse
{
    public string? Content { get; set; }
    public bool IsNarration { get; set; }
    public bool WaitingForHuman { get; set; }
    public string? PlayerName { get; set; }
    public string? LastNarration { get; set; }
    public string? SceneType { get; set; }
    public string? SceneTitle { get; set; }
}

public class FastEndResponse
{
    public string Conclusion { get; set; } = "";
    public string SuggestionType { get; set; } = "";
    public string SuggestionTitle { get; set; } = "";
    public string SuggestionDescription { get; set; } = "";
}

public class HumanActionRequest { public string Action { get; set; } = ""; }
public class NextSceneRequest { public string SceneType { get; set; } = ""; public string SceneTitle { get; set; } = ""; }
