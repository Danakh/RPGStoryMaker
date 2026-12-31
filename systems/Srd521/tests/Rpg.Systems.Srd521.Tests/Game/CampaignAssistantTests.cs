using Rpg.AI;
using Rpg.Game;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>An open campaign written step by step (<see cref="CampaignAssistant"/>), in the SRD's world and with its generic quests.</summary>
public sealed class CampaignAssistantTests
{
    private static readonly Srd521GameRules Rules = Srd521GameRules.Instance;

    internal const string Concept = """
        { "title": "The Salt Road", "summary": "Someone taxes the road, and it is not the council.", "hook": "The hero comes to town with a cart nobody paid for.",
          "background": "The council itself hired the riders.", "hub": "highcairn", "guild": "adventurers-guild", "life": "Market days and gossip.", "level": 1, "partySize": 2 }
        """;
    internal const string Powers = """
        { "factions": [ { "id": "salt-riders", "name": "The Salt Riders", "description": "Masked riders who tax the road.", "secret": "They serve the council.",
          "threat": { "name": "Own the road", "days": 4, "failures": 20, "steps": [ "A toll is asked.", "A cart burns.", "The road is theirs." ],
            "effects": [ { "step": 2, "rumor": "a cart burned on the salt road." } ] } } ] }
        """;
    internal const string Standings = """
        { "standings": [ { "id": "trust", "name": "Trust", "levels": [ { "at": 0, "name": "stranger" }, { "at": 3, "name": "friend" }, { "at": 6, "name": "protector" } ] } ],
          "pursuits": [ { "faction": "salt-riders", "standing": "trust" } ] }
        """;
    internal const string Goals = """
        { "goals": [ { "id": "free-road", "final": true, "title": "Free the road", "summary": "Nobody pays to walk home.", "when": [ { "standing": "trust", "min": 6 } ],
          "epilogue": "The carts roll again.", "setbacks": [ { "when": [ { "threat": "salt-riders", "min": 3 } ], "text": "The road is theirs.", "require": [ { "measure": "level", "min": 4 } ] } ] } ] }
        """;
    internal const string Companions = """{ "firstCompanion": { "from": "nobody" } }""";
    internal const string Events = """
        { "events": [ { "id": "the-toll", "title": "The Toll", "due": true, "repeatDays": 8, "when": [ { "standing": "trust", "min": 3 } ],
            "steps": [ { "id": "asked", "moments": [ "town" ], "text": "A carter weeps at the gate.", "outcomes": [ { "label": "the hero hears them out", "imposed": { "days": 8 },
              "generic": { "frame": "theft", "background": "The riders took it.", "onSuccess": [ { "threat": "salt-riders", "add": -1 } ], "onFailure": [ { "standing": "trust", "add": -1 } ] } } ] } ] } ] }
        """;
    internal const string Quests = """
        { "briefs": [ { "brief": { "id": "burned-cart", "title": "The Burned Cart", "giver": { "name": "Mara Quill", "description": "A tired carter." }, "place": { "name": "The Black Bend", "description": "Wheel ruts and ashes." },
              "truth": "The riders wear the council's boots.", "objective": "Bring back the cart's strongbox.", "summary": "Mara Quill asks for help on the salt road. Nobody else dares." }, "onSuccess": [ { "standing": "trust", "add": 1 } ] },
            { "brief": { "id": "missing-clerk", "title": "The Missing Clerk", "giver": { "name": "Tobin Ash", "description": "A tired scribe." }, "place": { "name": "The Toll House", "description": "Wheel ruts and ashes." },
              "truth": "The riders wear the council's boots.", "objective": "Find the clerk who kept the toll book.", "summary": "Tobin Ash asks for help on the salt road. Nobody else dares." }, "onSuccess": [ { "standing": "trust", "add": 1 } ] },
            { "brief": { "id": "riders-camp", "title": "The Riders' Camp", "giver": { "name": "Sela Voss", "description": "A tired drover." }, "place": { "name": "The Salt Hollow", "description": "Wheel ruts and ashes." },
              "truth": "The riders wear the council's boots.", "objective": "Learn who pays the riders.", "summary": "Sela Voss asks for help on the salt road. Nobody else dares." }, "when": [ { "quest": "missing-clerk" } ], "onSuccess": [ { "standing": "trust", "add": 1 } ] } ],
          "frames": [ { "frame": "escort", "background": "The riders watch the road.", "onSuccess": [ { "standing": "trust", "add": 1 } ] },
                      { "frame": "beast", "onSuccess": [ { "standing": "trust", "add": 1 } ] } ] }
        """;

    private static readonly (CampaignStep Step, string Json)[] Written =
        [(CampaignStep.Concept, Concept), (CampaignStep.Powers, Powers), (CampaignStep.Standings, Standings), (CampaignStep.Goals, Goals), (CampaignStep.Companions, Companions), (CampaignStep.Events, Events), (CampaignStep.Quests, Quests)];

    private static (SettingLibrary Library, CampaignDrafts Drafts, CampaignDraft Draft) New()
    {
        var store = new MemoryDocumentStore();
        var library = new SettingLibrary(Rules, store);
        var drafts = new CampaignDrafts(store);
        return (library, drafts, drafts.Create("sunreach-lands", Language.English, library));
    }

    private static CampaignDraft Through(CampaignDraft draft, CampaignStep last, SettingLibrary library)
    {
        foreach (var (step, json) in Written.Where(w => w.Step <= last))
        {
            var result = CampaignAssistant.Write(draft, step, json, Rules, library);
            Assert.Empty(result.Errors);
            draft = result.Draft;
        }
        return draft;
    }

    [Fact]
    public void StepByStep_TheCampaignIsWritten_ThenPlayed()
    {
        var (library, drafts, draft) = New();
        draft = Through(draft, CampaignStep.Quests, library);
        drafts.Save(draft);
        Assert.Null(drafts.Find(draft.Id).Next);

        var import = CampaignAssistant.Finish(drafts.Find(draft.Id), Rules, library);
        Assert.Empty(import.Errors);
        ContentAuthoring.Save(import, library);

        var campaign = library.FindCampaign("the-salt-road");
        Assert.Equal("trust", campaign.Factions.Single().Threat!.DrivenBy);
        Assert.Equal(["story-events", "threats"], campaign.Options);
        Assert.Equal(["burned-cart", "missing-clerk", "riders-camp"], campaign.Briefs().Select(b => b.Id));
        var (setting, start) = library.Setup(null, campaign.Id, null);
        var session = GameSession.Create("g", "G", Rules, Rules.CreateCharacter(Pregenerated.OfClass("rogue")!), Language.English, 1, adventure: start, setting: setting);
        Assert.True(session.Options.Threats);
        Assert.Equal("stranger", session.World.Standings.Single().Level);
    }

    [Fact]
    public void AStep_IsCheckedAlone_AgainstTheOnesBefore()
    {
        var (library, _, draft) = New();
        Assert.Throws<LocalizedException>(() => CampaignAssistant.Write(draft, CampaignStep.Goals, Goals, Rules, library));

        var refused = CampaignAssistant.Write(draft, CampaignStep.Concept, Concept.Replace("\"hub\": \"highcairn\"", "\"hub\": \"nowhere\""), Rules, library);
        Assert.Contains(refused.Errors, e => e.Contains("nowhere"));
        Assert.Same(draft, refused.Draft);

        draft = Through(draft, CampaignStep.Companions, library);
        // A standing written again under another name: the goals step is the one to go over, not the powers.
        var renamed = CampaignAssistant.Write(draft, CampaignStep.Standings, Standings.Replace("\"trust\"", "\"fame\""), Rules, library);
        Assert.True(renamed.Accepted);
        Assert.Empty(CampaignSteps.Problems(renamed.Draft, CampaignStep.Powers, Rules, library));
        Assert.Contains(CampaignSteps.Problems(renamed.Draft, CampaignStep.Goals, Rules, library), e => e.Contains("unknown standing \"trust\""));
        Assert.Throws<LocalizedException>(() => CampaignAssistant.Finish(renamed.Draft, Rules, library));
    }

    [Fact]
    public void EveryStanding_NeedsASourceAndAConsequence_AndTheFinalGoalStaysPossible()
    {
        var (library, _, draft) = New();
        var companions = Through(draft, CampaignStep.Companions, library);
        draft = Through(draft, CampaignStep.Events, library);
        var noSource = CampaignAssistant.Write(draft, CampaignStep.Quests, Quests.Replace("{ \"standing\": \"trust\", \"add\": 1 }", ""), Rules, library);
        Assert.Contains(noSource.Errors, e => e.Contains("Nothing raises the standing \"trust\""));
        Assert.Contains(noSource.Errors, e => e.Contains("can only raise it by 0"));

        // Neither the goals, the pursuit nor an event read a second standing.
        var idle = Standings.Replace("} ],\n  \"pursuits\"", "}, { \"id\": \"fear\", \"name\": \"Fear\", \"levels\": [ { \"at\": 0, \"name\": \"a\" }, { \"at\": 2, \"name\": \"b\" } ] } ],\n  \"pursuits\"");
        Assert.NotEqual(Standings, idle);
        var two = CampaignAssistant.Write(companions, CampaignStep.Standings, idle, Rules, library).Draft;
        two = CampaignAssistant.Write(two, CampaignStep.Events, Events, Rules, library).Draft;
        Assert.Contains(CampaignAssistant.Write(two, CampaignStep.Quests, Quests, Rules, library).Errors, e => e.Contains("Nothing depends on the standing \"fear\""));

        Assert.Empty(CampaignCoherence.Problems(Rules.Campaigns.Single(c => c.Id == "highcairn-guild")));
    }

    [Fact]
    public void TheCampaignsOwnQuests_AreEnough_AndNoneWaitsForever()
    {
        var (library, _, draft) = New();
        draft = Through(draft, CampaignStep.Events, library);
        Assert.Contains(CampaignAssistant.Write(draft, CampaignStep.Quests, """{ "briefs": [] }""", Rules, library).Errors, e => e.Contains("at least 3 quests of its own"));
        var waits = CampaignAssistant.Write(draft, CampaignStep.Quests, Quests.Replace("\"quest\": \"missing-clerk\"", "\"quest\": \"riders-camp\""), Rules, library);
        Assert.Contains(waits.Errors, e => e.Contains("\"riders-camp\" is never posted"));
        // Their titles and truths are for the game to tell.
        var campaign = CampaignSteps.Assemble(Through(draft, CampaignStep.Quests, library), Rules, library)!;
        var outline = Assert.Single(CampaignSteps.Outline(campaign, CampaignStep.Quests, new ResolvedSetting(library.FindWorld("sunreach-lands"), campaign))).English;
        Assert.Contains("own: 3", outline);
        Assert.DoesNotContain("Clerk", outline);
    }

    /// <summary>Whoever joins is there, and their event gives a companion: what a model forgets to write is set right, not sent back.</summary>
    [Fact]
    public void ACompanionsEvent_IsSetRight()
    {
        var (library, _, draft) = New();
        draft = Through(draft, CampaignStep.Goals, library);
        const string companions = """
            { "firstCompanion": { "from": "events", "within": 2 },
              "npcs": [ { "id": "fersa", "name": "Fersa Cobb", "description": "A drover with a limp.", "attitude": "friendly", "recruit": { "class": "Fighter", "terms": "She wants the road safe." } } ],
              "events": [ { "id": "the-drover", "title": "The Drover", "steps": [ { "id": "asked", "moments": [ "town" ], "text": "Fersa asks for company.",
                "outcomes": [ { "label": "the hero takes her along", "joins": "fersa" } ] } ] } ] }
            """;
        Assert.Contains(CampaignAssistant.Write(draft, CampaignStep.Companions, companions, Rules, library).Errors, e => e.Contains("is not an NPC of the step"));
        var written = CampaignAssistant.Write(draft, CampaignStep.Companions, companions, Rules, library, StepAuthor.Model);
        Assert.Empty(written.Errors);
        var joined = CampaignSteps.Assemble(written.Draft, Rules, library)!.Events.Single();
        Assert.Equal((EventPurpose.Companion, "fersa"), (joined.Purpose, joined.Steps[0].Npcs.Single()));
    }

    /// <summary>The same id twice is an error sent back, not a crash.</summary>
    [Fact]
    public void AnIdWrittenTwice_IsSentBack()
    {
        var (library, _, draft) = New();
        draft = Through(draft, CampaignStep.Companions, library);
        var events = System.Text.Json.Nodes.JsonNode.Parse(Events)!;
        events["events"]!.AsArray().Add(events["events"]![0]!.DeepClone());
        Assert.Contains(CampaignAssistant.Write(draft, CampaignStep.Events, events.ToJsonString(), Rules, library).Errors, e => e.Contains("duplicate event id \"the-toll\""));
    }

    /// <summary>Room is left for the answer and a correction in the 32k a local model is loaded with (about 3.5 characters per token).</summary>
    [Fact]
    public void EveryStep_FitsALocalModel()
    {
        var (library, _, draft) = New();
        draft = Through(draft, CampaignStep.Quests, library);
        Assert.All(CampaignSteps.All, s => Assert.InRange(CampaignAssistant.Prompt(draft, s, null, Rules, library).Length, 1, 80_000));

        // As talkative as Qwen4 was: eight events of six steps. The quests come after them all, and an answer sent back needs as much room again.
        var events = System.Text.Json.Nodes.JsonNode.Parse(Events)!;
        var list = events["events"]!.AsArray();
        var steps = Enumerable.Range(0, 6).Select(i => $$"""{ "id": "s{{i}}", "moments": [ "town" ], "text": "Step {{i}}. {{new string('x', 400)}}", "outcomes": [ { "label": "{{new string('l', 50)}}", "input": "{{new string('i', 50)}}"{{(i < 5 ? $", \"next\": \"s{i + 1}\"" : "")}} } ] }""");
        for (int i = 0; i < 8; i++)
            list.Add(System.Text.Json.Nodes.JsonNode.Parse($$"""{ "id": "e{{i}}", "title": "E{{i}}", "steps": [ {{string.Join(", ", steps)}} ] }"""));
        var written = CampaignAssistant.Write(draft, CampaignStep.Events, events.ToJsonString(), Rules, library);
        Assert.Empty(written.Errors);
        var prompt = CampaignAssistant.Prompt(written.Draft, CampaignStep.Quests, null, Rules, library);
        Assert.InRange(prompt.Length, 1, 80_000);
        Assert.Contains("\"e7\"", prompt);
        Assert.Contains("Step 0.", prompt);
        Assert.DoesNotContain("Step 1.", prompt);
    }

    /// <summary>Cut short for lack of room (Qwen4, 2026-12-31), an answer is asked for again without being sent back.</summary>
    [Fact]
    public async Task AnAnswerCutShort_IsAskedForAgain_Shorter()
    {
        var (library, _, draft) = New();
        draft = Through(draft, CampaignStep.Events, library);
        var model = new CutModel(new(Quests[..200], "length", null), new(Quests.Replace("\"add\": 1", "\"add\": 1 }, { \"standing\": \"trust\", \"add\": 0"), "stop", null));
        var result = await CampaignAssistant.GenerateAsync(model, draft, CampaignStep.Quests, null, Rules, library);
        // Its effects that add nothing are left out.
        Assert.Empty(result.Errors);
        Assert.DoesNotContain("\"add\": 0", result.Draft.Find(CampaignStep.Quests)!.Json);
        Assert.Equal(2, result.Attempts);
        Assert.Contains("cut short", Assert.Single(model.Requests[1].Messages).Content);

        var never = new CutModel([.. Enumerable.Repeat(new LlmResponse("{", "length", null), 3)]);
        Assert.Contains("cut short", Assert.Single((await CampaignAssistant.GenerateAsync(never, draft, CampaignStep.Quests, null, Rules, library)).Errors));
    }

    /// <summary>What the campaign lacks is known before its quests are written, and an id that is no slug is made one, wherever it is named.</summary>
    [Fact]
    public void WhatIsMissing_IsSaidAtOnce_AndABriefsId_IsMadeASlug()
    {
        var (library, _, draft) = New();
        draft = Through(draft, CampaignStep.Events, library);
        Assert.Contains("Nothing raises the standing \"trust\"", CampaignAssistant.Prompt(draft, CampaignStep.Quests, null, Rules, library));
        var written = CampaignAssistant.Write(draft, CampaignStep.Quests, Quests.Replace("missing-clerk", "The Clerk's Book"), Rules, library, StepAuthor.Model);
        Assert.Empty(written.Errors);
        var briefs = CampaignSteps.Assemble(written.Draft, Rules, library)!.OpenWorld!.Generic!.Briefs;
        Assert.Equal(["burned-cart", "the-clerks-book", "riders-camp"], briefs.Select(b => b.Brief!.Id));
        Assert.Contains(briefs, b => b.When.Any(c => c.Quest is { } quest && briefs.Any(other => other.Brief!.Id == quest)));
    }

    /// <summary>One slip among many quests: only what changes is asked for, and the rest is kept as it was. Then, if need be, the whole step.</summary>
    [Fact]
    public async Task ASlipInALongStep_IsCorrectedAlone()
    {
        var (library, _, draft) = New();
        draft = Through(draft, CampaignStep.Events, library);
        var quests = System.Text.Json.Nodes.JsonNode.Parse(Quests)!;
        var slip = quests["briefs"]![0]!.DeepClone();
        slip["onSuccess"]![0]!["standing"] = "nobody";
        var wrong = quests.DeepClone();
        wrong["briefs"]![0] = slip.DeepClone();
        var right = quests["briefs"]![0]!.ToJsonString();
        LlmResponse Said(string text) => new(text, "stop", null);

        var model = new CutModel(Said(wrong.ToJsonString()), Said($$"""{ "briefs": [ {{right}} ], "frames": [] }"""));
        var result = await CampaignAssistant.GenerateAsync(model, draft, CampaignStep.Quests, null, Rules, library);
        Assert.Empty(result.Errors);
        Assert.Contains("holding only the one or few elements to change", model.Requests[1].Messages[^1].Content);
        var generic = CampaignSteps.Assemble(result.Draft, Rules, library)!.OpenWorld!.Generic!;
        Assert.Equal(["burned-cart", "missing-clerk", "riders-camp"], generic.Briefs.Select(b => b.Brief!.Id));
        Assert.Equal(["escort", "beast"], generic.Frames.Select(f => f.Frame));

        var stubborn = new CutModel(Said(wrong.ToJsonString()), Said($$"""{ "briefs": [ {{slip.ToJsonString()}} ] }"""), Said(Quests));
        Assert.Empty((await CampaignAssistant.GenerateAsync(stubborn, draft, CampaignStep.Quests, null, Rules, library)).Errors);
        Assert.Contains("missing-clerk", stubborn.Requests[2].Messages[1].Content);
        Assert.Contains("complete corrected file", stubborn.Requests[2].Messages[^1].Content);
    }

    private sealed class CutModel(params LlmResponse[] answers) : ILlmProvider
    {
        public List<LlmRequest> Requests { get; } = [];

        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(answers[Requests.Count - 1]);
        }

        public IAsyncEnumerable<string> StreamAsync(LlmRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    /// <summary>What Qwen4 got wrong (2026-12-31): a town named and never written, and a field it had no use for left empty.</summary>
    [Fact]
    public void AMissingTown_IsExplained_AndAnEmptyField_IsOneNotWritten()
    {
        var (library, _, draft) = New();
        var hub = System.Text.Json.Nodes.JsonNode.Parse(Concept)!["hub"]!.GetValue<string>();
        var unknown = CampaignAssistant.Write(draft, CampaignStep.Concept, Concept.Replace($"\"{hub}\"", "\"brackwell\""), Rules, library);
        Assert.Contains(unknown.Errors, e => e.Contains("\"brackwell\"") && e.Contains("in full in \"locations\""));

        draft = Through(draft, CampaignStep.Standings, library);
        var goals = System.Text.Json.Nodes.JsonNode.Parse(Goals)!;
        goals["goals"]![0]!["quest"] = "";
        Assert.Empty(CampaignAssistant.Write(draft, CampaignStep.Goals, goals.ToJsonString(), Rules, library).Errors);
        // A model's epilogue on a milestone is left out rather than sent back; the player's own is not dropped without a word.
        var milestone = System.Text.Json.Nodes.JsonNode.Parse(Goals)!;
        var first = milestone["goals"]![0]!.DeepClone();
        (first["id"], first["final"], first["epilogue"]) = ("milestone", false, "Told halfway.");
        milestone["goals"]!.AsArray().Add(first);
        var written = CampaignAssistant.Write(draft, CampaignStep.Goals, milestone.ToJsonString(), Rules, library, StepAuthor.Model);
        Assert.Empty(written.Errors);
        Assert.DoesNotContain("Told halfway", written.Draft.Find(CampaignStep.Goals)!.Json);
        Assert.Contains(CampaignAssistant.Write(draft, CampaignStep.Goals, milestone.ToJsonString(), Rules, library).Errors, e => e.Contains("has an \"epilogue\""));
        // One that is needed is named.
        goals["goals"]![0]!["title"] = " ";
        Assert.Contains(CampaignAssistant.Write(draft, CampaignStep.Goals, goals.ToJsonString(), Rules, library).Errors, e => e.Contains("title"));
    }

    /// <summary>A draft begun before the quests had a step of their own is still read: they are left to write.</summary>
    [Fact]
    public void AnOlderDraft_HasItsQuestsLeftToWrite()
    {
        var (library, drafts, draft) = New();
        draft = Through(draft, CampaignStep.Events, library);
        var events = draft.Find(CampaignStep.Events)!;
        drafts.Save(draft.With(events with { Json = events.Json.TrimEnd()[..^1] + """, "frames": [ { "frame": "escort" } ] }""" }));
        var read = drafts.Find(draft.Id);
        Assert.Equal(CampaignStep.Quests, read.Next);
        Assert.Empty(CampaignSteps.Problems(read, CampaignStep.Events, Rules, library));
    }

    [Fact]
    public async Task TheModel_WritesAStep_ItsErrorsSentBack_AndNothingItHidesIsOutlined()
    {
        var (library, _, draft) = New();
        draft = Through(draft, CampaignStep.Concept, library);
        var model = new ScriptedProvider([Powers.Replace("\"step\": 2", "\"step\": 9"), $"```json\n{Powers}\n```"]);
        var result = await CampaignAssistant.GenerateAsync(model, draft, CampaignStep.Powers, "Riders on the road", Rules, library);

        Assert.True(result.Accepted, string.Join("\n", result.Errors));
        Assert.Equal((2, StepAuthor.Model), (result.Attempts, result.Draft.Find(CampaignStep.Powers)!.Author));
        var prompt = model.Requests[0].Messages.Single().Content;
        Assert.Contains("Riders on the road", prompt);
        Assert.Contains("The Salt Road", prompt);
        Assert.Contains("effects of step 9", model.Requests[1].Messages[^1].Content);

        var campaign = CampaignSteps.Assemble(result.Draft, Rules, library)!;
        var outline = string.Join("\n", CampaignSteps.Outline(campaign, CampaignStep.Concept, new ResolvedSetting(library.FindWorld("sunreach-lands"), campaign))
            .Concat(CampaignSteps.Outline(campaign, CampaignStep.Powers, new ResolvedSetting(library.FindWorld("sunreach-lands"), campaign))).Select(t => t.English));
        Assert.Contains("Highcairn", outline);
        Assert.DoesNotContain("council itself", outline);
        Assert.DoesNotContain("Salt Riders", outline);
    }

    [Fact]
    public async Task TheModel_OffersIdeas_ToChooseFrom()
    {
        var (library, _, draft) = New();
        var model = new ScriptedProvider(["""{ "ideas": [ { "title": "Salt", "pitch": "A road." }, { "title": "Smoke", "pitch": "A fire." } ] }""", "no idea"]);
        Assert.Equal(["Salt", "Smoke"], (await CampaignAssistant.IdeasAsync(model, draft, CampaignStep.Concept, null, Rules, library)).Select(i => i.Title));
        Assert.Empty(await CampaignAssistant.IdeasAsync(model, draft, CampaignStep.Concept, null, Rules, library));
    }

    [Fact]
    public void EveryStep_HasASchemaAndAPrompt_InBothLanguages()
    {
        var (library, _, draft) = New();
        foreach (var (step, _) in Written)
        {
            var before = step == CampaignStep.Concept ? draft : Through(draft, step - 1, library);
            Assert.NotEmpty(CampaignAssistant.Schema(step, Rules)["properties"]!.AsObject());
            Assert.Contains(CampaignSteps.Name(step).English, CampaignAssistant.Prompt(before, step, null, Rules, library));
            Assert.Contains(CampaignSteps.Name(step).French, CampaignAssistant.Prompt(before with { Language = Language.French }, step, null, Rules, library));
        }
    }
}
