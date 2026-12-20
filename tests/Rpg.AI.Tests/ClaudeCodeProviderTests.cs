using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Rpg.AI.Tests;

public class ClaudeCodeProviderTests
{
    /// <summary>Records the invocation (and the system prompt file while it exists) and prints canned lines.</summary>
    private sealed class FakeRunner(IReadOnlyList<string> lines, int exitCode = 0, string standardError = "") : IProcessRunner
    {
        public ProcessInvocation? Invocation { get; private set; }
        public string? SystemPrompt { get; private set; }

        public async IAsyncEnumerable<string> RunAsync(ProcessInvocation invocation, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Invocation = invocation;
            var index = invocation.Arguments.ToList().IndexOf("--system-prompt-file");
            if (index >= 0)
                SystemPrompt = await File.ReadAllTextAsync(invocation.Arguments[index + 1], cancellationToken);
            foreach (var line in lines)
                yield return line;
            if (exitCode != 0)
                throw new ProcessFailedException(exitCode, standardError);
        }
    }

    private static ClaudeCodeProvider Create(FakeRunner runner, string model = "sonnet") =>
        new(new LlmProviderOptions { Kind = LlmProviderKind.ClaudeCode, BaseUrl = "claude", Model = model }, runner, command => "/bin/" + command);

    private static readonly LlmJsonSchema Schema = new("gm", JsonDocument.Parse(
        """{"type":"object","properties":{"narration":{"type":"string"}},"required":["narration"],"additionalProperties":false}""").RootElement);

    private const string Result =
        """{"type":"result","subtype":"success","is_error":false,"stop_reason":"tool_use","result":"{\"narration\":\"Bonjour\"}","structured_output":{"narration":"Bonjour"},"usage":{"input_tokens":2,"cache_creation_input_tokens":100,"cache_read_input_tokens":10,"output_tokens":7}}""";

    private static string Event(string json) => $$"""{"type":"stream_event","event":{{json}}}""";

    /// <summary>First run: Claude Code gives up on the structured output; second run: a plain text answer.</summary>
    private sealed class GiveUpThenAnswerRunner : IProcessRunner
    {
        public List<ProcessInvocation> Invocations { get; } = [];
        public List<string> SystemPrompts { get; } = [];

        public async IAsyncEnumerable<string> RunAsync(ProcessInvocation invocation, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Invocations.Add(invocation);
            var index = invocation.Arguments.ToList().IndexOf("--system-prompt-file");
            SystemPrompts.Add(await File.ReadAllTextAsync(invocation.Arguments[index + 1], cancellationToken));
            if (Invocations.Count == 1)
            {
                yield return """{"type":"result","subtype":"error_max_structured_output_retries","is_error":true,"result":""}""";
                throw new ProcessFailedException(1, "");
            }
            yield return """{"type":"result","subtype":"success","is_error":false,"result":"{\"narration\":\"Bonjour\"}"}""";
        }
    }

    [Fact]
    public async Task AStructuredOutputGivenUp_IsAskedAgainWithTheSchemaInThePrompt()
    {
        var runner = new GiveUpThenAnswerRunner();
        var provider = new ClaudeCodeProvider(new LlmProviderOptions { Kind = LlmProviderKind.ClaudeCode, BaseUrl = "claude", Model = "haiku" }, runner, command => "/bin/" + command);

        var response = await provider.CompleteAsync(new LlmRequest([LlmMessage.System("Tu es le MJ."), LlmMessage.User("J'entre.")]) { JsonSchema = Schema });

        Assert.Equal("""{"narration":"Bonjour"}""", response.Content);
        Assert.Equal(2, runner.Invocations.Count);
        Assert.Contains("--json-schema", runner.Invocations[0].Arguments);
        Assert.DoesNotContain("--json-schema", runner.Invocations[1].Arguments);
        Assert.Contains("matching this JSON schema", runner.SystemPrompts[1]);
    }

    [Fact]
    public void UsageLimit_IsToldApartFromOtherFailures()
    {
        Assert.True(ClaudeCodeProvider.UsageLimit("You've hit your 5-hour limit · resets 12:10am (Europe/Paris) · out of usage credits"));
        Assert.False(ClaudeCodeProvider.UsageLimit("error_max_structured_output_retries"));
    }

    /// <summary>What Claude Code prints when a safety classifier declines the request (seen during an automatic game).</summary>
    private const string RefusalOutput =
        "API Error: Haiku 5.5 can't help with this. Start a new session to continue.\n\n"
        + "Learn more: https://www.anthropic.com/legal/aup\n\nDetails: `[bio]`\n\nRequest ID: req_011CiBgjCrRKJHLtRSdkd4am";

    [Fact]
    public void ARefusal_IsToldApartFromOtherFailures_WithItsCategory()
    {
        Assert.True(ClaudeCodeProvider.Refusal(RefusalOutput));
        Assert.Equal("bio", ClaudeCodeProvider.RefusalCategory(RefusalOutput));
        Assert.False(ClaudeCodeProvider.Refusal("error_max_structured_output_retries"));
        Assert.Null(ClaudeCodeProvider.RefusalCategory("Details: nothing here"));
        // A refusal that maps to no named category still is one.
        Assert.True(ClaudeCodeProvider.Refusal("API Error: Claude can't help with this."));
        Assert.Null(ClaudeCodeProvider.RefusalCategory("API Error: Claude can't help with this."));
    }

    [Fact]
    public async Task ADeclinedRequest_FailsAsRefused_NotAsAnOrdinaryError()
    {
        var runner = new FakeRunner([], exitCode: 1, standardError: RefusalOutput);

        var error = await Assert.ThrowsAsync<LlmException>(() => Create(runner).CompleteAsync(
            new LlmRequest([LlmMessage.User("Je demande comment préparer la plante.")])));

        Assert.Equal(LlmFailure.Refused, error.Failure);
        Assert.Contains("(bio)", error.Text.English);
        // The provider's own message, not Claude Code's exit code.
        Assert.DoesNotContain("code 1", error.Text.English);
    }

    [Fact]
    public async Task CompleteAsync_RunsAFreshSessionWithoutToolsAndReturnsTheStructuredOutput()
    {
        var runner = new FakeRunner(["warning: something", Result]);
        var request = new LlmRequest([LlmMessage.System("Tu es le MJ."), LlmMessage.User("J'entre.")]) { JsonSchema = Schema };

        var response = await Create(runner).CompleteAsync(request);

        Assert.Equal("""{"narration":"Bonjour"}""", response.Content);
        Assert.Equal(new LlmUsage(112, 7), response.Usage);
        var invocation = runner.Invocation!;
        Assert.Equal("/bin/claude", invocation.FileName);
        Assert.Equal("J'entre.", invocation.StandardInput);
        Assert.Equal("Tu es le MJ.", runner.SystemPrompt);
        var arguments = invocation.Arguments.ToList();
        Assert.Equal("-p", arguments[0]);
        Assert.Equal("", arguments[arguments.IndexOf("--tools") + 1]);
        Assert.Equal("", arguments[arguments.IndexOf("--setting-sources") + 1]);
        Assert.Contains("--strict-mcp-config", arguments);
        Assert.Contains("--no-session-persistence", arguments);
        Assert.Equal("json", arguments[arguments.IndexOf("--output-format") + 1]);
        Assert.Equal("sonnet", arguments[arguments.IndexOf("--model") + 1]);
        Assert.Equal(Schema.Schema.GetRawText(), arguments[arguments.IndexOf("--json-schema") + 1]);
        // The temporary working directory (no CLAUDE.md, no project settings) is removed afterwards.
        Assert.False(Directory.Exists(invocation.WorkingDirectory));
    }

    /// <summary>MCP servers of the request: written to an --mcp-config file, their tools allowed; nothing else is enabled.</summary>
    [Fact]
    public async Task CompleteAsync_GivesTheRequestsMcpServers()
    {
        string? config = null;
        var runner = new RecordingRunner(invocation =>
        {
            var arguments = invocation.Arguments.ToList();
            config = File.ReadAllText(arguments[arguments.IndexOf("--mcp-config") + 1]);
        });
        var request = new LlmRequest([LlmMessage.User("Où est Odile ?")])
        {
            McpServers = [new McpServerSpec("rpg-world", "C:/rpg/rpg.exe", ["mcp", "world", "g"])],
        };

        await new ClaudeCodeProvider(new LlmProviderOptions { Kind = LlmProviderKind.ClaudeCode, BaseUrl = "claude" }, runner, c => c).CompleteAsync(request);

        var arguments = runner.Invocation!.Arguments.ToList();
        Assert.Equal("mcp__rpg-world", arguments[arguments.IndexOf("--allowedTools") + 1]);
        Assert.Contains("--strict-mcp-config", arguments);
        Assert.Equal("", arguments[arguments.IndexOf("--tools") + 1]);
        Assert.Equal("""{"mcpServers":{"rpg-world":{"command":"C:/rpg/rpg.exe","args":["mcp","world","g"]}}}""", config);
        // Without servers, no configuration.
        var plain = new FakeRunner([Result]);
        await Create(plain).CompleteAsync(new LlmRequest([LlmMessage.User("x")]));
        Assert.DoesNotContain("--mcp-config", plain.Invocation!.Arguments);
    }

    private sealed class RecordingRunner(Action<ProcessInvocation> inspect) : IProcessRunner
    {
        public ProcessInvocation? Invocation { get; private set; }

        public async IAsyncEnumerable<string> RunAsync(ProcessInvocation invocation, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Invocation = invocation;
            inspect(invocation);
            await Task.Yield();
            yield return Result;
        }
    }

    [Fact]
    public async Task CompleteAsync_SendsAConversationAsTaggedMessages()
    {
        var runner = new FakeRunner([Result]);
        var request = new LlmRequest([LlmMessage.System("S"), LlmMessage.User("u1"), LlmMessage.Assistant("a1"), LlmMessage.User("u2")]);

        await Create(runner, model: "").CompleteAsync(request);

        var input = runner.Invocation!.StandardInput;
        Assert.Contains("<message role=\"user\">\nu1\n</message>\n<message role=\"assistant\">\na1\n</message>\n<message role=\"user\">\nu2\n</message>", input);
        Assert.EndsWith("answering the last user message.", input);
        Assert.DoesNotContain("--model", runner.Invocation.Arguments);
        Assert.DoesNotContain("--json-schema", runner.Invocation.Arguments);
    }

    [Fact]
    public async Task CompleteAsync_PutsATooLongSchemaInTheSystemPrompt()
    {
        var values = string.Join(",", Enumerable.Range(0, 3000).Select(i => $"\"value-{i}\""));
        var schema = new LlmJsonSchema("big", JsonDocument.Parse("""{"type":"object","properties":{"v":{"type":"string","enum":[""" + values + "]}}}").RootElement);
        Assert.True(schema.Schema.GetRawText().Length > ClaudeCodeProvider.MaxInlineSchemaLength);
        var runner = new FakeRunner([Result]);

        await Create(runner).CompleteAsync(new LlmRequest([LlmMessage.System("S"), LlmMessage.User("u")]) { JsonSchema = schema });

        Assert.DoesNotContain("--json-schema", runner.Invocation!.Arguments);
        Assert.StartsWith("S", runner.SystemPrompt);
        Assert.Contains("value-2999", runner.SystemPrompt);
    }

    [Fact]
    public async Task CompleteAsync_ReportsErrors()
    {
        var error = """{"type":"result","subtype":"success","is_error":true,"result":"Not logged in"}""";
        var failed = await Assert.ThrowsAsync<LlmException>(() => Create(new FakeRunner([error], exitCode: 1)).CompleteAsync(new LlmRequest([LlmMessage.User("u")])));
        Assert.Contains("Not logged in", failed.Text.English);

        var reported = await Assert.ThrowsAsync<LlmException>(() => Create(new FakeRunner([error])).CompleteAsync(new LlmRequest([LlmMessage.User("u")])));
        Assert.Contains("Not logged in", reported.Text.English);

        await Assert.ThrowsAsync<LlmException>(() => Create(new FakeRunner([])).CompleteAsync(new LlmRequest([LlmMessage.User("u")])));
    }

    [Fact]
    public async Task StreamAsync_StreamsTheFirstStructuredOutputInput()
    {
        var runner = new FakeRunner(
        [
            """{"type":"system","subtype":"init"}""",
            Event("""{"type":"message_start","message":{}}"""),
            Event("""{"type":"content_block_start","index":0,"content_block":{"type":"thinking","thinking":""}}"""),
            Event("""{"type":"content_block_delta","index":0,"delta":{"type":"thinking_delta","thinking":"hmm"}}"""),
            Event("""{"type":"content_block_stop","index":0}"""),
            Event("""{"type":"content_block_start","index":1,"content_block":{"type":"tool_use","name":"StructuredOutput","input":{}}}"""),
            Event("""{"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":"{\"narration\": \"Bon"}}"""),
            Event("""{"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":"jour\"}"}}"""),
            Event("""{"type":"content_block_stop","index":1}"""),
            // A second attempt is not streamed.
            Event("""{"type":"message_start","message":{}}"""),
            Event("""{"type":"content_block_start","index":0,"content_block":{"type":"tool_use","name":"StructuredOutput","input":{}}}"""),
            Event("""{"type":"content_block_delta","index":0,"delta":{"type":"input_json_delta","partial_json":"{}"}}"""),
            Result,
        ]);

        var chunks = new List<string>();
        await foreach (var chunk in Create(runner).StreamAsync(new LlmRequest([LlmMessage.User("u")]) { JsonSchema = Schema }))
            chunks.Add(chunk);

        Assert.Equal(["{\"narration\": \"Bon", "jour\"}"], chunks);
        var arguments = runner.Invocation!.Arguments.ToList();
        Assert.Equal("stream-json", arguments[arguments.IndexOf("--output-format") + 1]);
        Assert.Contains("--include-partial-messages", arguments);
    }

    [Fact]
    public async Task StreamAsync_StreamsTextWithoutSchema()
    {
        var runner = new FakeRunner(
        [
            Event("""{"type":"message_start","message":{}}"""),
            Event("""{"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}"""),
            Event("""{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Bon"}}"""),
            Event("""{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"jour"}}"""),
            Event("""{"type":"content_block_stop","index":0}"""),
            """{"type":"result","is_error":false,"result":"Bonjour"}""",
        ]);

        var chunks = new List<string>();
        await foreach (var chunk in Create(runner).StreamAsync(new LlmRequest([LlmMessage.User("u")])))
            chunks.Add(chunk);

        Assert.Equal(["Bon", "jour"], chunks);
    }

    [Fact]
    public async Task ListModelsAsync_ChecksTheCommandAndListsAliases()
    {
        var runner = new FakeRunner(["2.1.316 (Claude Code)"]);

        var models = await Create(runner).ListModelsAsync();

        Assert.Equal(ClaudeCodeProvider.ModelAliases, models);
        Assert.Equal(["--version"], runner.Invocation!.Arguments);
        await Assert.ThrowsAsync<LlmException>(() => Create(new FakeRunner([], exitCode: 1, "boom")).ListModelsAsync());
    }

    [Fact]
    public void ResolveExecutable_RejectsAMissingCommand() =>
        Assert.Throws<LlmException>(() => ClaudeCodeProvider.ResolveExecutable("rpg-no-such-command-" + Guid.NewGuid().ToString("N")));

    [Fact]
    public void Factory_CreatesTheClaudeCodeProvider() =>
        Assert.IsType<ClaudeCodeProvider>(LlmProviderFactory.Create(
            new LlmProviderOptions { Kind = LlmPresets.ClaudeCode.Kind, BaseUrl = LlmPresets.ClaudeCode.BaseUrl }, new HttpClient()));

    /// <summary>Fails to start (the executable is gone) a number of times, then prints the result.</summary>
    private sealed class VanishingRunner(int failures) : IProcessRunner
    {
        public int Starts { get; private set; }

        public async IAsyncEnumerable<string> RunAsync(ProcessInvocation invocation, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Starts++;
            await Task.Yield();
            if (Starts <= failures)
                throw new System.ComponentModel.Win32Exception(2, "The system cannot find the file specified.");
            yield return Result;
        }
    }

    private static readonly LlmProviderOptions Options = new() { Kind = LlmProviderKind.ClaudeCode, BaseUrl = "claude", Model = "haiku" };

    /// <summary>The npm package being reinstalled by its updater: claude.exe is missing for a few seconds, then back.</summary>
    [Fact]
    public async Task CompleteAsync_WaitsForAMissingExecutable_ThenRuns()
    {
        int lookups = 0;
        string Resolve(string command) => ++lookups < 3
            ? throw new LlmException("introuvable", "not found", failure: LlmFailure.CannotRun)
            : "/bin/" + command;
        var runner = new FakeRunner([Result]);

        var response = await new ClaudeCodeProvider(Options, runner, Resolve, TimeSpan.Zero).CompleteAsync(new LlmRequest([LlmMessage.User("x")]));

        Assert.Equal("{\"narration\":\"Bonjour\"}", response.Content);
        Assert.Equal(3, lookups);
    }

    [Fact]
    public async Task CompleteAsync_StartsAgain_WhenTheExecutableVanishesBeforeAnyOutput()
    {
        var runner = new VanishingRunner(failures: 2);

        var response = await new ClaudeCodeProvider(Options, runner, c => c, TimeSpan.Zero).CompleteAsync(new LlmRequest([LlmMessage.User("x")]));

        Assert.Equal("{\"narration\":\"Bonjour\"}", response.Content);
        Assert.Equal(3, runner.Starts);
    }

    [Fact]
    public async Task CompleteAsync_GivesUp_AfterTheLastAttempt()
    {
        var runner = new VanishingRunner(failures: int.MaxValue);
        var provider = new ClaudeCodeProvider(Options, runner, c => c, TimeSpan.Zero);

        var error = await Assert.ThrowsAsync<LlmException>(() => provider.CompleteAsync(new LlmRequest([LlmMessage.User("x")])));

        Assert.Equal(LlmFailure.CannotRun, error.Failure);
        Assert.Equal(ClaudeCodeProvider.MaxStartAttempts, runner.Starts);
        int lookups = 0;
        var missing = new ClaudeCodeProvider(Options, new FakeRunner([Result]), c => { lookups++; throw new LlmException("introuvable", "not found", failure: LlmFailure.CannotRun); }, TimeSpan.Zero);
        Assert.Equal(LlmFailure.CannotRun, (await Assert.ThrowsAsync<LlmException>(() => missing.CompleteAsync(new LlmRequest([LlmMessage.User("x")])))).Failure);
        Assert.Equal(ClaudeCodeProvider.MaxStartAttempts, lookups);
    }
}
