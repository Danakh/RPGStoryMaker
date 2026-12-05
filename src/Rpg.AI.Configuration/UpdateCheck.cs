using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Rpg.AI.Configuration;

/// <summary>What the last look at the releases found, and whether the player wants it (file <c>update.json</c> of the application folder).</summary>
public sealed class UpdateState
{
    /// <summary>The player turned the check off.</summary>
    public bool Disabled { get; set; }
    public DateTimeOffset? LastCheck { get; set; }
    /// <summary>The latest release's version ("1.2.0") and page, as found by the last check.</summary>
    public string? Latest { get; set; }
    public string? Url { get; set; }
}

/// <summary>A newer release to download.</summary>
public sealed record AvailableUpdate(string Version, string Url);

/// <summary>
/// Compares the application's version with the latest GitHub Release of its repository (<c>api.github.com/repos/&lt;repository&gt;/releases/latest</c>,
/// no account: 60 calls per hour per address), at most once a day, the result kept in a file; the player can turn it off.
/// A development build (<c>-dev</c>) never asks. The repository is a setting of the application (bridge, local Soroto), never of a library.
/// </summary>
public sealed class UpdateCheck(JsonFile<UpdateState> file, string repository, string currentVersion, Func<HttpClient> http)
{
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    private UpdateState _state = file.Load();

    public string Repository => repository;

    public string CurrentVersion => currentVersion;

    /// <summary>The page listing the releases: where a too old application sends the player.</summary>
    public static string ReleasesUrl(string repository) => $"https://github.com/{repository}/releases/latest";

    public string Releases => ReleasesUrl(repository);

    public bool Enabled
    {
        get => !_state.Disabled;
        set
        {
            _state.Disabled = !value;
            file.Save(_state);
            Changed?.Invoke();
        }
    }

    /// <summary>The newer release the last check found (null: none, unknown, or the check is off).</summary>
    public AvailableUpdate? Available =>
        Enabled && _state.Latest is { } latest && IsNewer(latest, currentVersion) ? new AvailableUpdate(latest, _state.Url ?? Releases) : null;

    /// <summary>Raised when <see cref="Available"/> or <see cref="Enabled"/> may have changed.</summary>
    public event Action? Changed;

    /// <summary>Asks GitHub unless it was asked less than a day ago (or the check is off, or this is a development build); network errors are ignored.</summary>
    public async Task<AvailableUpdate?> CheckAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        if (!Enabled || currentVersion.EndsWith("-dev", StringComparison.Ordinal) || now - _state.LastCheck < Interval)
            return Available;
        try
        {
            using var client = http();
            client.Timeout = TimeSpan.FromSeconds(10);
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repository}/releases/latest");
            // GitHub refuses requests without a User-Agent; a generic one, nothing about the player.
            request.Headers.UserAgent.ParseAdd("Soroto-update-check");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await client.SendAsync(request, cancellationToken);
            _state.LastCheck = now;
            if (response.IsSuccessStatusCode && await response.Content.ReadFromJsonAsync<Release>(cancellationToken) is { TagName: { Length: > 0 } tag } release)
            {
                _state.Latest = tag.TrimStart('v', 'V');
                _state.Url = release.HtmlUrl;
            }
            file.Save(_state);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or IOException)
        {
            // Offline, GitHub down: tried again on the next start.
        }
        Changed?.Invoke();
        return Available;
    }

    /// <summary>Whether <paramref name="latest"/> ("1.2.0", "v1.3.0-beta") is a later version than <paramref name="current"/>; a pre-release comes before its release.</summary>
    public static bool IsNewer(string latest, string current)
    {
        static (Version Number, string Suffix)? Parse(string text)
        {
            text = text.Trim().TrimStart('v', 'V');
            var plus = text.IndexOf('+');
            if (plus >= 0)
                text = text[..plus];
            var dash = text.IndexOf('-');
            var number = dash >= 0 ? text[..dash] : text;
            var parts = number.Split('.');
            if (parts.Length is < 1 or > 4 || parts.Any(p => !int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out _)))
                return null;
            while (parts.Length < 3)
                parts = [.. parts, "0"];
            return (Version.Parse(string.Join('.', parts)), dash >= 0 ? text[(dash + 1)..] : "");
        }
        if (Parse(latest) is not { } l || Parse(current) is not { } c)
            return false;
        var order = l.Number.CompareTo(c.Number);
        if (order != 0)
            return order > 0;
        // Same number: the release ("") is newer than a pre-release ("beta"); two pre-releases compare as text.
        if (l.Suffix.Length == 0 || c.Suffix.Length == 0)
            return l.Suffix.Length == 0 && c.Suffix.Length > 0;
        return string.CompareOrdinal(l.Suffix, c.Suffix) > 0;
    }

    private sealed record Release([property: JsonPropertyName("tag_name")] string? TagName, [property: JsonPropertyName("html_url")] string? HtmlUrl);
}
