using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using Rpg.AI;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game;

// Talking to the game master: the prompt and the schema of a call, the correction loop, who acts for an action.
public sealed partial class GameEngine
{
    /// <summary>The kind of the GM call being made (<see cref="AskGmAsync"/>): which model answers it.</summary>
    private GmTurnKind _callKind;

    /// <summary>The kind the next call is, set by the engine where it knows (a fight's report, a conclusion, a death).</summary>
    private GmTurnKind? _nextKind;

    /// <summary>
    /// What the next GM call is: what the engine said it is, else the first answer of a scene (an opening included), the
    /// final scene of an adventure, or an ordinary turn.
    /// </summary>
    private GmTurnKind NextCallKind()
    {
        if (_nextKind is { } kind)
            return kind;
        if (!Scene.Transcript.Any(e => e.Role == TranscriptRole.GameMaster))
            return GmTurnKind.SceneStart;
        if (Adventure is not null && Session.Adventure is { Completed: false } progress && Adventure.FindScene(progress.SceneId) is { IsFinal: true })
            return GmTurnKind.Ending;
        return GmTurnKind.Ordinary;
    }

    /// <summary>The GM's model for this call: the key moments' one (the GM's when the player gave none) but for ordinary turns.</summary>
    private ILlmProvider GmModel => _models.For(_callKind == GmTurnKind.Ordinary ? ModelRole.GameMaster : ModelRole.KeyMoments);

    /// <summary>Sends an engine message and has the GM answer with a narration only (actions are ignored).</summary>
    private async Task NarrateOnlyAsync(TurnOutputs outputs, string engineMessage, GmTurnKind kind, CancellationToken cancellationToken)
    {
        _nextKind = kind;
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, engineMessage));
        var warnings = new List<GameOutput>();
        var response = await AskGmAsync(warnings, narrationOnly: true, cancellationToken);
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.GameMaster, response.ToJson()));
        if (response.Narration.Length > 0)
        {
            outputs.Add(new GameOutput(GameOutputKind.Narration, LocalizedText.Invariant(response.Narration)));
            Log(new GmNarrated(response.Narration));
        }
        outputs.AddRange(warnings);
        LearnNames(outputs, [response.Narration]);
    }

    /// <summary>Asks the GM, validating the answer and sending it back for correction when needed.</summary>
    /// <param name="narrationOnly">The answer must be a narration without actions (decisive moments of an encounter).</param>
    private async Task<GmResponse> AskGmAsync(List<GameOutput> warnings, bool narrationOnly, CancellationToken cancellationToken)
    {
        _callKind = NextCallKind();
        _nextKind = null;
        var messages = BuildMessages(narrationOnly
            ? GmPrompts.HighlightReminder(Language) + (_options.Quality >= GmQuality.Medium ? " " + GmPrompts.HighlightFaithful(Language) : "")
            : null, await BudgetAsync(cancellationToken));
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
        // narration would otherwise let its correction through unchecked.
        bool netsRan = false;
        // The judge model reads one answer per call at most (option judge-checks).
        bool judged = false;
        var departureTold = narrationOnly ? null : DepartureRewards();

        for (int attempt = 1; attempt <= _options.MaxCorrections + 1; attempt++)
        {
            var request = new LlmRequest(messages)
            {
                JsonSchema = narrationOnly ? GmResponse.NarrationSchema : CurrentSchema(),
                Temperature = _options.GmTemperature,
                MaxTokens = _options.GmMaxTokens,
                McpServers = narrationOnly ? [] : _options.WorldTools,
                StableSystemPrefix = GmPrompts.StablePrefixLength(messages[0].Content, Language),
            };
            lastContent = await CompleteGmAsync(request, cancellationToken, warnings);

            List<string> errors;
            nets.Clear();
            if (GmResponse.TryParse(lastContent, out var parsed, out var parseError))
            {
                if (!narrationOnly && Adventure is not null)
                    parsed = AdventureActions.SceneTitlesAsPlaces(
                        AdventureActions.AdoptPlannedFight(parsed, Adventure, Session.Adventure!, _rules, _actions, Language, Session.World),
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
                errors = ValidateAll(parsed.Actions);
                var repeated = parsed.Actions.Select(RepeatedReward).OfType<string>().ToList();
                errors.AddRange(repeated);
                nets.AddRange(repeated.Select(_ => GmAnswerRejected.RepeatedReward));
                if (!narrationOnly && Adventure is not null && !(CanGenerateScene && AdventureActions.IsOffScript(parsed.Scene))
                    && AdventureActions.Resolve(parsed.Scene, Adventure, Session.Adventure!).Error is { } sceneError)
                    errors.Add(sceneError[Language]);
                if (!narrationOnly && Adventure is not null && AdventureActions.PlannedRoll(parsed.Check, Adventure, Session.Adventure!, _actions, Language).Error is { } checkError)
                    errors.Add(checkError[Language]);
                if (!narrationOnly && Adventure is not null && AdventureActions.PlannedFight(parsed.Fight, Adventure, Session.Adventure!, _rules, Language, Session.World).Error is { } fightError)
                    errors.Add(fightError[Language]);
                if (!narrationOnly && Adventure is not null && AdventureActions.PlannedRewards(parsed.Rewards, Adventure, Session.Adventure!, _actions, Language,
                    Session.World, parsed.Actions, _concluding).Error is { } rewardError)
                    errors.Add(rewardError[Language]);
                if (!narrationOnly && parsed.Actions.Select(a => a.Type).Where(PlannedOnly).Distinct().ToList() is { Count: > 0 } plannedOnly)
                    errors.Add(Language.Pick(
                        $"{string.Join(", ", plannedOnly)} : pendant cette aventure, cela ne vient que des récompenses prévues (champ « rewards », quand leur objectif est atteint) et des combats ; retire cette action.",
                        $"{string.Join(", ", plannedOnly)}: during this adventure, this only comes from the planned rewards (\"rewards\" field, once their objective is reached) and fights; remove this action."));
                if (!narrationOnly && parsed.Roll is { } rollValue &&!GmResponse.RollChoices(Language).Any(c => World.WorldState.SameName(c, rollValue)))
                    errors.Add(Language.Pick($"« roll » : « {rollValue} » n'est pas une valeur possible ({string.Join(", ", GmResponse.RollChoices(Language).Select(c => $"« {c} »"))})",
                        $"\"roll\": \"{rollValue}\" is not a possible value ({string.Join(", ", GmResponse.RollChoices(Language).Select(c => $"\"{c}\""))})"));
                if (!narrationOnly)
                    foreach (var decision in _decisions)
                        if (parsed.Decision(decision.Name) is { } value && decision.Find(value) is null)
                            errors.Add(Language.Pick($"« {decision.Name} » : « {value} » n'est pas une valeur possible ({string.Join(", ", decision.Choices.Select(c => $"« {c.Value} »"))})",
                                $"\"{decision.Name}\": \"{value}\" is not a possible value ({string.Join(", ", decision.Choices.Select(c => $"\"{c.Value}\""))})"));
                // A planned check or fight counts as an action: its narration would be dropped before the dice anyway.
                if (parsed.Narration.Length == 0 && DerivedActions(parsed).Count == 0)
                    errors.Add(EmptyNarration(parsed));
                // The nets: the first otherwise valid answer is sent back once by the first check that finds something
                // (never the last attempt, which would leave no chance to answer).
                if (!netsRan && attempt <= _options.MaxCorrections && errors.Count == 0)
                {
                    netsRan = true;
                    var answer = new AnswerContext(parsed, playerInput, narrationOnly);
                    foreach (var check in FirstAnswerChecks)
                    {
                        if (check.Check(answer) is not { } found)
                            continue;
                        errors.Add(found);
                        nets.Add(check.Net);
                        break;
                    }
                }
                if (!judged && attempt <= _options.MaxCorrections && errors.Count == 0 && (Session.Options.JudgeChecks || AdultContentActive) && parsed.Narration.Length > 0)
                {
                    judged = true;
                    if (await JudgeNarrationAsync(parsed.Narration, cancellationToken) is { } problem)
                    {
                        errors.Add(problem);
                        nets.Add(GmAnswerRejected.Judge);
                    }
                }
                // Rewards already put before the GM with the departure the player announced: leaving them out is its choice.
                if (!rewardsAsked && departureTold is null && attempt <= _options.MaxCorrections && errors.Count == 0 && !narrationOnly && MissedRewards(parsed) is { } unclaimed)
                {
                    rewardsAsked = true;
                    errors.Add(unclaimed);
                    nets.Add(GmAnswerRejected.MissedRewards);
                }
                if (errors.Count == 0)
                    return parsed;
            }
            else
            {
                lastParsed = null;
                errors = [Language.Pick("format invalide (", "invalid format (") + parseError + ")"];
            }

            Log(new GmAnswerRejected(attempt, errors, lastContent) { Nets = [.. nets] });
            Observer?.NarrationRetried();
            messages = [.. messages, LlmMessage.Assistant(lastContent), LlmMessage.User(GmPrompts.Correction(Language, errors))];
        }

        // Fallback: keep what can be kept rather than blocking the game.
        if (lastParsed is not null)
        {
            // Unknown types are dropped here; other invalid actions are rejected one by one when applied.
            var known = lastParsed.Actions.Where(a => _actions.Any(d => d.Type == a.Type)).ToList();
            foreach (var dropped in lastParsed.Actions.Except(known))
            {
                var reason = new LocalizedText($"Action inconnue ignorée : {dropped.Type}", $"Unknown action ignored: {dropped.Type}");
                warnings.Add(new GameOutput(GameOutputKind.Warning, reason));
                Log(new ActionRejected(dropped.Type, reason));
            }
            return lastParsed with { Actions = known };
        }

        warnings.Add(new GameOutput(GameOutputKind.Warning, new(
            "Le MJ n'a pas répondu dans le format attendu : sa réponse est affichée telle quelle et aucune action n'est appliquée.",
            "The GM did not answer in the expected format: its answer is shown as is and no action is applied.")));
        return new GmResponse(lastContent.Trim(), []);
    }

    /// <summary>
    /// One GM call; streamed when an observer follows the turn, so that the narration shows up as it is generated. The prompt
    /// size the server reports is checked (<see cref="PromptBudget.Observe"/>): a prompt it cut is logged and, the first time,
    /// told to the player in <paramref name="warnings"/>.
    /// </summary>
    private async Task<string> CompleteGmAsync(LlmRequest request, CancellationToken cancellationToken, List<GameOutput>? warnings = null)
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
    private async Task<PromptBudget> BudgetAsync(CancellationToken cancellationToken)
    {
        if (_budget is not null)
            return _budget;
        int? context = _options.ContextTokens;
        if (context is null)
            try
            {
                // With a model of its own for key moments, the prompt must fit the smaller of the two contexts.
                var gm = _models.For(ModelRole.GameMaster);
                context = await gm.ContextTokensAsync(cancellationToken);
                if (_models.For(ModelRole.KeyMoments) is var key && !ReferenceEquals(key, gm)
                    && await key.ContextTokensAsync(cancellationToken) is > 0 and var keyContext)
                    context = context is > 0 ? Math.Min(context.Value, keyContext) : keyContext;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Unknown: nothing is cut until the server shows it cut a prompt.
            }
        return _budget = new PromptBudget(context is > 0 ? context : null, _options.GmMaxTokens);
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

    /// <summary>
    /// Error messages for the GM (in the game's language). World actions are checked in order on a copy of the world,
    /// so that an answer may create an NPC and update it right away.
    /// </summary>
    private List<string> ValidateAll(IReadOnlyList<GmAction> actions)
    {
        var errors = new List<string>();
        var world = Session.World.Clone();
        foreach (var action in actions)
        {
            LocalizedText? error;
            if (WorldActions.Types.Contains(action.Type))
            {
                var (holder, holderError) = Party.ActorOf(action);
                error = holderError ?? WorldActions.Validate(action, world, holder!.Character, _rules.Terrains);
                if (error is null && action.Type == WorldActions.Travel && WorldActions.PaceOf(action, _paces) is null)
                    error = LocalizedText.Create(l => l.Pick($"allure inconnue « {action.GetString(WorldActions.PaceParameter)} » : ", $"unknown pace \"{action.GetString(WorldActions.PaceParameter)}\": ")
                        + string.Join(", ", _paces.Select(p => p.Name[l])));
                if (error is null && action.Type is not (WorldActions.EndScene or WorldActions.EndChapter))
                    WorldActions.Apply(action, world, terrains: _rules.Terrains);
            }
            else if (action.Type == PassItem)
                error = ValidatePassItem(action);
            else if (action.Type == NpcLight)
                error = ValidateNpcLight(action, world);
            else if (IsTradeAction(action.Type) && _rules.Trade is not null)
                error = _actions.Any(a => a.Type == action.Type) ? ValidateTrade(action, world) : NoMerchantHere(action.Type);
            else if (action.Type == RecruitCompanionAction)
                error = ValidateRecruit(action, world);
            else if (action.Type == CompanionLeavesAction)
                error = ValidateCompanionLeaves(action);
            else if (IsThreatAction(action.Type) && _actions.Any(a => a.Type == action.Type))
                error = ValidateThreatAction(action, world);
            else if (_actions.Any(a => a.Type == action.Type))
            {
                var (actor, actorError) = Party.ActorOf(action);
                error = actorError ?? actor!.Character.Validate(action);
            }
            else
            {
                errors.Add(Language.Pick($"action inconnue « {action.Type} »", $"unknown action \"{action.Type}\""));
                continue;
            }
            if (error is not null)
                errors.Add($"{action.Type} : {error[Language]}");
        }
        return errors;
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
        bool fight = World.WorldState.SameName(roll, GmResponse.RollChoices(Language)[2]);
        string planned = Adventure is null ? ""
            : fight ? Language.Pick(" ou le combat prévu dans « fight »", " or the planned fight in \"fight\"")
            : Language.Pick(" ou le test prévu dans « check »", " or the planned check in \"check\"");
        return Language.Pick(
            $"la narration est vide et « roll » vaut « {roll} » sans que rien ne {(fight ? "déclenche de combat" : "demande de jet")} : ajoute l'action qui {(fight ? "le déclenche" : "le demande")}{planned}, ou mets « roll » à « {AdventureActions.NoCheck[Language]} » ; dans les deux cas, écris la narration (avec un jet ou un combat, une ou deux phrases de mise en place)",
            $"the narration is empty and \"roll\" is \"{roll}\" while nothing {(fight ? "starts a fight" : "asks for a roll")}: add the action that {(fight ? "starts it" : "asks for it")}{planned}, or set \"roll\" to \"{AdventureActions.NoCheck[Language]}\"; either way, write the narration (with a roll or a fight, one or two sentences of setup)");
    }

    /// <summary>The answer's actions plus those the engine derives from its planned check and fight fields.</summary>
    private List<GmAction> DerivedActions(GmResponse response)
    {
        var actions = response.Actions.ToList();
        if (Adventure is null)
            return actions;
        if (AdventureActions.PlannedRoll(response.Check, Adventure, Session.Adventure!, _actions, Language, out _).Roll is { } roll)
            actions.Add(roll);
        if (AdventureActions.PlannedFight(response.Fight, Adventure, Session.Adventure!, _rules, Language, out _, Session.World).Actions is { } fight)
            actions.AddRange(fight);
        return actions;
    }

    /// <summary>
    /// <see cref="DerivedActions"/> plus the actions of the system's decision fields (a rest chosen in "rest"), for the
    /// rule system's check of a forgotten intent.
    /// </summary>
    private List<GmAction> DecidedActions(GmResponse response)
    {
        var actions = DerivedActions(response);
        foreach (var decision in _decisions)
            if (decision.Find(response.Decision(decision.Name))?.Action is { } action && actions.All(a => a.Type != action.Type))
                actions.Add(action);
        return actions;
    }

    /// <summary>Whether the answer takes the character away: to another adventure scene, or another place.</summary>
    private bool Leaves(GmResponse response) =>
        Adventure is not null && (AdventureActions.Resolve(response.Scene, Adventure, Session.Adventure!).Next is not null || CanGenerateScene && AdventureActions.IsOffScript(response.Scene))
        || response.Actions.Any(a => a.Type is WorldActions.ChangeLocation or WorldActions.Travel);

    /// <summary>
    /// What the player announced in the current scene: their last input and the intents listed since (by this answer and the
    /// earlier ones); empty when the player has not spoken in this scene yet.
    /// </summary>
    private List<string> Announced(GmResponse answer)
    {
        var input = Scene.Transcript.LastOrDefault(e => e.Role == TranscriptRole.Player)?.Content;
        if (input is null)
            return [];
        return [input, .. answer.Intents ?? [], .. AnswersSincePlayerInput().SelectMany(a => a.Intents ?? [])];
    }

    /// <summary>The GM's answers in the current scene since the player's last input.</summary>
    private List<GmResponse> AnswersSincePlayerInput()
    {
        var answers = new List<GmResponse>();
        for (int i = Scene.Transcript.Count - 1; i >= 0 && Scene.Transcript[i].Role != TranscriptRole.Player; i--)
            if (Scene.Transcript[i].Role == TranscriptRole.GameMaster && GmResponse.TryParse(Scene.Transcript[i].Content, out var answer, out _))
                answers.Add(answer);
        return answers;
    }

    /// <summary>
    /// What may bring back an NPC who is not with the character: the current scene's transcript and the summary of the scene
    /// before it (the GM continues from it).
    /// </summary>
    private List<string> PartyContext()
    {
        var context = Scene.Transcript.Select(e => e.Content).ToList();
        if (Session.Story.CurrentChapter.Scenes.LastOrDefault(s => s != Scene && s.Summary is not null)?.Summary is { } previous)
            context.Add(previous);
        return context;
    }

    /// <summary>
    /// In a game with companions, an action a companion may do gets the required parameter "by": who acts (the character
    /// or a companion, by name).
    /// </summary>
    private GmActionDefinition WithActor(GmActionDefinition action) => !action.CompanionsMayAct || Session.Companions.Count == 0 ? action : action with
    {
        Parameters =
        [
            new GmActionParameter(GmAction.ActorParameter,
                GmSchema.Enum([Character.Name, .. _companions.Select(c => c.Character.Name), .. action.GroupMayAct ? [Party.GroupName(Language)] : Array.Empty<string>()]),
                action.GroupMayAct
                    ? new($"qui agit : le personnage, ou le compagnon à qui le joueur le demande (ses propres compétences et ressources sont utilisées), ou « {Party.GroupName(Language.French)} » quand tous le font ensemble (se faufiler, escalader, chercher à plusieurs) : chacun fait le test, réussi si au moins la moitié réussit",
                        $"who acts: the character, or the companion the player asks to (their own abilities and resources are used), or \"{Party.GroupName(Language.English)}\" when they all do it together (sneaking, climbing, searching together): each makes the check, a success if at least half succeed")
                    : new("qui agit : le personnage, ou le compagnon à qui le joueur le demande (ses propres compétences et ressources sont utilisées)",
                        "who acts: the character, or the companion the player asks to (their own abilities and resources are used)")),
            .. action.Parameters,
        ],
    };

    /// <summary>"Mira — …": what a companion did, for the player and the GM.</summary>
    private static LocalizedText Done(PartyMember? companion, LocalizedText text) =>
        companion is null || companion.IsHero || text == LocalizedText.Empty ? text : LocalizedText.Create(l => $"{companion.Name} — {text[l]}");

    private static GmActionResult Done(PartyMember? companion, GmActionResult result) => companion is null || companion.IsHero ? result : result switch
    {
        GmActionApplied applied => applied with { Note = Done(companion, applied.Note), GmReport = applied.GmReport is { } report ? Done(companion, report) : null },
        GmRollRequired roll => roll with { Description = Done(companion, roll.Description) },
        GmActionRejected rejected => rejected with { Reason = Done(companion, rejected.Reason) },
        _ => result,
    };

    /// <summary>The answer schema; during an adventure scene with exits, it requires the "scene" field.</summary>
    private LlmJsonSchema CurrentSchema()
    {
        var opening = _opening == Opening.None ? null
            : new Dictionary<string, IReadOnlyList<string>> { [OpeningConditions.TimeField] = OpeningConditions.TimeChoices(Language) };
        // In the town of an open world: "scene" takes the quest or the dungeon floor the player goes to, or stays in town.
        if (InTown)
            return GmResponse.Schema(_actions.Where(a => !PlannedOnly(a.Type)), TownSceneChoices, decisions: _decisions, suggestions: _options.SuggestActions,
                rolls: GmResponse.RollChoices(Language), opening: opening);
        if (Adventure is null)
            return opening is null ? _schema
                : GmResponse.Schema(_actions, decisions: _decisions, suggestions: _options.SuggestActions, rolls: GmResponse.RollChoices(Language), opening: opening);
        var scenes = AdventureActions.SceneChoices(Adventure, Session.Adventure!, Language);
        if (scenes is not null && CanGenerateScene)
            scenes = [.. scenes, AdventureActions.OffScriptLabel[Language]];
        var checks = AdventureActions.CheckChoices(Adventure, Session.Adventure!, Language);
        var fights = AdventureActions.FightChoices(Adventure, Session.Adventure!, _rules, Language, Session.World);
        var rewards = AdventureActions.RewardChoices(Adventure, Session.Adventure!, Language, _concluding);
        // Actions only planned rewards grant (XP) are left out of the schema while they are forbidden.
        bool forbidden = _actions.Any(a => PlannedOnly(a.Type));
        return scenes is null && checks is null && fights is null && rewards is null && !forbidden && opening is null ? _schema
            : GmResponse.Schema(_actions.Where(a => !PlannedOnly(a.Type)), scenes, checks, fights, _decisions, _options.SuggestActions, GmResponse.RollChoices(Language), rewards, opening);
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

    /// <summary>The engine asks more of the GM model (<see cref="GmQuality.Medium"/>).</summary>
    private bool Medium => _options.Quality >= GmQuality.Medium;

    /// <summary>
    /// System prompt, then the current scene as a conversation (consecutive messages of the same role merged). With a known
    /// context (<paramref name="budget"/>), the least useful sections are left out until the prompt fits
    /// (<see cref="PromptBudget.CutOrder"/>), and logged (<see cref="PromptTrimmed"/>).
    /// </summary>
    /// <param name="reminder">Replaces the usual reminder appended to the last message.</param>
    private List<LlmMessage> BuildMessages(string? reminder, PromptBudget? budget)
    {
        Perceive();
        RefreshCatalog();
        reminder ??= Reminder();
        var parts = GmPrompts.SystemParts(Session, _rules, Character, [.. _actions.Where(a => !PlannedOnly(a.Type))], Adventure, _options.SuggestActions, _options.WorldTools.Count > 0, PartyRules, catalog: _context, opening: _opening is Opening.NewGame or Opening.NextAdventure, adult: AdultContentActive);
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
                // Dice lines kept by an older game: shown again, the model would copy them.
                ? (LlmRole.Assistant, GmResponse.TryParse(entry.Content, out var told, out _) && told.DiceWritten is not null ? told.ToJson() : entry.Content)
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
    private string Reminder()
    {
        var reminder = GmPrompts.Reminder(Language, Character.Name, _options.SuggestActions);
        if (Medium)
            reminder += " " + GmPrompts.Freedom(Language, Character.Name);
        if (_options.SuggestActions && _previousSuggestions.Count > 0)
            reminder += " " + GmPrompts.PreviousSuggestions(Language, _previousSuggestions);
        reminder += " " + (_opening switch
        {
            Opening.None => GmPrompts.TimeReminder(Language, Session.Story.Time),
            Opening.Scene => OpeningConditions.SceneInstruction(Language, Session.Story.Time),
            _ => OpeningConditions.Instruction(Language, Session.Story.Time),
        });
        if (_rules.GmReminder[Language] is { Length: > 0 } systemReminder)
            reminder += " " + systemReminder;
        foreach (var decision in _decisions)
            reminder += " " + decision.Instruction;
        if (TownReminder() is { } town)
            reminder += " " + town;
        if (Adventure is not null && AdventureActions.Reminder(Adventure, Session.Adventure!, Language, AdventureSceneInputs()) is { Length: > 0 } adventureReminder)
            reminder += " " + adventureReminder;
        if (Medium && Adventure is not null && AdventureActions.ToDiscover(Adventure, Session.Adventure!, Session.World, Language) is { Length: > 0 } discover)
            reminder += " " + discover;
        if (Medium && Adventure is not null && AdventureActions.Elsewhere(Adventure, Session.Adventure!, Session.World, Language) is { Length: > 0 } elsewhere)
            reminder += " " + elsewhere;
        if (Medium && Adventure is not null && AdventureActions.FoesComing(Adventure, Session.Adventure!, _rules, Language, Session.World) is { Length: > 0 } foes)
            reminder += " " + foes;
        if (Medium && _options.SuggestActions && Adventure is not null
            && AdventureActions.OpenGoals(Adventure, Session.Adventure!, Language, AdventureSceneInputs()) is { Length: > 0 } goals)
            reminder += " " + goals;
        if (DepartureRewards() is { } departure)
            reminder += " " + departure;
        if (CanGenerateScene)
            reminder += " " + AdventureActions.OffScriptReminder(Language);
        if (PartyRules.Situation[Language] is { Length: > 0 } situation)
            reminder += " " + situation;
        if (RecruitReminder() is { } recruits)
            reminder += " " + recruits[Language];
        if (GmPrompts.Party(Session.World, Language, PartyContext()) is { Length: > 0 } party)
            reminder += " " + party;
        if (Medium && GmPrompts.PartyStates(Session.World, Language) is { Length: > 0 } states)
            reminder += " " + states;
        return reminder;
    }
}

/// <summary>
/// What a call to the GM is for: an ordinary turn, or one of the moments that matter, answered by the model of
/// <see cref="ModelRole.KeyMoments"/> (the GM's own when the player gave none).
/// </summary>
public enum GmTurnKind
{
    /// <summary>An everyday turn: exploration, dialogue, a check.</summary>
    Ordinary,
    /// <summary>The first answer of a scene: the opening of a game, of an adventure, of a scene or of a stay in town.</summary>
    SceneStart,
    /// <summary>A fight told: its opening, its decisive moments, its outcome.</summary>
    Fight,
    /// <summary>The final scene of an adventure and its conclusion, the hero's death.</summary>
    Ending,
}
