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

    // ── Worlds ────────────────────────────────────────────────────────────────

    public Task<List<WorldDto>?> GetWorldsAsync(CancellationToken ct = default) =>
        _http.GetFromJsonAsync<List<WorldDto>>("/api/worlds", ct);

    public async Task<WorldDto?> SaveWorldAsync(WorldDto world, CancellationToken ct = default)
    {
        var resp = await _http.PostAsJsonAsync("/api/worlds", world, ct);
        return await ReadJson<WorldDto>(resp, ct);
    }

    public Task DeleteWorldAsync(string id, CancellationToken ct = default) =>
        _http.DeleteAsync($"/api/worlds/{id}", ct);

    // ── Characters ────────────────────────────────────────────────────────────

    public Task<List<CharacterDto>?> GetCharactersAsync(CancellationToken ct = default) =>
        _http.GetFromJsonAsync<List<CharacterDto>>("/api/characters", ct);

    public async Task<CharacterDto?> SaveCharacterAsync(CharacterDto character, CancellationToken ct = default)
    {
        var resp = await _http.PostAsJsonAsync("/api/characters", character, ct);
        return await ReadJson<CharacterDto>(resp, ct);
    }

    public Task DeleteCharacterAsync(string id, CancellationToken ct = default) =>
        _http.DeleteAsync($"/api/characters/{id}", ct);

    // ── Stories ───────────────────────────────────────────────────────────────

    public Task<List<StorySummaryDto>?> GetStoriesAsync(CancellationToken ct = default) =>
        _http.GetFromJsonAsync<List<StorySummaryDto>>("/api/stories", ct);

    public Task<List<SceneTypeDto>?> GetDefaultSceneTypesAsync(CancellationToken ct = default) =>
        _http.GetFromJsonAsync<List<SceneTypeDto>>("/api/scene-types/defaults", ct);

    public async Task<string?> CreateStoryAsync(CreateStoryRequest req, CancellationToken ct = default)
    {
        var resp = await _http.PostAsJsonAsync("/api/stories", req, ct);
        var created = await ReadJson<CreatedStoryDto>(resp, ct);
        return created?.Id;
    }

    public Task DeleteStoryAsync(string id, CancellationToken ct = default) =>
        _http.DeleteAsync($"/api/stories/{id}", ct);

    public async Task<StoryStateResponse?> OpenStoryAsync(string id, CancellationToken ct = default)
    {
        var resp = await _http.PostAsync($"/api/stories/{id}/open", null, ct);
        return await ReadJson<StoryStateResponse>(resp, ct);
    }

    // ── Active game ───────────────────────────────────────────────────────────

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

    public async Task<StoryStateResponse?> SetControlAsync(bool controlledByHuman, CancellationToken ct = default)
    {
        var resp = await _http.PostAsJsonAsync("/api/game/control", new ControlRequest { ControlledByHuman = controlledByHuman }, ct);
        return await ReadJson<StoryStateResponse>(resp, ct);
    }

    public async Task<SkipSceneResponse?> SkipSceneAsync(CancellationToken ct = default)
    {
        var resp = await _http.PostAsync("/api/game/skip-scene", null, ct);
        return await ReadJson<SkipSceneResponse>(resp, ct);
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
        if (!resp.IsSuccessStatusCode)
        {
            string message = $"Erreur {(int)resp.StatusCode}";
            try
            {
                var body = await resp.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(body);
                if (TryProp(doc.RootElement, "error", out var err))
                    message = err.GetString() ?? message;
            }
            catch { }
            throw new HttpRequestException(message);
        }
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

    private class CreatedStoryDto { public string Id { get; set; } = ""; }
}

// ── DTOs (mirror of backend contracts) ────────────────────────────────────────

public class WorldDto
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
}

public class CharacterDto
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Occupation { get; set; } = "";
    public string Motivations { get; set; } = "";
    public string Description { get; set; } = "";
    public List<string> Traits { get; set; } = new();
}

public class SceneTypeDto
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
}

public class StorySummaryDto
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string WorldName { get; set; } = "";
    public string ProtagonistName { get; set; } = "";
    public List<string> Companions { get; set; } = new();
    public int ChapterCount { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class CreateStoryRequest
{
    public string Title { get; set; } = "";
    public string WorldId { get; set; } = "";
    public string ProtagonistId { get; set; } = "";
    public List<string> CompanionIds { get; set; } = new();
    public List<string> Traits { get; set; } = new();
    public List<SceneTypeDto> SceneTypes { get; set; } = new();
    public bool ProtagonistControlledByHuman { get; set; } = true;
}

public class TurnDto
{
    public string CharacterName { get; set; } = "";
    public string Content { get; set; } = "";
    public bool IsNarration { get; set; }
}

public class SceneStateDto
{
    public string Type { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Summary { get; set; }
    public bool IsEnded { get; set; }
}

public class ChapterStateDto
{
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string? Summary { get; set; }
    public bool IsEnded { get; set; }
    public List<SceneStateDto> Scenes { get; set; } = new();
}

public class StoryStateResponse
{
    public string StoryId { get; set; } = "";
    public string Title { get; set; } = "";
    public string ProtagonistName { get; set; } = "";
    public bool ProtagonistControlledByHuman { get; set; }
    public List<SceneTypeDto> SceneTypes { get; set; } = new();
    public List<CharacterDto> SecondaryCharacters { get; set; } = new();
    public List<ChapterStateDto> Chapters { get; set; } = new();
    public List<TurnDto> CurrentSceneTurns { get; set; } = new();
    public bool SceneEnded { get; set; }
    public bool WaitingForHuman { get; set; }
    public int ChapterNumber { get; set; }
    public string ChapterTitle { get; set; } = "";
    public string SceneType { get; set; } = "";
    public string SceneTitle { get; set; } = "";
}

public class GameTurnResponse
{
    public string? CharacterName { get; set; }
    public string? Content { get; set; }
    public bool IsNarration { get; set; }
    public bool WaitingForHuman { get; set; }
    public string? PlayerName { get; set; }
    public int ChapterNumber { get; set; }
    public string ChapterTitle { get; set; } = "";
    public string SceneType { get; set; } = "";
    public string SceneTitle { get; set; } = "";
}

public class SkipSceneResponse
{
    public string Conclusion { get; set; } = "";
    public string SceneSummary { get; set; } = "";
    public bool ChapterEnded { get; set; }
    public string? ChapterSummary { get; set; }
    public List<CharacterDto> NewCharacters { get; set; } = new();
    public string SuggestionType { get; set; } = "";
    public string SuggestionTitle { get; set; } = "";
    public string SuggestionDescription { get; set; } = "";
    public bool NewChapter { get; set; }
    public string? NextChapterTitle { get; set; }
}

public class HumanActionRequest { public string Action { get; set; } = ""; }
public class NextSceneRequest { public string SceneType { get; set; } = ""; public string SceneTitle { get; set; } = ""; }
public class ControlRequest { public bool ControlledByHuman { get; set; } = true; }
