using System.Text.Json;
using Rpg.AI;
using Rpg.Game.GameMaster;
using Rpg.Game.Story;
using Rpg.Localization;

namespace Rpg.Game.Tests;

public class PromptBudgetTests
{
    private static readonly FakeRules Rules = new();

    private static GameSession NewSession() =>
        GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.English, seed: 7);

    private static string Gm(string narration) => JsonSerializer.Serialize(new { narration, actions = Array.Empty<object>() });

    private static int Characters(LlmRequest request) => request.Messages.Sum(m => m.Content.Length);

    /// <summary>A session whose story holds a long chronicle and a long current scene.</summary>
    private static GameSession LongSession()
    {
        var session = NewSession();
        session.Story.Chronicle = string.Join(" ", Enumerable.Repeat("Long ago the hero fought many battles.", 300));
        session.Story.ChronicledChapters = 3;
        // Below the scene's length limit (GameEngineOptions.MaxSceneEntries) with two more exchanges.
        for (int i = 0; i < 17; i++)
        {
            session.Story.CurrentScene.Transcript.Add(new TranscriptEntry(TranscriptRole.Player, $"Input {i}: " + new string('x', 1500)));
            session.Story.CurrentScene.Transcript.Add(new TranscriptEntry(TranscriptRole.GameMaster, Gm($"Answer {i}: " + new string('y', 1500))));
        }
        return session;
    }

    [Fact]
    public async Task UnknownContext_SendsTheWholePrompt()
    {
        var provider = new ScriptedProvider([Gm("Go on.")]);
        var engine = new GameEngine(LongSession(), Rules, provider);

        await engine.PlayAsync("I wait.");

        var request = Assert.Single(provider.Requests);
        Assert.Contains("Long ago the hero", request.Messages[0].Content);
        Assert.Contains("Input 0:", string.Concat(request.Messages.Select(m => m.Content)));
        Assert.Empty(engine.Session.Log.OfType<PromptTrimmed>());
    }

    [Fact]
    public async Task KnownContext_CutsTheLeastUsefulSectionsFirst()
    {
        var provider = new ScriptedProvider([Gm("Go on.")]) { ContextTokens = 16_000 };
        var engine = new GameEngine(LongSession(), Rules, provider, options: new GameEngineOptions { GmMaxTokens = 1000 });

        await engine.PlayAsync("I wait.");

        var request = Assert.Single(provider.Requests);
        var budget = new PromptBudget(16_000, 1000);
        Assert.True(Characters(request) <= budget.Characters + 500, $"{Characters(request)} > {budget.Characters}");
        // The chronicle goes before the scene's exchanges, the latest of which stay.
        Assert.DoesNotContain("Long ago the hero", request.Messages[0].Content);
        var trimmed = Assert.Single(engine.Session.Log.OfType<PromptTrimmed>());
        Assert.Equal([PromptBudget.Chronicle, PromptBudget.Transcript], trimmed.Sections);
        Assert.True(trimmed.Entries > 0);
        var conversation = string.Concat(request.Messages.Skip(1).Select(m => m.Content));
        Assert.DoesNotContain("Input 0:", conversation);
        Assert.Contains("Input 16:", conversation);
        Assert.Contains("I wait.", conversation);
        Assert.Contains("left out", request.Messages[1].Content);
        Assert.Equal(LlmRole.User, request.Messages[1].Role);
    }

    [Fact]
    public async Task ContextOption_OverridesTheModel()
    {
        var provider = new ScriptedProvider([Gm("Go on.")]) { ContextTokens = 1_000_000 };
        var engine = new GameEngine(LongSession(), Rules, provider, options: new GameEngineOptions { ContextTokens = 16_000, GmMaxTokens = 1000 });

        await engine.PlayAsync("I wait.");

        Assert.Single(engine.Session.Log.OfType<PromptTrimmed>());
    }

    [Fact]
    public async Task PromptCutByTheServer_IsLoggedAndTold_ThenTheNextPromptsFit()
    {
        // The server read 4,000 tokens of a much longer prompt (LM Studio's silent cut).
        var provider = new ScriptedProvider([Gm("Go on."), Gm("Still here.")]) { PromptTokens = _ => 4_000 };
        var engine = new GameEngine(LongSession(), Rules, provider, options: new GameEngineOptions { GmMaxTokens = 1000 });

        var outcome = await engine.PlayAsync("I wait.");

        var truncated = Assert.Single(engine.Session.Log.OfType<PromptTruncated>());
        Assert.Equal(4_000, truncated.Read);
        Assert.Contains(outcome.Outputs, o => o.Kind == GameOutputKind.Warning && o.Text.English.Contains("cut the GM's prompt"));

        // The context is now known (what the server read + the answer): the next prompt is shortened.
        await engine.PlayAsync("I wait more.");
        Assert.Single(engine.Session.Log.OfType<PromptTrimmed>());
        Assert.True(Characters(provider.Requests[1]) < Characters(provider.Requests[0]));
    }

    [Fact]
    public void Observe_MeasuresCharactersPerToken()
    {
        var budget = new PromptBudget(10_000, 1000);
        Assert.False(budget.Observe(40_000, 8_000));
        Assert.Equal(5.0, budget.CharactersPerToken);
        Assert.False(budget.Observe(30_000, 9_000));
        Assert.Equal(30_000 / 9_000.0, budget.CharactersPerToken, 3);
        // Read much shorter than sent: cut.
        Assert.True(budget.Observe(90_000, 9_000));
        Assert.Equal(10_000, budget.ContextTokens);
    }

    [Fact]
    public void SystemPrompt_IsTheSameInParts()
    {
        var session = LongSession();
        var character = Rules.LoadCharacter(session.Character);
        var parts = GmPrompts.SystemParts(session, Rules, character, Rules.Actions(Language.English));
        Assert.Equal(GmPrompts.System(session, Rules, character, Rules.Actions(Language.English)), parts.Text().TrimEnd());
        Assert.Contains(PromptBudget.Chronicle, parts.Sections);
        Assert.DoesNotContain("Long ago", parts.Text([PromptBudget.Chronicle]));
    }
}
