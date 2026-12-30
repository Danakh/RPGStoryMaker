using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.AutoPlay;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>Tasks of an adventure (<see cref="AdventureTasks"/>): in the order the player likes, or one way among several, counted by the engine.</summary>
public class AdventureTaskTests
{
    private static string Text(string text) => $$"""{ "fr": "{{text}} (fr)", "en": "{{text}}" }""";

    private static string Scene(string id, string title, string? task, string exits, string rewards = "") => $$"""
        { "id": "{{id}}", "title": {{Text(title)}}, "goal": {{Text("Goal of " + id)}}, "notes": {{Text("Notes of " + id)}},
          {{(task is null ? "" : $"\"task\": \"{task}\",")}} "plannedRewards": [{{rewards}}], "exits": [{{exits}}] }
        """;

    private static string Exit(string scene, string? needs = null) => $$"""{ "scene": "{{scene}}", "when": {{Text("Heads for " + scene)}}{{(needs is null ? "" : $", \"needs\": {needs}")}} }""";

    private static string Reward(string label, int gold = 0) => $$"""{ "label": {{Text(label)}}, "grants": [{{(gold == 0 ? "" : $"{{ \"type\": \"gain_gold\", \"amount\": {gold} }}")}}], "achieves": true }""";

    private static Adventure Make(string tasks, params string[] scenes) => Adventure.Parse($$"""
        { "id": "tasks", "title": {{Text("The Bells")}}, "summary": {{Text("Bells.")}}, "hook": {{Text("Find the bells.")}}, "background": {{Text("Secret.")}},
          "quest": { "title": {{Text("The Bells")}}, "goal": {{Text("Find them.")}} }, "tasks": [{{tasks}}], "scenes": [{{string.Join(",", scenes)}}] }
        """);

    private static string Task(string id, string title, string? choice = null) => $$"""{ "id": "{{id}}", "title": {{Text(title)}}{{(choice is null ? "" : $", \"choice\": \"{choice}\"")}} }""";

    /// <summary>Three bells in three places (the last takes two scenes), then back.</summary>
    private static readonly Adventure Bells = Make(
        $"{Task("mill", "Find the mill bell")}, {Task("well", "Find the well bell")}, {Task("tower", "Find the tower bell")}",
        Scene("start", "Village", null, $"{Exit("mill")}, {Exit("well")}, {Exit("tower")}"),
        Scene("mill", "Mill", "mill", $"{Exit("well")}, {Exit("tower")}, {Exit("end", "{}")}", Reward("Mill bell taken", 5)),
        Scene("well", "Well", "well", $"{Exit("mill")}, {Exit("tower")}, {Exit("end", "{}")}", Reward("Well bell taken")),
        Scene("tower", "Tower", "tower", $"{Exit("roof")}, {Exit("mill")}, {Exit("well")}"),
        Scene("roof", "Roof", "tower", $"{Exit("mill")}, {Exit("well")}, {Exit("end", "{}")}", Reward("Tower bell taken")),
        Scene("end", "Return", null, "", """{ "label": { "fr": "Payé", "en": "Paid" }, "grants": [{ "type": "gain_gold", "amount": 30 }] }"""));

    /// <summary>Two ways into the same manor.</summary>
    private static readonly Adventure Ways = Make(
        $"{Task("guile", "Talk your way in", "in")}, {Task("force", "Break in", "in")}",
        Scene("start", "Gate", null, $"{Exit("guile")}, {Exit("force")}"),
        Scene("guile", "Parlor", "guile", $"{Exit("force")}, {Exit("end", "{}")}", Reward("Invited in")),
        Scene("force", "Cellar", "force", $"{Exit("guile")}, {Exit("end", "{}")}", Reward("Broken in")),
        Scene("end", "Manor", null, ""));

    private static readonly FakeRules Rules = new() { Adventures = [Bells, Ways], WithXp = true };

    private static GameSession NewSession(Adventure adventure) => GameSession.Create("test", "Test", Rules,
        Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.English, seed: 7, adventure: adventure);

    private static string Gm(string scene, string narration, params string[] rewards) =>
        JsonSerializer.Serialize(new { scene, narration, actions = Array.Empty<object>(), rewards });

    private static IReadOnlyList<string>? Scenes(GameEngine engine) => AdventureActions.SceneChoices(engine.Adventure!, engine.Session.Adventure!, Language.English);

    [Fact]
    public void Samples_AreValid()
    {
        Assert.Empty(Bells.Validate(Rules));
        Assert.Empty(Ways.Validate(Rules));
    }

    [Fact]
    public void Validation_FindsWhatWouldLeaveThePlayerStuck()
    {
        AdventureScene Change(string id, Func<AdventureScene, AdventureScene> change) => change(Bells.FindScene(id)!);
        IReadOnlyList<string> Errors(params AdventureScene[] changed) =>
            (Bells with { Scenes = [.. Bells.Scenes.Select(s => changed.FirstOrDefault(c => c.Id == s.Id) ?? s)] }).Validate(Rules);

        // The well done last: no way back to the village.
        Assert.Contains(Errors(Change("well", s => s with { Exits = [.. s.Exits.Where(e => e.Scene != "end")] })), e => e.Contains("tasks/well: no way to the end of the adventure from there once"));
        Assert.Contains(Errors(Change("mill", s => s with { PlannedRewards = [] })), e => e.Contains("the task \"mill\" needs a planned reward"));
        Assert.Contains(Errors(Change("mill", s => s with { Task = "barn" })), e => e.Contains("unknown task \"barn\""));
        Assert.Contains(Errors(Change("mill", s => s with { Exits = [.. s.Exits, new("end", LocalizedText.Invariant("x"), new(["barn"], 2))] })), e => e.Contains("needs the unknown task \"barn\""));
        Assert.Contains(Errors(Change("end", s => s with { Task = "mill" })), e => e.Contains("a final scene belongs to no task"));
        Assert.Contains((Ways with { Tasks = [Ways.Tasks[0], Ways.Tasks[1] with { Choice = "other" }] }).Validate(Rules), e => e.Contains("the only one of the choice"));
    }

    [Fact]
    public async Task Tasks_AreDoneInAnyOrder_AndTheEndOpensOnceAllAre()
    {
        var provider = new ScriptedProvider([
            Gm("Village", "The village asks for its bells."),
            Gm("Well", "Off to the well."), "Summary.", Gm("Well", "A deep well."),
            // The bell and the departure in one answer.
            Gm("Mill", "You take the bell and leave for the mill.", "Well bell taken"), "Summary.", Gm("Mill", "An old mill."),
            Gm("Tower", "You take it too, then climb the tower.", "Mill bell taken"), "Summary.", Gm("Tower", "Stairs."),
            Gm("Roof", "Up the stairs."), "Summary.", Gm("Roof", "The last bell."),
            Gm("Return", "The last bell, and home.", "Tower bell taken"), "Summary.", Gm("Return", "Cheers."),
        ]);
        var engine = new GameEngine(NewSession(Bells), Rules, provider);
        await engine.StartAsync();
        Assert.Equal(["Village", "Mill", "Well", "Tower"], Scenes(engine));

        await engine.PlayAsync("I go to the well");
        // The end is not in sight: two others are left, whatever is done here.
        Assert.Equal(["Well", "Mill", "Tower"], Scenes(engine));
        var outcome = await engine.PlayAsync("I take the bell and go to the mill");
        Assert.Contains(outcome.Outputs, o => o.Text.English == "Task done: \"Find the well bell\". Left: \"Find the mill bell\", \"Find the tower bell\".");
        Assert.Equal(["Mill", "Tower"], Scenes(engine));
        var prompt = provider.Requests[^1].Messages[0].Content;
        Assert.Contains("- Find the well bell [done]", prompt);
        Assert.Contains("- Find the mill bell [being done here]", prompt);
        Assert.Contains("- Not open yet: \"Return\". Still to do: \"Find the mill bell\", \"Find the tower bell\".", prompt);

        await engine.PlayAsync("I take the bell and go to the tower");
        Assert.Equal(5, ((FakeCharacter)engine.Character).Current.Gold);
        Assert.Equal(["Tower", "Roof"], Scenes(engine));
        await engine.PlayAsync("I climb");
        // The last task: the way home is within reach of the answer that does it.
        Assert.Equal(["Roof", "Return"], Scenes(engine));
        await engine.PlayAsync("I take the bell and go home");
        Assert.Equal("end", engine.Session.Adventure!.SceneId);
        Assert.Equal([TaskState.Done, TaskState.Done, TaskState.Done], PlayerKnowledge.Journal(engine.Session).Quests.Single().Tasks.Select(t => t.State));
    }

    [Fact]
    public async Task LeavingATaskUndone_KeepsItForLater()
    {
        var provider = new ScriptedProvider([
            Gm("Village", "The village asks for its bells."),
            Gm("Mill", "Off to the mill."), "Summary.", Gm("Mill", "An old mill."),
            // Leaving it undone is asked about once, then allowed.
            Gm("Well", "You leave it for now."), Gm("Well", "You leave it for now."), "Summary.", Gm("Well", "A deep well."),
            Gm("Mill", "Back.", "Well bell taken"), "Summary.", Gm("Mill", "The mill again."),
        ]);
        var engine = new GameEngine(NewSession(Bells), Rules, provider);
        await engine.StartAsync();
        await engine.PlayAsync("To the mill");
        await engine.PlayAsync("Not now, to the well");
        Assert.Contains(provider.Requests, r => r.Messages[^1].Content.Contains("its task, \"Find the mill bell\", is not done"));
        Assert.DoesNotContain(engine.Session.Log, e => e is RewardsForgone);
        Assert.Contains("Mill", Scenes(engine)!);

        await engine.PlayAsync("I take the bell and go back to the mill");

        Assert.Equal("mill", engine.Session.Adventure!.SceneId);
        Assert.Contains("Mill bell taken", AdventureActions.RewardChoices(Bells, engine.Session.Adventure, Language.English)!);
    }

    [Fact]
    public async Task TheLastTask_MustBeNamed_BeforeTheEnd()
    {
        var session = NewSession(Bells);
        var progress = session.Adventure!;
        progress.SceneId = "well";
        progress.Rewarded.AddRange([AdventureProgress.RewardKey("mill", 0), AdventureProgress.RewardKey("roof", 0)]);
        var provider = new ScriptedProvider([Gm("Well", "A deep well."),
            Gm("Return", "You go home."), Gm("Return", "You go home."), Gm("Return", "You go home."), Gm("Well", "You go home."),
            Gm("Return", "You go home."), Gm("Return", "You go home.", "Well bell taken"), "Summary.", Gm("Return", "Cheers.")]);
        var engine = new GameEngine(session, Rules, provider, options: new GameEngineOptions { MaxCorrections = 2 });
        await engine.StartAsync();

        // Never named: sent back twice, then kept without the departure.
        await engine.PlayAsync("I go home");
        Assert.Contains("\"Return\" only opens once this scene's task is done", provider.Requests[2].Messages[^1].Content);
        Assert.Equal("well", engine.Session.Adventure!.SceneId);

        while (engine.Session.Adventure!.SceneId == "well" && provider.Requests.Count < 9)
            await engine.PlayAsync("I take the bell home");
        Assert.Equal("end", engine.Session.Adventure!.SceneId);
    }

    [Fact]
    public async Task OneWayAmongSeveral_ClosesTheOthers()
    {
        var provider = new ScriptedProvider([
            Gm("Gate", "The gate is shut."),
            Gm("Parlor", "In you go."), "Summary.", Gm("Parlor", "Tea is served."),
            Gm("Parlor", "You are welcome here.", "Invited in"),
            Gm("Manor", "On to the manor."), "Summary.", Gm("Manor", "The manor."),
        ]);
        var engine = new GameEngine(NewSession(Ways), Rules, provider);
        await engine.StartAsync();
        Assert.Contains("(one way among others: one is enough, it replaces \"Break in\")", provider.Requests[0].Messages[0].Content);
        await engine.PlayAsync("I ring");
        Assert.Equal(["Parlor", "Cellar", "Manor"], Scenes(engine));

        await engine.PlayAsync("I charm them");

        Assert.Equal(["Parlor", "Manor"], Scenes(engine));
        Assert.Equal([TaskState.Done, TaskState.Closed], PlayerKnowledge.Journal(engine.Session).Quests.Single().Tasks.Select(t => t.State));
        await engine.PlayAsync("I go in");
        Assert.Contains("3. Cellar [will not happen]", provider.Requests[^1].Messages[0].Content);
    }

    [Fact]
    public async Task AStalledTask_MayBeCountedAsDoneByThePlayer_ButNoClosedWayIsOffered()
    {
        var answers = new List<string> { Gm("Village", "Bells."), Gm("Mill", "Off."), "Summary.", Gm("Mill", "An old mill.") };
        answers.AddRange(Enumerable.Range(0, 12).Select(i => Gm("Mill", $"Something else happens, number {i}.")));
        answers.Add(JsonSerializer.Serialize(new { narration = "There it is." }));
        var engine = new GameEngine(NewSession(Bells), Rules, new ScriptedProvider(answers));
        await engine.StartAsync();
        await engine.PlayAsync("To the mill");
        for (int i = 0; i < 12; i++)
            await engine.PlayAsync($"I search, {i}");
        Assert.Equal(["task", "exit:well", "exit:tower"], engine.ProgressOptions.Select(o => o.Id));

        await engine.ForceProgressAsync("task");

        Assert.Contains("mill", AdventureTasks.Done(Bells, engine.Session.Adventure!));
        Assert.Equal(["exit:well", "exit:tower"], engine.ProgressOptions.Select(o => o.Id));
    }

    [Fact]
    public void SomeOfTheTasks_MayBeEnough()
    {
        var two = Bells with { Scenes = [.. Bells.Scenes.Select(s => s with { Exits = [.. s.Exits.Select(e => e.Needs is null ? e : e with { Needs = new(Count: 2) })] })] };
        Assert.Empty(two.Validate(Rules));
        var progress = AdventureProgress.Start(two);
        progress.SceneId = "mill";
        progress.Rewarded.Add(AdventureProgress.RewardKey("mill", 0));
        Assert.Contains("Still to do, by choice (1 of 2)", AdventureActions.Prompt(two, progress, Rules, Language.English));
        Assert.Contains("to do: \"Find the well bell\", \"Find the tower bell\", in the order", AdventureActions.Reminder(two, progress, Language.English));
        progress.Rewarded.Add(AdventureProgress.RewardKey("well", 0));
        Assert.Contains("still possible, if the player cares to: \"Find the tower bell\"", AdventureActions.Reminder(two, progress, Language.English));
        Assert.Contains(AdventureTasks.OpenExits(two, progress), e => e.Scene == "end");
        // The third may still be done.
        Assert.Contains(AdventureTasks.OpenExits(two, progress), e => e.Scene == "tower");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheWalkthrough_PlaysThemToTheEnd(bool ordered)
    {
        var adventure = ordered ? Bells : Ways;
        var games = new GameRepository(new Storage.MemoryDocumentStore());
        games.Save(NewSession(adventure));
        var gm = new WalkthroughGameMaster();
        var recorder = new AutoPlayRecorder(new AutoPlayReport { GameId = "test", Language = Language.English });
        var player = new AutoPlayer(() => gm.Engine = new GameEngine(games.Find("test"), Rules, gm), games.Save, new SuggestionPolicy(4), recorder,
            new AutoPlayerOptions { MaxConsecutiveFailures = 1, MaxInputs = 40 });
        var stop = await player.RunAsync();
        Assert.Equal(AutoPlayStopReason.Completed, stop.Reason);
        Assert.Equal(ordered ? ["start", "mill", "well", "tower", "roof", "end"] : ["start", "guile", "end"], gm.Engine!.Session.Adventure!.Visited);
    }
}
