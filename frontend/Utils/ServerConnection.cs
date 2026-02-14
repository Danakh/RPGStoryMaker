using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Frontend.Utils;

public class ServerConnection
{
    private readonly HttpClient _http;

    public ServerConnection(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    /// <summary>
    /// Checks the backend diagnostics endpoint and returns a human-readable status message.
    /// Never throws; errors are returned as messages.
    /// </summary>
    public async Task<string> GetInitialStatusAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var resp = await _http.GetAsync("/api/llm/diagnostics", cancellationToken);
            var status = (int)resp.StatusCode;
            var contentType = resp.Content.Headers.ContentType?.MediaType ?? string.Empty;
            string body = string.Empty;
            try
            {
                body = await resp.Content.ReadAsStringAsync(cancellationToken);
            }
            catch
            {
                body = string.Empty;
            }

            // Short helper for preview
            static string Preview(string s, int max = 300) => string.IsNullOrEmpty(s) ? "(vide)" : (s.Length <= max ? s : s.Substring(0, max) + "...");

            // If JSON, try to parse and extract known fields
            if (contentType.Contains("application/json", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    var root = doc.RootElement;

                    // case-insensitive property lookup
                    static bool TryGetProp(JsonElement el, string name, out JsonElement value)
                    {
                        if (el.ValueKind != JsonValueKind.Object) { value = default; return false; }
                        if (el.TryGetProperty(name, out value)) return true;
                        var pascal = char.ToUpperInvariant(name[0]) + name.Substring(1);
                        if (el.TryGetProperty(pascal, out value)) return true;
                        if (el.TryGetProperty(name.ToUpperInvariant(), out value)) return true;
                        return false;
                    }

                    if (TryGetProp(root, "available", out var avail) && avail.ValueKind == JsonValueKind.True)
                    {
                        return $"OK ({status}) — Backend disponible, LLM initialisé.";
                    }

                    // Build informational message
                    var parts = new System.Collections.Generic.List<string>();
                    parts.Add($"HTTP {status}");
                    if (TryGetProp(root, "error", out var err) && err.ValueKind == JsonValueKind.String)
                        parts.Add("error: " + err.GetString());
                    if (TryGetProp(root, "InitError", out var initErr) && initErr.ValueKind == JsonValueKind.String)
                        parts.Add("initError: " + initErr.GetString());
                    if (TryGetProp(root, "types", out var types) && types.ValueKind != JsonValueKind.Undefined)
                        parts.Add("types: " + Preview(types.ToString(), 200));

                    if (parts.Count == 1)
                        parts.Add("Backend joignable, mais LLM non initialisé.");

                    return string.Join(" — ", parts);
                }
                catch
                {
                    return $"HTTP {status} — réponse JSON incorrecte. bodyPreview: {Preview(body)}";
                }
            }

            // Non-JSON response
            if (resp.IsSuccessStatusCode)
                return $"HTTP {status} — backend joignable (non-JSON). bodyPreview: {Preview(body)}";
            else
                return $"HTTP {status} — erreur côté serveur. bodyPreview: {Preview(body)}";
        }
        catch (OperationCanceledException)
        {
            return "Vérification du backend annulée (timeout).";
        }
        catch (Exception ex)
        {
            return "Impossible de joindre le serveur de backend (diagnostic). Détails: " + ex.Message;
        }
    }
}
