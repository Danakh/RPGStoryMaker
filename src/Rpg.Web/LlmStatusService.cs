using System.Net.Http.Json;
using Rpg.Contracts;

namespace Rpg.Web;

/// <summary>
/// State of the model roles (<c>GET /api/llm/status</c>), shown as a banner by the layout. Checked when the app starts,
/// when the language changes, and after the LLM settings are saved. On the Tools page, the settings panels send what is
/// typed in their form (<see cref="CheckDraftAsync"/>, <c>POST /api/llm/status</c>): the banner follows the form before
/// it is saved, and its "Test connection" button runs the panels' own test (<see cref="RegisterTester"/>).
/// </summary>
public sealed class LlmStatusService(HttpClient http)
{
    private int _version;
    private readonly Dictionary<string, LlmRoleStatusDto> _drafts = [];
    private readonly Dictionary<string, int> _draftVersions = [];
    private readonly List<Func<Task>> _testers = [];
    private bool _testing;

    public IReadOnlyList<LlmRoleStatusDto> Roles { get; private set; } = [];

    /// <summary>
    /// Roles that cannot be used, or whose unsaved settings need saving; a role's form on the Tools page replaces its saved
    /// state. Roles sharing the game master's settings are left out: the GM's line covers them.
    /// </summary>
    public IEnumerable<LlmRoleStatusDto> Problems => Roles
        .Select(r => _drafts.GetValueOrDefault(r.Role) ?? r)
        .Where(r => r.Error is not null && !r.SameAsGameMaster);

    public bool Checking { get; private set; }

    /// <summary>The server itself could not be reached.</summary>
    public string? ServerError { get; private set; }

    public event Action? Changed;

    public async Task RefreshAsync()
    {
        var version = ++_version;
        Checking = true;
        Changed?.Invoke();
        IReadOnlyList<LlmRoleStatusDto> roles = [];
        string? serverError = null;
        try
        {
            roles = await http.GetFromJsonAsync<List<LlmRoleStatusDto>>("api/llm/status") ?? [];
        }
        catch (HttpRequestException ex)
        {
            serverError = ex.Message;
        }
        // A later check (settings saved meanwhile) wins.
        if (version != _version)
            return;
        (Roles, ServerError, Checking) = (roles, serverError, _testing);
        Changed?.Invoke();
    }

    /// <summary>Checks the settings typed in a role's form, not saved yet.</summary>
    public async Task CheckDraftAsync(string role, LlmSettingsUpdate update)
    {
        var version = _draftVersions[role] = _draftVersions.GetValueOrDefault(role) + 1;
        try
        {
            var response = await http.PostAsJsonAsync($"api/llm/status?role={role}", update);
            if (!response.IsSuccessStatusCode || await response.Content.ReadFromJsonAsync<LlmRoleStatusDto>() is not { } status)
                return;
            if (_draftVersions[role] != version)
                return;
            _drafts[role] = status;
            Changed?.Invoke();
        }
        catch (HttpRequestException)
        {
            // The full check reports an unreachable server.
        }
    }

    /// <summary>The role's form was saved or left: the banner shows its saved state again.</summary>
    public void ClearDraft(string role)
    {
        _draftVersions[role] = _draftVersions.GetValueOrDefault(role) + 1;
        if (_drafts.Remove(role))
            Changed?.Invoke();
    }

    /// <summary>A settings panel's test (save, then test the connection), run by the banner's button while the panel is shown.</summary>
    public IDisposable RegisterTester(Func<Task> test)
    {
        _testers.Add(test);
        return new Registration(() => _testers.Remove(test));
    }

    /// <summary>The banner's "Test connection" button: the panels' own test on the Tools page, else a new check.</summary>
    public async Task TestAsync()
    {
        if (_testers.Count == 0)
        {
            await RefreshAsync();
            return;
        }
        _testing = Checking = true;
        Changed?.Invoke();
        try
        {
            await Task.WhenAll(_testers.ToList().Select(test => test()));
        }
        finally
        {
            _testing = false;
        }
        await RefreshAsync();
    }

    private sealed class Registration(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
}
