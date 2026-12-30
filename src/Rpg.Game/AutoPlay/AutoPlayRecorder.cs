using Rpg.AI;
using Rpg.Game.GameMaster;
using Rpg.Localization;

namespace Rpg.Game.AutoPlay;

/// <summary>
/// Fills an <see cref="AutoPlayReport"/>: the models given to the engine are wrapped (<see cref="Record(IModelSet)"/>) so that every call is
/// measured, and after each engine step (<see cref="EndStep"/>) the new events of the game log are read — rejected answers
/// matched to their calls, refused actions, continuity nets, scenes, fights, levels.
/// </summary>
/// <param name="maxCorrections">The engine's <see cref="GameEngineOptions.MaxCorrections"/>: a rejection past it is a fallback.</param>
public sealed class AutoPlayRecorder(AutoPlayReport report, int maxCorrections = 2)
{
    private readonly Lock _lock = new();
    /// <summary>The raw answers of the current step's calls, to recognize the rejected ones (not kept in the report).</summary>
    private readonly Dictionary<AutoPlayCall, string> _responses = [];

    public AutoPlayReport Report { get; } = report;

    /// <summary>Number of player inputs sent so far (calls and events are attached to it).</summary>
    public int Input { get; set; } = report.Inputs.Count;

    /// <summary>The models, measured: give the engine these.</summary>
    public IModelSet Record(IModelSet models) => new RecordedModelSet(models, OnCall);

    /// <summary>One provider, measured.</summary>
    /// <param name="source">Its role's name (<see cref="ModelRoles.Name"/>); what each call is for is read from its request.</param>
    public ILlmProvider Record(ILlmProvider inner, string source) => new RecordingProvider(inner, source, OnCall);

    private void OnCall(LlmCallRecord record)
    {
        var request = record.Request;
        lock (_lock)
        {
            var call = new AutoPlayCall
            {
                Index = Report.Calls.Count + 1,
                Input = Input,
                Role = RoleOf(request),
                Source = record.Source,
                Started = record.Started,
                Seconds = Math.Round(record.Duration.TotalSeconds, 2),
                PromptCharacters = request.Messages.Sum(m => m.Content.Length),
                Messages = request.Messages.Count,
                ResponseCharacters = record.Response.Length,
                Failure = record.Error is null ? null : record.Error is LocalizedException localized ? localized.Text[Report.Language] : record.Error.Message,
            };
            Report.Calls.Add(call);
            _responses[call] = record.Response;
        }
    }

    /// <summary>What a call is for, from its request: the answer schema, else the summarizer's instructions.</summary>
    public static string RoleOf(LlmRequest request) => request.JsonSchema?.Name switch
    {
        null => request.Messages.FirstOrDefault() is { Role: LlmRole.System } system
            && (system.Content == GmPrompts.CondenseSystem(Language.French) || system.Content == GmPrompts.CondenseSystem(Language.English))
            ? AutoPlayRole.Condensation
            : AutoPlayRole.Summary,
        var name when name == GmResponse.NarrationSchema.Name => AutoPlayRole.Narration,
        var name when name == GmResponse.SuggestionsSchema.Name => AutoPlayRole.Suggestions,
        Engine.IntentReader.SchemaName => AutoPlayRole.Intents,
        "gm_actions" => AutoPlayRole.Rewards,
        "adventure_scene" => AutoPlayRole.Scene,
        _ => AutoPlayRole.Gm,
    };

    /// <summary>Adds an event at the current input.</summary>
    public void Event(string kind, string text)
    {
        lock (_lock)
            Report.Events.Add(new AutoPlayEvent(Input, kind, text));
    }

    /// <summary>
    /// After an engine step: matches the answers rejected during the step (<see cref="GmAnswerRejected"/>) to their calls, then,
    /// when the step <paramref name="succeeded"/>, records its notable events. A failed step's calls are marked discarded (the
    /// game goes back to its last save).
    /// </summary>
    /// <param name="callFrom">Number of calls before the step.</param>
    /// <param name="logFrom">Number of log events before the step.</param>
    /// <param name="levelBefore">The character's level before the step.</param>
    public void EndStep(GameEngine engine, int callFrom, int logFrom, int? levelBefore, bool succeeded)
    {
        var session = engine.Session;
        var language = session.Language;
        var events = session.Log.Skip(logFrom).ToList();
        lock (_lock)
        {
            var calls = Report.Calls.Skip(callFrom).ToList();
            MatchRejections(calls.Where(c => AutoPlayRole.IsChecked(c.Role)).ToList(), events.OfType<GmAnswerRejected>().ToList());
            _responses.Clear();
            if (!succeeded)
            {
                foreach (var call in calls)
                    call.Discarded = true;
                return;
            }
        }

        var companions = engine.Companions.Select(c => c.Character.Name).ToList();
        foreach (var gameEvent in events)
        {
            Record(gameEvent, language);
            // What a companion did out of fights, and how the party stands after a fight.
            switch (gameEvent)
            {
                case ActionApplied { Action: { } action } applied when action.GetText(Rules.GmAction.ActorParameter) is { } by
                    && companions.Any(name => World.WorldState.SameName(name, by)):
                    Event(AutoPlayEventKind.CompanionAction, $"{applied.Type}{Colon(language)}{OneLine(applied.Note[language])}");
                    break;
                case RollResolved roll when companions.Any(name => roll.Detail[language].StartsWith(name + " — ", StringComparison.Ordinal)):
                    Event(AutoPlayEventKind.CompanionAction, $"{roll.Type}{Colon(language)}{OneLine(roll.Detail[language])}");
                    break;
                case EncounterEnded when companions.Count > 0:
                    Event(AutoPlayEventKind.Party, string.Join(" ; ", Party(engine).Select(p => $"{p.Name}{Colon(language)}{p.Summary}")));
                    break;
            }
        }
        lock (_lock)
            Report.Party = Party(engine);
        if (engine.Character.Level is { } level && levelBefore is { } before && level > before)
            Event(AutoPlayEventKind.LevelUp, language.Pick($"Niveau {level}", $"Level {level}"));
    }

    /// <summary>The character, then the companions, as the rule system sums them up.</summary>
    private static List<AutoPlayPartyMember> Party(GameEngine engine)
    {
        var l = engine.Session.Language;
        return
        [
            new(engine.Character.Name, engine.Character.Summary[l], false, engine.Character.IsDead),
            .. engine.Companions.Select(c => new AutoPlayPartyMember(c.Character.Name, c.Character.Summary[l], true, c.Character.IsDead)),
        ];
    }

    /// <summary>Each rejection belongs to the first call after the previous match whose answer is the rejected content.</summary>
    private void MatchRejections(List<AutoPlayCall> calls, List<GmAnswerRejected> rejections)
    {
        int cursor = 0;
        foreach (var rejection in rejections)
        {
            int found = -1;
            for (int i = cursor; i < calls.Count && found < 0; i++)
                if (!calls[i].Rejected && _responses.GetValueOrDefault(calls[i]) == rejection.Content)
                    found = i;
            if (found < 0)
                continue;
            var call = calls[found];
            call.Rejected = true;
            call.Attempt = rejection.Attempt;
            call.Errors = [.. rejection.Errors];
            call.Nets = [.. rejection.Nets];
            call.Fallback = rejection.Attempt > maxCorrections;
            if (!call.Fallback && found + 1 < calls.Count)
                calls[found + 1].Correction = true;
            cursor = found + 1;
        }
    }

    private void Record(GameEvent gameEvent, Language l)
    {
        switch (gameEvent)
        {
            case ActionApplied applied when !WorldActions.Types.Contains(applied.Type) || applied.Type is WorldActions.ChangeLocation or WorldActions.Travel:
                Event(AutoPlayEventKind.Action, $"{applied.Type}{Colon(l)}{OneLine(applied.Note[l])}");
                break;
            case ActionRejected rejected:
                Event(AutoPlayEventKind.Refused, $"{rejected.Type}{Colon(l)}{OneLine(rejected.Reason[l])}");
                break;
            case RollResolved roll:
                Event(AutoPlayEventKind.Roll, $"{roll.Type}{Colon(l)}{OneLine(roll.Detail[l])}");
                break;
            case GmAnswerRejected answer:
                foreach (var net in answer.Nets.Distinct())
                    Event(net == GmAnswerRejected.RepeatedReward ? AutoPlayEventKind.RepeatedReward : AutoPlayEventKind.Net,
                        $"{net}{Colon(l)}{OneLine(string.Join(" / ", answer.Errors))}");
                break;
            case AdventureSceneStarted scene:
                Event(AutoPlayEventKind.Scene, scene.Title[l]);
                break;
            case SceneGenerated generated:
                Event(AutoPlayEventKind.GeneratedScene, $"{generated.Title} ({generated.SceneId}){Colon(l)}{OneLine(generated.Intent)}");
                break;
            case QuestRewritten rewritten:
                Event(AutoPlayEventKind.QuestRewritten, rewritten.Texts > 0
                    ? l.Pick($"{rewritten.Texts} textes, {rewritten.Attempts} appel(s)", $"{rewritten.Texts} texts, {rewritten.Attempts} call(s)") + (rewritten.Errors.Count > 0 ? Colon(l) + OneLine(string.Join(" / ", rewritten.Errors)) : "")
                    : l.Pick("textes d'origine gardés : ", "original texts kept: ") + OneLine(string.Join(" / ", rewritten.Errors)));
                break;
            case QuestTailored tailored:
                Event(AutoPlayEventKind.QuestTailored, (tailored.Whole ? l.Pick("en entier", "in full") : l.Pick("résumé", "brief")) + (tailored.Personal ? l.Pick(", but personnel", ", personal goal") : "")
                    + (tailored.Title is { } named ? ", " + named : tailored.Personal && tailored.Errors.Count == 0 ? "" : l.Pick(", échec", ", failed"))
                    + l.Pick($", {tailored.Attempts} appel(s)", $", {tailored.Attempts} call(s)") + (tailored.Errors.Count > 0 ? Colon(l) + OneLine(string.Join(" / ", tailored.Errors)) : ""));
                break;
            case MapWritten map:
                Event(AutoPlayEventKind.MapWritten, (map.Written ? map.LocationId : l.Pick("échec", "failed")) + l.Pick($", {map.Attempts} appel(s)", $", {map.Attempts} call(s)")
                    + (map.Errors.Count > 0 ? Colon(l) + OneLine(string.Join(" / ", map.Errors)) : ""));
                break;
            case AdventureStarted adventure:
                Event(AutoPlayEventKind.Adventure, adventure.Title[l]);
                break;
            case AdventureCompleted completed:
                Event(AutoPlayEventKind.AdventureCompleted, completed.AdventureId);
                break;
            case AdventureFailed failed:
                Event(AutoPlayEventKind.AdventureFailed, OneLine(failed.Note[l]));
                break;
            case SceneEnded scene:
                Event(AutoPlayEventKind.StoryScene, $"{scene.Number}. {scene.Title}");
                break;
            case ChapterEnded chapter:
                Event(AutoPlayEventKind.Chapter, $"{chapter.Number}. {chapter.Title}");
                break;
            case EncounterStarted started:
                Event(AutoPlayEventKind.FightStarted, string.Join(" ; ", started.Descriptions.Select(d => OneLine(d[l]))));
                break;
            case EncounterEnded ended:
                // The report's first lines: the outcome and the character's state.
                Event(AutoPlayEventKind.FightEnded, string.Join(" ", ended.Report[l].Split('\n', StringSplitOptions.RemoveEmptyEntries).Take(2)));
                break;
            case CharacterDied died:
                Event(AutoPlayEventKind.Death, died.Name);
                break;
            case ChoicesMade made:
                Event(AutoPlayEventKind.Choices, OneLine(made.Note[l]));
                break;
            case ItemsFound found:
                Event(AutoPlayEventKind.Found, OneLine(found.Note[l]));
                break;
            case RewardsForgone forgone:
                Event(AutoPlayEventKind.RewardsForgone, string.Join(" ; ", forgone.Labels.Select(label => label[l])));
                break;
            case PromptTrimmed trimmed:
                lock (_lock)
                {
                    Report.PromptsTrimmed++;
                    foreach (var section in trimmed.Sections)
                        Report.TrimmedSections[section] = Report.TrimmedSections.GetValueOrDefault(section) + 1;
                }
                break;
            case PromptTruncated truncated:
                lock (_lock)
                    Report.PromptsTruncated++;
                Event(AutoPlayEventKind.PromptTruncated, l.Pick($"envoyé ≈ {truncated.Sent} tokens, lu {truncated.Read}", $"sent ≈ {truncated.Sent} tokens, read {truncated.Read}"));
                break;
            case StoryCondensed condensed:
                Event(AutoPlayEventKind.Condensed, condensed.Chapters
                    ? l.Pick($"chapitres {condensed.First}–{condensed.Last}", $"chapters {condensed.First}–{condensed.Last}")
                    : l.Pick($"scènes {condensed.First}–{condensed.Last}", $"scenes {condensed.First}–{condensed.Last}"));
                break;
        }
    }

    private static string Colon(Language l) => l.Pick(" : ", ": ");

    private static string OneLine(string text) => string.Join(" ", text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
}
