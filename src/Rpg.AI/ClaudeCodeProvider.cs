using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace Rpg.AI;

/// <summary>
/// Uses the Claude Code command line (<c>claude -p</c>) as a model, with the user's Claude Code login (subscription,
/// no API key). Every call starts a fresh, stateless session: system prompt from a temporary file, the rest of the
/// conversation on standard input, no tools, no settings, no MCP server, nothing saved. The caller rebuilds the whole
/// prompt for each call, so the context stays bounded without having to clear a session.
/// <see cref="LlmProviderOptions.BaseUrl"/> is the command (default "claude"), <see cref="LlmProviderOptions.Model"/>
/// an alias (sonnet, opus, haiku) or a model id. Temperature and max tokens are not supported by the command line and ignored.
/// </summary>
public sealed class ClaudeCodeProvider : ILlmProvider
{
    public const string DefaultCommand = "claude";

    /// <summary>Aliases accepted by <c>claude --model</c>, listed by <see cref="ListModelsAsync"/>.</summary>
    public static IReadOnlyList<string> ModelAliases { get; } = ["sonnet", "opus", "haiku"];

    /// <summary>Name of the tool through which Claude Code returns a structured output.</summary>
    private const string StructuredOutputTool = "StructuredOutput";

    /// <summary>
    /// Above this size the JSON schema is written in the system prompt instead of being passed with --json-schema
    /// (which only takes inline JSON, and a Windows command line is limited to 32,767 characters).
    /// </summary>
    public const int MaxInlineSchemaLength = 24_000;

    /// <summary>
    /// Attempts to start Claude Code while its executable is missing: the npm package is sometimes reinstalled by its
    /// updater, and claude.exe is gone for a few seconds (seen in the middle of a bench run).
    /// </summary>
    public const int MaxStartAttempts = 4;

    /// <summary>Wait between two attempts to start Claude Code (<see cref="MaxStartAttempts"/>).</summary>
    public static readonly TimeSpan DefaultStartRetryDelay = TimeSpan.FromSeconds(5);

    private readonly LlmProviderOptions _options;

    public bool AllowsAdultContent => _options.AdultContent;
    private readonly IProcessRunner _runner;
    private readonly Func<string, string> _resolveExecutable;
    private readonly TimeSpan _startRetryDelay;

    public ClaudeCodeProvider(LlmProviderOptions options, IProcessRunner? runner = null, Func<string, string>? resolveExecutable = null,
        TimeSpan? startRetryDelay = null)
    {
        _options = options;
        _runner = runner ?? SystemProcessRunner.Instance;
        _resolveExecutable = resolveExecutable ?? ResolveExecutable;
        _startRetryDelay = startRetryDelay ?? DefaultStartRetryDelay;
    }

    /// <summary>The executable to start, looked up again a few times while it is missing (<see cref="MaxStartAttempts"/>).</summary>
    private async Task<string> ExecutableAsync(int attempt, CancellationToken cancellationToken)
    {
        while (true)
        {
            try
            {
                return _resolveExecutable(Command);
            }
            catch (LlmException ex) when (ex.Failure == LlmFailure.CannotRun && attempt < MaxStartAttempts)
            {
                attempt++;
                await Task.Delay(_startRetryDelay, cancellationToken);
            }
        }
    }

    private string Command => string.IsNullOrWhiteSpace(_options.BaseUrl) ? DefaultCommand : _options.BaseUrl.Trim();

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            return await CompleteOnceAsync(request, schemaInPrompt: false, cancellationToken);
        }
        catch (LlmException ex) when (InlineSchema(request, false) is not null && ex.Text.English.Contains(StructuredOutputGaveUp, StringComparison.Ordinal))
        {
            // Claude Code gave up on its structured output (Claude Haiku, an opening with companions): the schema goes in the
            // prompt instead, and the caller validates and corrects the answer as for any other model.
            return await CompleteOnceAsync(request, schemaInPrompt: true, cancellationToken);
        }
    }

    /// <summary>What Claude Code prints when the model never produced a structured output matching the schema.</summary>
    public const string StructuredOutputGaveUp = "error_max_structured_output_retries";

    private async Task<LlmResponse> CompleteOnceAsync(LlmRequest request, bool schemaInPrompt, CancellationToken cancellationToken)
    {
        ResultEvent? result = null;
        await foreach (var line in RunAsync(request, stream: false, cancellationToken, schemaInPrompt))
            if (ParseLine(line) is { } element && TypeOf(element) == "result")
                result = ReadResult(element);
        return ToResponse(result);
    }

    public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // With a schema the answer arrives as the input of the StructuredOutput tool: its JSON deltas are streamed.
        // If Claude Code rejects that input and the model tries again, only the first attempt is streamed (chunks
        // cannot be taken back); the caller validates the answer and corrects it when needed.
        bool structured = request.JsonSchema is not null;
        int message = 0;
        int? block = null;
        int? blockMessage = null;
        bool blockDone = false;
        var streamed = new StringBuilder();
        ResultEvent? result = null;

        await foreach (var line in RunAsync(request, stream: true, cancellationToken))
        {
            if (ParseLine(line) is not { } element)
                continue;
            switch (TypeOf(element))
            {
                case "result":
                    result = ReadResult(element);
                    break;
                case "stream_event" when element.TryGetProperty("event", out var streamEvent):
                    var eventType = TypeOf(streamEvent);
                    if (eventType == "message_start")
                    {
                        message++;
                    }
                    else if (eventType == "content_block_start" && block is null && !blockDone
                        && streamEvent.TryGetProperty("content_block", out var content))
                    {
                        var isAnswer = structured
                            ? TypeOf(content) == "tool_use" && content.TryGetProperty("name", out var name) && name.GetString() == StructuredOutputTool
                            : TypeOf(content) == "text";
                        if (isAnswer)
                            (block, blockMessage) = (streamEvent.GetProperty("index").GetInt32(), message);
                    }
                    else if (eventType == "content_block_stop" && IsBlock(streamEvent, block, blockMessage, message))
                    {
                        // Without a schema every text block of the answer is streamed; with one, only the first tool input.
                        (block, blockDone) = (null, structured);
                    }
                    else if (eventType == "content_block_delta" && IsBlock(streamEvent, block, blockMessage, message)
                        && streamEvent.TryGetProperty("delta", out var delta))
                    {
                        var chunk = TypeOf(delta) switch
                        {
                            "input_json_delta" when delta.TryGetProperty("partial_json", out var json) => json.GetString(),
                            "text_delta" when delta.TryGetProperty("text", out var text) => text.GetString(),
                            _ => null,
                        };
                        if (!string.IsNullOrEmpty(chunk))
                        {
                            streamed.Append(chunk);
                            yield return chunk;
                        }
                    }
                    break;
            }
        }

        var response = ToResponse(result);
        // Nothing was streamed (no partial messages): send the whole answer at once.
        if (streamed.Length == 0 && response.Content.Length > 0)
            yield return response.Content;
    }

    /// <summary>Checks that the command runs (<c>claude --version</c>) and lists the model aliases.</summary>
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
            throw new LlmException($"Impossible de lancer Claude Code ({executable}) : {ex.Message}", $"Cannot run Claude Code ({executable}): {ex.Message}", ex, LlmFailure.CannotRun);
        }
        return ModelAliases;
    }

    private async IAsyncEnumerable<string> RunAsync(LlmRequest request, bool stream, [EnumeratorCancellation] CancellationToken cancellationToken, bool schemaInPrompt = false)
    {
        int attempt = 1;
        var executable = await ExecutableAsync(attempt, cancellationToken);
        // A fresh empty directory: no CLAUDE.md, no project settings or memory of the caller's directory.
        var directory = Path.Combine(Path.GetTempPath(), "rpg-claude-code", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var (systemPrompt, input) = BuildPrompt(request, schemaInPrompt);
            var systemFile = Path.Combine(directory, "system.md");
            await File.WriteAllTextAsync(systemFile, systemPrompt, new UTF8Encoding(false), cancellationToken);
            string? mcpFile = null;
            if (request.McpServers.Count > 0)
            {
                mcpFile = Path.Combine(directory, "mcp.json");
                await File.WriteAllTextAsync(mcpFile, McpConfig(request.McpServers), new UTF8Encoding(false), cancellationToken);
            }
            var arguments = BuildArguments(request, systemFile, stream, mcpFile, schemaInPrompt);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_options.Timeout);
          start:
            var invocation = new ProcessInvocation(executable, arguments, directory, input);
            var lines = _runner.RunAsync(invocation, timeout.Token).GetAsyncEnumerator(timeout.Token);
            string? last = null;
            // The executable vanished before the process wrote anything: started again once it is back.
            bool restart = false;
            try
            {
                while (true)
                {
                    string line;
                    try
                    {
                        if (!await lines.MoveNextAsync())
                            break;
                        line = last = lines.Current;
                    }
                    catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
                    {
                        throw new LlmException("Claude Code n'a pas répondu dans le délai imparti.", "Claude Code did not answer in time.", ex, LlmFailure.Timeout);
                    }
                    catch (ProcessFailedException ex)
                    {
                        // Errors (not logged in, usage limit…) may only be in the result printed on standard output.
                        var details = ex.StandardError.Length > 0 ? ex.StandardError
                            : last is not null && ParseLine(last) is { } element && TypeOf(element) == "result" ? ReadResult(element).Content
                            : last ?? "";
                        if (Refusal(details) && !UsageLimit(details))
                        {
                            var category = RefusalCategory(details) is { } named ? $" ({named})" : "";
                            throw new LlmException($"Le modèle a refusé de répondre à cette demande{category}.",
                                $"The model declined to answer this request{category}.", ex, LlmFailure.Refused);
                        }
                        throw new LlmException($"Claude Code a échoué (code {ex.ExitCode}) : {Truncate(details, 500)}",
                            $"Claude Code failed (code {ex.ExitCode}): {Truncate(details, 500)}", ex, UsageLimit(details) ? LlmFailure.RateLimited : LlmFailure.Other);
                    }
                    catch (System.ComponentModel.Win32Exception) when (last is null && attempt < MaxStartAttempts)
                    {
                        restart = true;
                        break;
                    }
                    catch (System.ComponentModel.Win32Exception ex)
                    {
                        throw new LlmException($"Impossible de lancer Claude Code ({executable}) : {ex.Message}", $"Cannot run Claude Code ({executable}): {ex.Message}", ex, LlmFailure.CannotRun);
                    }
                    yield return line;
                }
            }
            finally
            {
                await lines.DisposeAsync();
            }
            if (restart)
            {
                attempt++;
                await Task.Delay(_startRetryDelay, cancellationToken);
                executable = await ExecutableAsync(attempt, cancellationToken);
                goto start;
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

    /// <summary>The --mcp-config file: { "mcpServers": { name: { "command", "args" } } }.</summary>
    public static string McpConfig(IReadOnlyList<McpServerSpec> servers)
    {
        var root = new System.Text.Json.Nodes.JsonObject();
        foreach (var server in servers)
            root[server.Name] = new System.Text.Json.Nodes.JsonObject
            {
                ["command"] = server.Command,
                ["args"] = new System.Text.Json.Nodes.JsonArray([.. server.Arguments.Select(a => (System.Text.Json.Nodes.JsonNode)System.Text.Json.Nodes.JsonValue.Create(a))]),
            };
        return new System.Text.Json.Nodes.JsonObject { ["mcpServers"] = root }.ToJsonString();
    }

    private List<string> BuildArguments(LlmRequest request, string systemFile, bool stream, string? mcpFile = null, bool schemaInPrompt = false)
    {
        List<string> arguments =
        [
            "-p",
            "--system-prompt-file", systemFile,
            "--tools", "",
            "--strict-mcp-config",
            "--setting-sources", "",
            "--disable-slash-commands",
            "--no-session-persistence",
            "--output-format", stream ? "stream-json" : "json",
        ];
        if (stream)
            arguments.AddRange(["--verbose", "--include-partial-messages"]);
        if (!string.IsNullOrWhiteSpace(_options.Model))
            arguments.AddRange(["--model", _options.Model.Trim()]);
        if (InlineSchema(request, schemaInPrompt) is { } schema)
            arguments.AddRange(["--json-schema", schema]);
        if (mcpFile is not null)
        {
            // Only these servers (--strict-mcp-config), their tools allowed without asking; built-in tools stay disabled.
            arguments.AddRange(["--mcp-config", mcpFile, "--allowedTools", string.Join(",", request.McpServers.Select(s => $"mcp__{s.Name}"))]);
        }
        return arguments;
    }

    /// <summary>
    /// A safety classifier declined the request ("… can't help with this", the usage policy's address and, between brackets,
    /// the refusal's category): Claude Code reports it as a failed run, where the API returns it as a normal answer with
    /// <c>stop_reason: "refusal"</c>. Retrying the same model is declined again, so the caller must change the request.
    /// </summary>
    public static bool Refusal(string details) =>
        details.Contains("anthropic.com/legal/aup", StringComparison.OrdinalIgnoreCase)
        || details.Contains("can't help with this", StringComparison.OrdinalIgnoreCase)
        || details.Contains("cannot help with this", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The refusal's policy category ("bio", "cyber", "general_harms"…), taken from the "Details: `[category]`" line, or null:
    /// a refusal that maps to no named category reports none. Only for the player's information, never to decide anything.
    /// </summary>
    public static string? RefusalCategory(string details) =>
        System.Text.RegularExpressions.Regex.Match(details, @"Details:\s*`?\[(?<category>[a-z_]{2,40})\]") is { Success: true } match
            ? match.Groups["category"].Value
            : null;

    /// <summary>The account's usage limit is reached ("You've hit your 5-hour limit · resets 12:10am"): retrying before it resets is useless.</summary>
    public static bool UsageLimit(string details) =>
        details.Contains("hit your", StringComparison.OrdinalIgnoreCase) && details.Contains("limit", StringComparison.OrdinalIgnoreCase)
        || details.Contains("out of usage credits", StringComparison.OrdinalIgnoreCase);

    private static string? InlineSchema(LlmRequest request, bool schemaInPrompt) =>
        !schemaInPrompt && request.JsonSchema?.Schema.GetRawText() is { Length: <= MaxInlineSchemaLength } schema ? schema : null;

    /// <summary>
    /// System prompt (system messages, plus the schema when it is too long to be passed inline) and standard input:
    /// the single user message as is, or the conversation as tagged messages followed by the instruction to answer it.
    /// </summary>
    private static (string SystemPrompt, string Input) BuildPrompt(LlmRequest request, bool schemaInPrompt = false)
    {
        var system = new StringBuilder();
        foreach (var message in request.Messages.Where(m => m.Role == LlmRole.System))
            system.AppendLine(message.Content).AppendLine();
        if (request.JsonSchema is { } schema && InlineSchema(request, schemaInPrompt) is null)
            system.AppendLine("Answer with a single JSON object (no text around it, no code fence) matching this JSON schema:")
                .AppendLine(schema.Schema.GetRawText());

        var conversation = request.Messages.Where(m => m.Role != LlmRole.System).ToList();
        if (conversation is [{ Role: LlmRole.User } single])
            return (system.ToString().TrimEnd(), single.Content);

        var input = new StringBuilder("<conversation>\n");
        foreach (var message in conversation)
            input.Append($"<message role=\"{message.Role.ToString().ToLowerInvariant()}\">\n{message.Content}\n</message>\n");
        input.Append("</conversation>\n\nYou are the assistant of this conversation: write the assistant's next message, answering the last user message.");
        return (system.ToString().TrimEnd(), input.ToString());
    }

    private sealed record ResultEvent(bool IsError, string Content, string? StopReason, LlmUsage? Usage);

    private static ResultEvent ReadResult(JsonElement element)
    {
        var isError = element.TryGetProperty("is_error", out var error) && error.ValueKind == JsonValueKind.True;
        var text = element.TryGetProperty("result", out var result) && result.ValueKind == JsonValueKind.String ? result.GetString()! : "";
        var content = element.TryGetProperty("structured_output", out var structured) && structured.ValueKind == JsonValueKind.Object
            ? structured.GetRawText()
            : text;
        if (isError && content.Length == 0)
            content = element.TryGetProperty("subtype", out var subtype) ? subtype.GetString() ?? "" : "";
        var stopReason = element.TryGetProperty("stop_reason", out var stop) && stop.ValueKind == JsonValueKind.String ? stop.GetString() : null;

        LlmUsage? usage = null;
        if (element.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object)
            usage = new LlmUsage(
                Tokens(u, "input_tokens") + Tokens(u, "cache_creation_input_tokens") + Tokens(u, "cache_read_input_tokens"),
                Tokens(u, "output_tokens"));
        return new ResultEvent(isError, content, stopReason, usage);
    }

    private static LlmResponse ToResponse(ResultEvent? result)
    {
        if (result is null)
            throw new LlmException("Claude Code n'a renvoyé aucun résultat.", "Claude Code returned no result.");
        if (result.IsError)
            throw new LlmException($"Claude Code a renvoyé une erreur : {Truncate(result.Content, 500)}", $"Claude Code returned an error: {Truncate(result.Content, 500)}");
        return new LlmResponse(result.Content, result.StopReason, result.Usage);
    }

    private static int Tokens(JsonElement usage, string name) =>
        usage.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 0;

    private static bool IsBlock(JsonElement streamEvent, int? block, int? blockMessage, int message) =>
        block is { } index && blockMessage == message
        && streamEvent.TryGetProperty("index", out var i) && i.GetInt32() == index;

    private static string? TypeOf(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty("type", out var type) ? type.GetString() : null;

    /// <summary>One line of output as JSON; null for anything else (Claude Code may print warnings).</summary>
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
    /// Full path of the command: as given when it is a path, else searched in PATH. The npm launcher (claude.cmd)
    /// is replaced by the executable it starts, because arguments holding JSON do not survive cmd.exe.
    /// </summary>
    public static string ResolveExecutable(string command)
    {
        var found = CommandLocator.Find(command);
        if (found is null)
            throw new LlmException(
                $"Claude Code introuvable (« {command} ») : installez-le, ou indiquez le chemin de l'exécutable à la place de l'URL.",
                $"Claude Code not found (\"{command}\"): install it, or give the executable's path instead of the URL.", failure: LlmFailure.CannotRun);

        if (CommandLocator.IsScript(found))
        {
            var executable = Path.Combine(Path.GetDirectoryName(found)!, "node_modules", "@anthropic-ai", "claude-code", "bin", "claude.exe");
            if (!File.Exists(executable))
                throw new LlmException(
                    $"« {found} » est un script de lancement : indiquez le chemin de claude.exe à la place de l'URL.",
                    $"\"{found}\" is a launcher script: give the path of claude.exe instead of the URL.", failure: LlmFailure.CannotRun);
            found = executable;
        }
        return found;
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max] + "…";
}
