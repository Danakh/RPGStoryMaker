using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Rpg.AI;

/// <summary>
/// Uses OpenAI's Codex command line (<c>codex exec</c>) as a model, with the user's Codex login (a ChatGPT subscription
/// through <c>codex login</c>, no API key needed). Every call is a fresh, ephemeral session in an empty temporary
/// directory, read-only sandbox, without the user's config.toml (so none of their MCP servers): the whole prompt goes on
/// standard input, the JSON schema (when structured outputs accept it) in an <c>--output-schema</c> file, and the answer is
/// the last agent message of the <c>--json</c> events. Codex does not stream the message's text: <see cref="StreamAsync"/>
/// yields it whole at the end.
/// <see cref="LlmProviderOptions.BaseUrl"/> is the command (default "codex"), <see cref="LlmProviderOptions.Model"/> a model
/// id, empty for Codex's default model. Temperature and max tokens are ignored.
/// </summary>
public sealed class CodexProvider : ILlmProvider
{
    public const string DefaultCommand = "codex";

    private readonly LlmProviderOptions _options;

    public bool AllowsAdultContent => _options.AdultContent;
    private readonly IProcessRunner _runner;
    private readonly Func<string, string> _resolveExecutable;

    public CodexProvider(LlmProviderOptions options, IProcessRunner? runner = null, Func<string, string>? resolveExecutable = null)
    {
        _options = options;
        _runner = runner ?? SystemProcessRunner.Instance;
        _resolveExecutable = resolveExecutable ?? ResolveExecutable;
    }

    private string Command => string.IsNullOrWhiteSpace(_options.BaseUrl) ? DefaultCommand : _options.BaseUrl.Trim();

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
    {
        string? message = null;
        string? error = null;
        string? failure = null;
        LlmUsage? usage = null;
        await foreach (var line in RunAsync(request, cancellationToken))
        {
            if (ParseLine(line) is not { } element)
                continue;
            switch (TypeOf(element))
            {
                case "item.completed" when element.TryGetProperty("item", out var item) && TypeOf(item) == "agent_message"
                        && item.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String:
                    message = text.GetString();
                    break;
                case "turn.completed" when element.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object:
                    usage = new LlmUsage(Tokens(u, "input_tokens"), Tokens(u, "output_tokens"));
                    break;
                case "turn.failed":
                    failure = element.TryGetProperty("error", out var turnError) ? MessageOf(turnError) : "turn failed";
                    break;
                case "error":
                    error = MessageOf(element);
                    break;
            }
        }

        if (failure is not null)
            throw Failed(failure);
        if (message is null)
            throw error is null
                ? new LlmException("Codex n'a renvoyé aucune réponse.", "Codex returned no answer.")
                : Failed(error);
        return new LlmResponse(message, "stop", usage);
    }

    public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await CompleteAsync(request, cancellationToken);
        if (response.Content.Length > 0)
            yield return response.Content;
    }

    /// <summary>
    /// Checks that the command runs (<c>codex --version</c>). No model is listed: the ones a ChatGPT plan offers change
    /// over time, an empty model means Codex's default.
    /// </summary>
    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
    {
        var executable = _resolveExecutable(Command);
        var invocation = new ProcessInvocation(executable, ["--version"], Path.GetTempPath(), "");
        try
        {
            await foreach (var _ in _runner.RunAsync(invocation, cancellationToken))
            {
            }
        }
        catch (Exception ex) when (ex is ProcessFailedException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new LlmException($"Impossible de lancer Codex ({executable}) : {ex.Message}", $"Cannot run Codex ({executable}): {ex.Message}", ex, LlmFailure.CannotRun);
        }
        return [];
    }

    private async IAsyncEnumerable<string> RunAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var executable = _resolveExecutable(Command);
        // A fresh empty directory: no AGENTS.md, nothing of the caller's directory to look at.
        var directory = Path.Combine(Path.GetTempPath(), "rpg-codex", Guid.NewGuid().ToString("N"));
        var workspace = Path.Combine(directory, "workspace");
        Directory.CreateDirectory(workspace);
        try
        {
            var schema = request.JsonSchema is { } requested ? StrictSchema(requested.Schema) : null;
            string? schemaFile = null;
            if (schema is not null)
            {
                schemaFile = Path.Combine(directory, "schema.json");
                await File.WriteAllTextAsync(schemaFile, schema.ToJsonString(), new UTF8Encoding(false), cancellationToken);
            }
            var invocation = new ProcessInvocation(executable, BuildArguments(workspace, schemaFile), workspace,
                BuildPrompt(request, schemaInPrompt: request.JsonSchema is not null && schema is null));

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_options.Timeout);
            var lines = _runner.RunAsync(invocation, timeout.Token).GetAsyncEnumerator(timeout.Token);
            string? lastError = null;
            try
            {
                while (true)
                {
                    string line;
                    try
                    {
                        if (!await lines.MoveNextAsync())
                            break;
                        line = lines.Current;
                    }
                    catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
                    {
                        throw new LlmException("Codex n'a pas répondu dans le délai imparti.", "Codex did not answer in time.", ex, LlmFailure.Timeout);
                    }
                    catch (ProcessFailedException ex)
                    {
                        // Errors (not logged in, usage limit…) may only be in the events printed on standard output.
                        var details = lastError ?? (ex.StandardError.Length > 0 ? ex.StandardError : "");
                        throw new LlmException($"Codex a échoué (code {ex.ExitCode}) : {Truncate(details, 500)}",
                            $"Codex failed (code {ex.ExitCode}): {Truncate(details, 500)}", ex);
                    }
                    catch (System.ComponentModel.Win32Exception ex)
                    {
                        throw new LlmException($"Impossible de lancer Codex ({executable}) : {ex.Message}", $"Cannot run Codex ({executable}): {ex.Message}", ex, LlmFailure.CannotRun);
                    }
                    if (ParseLine(line) is { } element)
                        lastError = TypeOf(element) switch
                        {
                            "error" => MessageOf(element),
                            "turn.failed" when element.TryGetProperty("error", out var e) => MessageOf(e),
                            _ => lastError,
                        };
                    yield return line;
                }
            }
            finally
            {
                await lines.DisposeAsync();
            }
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
                // Still in use by an exiting process: left in the temporary directory.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private List<string> BuildArguments(string workspace, string? schemaFile)
    {
        List<string> arguments =
        [
            "exec",
            "--json",
            "--ephemeral",
            "--skip-git-repo-check",
            "--ignore-user-config",
            "--ignore-rules",
            "--sandbox", "read-only",
            "--cd", workspace,
        ];
        if (!string.IsNullOrWhiteSpace(_options.Model))
            arguments.AddRange(["--model", _options.Model.Trim()]);
        if (schemaFile is not null)
            arguments.AddRange(["--output-schema", schemaFile]);
        // The prompt is read from standard input.
        arguments.Add("-");
        return arguments;
    }

    /// <summary>
    /// The whole prompt for standard input: the system messages as instructions, the conversation (the single user message
    /// as is, or tagged messages), then what to answer — Codex being a coding agent, it is told not to touch anything.
    /// </summary>
    public static string BuildPrompt(LlmRequest request, bool schemaInPrompt)
    {
        var prompt = new StringBuilder();
        var system = request.Messages.Where(m => m.Role == LlmRole.System).Select(m => m.Content).ToList();
        if (system.Count > 0)
            prompt.Append("<instructions>\n").AppendJoin("\n\n", system).Append("\n</instructions>\n\n");

        var conversation = request.Messages.Where(m => m.Role != LlmRole.System).ToList();
        if (conversation is [{ Role: LlmRole.User } single])
        {
            prompt.Append(single.Content);
        }
        else
        {
            prompt.Append("<conversation>\n");
            foreach (var message in conversation)
                prompt.Append($"<message role=\"{message.Role.ToString().ToLowerInvariant()}\">\n{message.Content}\n</message>\n");
            prompt.Append("</conversation>\n\nYou are the assistant of this conversation: write the assistant's next message, answering the last user message.");
        }

        prompt.Append("\n\nDo not run any command, read or write any file, or search the web: answer directly, following the instructions above.");
        if (schemaInPrompt && request.JsonSchema is { } schema)
            prompt.Append("\nAnswer with a single JSON object (no text around it, no code fence) matching this JSON schema:\n")
                .Append(schema.Schema.GetRawText());
        return prompt.ToString();
    }

    /// <summary>
    /// The schema as OpenAI's strict structured outputs accept it (<see cref="StructuredOutputSchema.Constrainable"/>: unsupported
    /// keywords removed, objects closed), or null when it has a free-form object or an optional property: it is then
    /// written in the prompt, and the engine checks the answer as for any server.
    /// </summary>
    public static JsonObject? StrictSchema(JsonElement schema)
    {
        var constrained = StructuredOutputSchema.Constrainable(schema);
        return constrained is not null && constrained["type"]?.GetValueKind() == JsonValueKind.String
            && constrained["type"]!.GetValue<string>() == "object" && AllRequired(constrained) ? constrained : null;
    }

    private static bool AllRequired(JsonNode? node, bool fieldNames = false)
    {
        switch (node)
        {
            case JsonObject obj when fieldNames:
                return obj.All(p => AllRequired(p.Value));
            case JsonObject obj:
                if (obj["properties"] is JsonObject properties)
                {
                    var required = obj["required"] is JsonArray list
                        ? list.Select(r => r?.GetValue<string>()).ToHashSet()
                        : [];
                    if (properties.Any(p => !required.Contains(p.Key)))
                        return false;
                }
                return obj.All(p => AllRequired(p.Value, fieldNames: p.Key == "properties"));
            case JsonArray array:
                return array.All(item => AllRequired(item));
            default:
                return true;
        }
    }

    private LlmException Failed(string message)
    {
        var failure = message.Contains("usage limit", StringComparison.OrdinalIgnoreCase) || message.Contains("rate limit", StringComparison.OrdinalIgnoreCase)
            ? LlmFailure.RateLimited
            : message.Contains("login", StringComparison.OrdinalIgnoreCase) || message.Contains("401", StringComparison.Ordinal)
                || message.Contains("unauthorized", StringComparison.OrdinalIgnoreCase)
                ? LlmFailure.Unauthorized
                : LlmFailure.Other;
        return new LlmException($"Codex a renvoyé une erreur : {Truncate(message, 500)}", $"Codex returned an error: {Truncate(message, 500)}", failure: failure);
    }

    private static string MessageOf(JsonElement element) =>
        element.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String ? message.GetString()! : element.GetRawText();

    private static int Tokens(JsonElement usage, string name) =>
        usage.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var count) ? count : 0;

    private static string? TypeOf(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty("type", out var type) ? type.GetString() : null;

    /// <summary>One line of output as JSON; null for anything else (Codex may print warnings).</summary>
    private static JsonElement? ParseLine(string line)
    {
        if (!line.TrimStart().StartsWith('{'))
            return null;
        try
        {
            using var document = JsonDocument.Parse(line);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Full path of the command: as given when it is a path, else searched in PATH. The npm launcher (codex.cmd) is replaced
    /// by the native codex.exe it starts when it can be found in the package, else kept (the arguments are plain).
    /// </summary>
    public static string ResolveExecutable(string command)
    {
        var found = CommandLocator.Find(command) ?? throw new LlmException(
            $"Codex introuvable (« {command} ») : installez-le (npm install -g @openai/codex), ou indiquez le chemin de l'exécutable à la place de l'URL.",
            $"Codex not found (\"{command}\"): install it (npm install -g @openai/codex), or give the executable's path instead of the URL.", failure: LlmFailure.CannotRun);
        if (CommandLocator.IsScript(found))
        {
            var package = Path.Combine(Path.GetDirectoryName(found)!, "node_modules", "@openai", "codex");
            if (Directory.Exists(package))
            {
                try
                {
                    if (Directory.EnumerateFiles(package, "codex.exe", SearchOption.AllDirectories).FirstOrDefault() is { } native)
                        return native;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        return found;
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max] + "…";
}
