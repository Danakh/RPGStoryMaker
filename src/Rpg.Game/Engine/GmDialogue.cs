using System.Text;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// Talking to the game master: the prompt and the schema of a call, the model that answers it, the correction loop — an answer
/// is sent back with its errors, then once by the first net that finds something (<see cref="AnswerNets"/>), then once by the
/// judge (<see cref="NarrationJudge"/>) —, the size of the prompt kept within the model's context.
/// </summary>
internal sealed class GmDialogue(GameEngine engine) : EnginePart(engine)
{
    /// <summary>What the latest call is for (<see cref="AskGmAsync"/>): which model answers it.</summary>
    private GmTurnKind _callKind;

    /// <summary>
    /// What a call is for when the engine did not say (<see cref="GmCall.Kind"/>): the first answer of a scene (an opening
    /// included), the final scene of an adventure, or an ordinary turn.
    /// </summary>
    private GmTurnKind KindFromStory()
    {
        if (!Scene.Transcript.Any(e => e.Role == TranscriptRole.GameMaster))
            return GmTurnKind.SceneStart;
        if (Adventure is not null && Session.Adventure is { Completed: false } progress && Adventure.FindScene(progress.SceneId) is { IsFinal: true })
            return GmTurnKind.Ending;
        return GmTurnKind.Ordinary;
    }

    /// <summary>The GM's model for this call: the key moments' one (the GM's when the player gave none) but for ordinary turns.</summary>
    private ILlmProvider GmModel => Models.For(_callKind == GmTurnKind.Ordinary ? ModelRole.GameMaster : ModelRole.KeyMoments);

    /// <summary>Sends an engine message and has the GM answer with a narration only (actions are ignored).</summary>
    public async Task NarrateOnlyAsync(TurnOutputs outputs, string engineMessage, GmTurnKind kind, CancellationToken cancellationToken)
    {
        TellGm(engineMessage);
        var warnings = new List<GameOutput>();
        var response = await AskGmAsync(warnings, new GmCall(kind), narrationOnly: true, cancellationToken);
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.GameMaster, response.ToJson()));
        if (response.Narration.Length > 0)
        {
            outputs.Add(new GameOutput(GameOutputKind.Narration, LocalizedText.Invariant(response.Narration)));
            Log(new GmNarrated(response.Narration));
        }
        outputs.AddRange(warnings);
        Applier.LearnNames(outputs, [response.Narration]);
    }

    /// <summary>
    /// Asks the GM for the suggestions its answer left empty while the player is about to act: a short call whose answer stays
    /// out of the transcript. A comfort only: empty when the model fails, the turn is played.
    /// </summary>
    public async Task<IReadOnlyList<string>> AskSuggestionsAsync(CancellationToken cancellationToken)
    {
        var reminder = GmPrompts.MissingSuggestions(Language);
        if (Inputs.Previous.Count > 0)
            reminder += " " + GmPrompts.PreviousSuggestions(Language, Inputs.Previous);
        var messages = BuildMessages(reminder, await BudgetAsync(cancellationToken));
        try
        {
            return GmResponse.SuggestionsOf(await CompleteGmAsync(new LlmRequest(messages)
            {
                JsonSchema = GmResponse.SuggestionsSchema,
                Temperature = Options.GmTemperature,
                MaxTokens = Options.GmMaxTokens,
                StableSystemPrefix = GmPrompts.StablePrefixLength(messages[0].Content, Language),
            }, cancellationToken));
        }
        catch (LlmException)
        {
            return [];
        }
    }

    /// <summary>Asks the GM, validating the answer and sending it back for correction when needed.</summary>
    /// <param name="narrationOnly">The answer must be a narration without actions (decisive moments of an encounter).</param>
    public async Task<GmResponse> AskGmAsync(List<GameOutput> warnings, GmCall call, bool narrationOnly, CancellationToken cancellationToken)
    {
        _callKind = call.Kind ?? KindFromStory();
        var messages = BuildMessages(narrationOnly
            ? GmPrompts.HighlightReminder(Language) + (Medium ? " " + GmPrompts.HighlightFaithful(Language) : "")
            : null, await BudgetAsync(cancellationToken), call.Opening);
        // The first answer to a player input is checked once by the rule system for a part of the input it forgot.
        var playerInput = !narrationOnly && Scene.Transcript.Count > 0 && Scene.Transcript[^1].Role == TranscriptRole.Player
            ? Scene.Transcript[^1].Content
            : null;
        GmResponse? lastParsed = null;
        string lastContent = "";
        // Which engine checks rejected the answer, for the event log (reports).
        var nets = new List<string>();
        // The planned rewards net asks once per player input, even when another net sent the first answer back.
        bool rewardsAsked = false;
        // The nets look at the first answer free of errors, not only the first answer: one sent back for an empty
        // narration would otherwise let its correction through unchecked. Each asks once per call, and those that said nothing
        // look at the corrected answer too: told that a threat may be near, the GM sent a rest back with a march to the next
        // scene in it (2026-12-28).
        var asked = new HashSet<AnswerNets.AnswerCheck>();
        IReadOnlyList<GmIntent>? intents = null;
        // What the engine refused in an earlier try: no net asks for it again (a potion wasted at full Hit Points, 2026-12-28).
        var refused = new List<GmAction>();
        // The judge model reads one answer per call at most (option judge-checks).
        bool judged = false;
        // Nor does the second reading: once for the player's requests, once for the rewards (an answer sent back may name them).
        bool requestsReviewed = false, rewardsReviewed = false;
        IReadOnlyList<string> earned = [];
        var departureTold = narrationOnly ? null : DepartureRewards();

        for (int attempt = 1; attempt <= Options.MaxCorrections + 1; attempt++)
        {
            var request = new LlmRequest(messages)
            {
                JsonSchema = narrationOnly ? GmResponse.NarrationSchema : CurrentSchema(call.Opening),
                Temperature = Options.GmTemperature,
                MaxTokens = Options.GmMaxTokens,
                McpServers = narrationOnly ? [] : Options.WorldTools,
                StableSystemPrefix = GmPrompts.StablePrefixLength(messages[0].Content, Language),
            };
            lastContent = await CompleteGmAsync(request, cancellationToken, warnings);

            List<string> errors;
            bool notApplied = false;
            nets.Clear();
            if (GmResponse.TryParse(lastContent, out var parsed, out var parseError))
            {
                if (!narrationOnly && Adventure is not null)
                    parsed = AdventureActions.SceneTitlesAsPlaces(
                        AdventureActions.AdoptPlannedFight(parsed, Adventure, Session.Adventure!, Rules, Catalog.Actions, Language, Session.World),
                        Adventure, Session.World, Language);
                if (narrationOnly && parsed.Actions.Count > 0)
                {
                    // Not worth a correction: the narration is kept, the actions are ignored.
                    var reason = new LocalizedText("Actions du MJ ignorées pendant le combat.", "GM actions ignored during the fight.");
                    warnings.Add(new GameOutput(GameOutputKind.Warning, reason));
                    Log(new ActionRejected(string.Join(", ", parsed.Actions.Select(a => a.Type)), reason));
                    parsed = parsed with { Actions = [] };
                }
                lastParsed = parsed;
                errors = Catalog.Validate(parsed.Actions);
                notApplied = errors.Count > 0;
                if (notApplied)
                    refused.AddRange(parsed.Actions.Where(a => Catalog.Validate([a]).Count > 0));
                var repeated = parsed.Actions.Select(Nets.RepeatedReward).OfType<string>().ToList();
                errors.AddRange(repeated);
                nets.AddRange(repeated.Select(_ => GmAnswerRejected.RepeatedReward));
                if (!narrationOnly && Adventure is not null && !(Detours.CanGenerateScene && AdventureActions.IsOffScript(parsed.Scene))
                    && AdventureActions.Resolve(parsed.Scene, Adventure, Session.Adventure!).Error is { } sceneError)
                    errors.Add(sceneError[Language]);
                if (!narrationOnly && Adventure is not null && AdventureActions.PlannedRoll(parsed.Check, Adventure, Session.Adventure!, Catalog.Actions, Language).Error is { } checkError)
                    errors.Add(checkError[Language]);
                if (!narrationOnly && Adventure is not null && AdventureActions.PlannedFight(parsed.Fight, Adventure, Session.Adventure!, Rules, Language, Session.World).Error is { } fightError)
                    errors.Add(fightError[Language]);
                if (!narrationOnly && Adventure is not null && AdventureActions.PlannedRewards(parsed.Rewards, Adventure, Session.Adventure!, Catalog.Actions, Language,
                    Session.World, parsed.Actions, Director.Concluding).Error is { } rewardError)
                    errors.Add(rewardError[Language]);
                if (!narrationOnly && parsed.Actions.Select(a => a.Type).Where(Catalog.PlannedOnly).Distinct().ToList() is { Count: > 0 } plannedOnly)
                    errors.Add(Language.Pick(
                        $"{string.Join(", ", plannedOnly)} : pendant cette aventure, cela ne vient que des récompenses prévues (champ « rewards », quand leur objectif est atteint) et des combats ; retire cette action.",
                        $"{string.Join(", ", plannedOnly)}: during this adventure, this only comes from the planned rewards (\"rewards\" field, once their objective is reached) and fights; remove this action."));
                if (!narrationOnly && parsed.Roll is { } rollValue && !GmResponse.RollChoices(Language).Any(c => WorldState.SameName(c, rollValue)))
                    errors.Add(Language.Pick($"« roll » : « {rollValue} » n'est pas une valeur possible ({string.Join(", ", GmResponse.RollChoices(Language).Select(c => $"« {c} »"))})",
                        $"\"roll\": \"{rollValue}\" is not a possible value ({string.Join(", ", GmResponse.RollChoices(Language).Select(c => $"\"{c}\""))})"));
                if (!narrationOnly)
                    foreach (var decision in Catalog.Decisions)
                        if (parsed.Decision(decision.Name) is { } value && decision.Find(value) is null)
                            errors.Add(Language.Pick($"« {decision.Name} » : « {value} » n'est pas une valeur possible ({string.Join(", ", decision.Choices.Select(c => $"« {c.Value} »"))})",
                                $"\"{decision.Name}\": \"{value}\" is not a possible value ({string.Join(", ", decision.Choices.Select(c => $"\"{c.Value}\""))})"));
                // A planned check or fight counts as an action: its narration would be dropped before the dice anyway.
                if (parsed.Narration.Length == 0 && Reader.DerivedActions(parsed).Count == 0)
                    errors.Add(EmptyNarration(parsed));
                if (attempt <= Options.MaxCorrections && errors.Count == 0 && parsed.Narration.Length > 0 && Nets.CopiedNarration(parsed.Narration, playerInput) is { } copied)
                {
                    errors.Add(copied);
                    nets.Add(GmAnswerRejected.CopiedNarration);
                }
                // The nets: an otherwise valid answer is sent back by the first check that finds something and has not asked yet
                // (never the last attempt, which would leave no chance to answer).
                if (attempt <= Options.MaxCorrections && errors.Count == 0)
                {
                    intents ??= playerInput is null ? null : await Intents.ReadAsync(playerInput, cancellationToken);
                    var answer = new AnswerNets.AnswerContext(parsed, playerInput, narrationOnly, intents, refused);
                    foreach (var check in Nets.FirstAnswerChecks)
                    {
                        if (asked.Contains(check) || check.Check(answer) is not { } found)
                            continue;
                        asked.Add(check);
                        errors.Add(found);
                        nets.Add(check.Net);
                        break;
                    }
                }
                if (!judged && attempt <= Options.MaxCorrections && errors.Count == 0 && (Session.Options.JudgeChecks || Engine.AdultContentActive) && parsed.Narration.Length > 0)
                {
                    judged = true;
                    if (await Judge.JudgeNarrationAsync(parsed.Narration, cancellationToken) is { } problem)
                    {
                        errors.Add(problem);
                        nets.Add(GmAnswerRejected.Judge);
                    }
                }
                // Rewards already put before the GM with the departure the player announced: leaving them out is its choice.
                if (!rewardsAsked && departureTold is null && attempt <= Options.MaxCorrections && errors.Count == 0 && !narrationOnly && Nets.MissedRewards(parsed) is { } unclaimed)
                {
                    rewardsAsked = true;
                    // Asked about every reward left behind, small models claim those they did not earn: only what the story shows is asked for.
                    if (Options.ReviewAnswers && Nets.RewardsLeft(parsed) is { Count: > 0 } left && await Reviewer.EarnedAmongAsync(parsed, left, cancellationToken) is { } shown)
                    {
                        earned = shown;
                        unclaimed = shown.Count == 0 ? null : Nets.MissedRewards(parsed, shown);
                    }
                    if (unclaimed is not null)
                    {
                        errors.Add(unclaimed);
                        nets.Add(GmAnswerRejected.MissedRewards);
                    }
                }
                if (Options.ReviewAnswers && attempt <= Options.MaxCorrections && errors.Count == 0 && !narrationOnly && parsed.Narration.Length > 0)
                {
                    if (!rewardsReviewed)
                    {
                        if (await Reviewer.UnearnedAsync(parsed, earned, cancellationToken) is { } unearned)
                        {
                            rewardsReviewed = true;
                            errors.Add(unearned);
                            nets.Add(GmAnswerRejected.UnearnedReward);
                        }
                    }
                    // Before a roll or a fight, the narration is dropped: what it leaves out is asked for once the result is told.
                    if (!requestsReviewed && errors.Count == 0 && !Reader.DerivedActions(parsed).Any(a => Director.PlannedTypes.Contains(a.Type)))
                    {
                        requestsReviewed = true;
                        if (await Reviewer.UnansweredAsync(parsed, cancellationToken) is { } unanswered)
                        {
                            errors.Add(unanswered);
                            nets.Add(GmAnswerRejected.UnansweredRequest);
                        }
                    }
                }
                if (errors.Count == 0)
                    return Reader.WithoutUnaskedDice(parsed);
            }
            else
            {
                lastParsed = null;
                errors = [Language.Pick("format invalide (", "invalid format (") + parseError + ")"];
            }

            Log(new GmAnswerRejected(attempt, errors, lastContent) { Nets = [.. nets] });
            Observer?.NarrationRetried();
            messages = [.. messages, LlmMessage.Assistant(lastContent), LlmMessage.User(GmPrompts.Correction(Language, errors, notApplied))];
        }

        // Fallback: keep what can be kept rather than blocking the game.
        if (lastParsed is not null)
        {
            // Unknown types are dropped here; other invalid actions are rejected one by one when applied.
            var known = lastParsed.Actions.Where(a => Catalog.Actions.Any(d => d.Type == a.Type)).ToList();
            foreach (var dropped in lastParsed.Actions.Except(known))
            {
                var reason = new LocalizedText($"Action inconnue ignorée : {dropped.Type}", $"Unknown action ignored: {dropped.Type}");
                warnings.Add(new GameOutput(GameOutputKind.Warning, reason));
                Log(new ActionRejected(dropped.Type, reason));
            }
            var kept = Reader.WithoutUnaskedDice(lastParsed with { Actions = known });
            return kept with { Narration = await WithoutRefusedAsync(kept, messages, cancellationToken) };
        }

        warnings.Add(new GameOutput(GameOutputKind.Warning, new(
            "Le MJ n'a pas répondu dans le format attendu : sa réponse est affichée telle quelle et aucune action n'est appliquée.",
            "The GM did not answer in the expected format: its answer is shown as is and no action is applied.")));
        return new GmResponse(lastContent.Trim(), []);
    }

    /// <summary>
    /// The narration of an answer kept after its last try although the engine refuses some of its actions: told once more without
    /// them (a narration alone), lest the player read what did not happen (Thorin drained the potion the engine refused, in 5 of
    /// the 9 first games of deeds-willowford). The narration as it is when nothing is refused, or when the call fails.
    /// </summary>
    private async Task<string> WithoutRefusedAsync(GmResponse kept, List<LlmMessage> messages, CancellationToken cancellationToken)
    {
        var refusals = Catalog.Validate(kept.Actions);
        if (refusals.Count == 0 || kept.Narration.Length == 0 || Reader.DerivedActions(kept).Any(a => Director.PlannedTypes.Contains(a.Type)))
            return kept.Narration;
        // The conversation up to the last correction: what the model answered to it is quoted there.
        var request = GmPrompts.WithoutRefused(Language, refusals);
        try
        {
            var content = await CompleteGmAsync(new LlmRequest([.. messages.SkipLast(1), LlmMessage.User(request)])
            {
                JsonSchema = GmResponse.NarrationSchema,
                Temperature = Options.GmTemperature,
                MaxTokens = Options.GmMaxTokens,
                StableSystemPrefix = GmPrompts.StablePrefixLength(messages[0].Content, Language),
            }, cancellationToken);
            return GmResponse.TryParse(content, out var told, out _) && told.Narration.Length > 0 ? told.Narration : kept.Narration;
        }
        catch (LlmException)
        {
            return kept.Narration;
        }
    }

    /// <summary>
    /// The error for an answer with neither narration nor action. Qwen4 35B A3B sent 116 of them in its 12-class pass, two in
    /// three with "roll" announcing dice or a fight that nothing asks for (it read "the narration is dropped before the dice"
    /// as "leave it empty"); told only that the narration was empty, it often sent the same answer again.
    /// </summary>
    private string EmptyNarration(GmResponse answer)
    {
        if (answer.Roll is not { } roll || !GmResponse.AnnouncesDice("roll", roll, Language))
            return Language.Pick("la narration est vide : raconte ce qui suit le dernier message du joueur",
                "the narration is empty: narrate what follows the player's last message");
        return Language.Pick("la narration est vide et ", "the narration is empty and ") + UnaskedDice(roll, Language.Pick(
            "dans les deux cas, écris la narration (avec un jet ou un combat, une ou deux phrases de mise en place)",
            "either way, write the narration (with a roll or a fight, one or two sentences of setup)"));
    }

    /// <summary>The error for "roll" announcing dice or a fight that nothing asks for; <paramref name="then"/> says what to narrate.</summary>
    public string UnaskedDice(string roll, string then)
    {
        bool fight = WorldState.SameName(roll, GmResponse.RollChoices(Language)[2]);
        string planned = Adventure is null ? ""
            : fight ? Language.Pick(" ou le combat prévu dans « fight »", " or the planned fight in \"fight\"")
            : Language.Pick(" ou le test prévu dans « check »", " or the planned check in \"check\"");
        return Language.Pick(
            $"« roll » vaut « {roll} » sans que rien ne {(fight ? "déclenche de combat" : "demande de jet")} : ajoute l'action qui {(fight ? "le déclenche" : "le demande")}{planned}, ou mets « roll » à « {AdventureActions.NoCheck[Language]} » ; {then}",
            $"\"roll\" is \"{roll}\" while nothing {(fight ? "starts a fight" : "asks for a roll")}: add the action that {(fight ? "starts it" : "asks for it")}{planned}, or set \"roll\" to \"{AdventureActions.NoCheck[Language]}\"; {then}");
    }

    /// <summary>The answer schema; during an adventure scene with exits, it requires the "scene" field.</summary>
    private LlmJsonSchema CurrentSchema(Opening opens)
    {
        var opening = opens == Opening.None ? null
            : new Dictionary<string, IReadOnlyList<string>> { [OpeningConditions.TimeField] = OpeningConditions.TimeChoices(Language) };
        // Set out from the map: the answer says whether the character leaves.
        var journey = Journeys.Asked is null ? null : GmResponse.JourneyChoices(Language);
        // In the town of an open world: "scene" takes the quest or the dungeon floor the player goes to, or stays in town.
        if (Town.InTown)
            return GmResponse.Schema(Catalog.Actions.Where(a => !Catalog.PlannedOnly(a.Type)), Town.TownSceneChoices, decisions: Catalog.Decisions, suggestions: Options.SuggestActions,
                rolls: GmResponse.RollChoices(Language), opening: opening, journey: journey);
        if (Quests.SceneChoices is { Count: > 0 } quests)
            return GmResponse.Schema(Catalog.Actions, quests, decisions: Catalog.Decisions, suggestions: Options.SuggestActions,
                rolls: GmResponse.RollChoices(Language), opening: opening, journey: journey);
        if (Adventure is null)
            return opening is null && journey is null ? Catalog.Schema
                : GmResponse.Schema(Catalog.Actions, decisions: Catalog.Decisions, suggestions: Options.SuggestActions, rolls: GmResponse.RollChoices(Language), opening: opening, journey: journey);
        var scenes = AdventureActions.SceneChoices(Adventure, Session.Adventure!, Language);
        if (scenes is not null && Detours.CanGenerateScene)
            scenes = [.. scenes, AdventureActions.OffScriptLabel[Language]];
        if (scenes is not null && Director.GmMayGiveUp)
            scenes = [.. scenes, AdventureActions.GiveUpLabel[Language]];
        var checks = AdventureActions.CheckChoices(Adventure, Session.Adventure!, Language);
        var fights = AdventureActions.FightChoices(Adventure, Session.Adventure!, Rules, Language, Session.World);
        var rewards = AdventureActions.RewardChoices(Adventure, Session.Adventure!, Language, Director.Concluding);
        // Actions only planned rewards grant (XP) are left out of the schema while they are forbidden.
        bool forbidden = Catalog.Actions.Any(a => Catalog.PlannedOnly(a.Type));
        return scenes is null && checks is null && fights is null && rewards is null && !forbidden && opening is null && journey is null ? Catalog.Schema
            : GmResponse.Schema(Catalog.Actions.Where(a => !Catalog.PlannedOnly(a.Type)), scenes, checks, fights, Catalog.Decisions, Options.SuggestActions, GmResponse.RollChoices(Language), rewards, opening, journey);
    }

    /// <summary>
    /// Medium quality: the player's last input seems to leave the current adventure scene (<see cref="AdventureActions.AnnouncesDeparture"/>)
    /// while planned rewards are still open there: the reminder lists them so that the GM names those earned in its first answer.
    /// The <see cref="GmAnswerRejected.MissedRewards"/> net then stays quiet: in the passes of levels 6 to 20, Claude Haiku
    /// answered three times out of four that the rewards it asked about were forgone, one more call per departure. Null otherwise.
    /// </summary>
    private string? DepartureRewards()
    {
        if (!Medium || Adventure is null || Session.Adventure is not { Completed: false } progress || Adventure.FindScene(progress.SceneId)!.IsFinal
            || Scene.Transcript.Count == 0 || Scene.Transcript[^1].Role != TranscriptRole.Player
            || !AdventureActions.AnnouncesDeparture(Adventure, progress, Scene.Transcript[^1].Content))
            return null;
        var open = AdventureActions.AvailableRewards(Adventure, progress).Select(r => r.Reward.Label[Language]).ToList();
        return open.Count == 0 ? null
            : AdventureActions.DepartureRewards(Language, string.Join(Language.Pick(" ; ", "; "), open.Select(o => Language.Pick($"« {o} »", $"\"{o}\""))));
    }

    /// <summary>
    /// System prompt, then the current scene as a conversation (consecutive messages of the same role merged). With a known
    /// context (<paramref name="budget"/>), the least useful sections are left out until the prompt fits
    /// (<see cref="PromptBudget.CutOrder"/>), and logged (<see cref="PromptTrimmed"/>).
    /// </summary>
    /// <param name="reminder">Replaces the usual reminder appended to the last message.</param>
    public List<LlmMessage> BuildMessages(string? reminder, PromptBudget? budget, Opening opening = Opening.None)
    {
        Perceive();
        // A merchant may have come with their shop since the last call.
        Trading.LabelShops();
        Catalog.Refresh();
        reminder ??= Reminder(opening);
        var parts = GmPrompts.SystemParts(Session, Rules, Character, [.. Catalog.Actions.Where(a => !Catalog.PlannedOnly(a.Type))], Adventure, Options.SuggestActions, Options.WorldTools.Count > 0, PartyRules, catalog: Catalog.Context, opening: opening is Opening.NewGame or Opening.NextAdventure, adult: Engine.AdultContentActive);
        var transcript = Scene.Transcript;
        var cut = new List<string>();
        int skipped = 0;
        if (budget?.Characters is { } room)
        {
            // The separators between merged messages and the note on left-out exchanges are small enough to leave out of the count.
            int Size() => parts.Length(cut) + transcript.Skip(skipped).Sum(e => e.Content.Length) + reminder.Length + 200;
            foreach (var section in PromptBudget.CutOrder)
            {
                if (Size() <= room)
                    break;
                if (section == PromptBudget.Transcript)
                {
                    while (Size() > room && transcript.Count - skipped > PromptBudget.MinTranscriptEntries)
                        skipped++;
                    if (skipped > 0)
                        cut.Add(section);
                }
                else if (parts.Sections.Contains(section))
                    cut.Add(section);
            }
            if (cut.Count > 0)
                Log(new PromptTrimmed([.. cut], skipped, budget.Tokens(Size()), budget.ContextTokens ?? 0));
        }
        var messages = new List<LlmMessage> { LlmMessage.System(parts.Text(cut).TrimEnd()) };
        if (skipped > 0)
            messages.Add(LlmMessage.User(Language.Pick(
                $"{GmPrompts.EngineTag(Language)} Les {skipped} premiers messages de cette scène sont omis (trop longs pour le contexte du modèle) ; la scène continue ci-dessous.",
                $"{GmPrompts.EngineTag(Language)} The first {skipped} messages of this scene are left out (too long for the model's context); the scene goes on below.")));
        foreach (var entry in transcript.Skip(skipped))
        {
            var (role, content) = entry.Role == TranscriptRole.GameMaster
                // Dice lines, or dice announced for nothing, kept by an older game: shown again, the model would copy them.
                ? (LlmRole.Assistant, GmResponse.TryParse(entry.Content, out var told, out _) && (told.DiceWritten is not null || Reader.AnnouncesUnaskedDice(told))
                    ? Reader.WithoutUnaskedDice(told).ToJson() : entry.Content)
                : (LlmRole.User, entry.Content);
            if (messages.Count > 1 && messages[^1].Role == role)
                messages[^1] = messages[^1] with { Content = messages[^1].Content + "\n\n" + content };
            else
                messages.Add(new LlmMessage(role, content));
        }

        // The conversation must start and end with a user message.
        var continuation = $"{GmPrompts.EngineTag(Language)} {Language.Pick("La partie continue.", "The game goes on.")}";
        if (messages.Count == 1 || messages[1].Role != LlmRole.User)
            messages.Insert(1, LlmMessage.User(continuation));
        if (messages[^1].Role != LlmRole.User)
            messages.Add(LlmMessage.User(continuation));
        messages[^1] = messages[^1] with { Content = messages[^1].Content + "\n\n" + reminder };
        return messages;
    }

    /// <summary>The usual reminder appended to the last message: hour, system reminder, decisions, adventure state, party.</summary>
    private string Reminder(Opening opening)
    {
        var reminder = GmPrompts.Reminder(Language, Character.Name, Options.SuggestActions);
        if (Medium)
            reminder += " " + GmPrompts.Freedom(Language, Character.Name);
        if (Options.SuggestActions && Inputs.Previous.Count > 0)
            reminder += " " + GmPrompts.PreviousSuggestions(Language, Inputs.Previous);
        reminder += " " + (opening switch
        {
            Opening.None => GmPrompts.TimeReminder(Language, Session.Story.Time),
            Opening.Scene => OpeningConditions.SceneInstruction(Language, Session.Story.Time),
            _ => OpeningConditions.Instruction(Language, Session.Story.Time),
        });
        if (Rules.GmReminder[Language] is { Length: > 0 } systemReminder)
            reminder += " " + systemReminder;
        foreach (var decision in Catalog.Decisions)
            reminder += " " + decision.Instruction;
        if (Town.TownReminder() is { } town)
            reminder += " " + town;
        if (Quests.Reminder() is { } quests)
            reminder += " " + quests;
        if (Adventure is not null && AdventureActions.Reminder(Adventure, Session.Adventure!, Language, Director.AdventureSceneInputs()) is { Length: > 0 } adventureReminder)
            reminder += " " + adventureReminder;
        if (Director.DeadlineReminder() is { } deadline)
            reminder += " " + deadline;
        if (Medium && Adventure is not null && AdventureActions.ToDiscover(Adventure, Session.Adventure!, Session.World, Language) is { Length: > 0 } discover)
            reminder += " " + discover;
        if (Medium && Adventure is not null && AdventureActions.Elsewhere(Adventure, Session.Adventure!, Session.World, Language) is { Length: > 0 } elsewhere)
            reminder += " " + elsewhere;
        if (Medium && Adventure is not null && AdventureActions.FoesComing(Adventure, Session.Adventure!, Rules, Language, Session.World) is { Length: > 0 } foes)
            reminder += " " + foes;
        if (Medium && Options.SuggestActions && Adventure is not null
            && AdventureActions.OpenGoals(Adventure, Session.Adventure!, Language, Director.AdventureSceneInputs()) is { Length: > 0 } goals)
            reminder += " " + goals;
        if (Events.Reminder() is { } happening)
            reminder += " " + happening;
        if (Quests.AgreedReminder() is { } agreed)
            reminder += " " + agreed;
        if (DepartureRewards() is { } departure)
            reminder += " " + departure;
        if (Detours.CanGenerateScene)
            reminder += " " + AdventureActions.OffScriptReminder(Language);
        if (Director.GmMayGiveUp)
            reminder += " " + AdventureActions.GiveUpReminder(Town.TownName, Language);
        if (PartyRules.Situation[Language] is { Length: > 0 } situation)
            reminder += " " + situation;
        if (Recruits.RecruitReminder() is { } recruits)
            reminder += " " + recruits[Language];
        if (GmPrompts.Party(Session.World, Language, Reader.PartyContext()) is { Length: > 0 } party)
            reminder += " " + party;
        if (Medium && GmPrompts.PartyStates(Session.World, Language) is { Length: > 0 } states)
            reminder += " " + states;
        return reminder;
    }

    /// <summary>
    /// One GM call; streamed when an observer follows the turn, so that the narration shows up as it is generated. The prompt
    /// size the server reports is checked (<see cref="PromptBudget.Observe"/>): a prompt it cut is logged and, the first time,
    /// told to the player in <paramref name="warnings"/>.
    /// </summary>
    public async Task<string> CompleteGmAsync(LlmRequest request, CancellationToken cancellationToken, List<GameOutput>? warnings = null)
    {
        LlmUsage? usage = null;
        request = request with { OnUsage = u => usage = u };
        var content = await CallGmAsync(request, cancellationToken);
        if (usage is { } reported && _budget is { } budget)
        {
            var characters = request.Messages.Sum(m => m.Content.Length);
            var sent = budget.Tokens(characters);
            if (budget.Observe(characters, reported.PromptTokens))
            {
                Log(new PromptTruncated(sent, reported.PromptTokens));
                if (!_truncationTold && warnings is not null)
                {
                    _truncationTold = true;
                    warnings.Add(new GameOutput(GameOutputKind.Warning, new(
                        $"Le serveur du modèle a coupé le prompt du MJ (envoyé ≈ {sent} tokens, lu {reported.PromptTokens}) : son contexte est trop petit, le MJ a perdu une partie de la partie. Le moteur raccourcit désormais le prompt ; mieux vaut charger le modèle avec un contexte plus grand (32k ou plus) et l'indiquer dans les réglages du modèle.",
                        $"The model's server cut the GM's prompt (sent ≈ {sent} tokens, read {reported.PromptTokens}): its context is too small, the GM lost part of the game. The engine now shortens the prompt; better load the model with a larger context (32k or more) and set it in the model's settings.")));
                }
            }
        }
        return content;
    }

    /// <summary>The GM model's context, asked once (<see cref="GameEngineOptions.ContextTokens"/>, else the model).</summary>
    public async Task<PromptBudget> BudgetAsync(CancellationToken cancellationToken)
    {
        if (_budget is not null)
            return _budget;
        int? context = Options.ContextTokens;
        if (context is null)
            try
            {
                // With a model of its own for key moments, the prompt must fit the smaller of the two contexts.
                var gm = Models.For(ModelRole.GameMaster);
                context = await gm.ContextTokensAsync(cancellationToken);
                if (Models.For(ModelRole.KeyMoments) is var key && !ReferenceEquals(key, gm)
                    && await key.ContextTokensAsync(cancellationToken) is > 0 and var keyContext)
                    context = context is > 0 ? Math.Min(context.Value, keyContext) : keyContext;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Unknown: nothing is cut until the server shows it cut a prompt.
            }
        return _budget = new PromptBudget(context is > 0 ? context : null, Options.GmMaxTokens);
    }

    private PromptBudget? _budget;
    private bool _truncationTold;

    private async Task<string> CallGmAsync(LlmRequest request, CancellationToken cancellationToken)
    {
        if (Observer is not { } observer)
            return (await GmModel.CompleteAsync(request, cancellationToken)).Content;

        var content = new StringBuilder();
        // A roll or fight announced before the narration (planned check or fight, "roll" field): that narration is dropped
        // before the dice, so the player does not see it appear then vanish.
        var narration = new NarrationExtractor((name, value) => GmResponse.AnnouncesDice(name, value, Language));
        bool withheld = false;
        await foreach (var chunk in GmModel.StreamAsync(request, cancellationToken))
        {
            content.Append(chunk);
            if (narration.Feed(chunk) is { Length: > 0 } text)
                observer.NarrationDelta(text);
            if (narration.Withheld && !withheld)
            {
                withheld = true;
                observer.NarrationWithheld();
            }
        }
        return content.ToString();
    }
}
