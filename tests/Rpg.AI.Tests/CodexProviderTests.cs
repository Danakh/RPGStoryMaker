using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Rpg.AI.Tests;

public class CodexProviderTests
{
    /// <summary>Records the invocation (and the schema file while it exists) and prints canned lines.</summary>
    private sealed class FakeRunner(IReadOnlyList<string> lines, int exitCode = 0, string standardError = "") : IProcessRunner
    {
        public ProcessInvocation? Invocation { get; private set; }
        public string? SchemaFile { get; private set; }

        public async IAsyncEnumerable<string> RunAsync(ProcessInvocation invocation, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Invocation = invocation;
            var index = invocation.Arguments.ToList().IndexOf("--output-schema");
            if (index >= 0)
                SchemaFile = await File.ReadAllTextAsync(invocation.Arguments[index + 1], cancellationToken);
            foreach (var line in lines)
                yield return line;
            if (exitCode != 0)
                throw new ProcessFailedException(exitCode, standardError);
        }
    }

    private static CodexProvider Create(FakeRunner runner, string model = "gpt-5-codex") =>
        new(new LlmProviderOptions { Kind = LlmProviderKind.Codex, BaseUrl = "codex", Model = model }, runner, command => "/bin/" + command);

    private static readonly LlmJsonSchema Schema = new("gm", JsonDocument.Parse(
        """{"type":"object","properties":{"narration":{"type":"string","minLength":1}},"required":["narration"]}""").RootElement);

    private static readonly string[] Answer =
    [
        """{"type":"thread.started","thread_id":"0199a213"}""",
        """{"type":"turn.started"}""",
        """{"type":"item.completed","item":{"id":"item_0","type":"reasoning","text":"thinking"}}""",
        """{"type":"item.completed","item":{"id":"item_1","type":"agent_message","text":"{\"narration\":\"Bonjour\"}"}}""",
        """{"type":"turn.completed","usage":{"input_tokens":120,"cached_input_tokens":100,"output_tokens":7,"reasoning_output_tokens":3}}""",
    ];

    [Fact]
    public async Task CompleteAsync_RunsAnEphemeralReadOnlySessionAndReturnsTheLastAgentMessage()
    {
        var runner = new FakeRunner(["warning: something", .. Answer]);
        var request = new LlmRequest([LlmMessage.System("Tu es le MJ."), LlmMessage.User("J'entre.")]) { JsonSchema = Schema };

        var response = await Create(runner).CompleteAsync(request);

        Assert.Equal("""{"narration":"Bonjour"}""", response.Content);
        Assert.Equal(new LlmUsage(120, 7), response.Usage);
        var invocation = runner.Invocation!;
        Assert.Equal("/bin/codex", invocation.FileName);
        var arguments = invocation.Arguments.ToList();
        Assert.Equal("exec", arguments[0]);
        Assert.Equal("-", arguments[^1]);
        Assert.Contains("--json", arguments);
        Assert.Contains("--ephemeral", arguments);
        Assert.Contains("--skip-git-repo-check", arguments);
        Assert.Contains("--ignore-user-config", arguments);
        Assert.Equal("read-only", arguments[arguments.IndexOf("--sandbox") + 1]);
        Assert.Equal("gpt-5-codex", arguments[arguments.IndexOf("--model") + 1]);
        // Strict structured outputs: unsupported keywords removed, the object closed.
        Assert.Equal("""{"type":"object","properties":{"narration":{"type":"string"}},"required":["narration"],"additionalProperties":false}""", runner.SchemaFile);
        Assert.StartsWith("<instructions>\nTu es le MJ.\n</instructions>\n\nJ'entre.", invocation.StandardInput);
        Assert.Contains("Do not run any command", invocation.StandardInput);
        Assert.DoesNotContain("JSON schema", invocation.StandardInput);
        // The temporary directory is removed afterwards.
        Assert.False(Directory.Exists(invocation.WorkingDirectory));
    }

    [Fact]
    public async Task CompleteAsync_SendsAConversationAsTaggedMessagesWithoutModel()
    {
        var runner = new FakeRunner(Answer);
        var request = new LlmRequest([LlmMessage.System("S"), LlmMessage.User("u1"), LlmMessage.Assistant("a1"), LlmMessage.User("u2")]);

        await Create(runner, model: "").CompleteAsync(request);

        var input = runner.Invocation!.StandardInput;
        Assert.Contains("<message role=\"user\">\nu1\n</message>\n<message role=\"assistant\">\na1\n</message>\n<message role=\"user\">\nu2\n</message>", input);
        Assert.DoesNotContain("--model", runner.Invocation.Arguments);
        Assert.DoesNotContain("--output-schema", runner.Invocation.Arguments);
    }

    [Theory]
    [InlineData("""{"type":"object","properties":{"a":{"type":"string"},"b":{"type":"string"}},"required":["a"]}""")]
    [InlineData("""{"type":"object","properties":{"roll":{"type":"object"}},"required":["roll"]}""")]
    public async Task CompleteAsync_PutsANonStrictSchemaInThePrompt(string json)
    {
        var schema = new LlmJsonSchema("s", JsonDocument.Parse(json).RootElement);
        Assert.Null(CodexProvider.StrictSchema(schema.Schema));
        var runner = new FakeRunner(Answer);

        await Create(runner).CompleteAsync(new LlmRequest([LlmMessage.User("u")]) { JsonSchema = schema });

        Assert.DoesNotContain("--output-schema", runner.Invocation!.Arguments);
        Assert.EndsWith(json, runner.Invocation.StandardInput);
    }

    [Fact]
    public void StrictSchema_AcceptsRequiredPropertiesInVariants()
    {
        var schema = JsonDocument.Parse("""
            {"type":"object","properties":{"actions":{"type":"array","items":{"anyOf":[
              {"type":"object","properties":{"type":{"type":"string","enum":["a"]},"x":{"type":"integer","minimum":0}},"required":["type","x"]},
              {"type":"object","properties":{"type":{"type":"string","enum":["b"]}},"required":["type"]}]}}},"required":["actions"]}
            """).RootElement;

        var strict = CodexProvider.StrictSchema(schema);

        Assert.NotNull(strict);
        Assert.DoesNotContain("minimum", strict.ToJsonString());
    }

    [Fact]
    public async Task CompleteAsync_ReportsErrors()
    {
        var request = new LlmRequest([LlmMessage.User("u")]);
        var failed = await Assert.ThrowsAsync<LlmException>(() => Create(new FakeRunner(
            ["""{"type":"turn.started"}""", """{"type":"turn.failed","error":{"message":"You've hit your usage limit."}}"""], exitCode: 1)).CompleteAsync(request));
        Assert.Contains("usage limit", failed.Text.English);

        var reported = await Assert.ThrowsAsync<LlmException>(() => Create(new FakeRunner(
            ["""{"type":"turn.failed","error":{"message":"You've hit your usage limit."}}"""])).CompleteAsync(request));
        Assert.Equal(LlmFailure.RateLimited, reported.Failure);

        var crashed = await Assert.ThrowsAsync<LlmException>(() => Create(new FakeRunner([], exitCode: 2, "error: unexpected argument")).CompleteAsync(request));
        Assert.Contains("unexpected argument", crashed.Text.English);

        await Assert.ThrowsAsync<LlmException>(() => Create(new FakeRunner(["""{"type":"turn.completed","usage":{}}"""])).CompleteAsync(request));
    }

    [Fact]
    public async Task StreamAsync_YieldsTheWholeAnswer()
    {
        var chunks = new List<string>();
        await foreach (var chunk in Create(new FakeRunner(Answer)).StreamAsync(new LlmRequest([LlmMessage.User("u")]) { JsonSchema = Schema }))
            chunks.Add(chunk);

        Assert.Equal(["""{"narration":"Bonjour"}"""], chunks);
    }

    [Fact]
    public async Task ListModelsAsync_ChecksTheCommand()
    {
        var runner = new FakeRunner(["codex-cli 0.80.0"]);

        Assert.Empty(await Create(runner).ListModelsAsync());
        Assert.Equal(["--version"], runner.Invocation!.Arguments);
        await Assert.ThrowsAsync<LlmException>(() => Create(new FakeRunner([], exitCode: 1, "boom")).ListModelsAsync());
    }

    [Fact]
    public void ResolveExecutable_RejectsAMissingCommand() =>
        Assert.Equal(LlmFailure.CannotRun, Assert.Throws<LlmException>(() => CodexProvider.ResolveExecutable("rpg-no-such-command-" + Guid.NewGuid().ToString("N"))).Failure);

    [Fact]
    public void Factory_CreatesTheCodexProvider() =>
        Assert.IsType<CodexProvider>(LlmProviderFactory.Create(
            new LlmProviderOptions { Kind = LlmPresets.Codex.Kind, BaseUrl = LlmPresets.Codex.BaseUrl }, new HttpClient()));
}
