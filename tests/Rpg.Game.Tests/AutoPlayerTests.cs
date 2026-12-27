using System.Text.Json;
using Rpg.AI;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.AutoPlay;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.Tests;

public class AutoPlayerTests
{
    private const string AdventureJson = """
        {
          "id": "auto-adventure",
          "title": { "fr": "La porte", "en": "The door" },
          "summary": { "fr": "Une porte.", "en": "A door." },
          "hook": { "fr": "Une porte close.", "en": "A closed door." },
          "background": { "fr": "Rien derrière.", "en": "Nothing behind." },
          "scenes": [
            { "id": "start", "title": { "fr": "Le départ", "en": "The start" }, "goal": { "fr": "Partir.", "en": "Leave." },
              "notes": { "fr": "Le chemin.", "en": "The path." },
              "exits": [ { "scene": "end", "when": { "fr": "Il arrive au bout.", "en": "They reach the end." } } ] },
            { "id": "end", "title": { "fr": "La fin", "en": "The end" }, "goal": { "fr": "Conclure.", "en": "Conclude." },
              "notes": { "fr": "Un coffre.", "en": "A chest." } }
          ]
        }
        """;

    private static readonly Adventure Door = Adventure.Parse(AdventureJson);
    private static readonly AutoRules Rules = new() { Adventures = [Door] };

    private static string Gm(string narration, object[]? actions = null, string? scene = null, string[]? remaining = null, string[]? suggestions = null) =>
        JsonSerializer.Serialize(new { narration, actions = actions ?? [], scene, remaining = remaining ?? [], suggestions = suggestions ?? [] });

    /// <summary>
    /// A model declining every request whose last player input holds <paramref name="declines"/>, and the call numbered
    /// <paramref name="declinesCall"/> (a safety classifier: <see cref="LlmFailure.Refused"/>); it answers the script otherwise.
    /// </summary>
    private sealed class DecliningProvider(ILlmProvider inner, string? declines, int? declinesCall = null) : ILlmProvider
    {
        private int _calls;

        public int Declined { get; private set; }

        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
        {
            _calls++;
            if (_calls == declinesCall
                || declines is not null && request.Messages.LastOrDefault(m => m.Role == LlmRole.User)?.Content.Contains(declines, StringComparison.OrdinalIgnoreCase) == true)
            {
                Declined++;
                throw new LlmException("Le modèle a refusé de répondre à cette demande (bio).",
                    "The model declined to answer this request (bio).", failure: LlmFailure.Refused);
            }
            return inner.CompleteAsync(request, cancellationToken);
        }

        public IAsyncEnumerable<string> StreamAsync(LlmRequest request, CancellationToken cancellationToken = default) =>
            inner.StreamAsync(request, cancellationToken);

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) =>
            inner.ListModelsAsync(cancellationToken);
    }

    /// <summary>A game saved in memory, played by an automatic player over a scripted GM.</summary>
    private sealed class Harness
    {
        private string _save;

        public Harness(IEnumerable<string> answers, Adventure? adventure = null, AutoPlayerOptions? options = null, IAutoPlayerPolicy? policy = null,
            string? companion = null, bool lights = false, string? declines = null, int? declinesCall = null)
        {
            var character = Rules.LoadCharacter(JsonSerializer.SerializeToElement(new AutoCharacter.State("Ana", Lights: lights)));
            IReadOnlyList<NewCompanion> companions = companion is null ? []
                : [new NewCompanion(Rules.LoadCharacter(JsonSerializer.SerializeToElement(new AutoCharacter.State(companion))))];
            var session = GameSession.Create("auto", "Auto", Rules, character, Language.French, seed: 3, adventure: adventure, companions: companions);
            _save = GameRepository.Serialize(session);
            Provider = new ScriptedProvider(answers);
            Report = new AutoPlayReport { GameId = session.Id, Language = Language.French };
            var recorder = new AutoPlayRecorder(Report);
            Declining = declines is null && declinesCall is null ? null : new DecliningProvider(Provider, declines, declinesCall);
            var gm = recorder.Record((ILlmProvider?)Declining ?? Provider, "gm");
            Player = new AutoPlayer(() => Engine = new GameEngine(GameRepository.Deserialize(_save), Rules, gm, options: new GameEngineOptions { NarrateEncounterHighlights = false }),
                s => _save = GameRepository.Serialize(s), policy ?? new SuggestionPolicy(3), recorder, options);
        }

        public ScriptedProvider Provider { get; }
        public DecliningProvider? Declining { get; }
        public AutoPlayReport Report { get; }
        public AutoPlayer Player { get; }
        public GameEngine Engine { get; private set; } = null!;
        public AutoCharacter Character => (AutoCharacter)Engine.Character;
        public GameSession Saved => GameRepository.Deserialize(_save);

        public Task<AutoPlayStop> RunAsync() => Player.RunAsync();

        public IEnumerable<string> Kinds => Report.Events.Select(e => e.Kind);
    }

    [Fact]
    public async Task FollowsRemainingThenSuggestions_ConfirmsRolls_StopsAtMaxInputs()
    {
        var harness = new Harness([
            Gm("Une porte.", suggestions: ["Ouvrir la porte et parler au garde", "Fouiller"]),
            Gm("Tu forces la porte.", [new { type = "roll", dc = 1 }], remaining: ["Parler au garde"]),
            Gm("Elle s'ouvre.", remaining: ["Parler au garde"], suggestions: ["Entrer"]),
            Gm("Le garde grogne."),
        ], options: new AutoPlayerOptions { MaxInputs = 3 });

        var stop = await harness.RunAsync();

        // The third input (the generic one: no suggestion left) finds no answer in the script: a failure, then the budget is spent.
        Assert.Equal(AutoPlayStopReason.MaxInputs, stop.Reason);
        Assert.Equal(["Ouvrir la porte et parler au garde", "Parler au garde", SuggestionPolicy.FallbackInput(Language.French)], harness.Report.Inputs.Take(3).Select(i => i.Text));
        Assert.Equal([AutoPlayInputSource.Suggestion, AutoPlayInputSource.Remaining, AutoPlayInputSource.Fallback], harness.Report.Inputs.Take(3).Select(i => i.Source));
        Assert.Equal(1, harness.Report.Rolls);
        Assert.Contains(AutoPlayEventKind.Roll, harness.Kinds);
    }

    [Fact]
    public async Task AnInputDeclinedByTheModel_IsNeverSentNorOfferedAgain()
    {
        // The GM suggests a line its own model then declines: the automatic player takes the next one instead of replaying it.
        var harness = new Harness([
            Gm("Une porte.", suggestions: ["Préparer l'ellébore", "Fouiller le coffre"]),
            Gm("Tu fouilles le coffre.", suggestions: ["Préparer l'ellébore", "Ouvrir la porte"]),
            Gm("La porte s'ouvre."),
        ], options: new AutoPlayerOptions { MaxInputs = 3 }, declines: "ellébore");

        await harness.RunAsync();

        // Sent once, declined once: the player never comes back to it, where replaying it was declined again and again.
        Assert.Equal(1, harness.Declining!.Declined);
        Assert.Equal(["Préparer l'ellébore", "Fouiller le coffre", "Ouvrir la porte"], harness.Report.Inputs.Select(i => i.Text));
        Assert.Contains(AutoPlayEventKind.Refusal, harness.Kinds);
        // Remembered by the game, so a human player is never offered it again either, in this game or when it resumes.
        Assert.Equal(["Préparer l'ellébore"], harness.Saved.Story.RefusedInputs);
        Assert.DoesNotContain("Préparer l'ellébore", harness.Saved.Suggestions);
    }

    [Fact]
    public async Task WhenEveryInputLeftIsDeclined_ThePlayerHasNothingToSay()
    {
        // The suggestion, the generic input and the scene's only exit all declined: nothing left that the model would answer.
        var harness = new Harness([
            Gm("Une porte.", scene: "Le départ", suggestions: ["Préparer l'ellébore"]),
            Gm("Tu prépares.", scene: "Le départ", suggestions: ["Préparer l'ellébore"]),
        ], Door, new AutoPlayerOptions { MaxInputs = 1 });
        await harness.RunAsync();
        var engine = harness.Engine;
        var policy = new SuggestionPolicy(3);
        Assert.NotNull(await policy.ChooseInputAsync(engine));

        foreach (var input in new[] { "Préparer l'ellébore", SuggestionPolicy.FallbackInput(Language.French), "Je me mets en route : La fin." })
            engine.RecordRefusedInput(input);

        Assert.Null(await policy.ChooseInputAsync(engine));
    }

    [Fact]
    public async Task ARefusalWithNoInputOfThePlayers_CountsAsAModelFailure()
    {
        // The opening carries no input to put aside: retrying it forever would hang the game, so it stops like any failure.
        var harness = new Harness([Gm("Une porte.")], options: new AutoPlayerOptions { MaxConsecutiveFailures = 2 }, declinesCall: 1);

        var stop = await harness.RunAsync();

        Assert.Equal(AutoPlayStopReason.ModelFailures, stop.Reason);
        Assert.Empty(harness.Saved.Story.RefusedInputs);
    }

    [Fact]
    public async Task ASuggestionAlreadySentInTheScene_IsNotSentAgain_ThenTheSceneIsLeft()
    {
        var harness = new Harness([
            Gm("Le départ.", scene: "Le départ", suggestions: ["Regarder l'ombre"]),
            Gm("Une ombre passe.", scene: "Le départ", suggestions: ["Regarder l'ombre"]),
            Gm("L'ombre revient.", scene: "Le départ", suggestions: ["Regarder l'ombre"]),
            Gm("Elle danse encore.", scene: "Le départ", suggestions: ["Regarder l'ombre"]),
        ], Door, new AutoPlayerOptions { MaxInputs = 3 });

        await harness.RunAsync();

        Assert.Equal(["Regarder l'ombre", SuggestionPolicy.FallbackInput(Language.French), "Je me mets en route : La fin."],
            harness.Report.Inputs.Select(i => i.Text));
        Assert.Equal([AutoPlayInputSource.Suggestion, AutoPlayInputSource.Fallback, AutoPlayInputSource.Exit], harness.Report.Inputs.Select(i => i.Source));
    }

    [Fact]
    public async Task WhatTheCharactersSituationCallsFor_IsSentAgainInTheScene_ATorchBurntOut()
    {
        object[] Gold() => [new { type = "gain_gold", amount = 1, reason = "" }];
        var harness = new Harness([
            Gm("Il fait noir.", scene: "Le départ", suggestions: ["Regarder"]),
            Gm("La torche s'allume.", Gold(), scene: "Le départ", suggestions: ["Regarder"]),
            Gm("La torche s'éteint, consumée.", Gold(), scene: "Le départ", suggestions: ["Regarder"]),
            Gm("Tu en allumes une autre.", Gold(), scene: "Le départ", suggestions: ["Regarder"]),
            Gm("Rien de plus."),
        ], Door, new AutoPlayerOptions { MaxInputs = 4 }, lights: true);

        await harness.RunAsync();

        Assert.Equal(["J'allume ma torche.", "Regarder", "J'allume ma torche.", SuggestionPolicy.FallbackInput(Language.French)], harness.Report.Inputs.Select(i => i.Text));
        Assert.Equal(AutoPlayInputSource.Character, harness.Report.Inputs[2].Source);
    }

    [Fact]
    public async Task ACompanion_IsAskedOncePerScene_AfterTheFirstInput()
    {
        var harness = new Harness([
            Gm("Le départ.", scene: "Le départ", suggestions: ["Regarder l'ombre"]),
            Gm("Une ombre passe.", scene: "Le départ", suggestions: ["Suivre l'ombre"]),
            Gm("Mira hausse les épaules.", scene: "Le départ", suggestions: ["Suivre l'ombre"]),
            Gm("L'ombre file.", scene: "Le départ", suggestions: ["Courir"]),
        ], Door, new AutoPlayerOptions { MaxInputs = 3 }, companion: "Mira");

        await harness.RunAsync();

        Assert.Equal([AutoPlayInputSource.Suggestion, AutoPlayInputSource.Companion, AutoPlayInputSource.Suggestion], harness.Report.Inputs.Select(i => i.Source));
        Assert.Contains(harness.Report.Inputs[1].Text, SuggestionPolicy.CompanionRequests(Language.French, "Mira"));
        Assert.Equal("Suivre l'ombre", harness.Report.Inputs[2].Text);
    }

    [Fact]
    public async Task StopsAtMaxInputs()
    {
        var harness = new Harness([
            Gm("Une porte.", suggestions: ["Ouvrir la porte"]),
            Gm("Elle s'ouvre.", suggestions: ["Entrer"]),
            Gm("Une salle.", suggestions: ["Fouiller"]),
        ], options: new AutoPlayerOptions { MaxInputs = 2 });

        var stop = await harness.RunAsync();

        Assert.Equal(AutoPlayStopReason.MaxInputs, stop.Reason);
        Assert.Equal(2, harness.Report.Inputs.Count);
        Assert.Equal(3, harness.Report.Calls.Count);
        Assert.All(harness.Report.Calls, c => Assert.Equal(AutoPlayRole.Gm, c.Role));
        Assert.Equal([0, 1, 2], harness.Report.Calls.Select(c => c.Input));
        // Saved after every step.
        Assert.Equal(2, harness.Saved.Log.OfType<PlayerActed>().Count());
    }

    [Fact]
    public async Task RemainingJustSent_IsNotSentAgain()
    {
        var harness = new Harness([
            Gm("Une porte.", suggestions: ["Crier"]),
            Gm("Personne.", remaining: ["Crier"], suggestions: ["Partir"]),
            Gm("Tu pars."),
        ], options: new AutoPlayerOptions { MaxInputs = 2 });

        await harness.RunAsync();

        Assert.Equal(["Crier", "Partir"], harness.Report.Inputs.Select(i => i.Text));
    }

    [Fact]
    public async Task PlaysTheEncounterAutomatically_AndAnswersLevelChoices()
    {
        var harness = new Harness([
            Gm("Un loup !", [new { type = "fight", turns = 2, deadly = false }]),
            Gm("Le loup est mort.", [new { type = "gain_xp", amount = 100 }]),
        ], options: new AutoPlayerOptions { MaxInputs = 0 });

        var stop = await harness.RunAsync();

        Assert.Equal(AutoPlayStopReason.MaxInputs, stop.Reason);
        Assert.Equal(2, harness.Report.EncounterCommands);
        Assert.Equal(1, harness.Report.ChoicesMade);
        // The first option is refused by the rules: the next one is taken.
        Assert.Equal("good", harness.Character.Current.Feat);
        Assert.Equal(["b", "c"], harness.Character.Current.Skills);
        Assert.Null(harness.Character.PendingChoices);
        Assert.Equal(2, harness.Character.Level);
        Assert.Contains(AutoPlayEventKind.FightStarted, harness.Kinds);
        Assert.Contains(AutoPlayEventKind.FightEnded, harness.Kinds);
        Assert.Contains(AutoPlayEventKind.LevelUp, harness.Kinds);
        Assert.Contains(AutoPlayEventKind.Choices, harness.Kinds);
        Assert.Equal(0, harness.Provider.RemainingResponses);
    }

    /// <summary>An opening that starts a fight drops its narration: the game is still started (not opened twice).</summary>
    [Fact]
    public async Task StopsWhenTheCharacterDies()
    {
        var harness = new Harness([
            Gm("Un ours !", [new { type = "fight", turns = 1, deadly = true }]),
            Gm("Ana tombe."),
        ]);

        var stop = await harness.RunAsync();

        Assert.Equal(AutoPlayStopReason.Died, stop.Reason);
        Assert.Contains(AutoPlayEventKind.Death, harness.Kinds);
        Assert.Equal(AutoPlayRole.Narration, harness.Report.Calls[^1].Role);
        Assert.Empty(harness.Report.Inputs);
    }

    [Fact]
    public async Task CompletedAdventure_Stops_AndTheReportCountsCorrectionsRefusalsAndScenes()
    {
        var end = AdventureActions.EndLabel.French;
        var chest = new { type = "gain_gold", amount = 5, reason = "coffre" };
        var harness = new Harness([
            Gm("Le départ.", scene: "Le départ", suggestions: ["Partir"]),
            // Input 1: invalid JSON, then an unknown action twice: the last answer is kept without it (fallback).
            "pas du JSON",
            Gm("Tu pars.", [new { type = "fly" }], scene: "La fin"),
            Gm("Tu pars.", [new { type = "fly" }], scene: "La fin"),
            "Résumé du départ.",
            Gm("Un coffre.", [chest], scene: "La fin", suggestions: ["Conclure"]),
            // Input 2: the chest's gold granted again is refused, then the adventure ends.
            Gm("Victoire.", [chest], scene: end),
            Gm("Victoire.", scene: end),
            Gm("Épilogue."),
            "Résumé de la fin.",
            "Résumé du chapitre.",
        ], Door);

        var stop = await harness.RunAsync();

        Assert.Equal(AutoPlayStopReason.Completed, stop.Reason);
        Assert.Equal(0, harness.Provider.RemainingResponses);
        var report = harness.Report;
        Assert.Equal(["Partir", "Conclure"], report.Inputs.Select(i => i.Text));
        var summary = AutoPlaySummary.Of(report);
        Assert.Equal(11, summary.Calls);
        Assert.Equal(4, summary.RejectedAnswers);
        Assert.Equal(3, summary.Corrections);
        Assert.Equal(1, summary.Fallbacks);
        Assert.Equal(20, summary.CorrectionsPer10Inputs);
        Assert.Equal(1, summary.Nets[GmAnswerRejected.RepeatedReward]);
        Assert.Equal(1, summary.ScenesReached);
        Assert.Equal(1, summary.AdventuresCompleted);
        Assert.True(summary.RefusedActions >= 1);
        Assert.Equal(3, report.Calls.Count(c => c.Role == AutoPlayRole.Summary));
        var fallback = report.Calls.Single(c => c.Fallback);
        Assert.Equal(3, fallback.Attempt);
        Assert.Contains(report.Calls, c => c.Rejected && c.Errors.Any(e => e.Contains("format invalide")));
        Assert.Contains(report.Events, e => e.Kind == AutoPlayEventKind.Scene && e.Text == "La fin" && e.Input == 1);
        Assert.Contains(report.Events, e => e.Kind == AutoPlayEventKind.RepeatedReward && e.Input == 2);

        var markdown = AutoPlayReportWriter.Markdown(report, harness.Saved);
        Assert.Contains("Terminée", markdown);
        Assert.Contains("**> Partir**", markdown);
        Assert.Contains("Victoire.", markdown);
        Assert.Contains("repeatedReward", markdown);
        var json = AutoPlayReportWriter.Json(report);
        var read = AutoPlayReportWriter.ReadJson(json);
        Assert.Equal(report.Calls.Count, read.Calls.Count);
        Assert.Equal(AutoPlayStopReason.Completed, read.Stop!.Reason);
    }

    /// <summary>
    /// A scene that never ends: past <see cref="AutoPlayerOptions.ForceProgressAfter"/> inputs (once the engine offers it), the
    /// engine takes its exit.
    /// </summary>
    [Fact]
    public async Task AStalledScene_IsMovedOnByTheEngine()
    {
        int limit = AdventureActions.ForcedProgressAfter(Door.Scenes[0]);
        var answers = new List<string> { Gm("Le départ.", scene: "Le départ", suggestions: ["Regarder 1"]) };
        for (int i = 1; i <= limit; i++)
            answers.Add(Gm("Rien.", scene: "Le départ", suggestions: [$"Regarder {i + 1}"]));
        answers.AddRange(["Résumé du départ.", Gm("Un coffre.", scene: "La fin", suggestions: ["Ouvrir"]), Gm("Il est vide.", scene: "La fin")]);
        // Asked to force earlier than the engine offers: it waits for the offer.
        var harness = new Harness(answers, Door, new AutoPlayerOptions { ForceProgressAfter = 3, MaxInputs = limit + 2 });

        var stop = await harness.RunAsync();

        Assert.Equal(AutoPlayStopReason.MaxInputs, stop.Reason);
        Assert.Equal(0, harness.Provider.RemainingResponses);
        Assert.Equal(["Passer à : La fin", "Ouvrir"], harness.Report.Inputs.Skip(limit).Select(i => i.Text));
        Assert.Equal(AutoPlayInputSource.Progress, harness.Report.Inputs[limit].Source);
        Assert.Equal("end", harness.Saved.Adventure!.SceneId);
        Assert.Contains("(progression forcée) Passer à : La fin", AutoPlayReportWriter.Markdown(harness.Report, harness.Saved));
    }

    [Fact]
    public async Task ModelFailures_ReplayTheTurnFromTheSave_ThenStop()
    {
        var harness = new Harness([Gm("Une porte.", suggestions: ["Ouvrir"])], options: new AutoPlayerOptions { MaxConsecutiveFailures = 2 });

        var stop = await harness.RunAsync();

        Assert.Equal(AutoPlayStopReason.ModelFailures, stop.Reason);
        Assert.Equal(2, harness.Report.Events.Count(e => e.Kind == AutoPlayEventKind.ModelFailure));
        Assert.All(harness.Report.Calls.Skip(1), c => Assert.True(c.Discarded && c.Failure is not null));
        // The save holds the opening only: the failed turns left it untouched.
        Assert.Empty(harness.Saved.Log.OfType<PlayerActed>());
    }

    [Fact]
    public void Choices_FirstValidOption_DeterministicWithAnOffset()
    {
        var choices = new AutoCharacter.LevelChoices(new AutoCharacter(new AutoCharacter.State("Ana", Pending: true)));
        Assert.Equal([["good"], ["b", "c"]], AutoChoices.Answer(choices.Next)!);
        Assert.Equal(AutoChoices.Answer(choices.Next, 5), AutoChoices.Answer(choices.Next, 5));
    }

    [Fact]
    public void RoleOf_TellsCallsApart()
    {
        Assert.Equal(AutoPlayRole.Summary, AutoPlayRecorder.RoleOf(new LlmRequest([LlmMessage.System(GmPrompts.SummarizerSystem(Language.French)), LlmMessage.User("x")])));
        Assert.Equal(AutoPlayRole.Condensation, AutoPlayRecorder.RoleOf(new LlmRequest([LlmMessage.System(GmPrompts.CondenseSystem(Language.English)), LlmMessage.User("x")])));
        Assert.Equal(AutoPlayRole.Narration, AutoPlayRecorder.RoleOf(new LlmRequest([]) { JsonSchema = GmResponse.NarrationSchema }));
        Assert.Equal(AutoPlayRole.Suggestions, AutoPlayRecorder.RoleOf(new LlmRequest([]) { JsonSchema = GmResponse.SuggestionsSchema }));
        Assert.Equal(AutoPlayRole.Gm, AutoPlayRecorder.RoleOf(new LlmRequest([]) { JsonSchema = GmResponse.Schema([]) }));
    }
}

/// <summary>Rules for the automatic player: gold with a reason, a d20 roll, a fight played by automatic turns, XP and a level-up choice.</summary>
public sealed class AutoRules : IGameRules
{
    public string SystemId => "fake";

    public LocalizedText Name { get; } = LocalizedText.Invariant("Fake");

    public LocalizedText GmGuidelines { get; } = new("Règles factices.", "Fake rules.");

    public IReadOnlyList<CompanionTacticsOption> CompanionTactics { get; } = [new("default", LocalizedText.Invariant("Default"), LocalizedText.Invariant("Default"))];

    public IReadOnlyList<GmActionDefinition> Actions(Language language) =>
    [
        new("gain_gold", new("Or.", "Gold."), [new("amount", GmSchema.Integer(1, 100), new("montant", "amount")), new("reason", GmSchema.String(), new("raison", "reason"))]),
        new("roll", new("Jet de d20.", "d20 roll."), [new("dc", GmSchema.Integer(1, 30), new("DD", "DC"))]),
        new("fight", new("Combat.", "Fight."), [new("turns", GmSchema.Integer(1, 10), new("tours", "turns"))]),
        new("gain_xp", new("PX.", "XP."), [new("amount", GmSchema.Integer(1, 1000), new("montant", "amount"))]),
    ];

    public IPlayerCharacter LoadCharacter(JsonElement state) => new AutoCharacter(state.Deserialize<AutoCharacter.State>()!);

    public IPartyRules Party(Party party) => new AutoParty(party);

    /// <summary>The party of an <see cref="AutoCharacter"/>: its suggestions and its fights.</summary>
    private sealed class AutoParty(Party party) : IPartyRules
    {
        public Party Party => party;

        private AutoCharacter Hero => (AutoCharacter)party.Hero.Character;

        public IReadOnlyList<LocalizedText> SuggestedInputs => Hero.SuggestedInputs;

        public IEncounter StartEncounter(IReadOnlyList<GmAction> actions, IRandomSource random, JsonElement? survivors = null) => Hero.StartEncounter(actions, random);

        public IEncounter LoadEncounter(JsonElement state, IRandomSource random) => Hero.LoadEncounter(state, random);
    }

    public ICharacterStore Characters(Rpg.Game.Storage.IDocumentStore store) => throw new NotSupportedException();

    public IReadOnlyList<Adventure> Adventures { get; init; } = [];
}

public sealed class AutoCharacter(AutoCharacter.State state) : IPlayerCharacter
{
    public sealed record State(string Name, int Gold = 0, int Experience = 0, int CurrentLevel = 1, bool Dead = false, bool Pending = false,
        string? Feat = null, IReadOnlyList<string>? Skills = null, bool Lights = false);

    public State Current { get; set; } = state;

    public string Name => Current.Name;

    public bool IsDead => Current.Dead;

    public int? Level => Current.CurrentLevel;

    public JsonElement Save() => JsonSerializer.SerializeToElement(Current);

    public LocalizedText Describe() => LocalizedText.Invariant($"{Name}, niveau {Current.CurrentLevel}");

    /// <summary>An even purse stands for a torch out (none lit, or burnt out): the character asks to light one.</summary>
    public IReadOnlyList<LocalizedText> SuggestedInputs => Current.Lights && Current.Gold % 2 == 0 ? [new("J'allume ma torche.", "I light my torch.")] : [];

    public LocalizedText? Validate(GmAction action) => action.Type switch
    {
        "gain_gold" or "gain_xp" => action.GetInt("amount") is >= 1 ? null : new("montant invalide", "invalid amount"),
        "roll" or "fight" => null,
        _ => throw new ArgumentException(action.Type),
    };

    public GmActionResult Apply(GmAction action)
    {
        switch (action.Type)
        {
            case "roll":
                return new GmRollRequired(new("d20", "d20"));
            case "fight":
                return new GmEncounterRequired(new("Combat", "Fight"));
            case "gain_xp":
                int xp = Current.Experience + action.GetInt("amount")!.Value;
                Current = Current with { Experience = xp, CurrentLevel = xp >= 100 ? 2 : 1, Pending = Current.Pending || (xp >= 100 && Current.CurrentLevel < 2) };
                return new GmActionApplied(new($"+{action.GetInt("amount")} PX", $"+{action.GetInt("amount")} XP"));
            default:
                Current = Current with { Gold = Current.Gold + action.GetInt("amount")!.Value };
                return new GmActionApplied(new($"+{action.GetInt("amount")} or", $"+{action.GetInt("amount")} gold"));
        }
    }

    public GmRollResolution Roll(GmAction action, IRandomSource random)
    {
        var text = LocalizedText.Invariant($"d20 = {random.NextInt(1, 20)}");
        return new GmRollResolution(text, text, true);
    }

    public IEncounter StartEncounter(IReadOnlyList<GmAction> actions, IRandomSource random) =>
        new Fight(this, new Fight.State(actions[0].GetInt("turns") ?? 1, actions[0].Arguments.TryGetProperty("deadly", out var deadly) && deadly.GetBoolean()));

    public IEncounter LoadEncounter(JsonElement state, IRandomSource random) => new Fight(this, state.Deserialize<Fight.State>()!);

    public ICharacterChoices? PendingChoices => Current.Pending ? new LevelChoices(this) : null;

    /// <summary>Two questions: a feat ("bad" is refused), then two skills among three.</summary>
    public sealed class LevelChoices(AutoCharacter character) : ICharacterChoices
    {
        private static readonly CreationQuestion Feat = new(new("Niveau 2", "Level 2"), new("Don", "Feat"), CreationInputKind.Choice)
        {
            Options = [new("bad", LocalizedText.Invariant("Mauvais")), new("good", LocalizedText.Invariant("Bon"))],
        };

        private static readonly CreationQuestion Skills = new(new("Niveau 2", "Level 2"), new("Compétences", "Skills"), CreationInputKind.MultiChoice)
        {
            Options = [new("b", LocalizedText.Invariant("B")), new("c", LocalizedText.Invariant("C")), new("d", LocalizedText.Invariant("D"))],
            Count = 2,
        };

        public LocalizedText Title { get; } = new("Niveau 2", "Level 2");

        public CreationStep Next(IReadOnlyList<IReadOnlyList<string>> answers)
        {
            if (answers.Count == 0)
                return new(0, Feat, null, null);
            if (answers[0][0] != "good")
                return new(0, Feat, new("Don refusé", "Feat refused"), null);
            if (answers.Count == 1)
                return new(1, Skills, null, null);
            return new(2, null, null, null);
        }

        public LocalizedText Apply(IReadOnlyList<IReadOnlyList<string>> answers)
        {
            if (Next(answers).Question is not null)
                throw new LocalizedException("Incomplet", "Incomplete");
            character.Current = character.Current with { Pending = false, Feat = answers[0][0], Skills = answers[1] };
            return new("Niveau 2 choisi", "Level 2 chosen");
        }
    }

    /// <summary>Ends after its number of automatic turns; a deadly one kills the character.</summary>
    private sealed class Fight(AutoCharacter character, Fight.State state) : IEncounter
    {
        public sealed record State(int Turns, bool Deadly);

        private State _state = state;
        private readonly List<EncounterLine> _lines = [new(LocalizedText.Invariant("Le combat commence."))];

        public bool IsOver => _state.Turns <= 0;

        public IReadOnlyList<EncounterLine> TakeNewLines()
        {
            var lines = _lines.ToList();
            _lines.Clear();
            return lines;
        }

        public LocalizedText Status => LocalizedText.Invariant($"{_state.Turns} tours");

        public LocalizedText Help => LocalizedText.Invariant("auto");

        public string? AutoCommand => "auto";

        public bool Act(string command)
        {
            if (command != "auto")
                throw new LocalizedException("Commande inconnue", "Unknown command");
            _state = _state with { Turns = _state.Turns - 1 };
            _lines.Add(new(LocalizedText.Invariant("Un coup.")));
            if (IsOver && _state.Deadly)
                character.Current = character.Current with { Dead = true };
            return true;
        }

        public LocalizedText Report => new(_state.Deadly ? "Issue : défaite.\nAna : 0/10 PV." : "Issue : victoire.\nAna : 7/10 PV.", "Outcome.");

        public JsonElement Save() => JsonSerializer.SerializeToElement(_state);
    }
}
