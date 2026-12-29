using Rpg.Localization;

namespace Rpg.Game.AutoPlay;

/// <summary>
/// What an automatic game (<see cref="AutoPlayer"/>) recorded: every model call, the engine's notable events, the inputs sent and
/// why it stopped. Written as JSON (read back to resume) and Markdown (<see cref="AutoPlayReportWriter"/>).
/// </summary>
public sealed class AutoPlayReport
{
    public string GameId { get; set; } = "";
    public string Title { get; set; } = "";
    public string SystemId { get; set; } = "";
    public string Character { get; set; } = "";
    public Language Language { get; set; }
    public ulong Seed { get; set; }
    /// <summary>The models used (as the application describes them: preset, model, summary model…).</summary>
    public string Model { get; set; } = "";
    /// <summary>The campaign, world or adventure played.</summary>
    public string Setting { get; set; } = "";
    public DateTimeOffset Started { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset Updated { get; set; } = DateTimeOffset.Now;
    /// <summary>Number of runs (a resumed game adds one).</summary>
    public int Runs { get; set; }
    public int Rolls { get; set; }
    public int EncounterCommands { get; set; }
    public int ChoicesMade { get; set; }
    public List<AutoPlayInputRecord> Inputs { get; set; } = [];
    public List<AutoPlayCall> Calls { get; set; } = [];
    public List<AutoPlayEvent> Events { get; set; } = [];
    /// <summary>The party as it stands (the character first, then the companions), updated after each step.</summary>
    public List<AutoPlayPartyMember> Party { get; set; } = [];
    /// <summary>GM prompts shortened to fit the model's context (<see cref="PromptTrimmed"/>), and how often each section was left out.</summary>
    public int PromptsTrimmed { get; set; }
    public Dictionary<string, int> TrimmedSections { get; set; } = [];
    /// <summary>GM prompts the model's server cut itself (<see cref="PromptTruncated"/>).</summary>
    public int PromptsTruncated { get; set; }
    /// <summary>Why the last run stopped; null while it goes on.</summary>
    public AutoPlayStop? Stop { get; set; }
    /// <summary>Totals, computed when the report is written.</summary>
    public AutoPlaySummary? Summary { get; set; }
}

/// <summary>A member of the party: the character or a companion, with the rule system's summary (class, level, hit points).</summary>
public sealed record AutoPlayPartyMember(string Name, string Summary, bool Companion, bool Dead);

/// <summary>An input sent to the GM: its number (from 1), text and <see cref="AutoPlayInputSource"/>.</summary>
public sealed record AutoPlayInputRecord(int Index, string Text, string Source, DateTimeOffset At);

/// <summary>What a model call was for (<see cref="AutoPlayCall.Role"/>).</summary>
public static class AutoPlayRole
{
    /// <summary>The GM's main answer (narration, actions, answer fields).</summary>
    public const string Gm = "gm";
    /// <summary>A narration without actions (decisive moments of a fight, epilogues).</summary>
    public const string Narration = "narration";
    /// <summary>The suggestions an answer left empty, asked for alone.</summary>
    public const string Suggestions = "suggestions";
    /// <summary>What the player attempts, sorted by kind for the nets.</summary>
    public const string Intents = "intents";
    /// <summary>The "forgotten rewards" call when leaving a scene.</summary>
    public const string Rewards = "rewards";
    /// <summary>A scene or chapter summary.</summary>
    public const string Summary = "summary";
    /// <summary>Old summaries folded into one (hierarchical memory).</summary>
    public const string Condensation = "condensation";
    /// <summary>A scene written by the author model out of the adventure's frame.</summary>
    public const string Scene = "scene";

    /// <summary>Calls whose answers the engine validates (and may reject).</summary>
    public static bool IsChecked(string role) => role is Gm or Narration or Rewards;
}

/// <summary>One call to a model.</summary>
public sealed class AutoPlayCall
{
    public int Index { get; set; }
    /// <summary>Number of player inputs sent before the call (0: the opening).</summary>
    public int Input { get; set; }
    public string Role { get; set; } = "";
    /// <summary>Which provider made it ("gm", "summarizer").</summary>
    public string Source { get; set; } = "";
    public DateTimeOffset Started { get; set; }
    public double Seconds { get; set; }
    public int PromptCharacters { get; set; }
    public int Messages { get; set; }
    public int ResponseCharacters { get; set; }
    /// <summary>The engine rejected the answer (errors sent back for correction, or fallback after the last attempt).</summary>
    public bool Rejected { get; set; }
    /// <summary>The attempt that was rejected (1 = first answer).</summary>
    public int? Attempt { get; set; }
    public List<string> Errors { get; set; } = [];
    /// <summary>The engine's continuity nets behind the rejection (<see cref="GmAnswerRejected.Nets"/>).</summary>
    public List<string> Nets { get; set; } = [];
    /// <summary>This call answers a correction (the previous answer was rejected).</summary>
    public bool Correction { get; set; }
    /// <summary>Rejected at the last attempt: the engine kept what it could of the answer.</summary>
    public bool Fallback { get; set; }
    /// <summary>The call failed (model error, timeout…).</summary>
    public string? Failure { get; set; }
    /// <summary>The call belonged to a turn that failed and was replayed from the last save.</summary>
    public bool Discarded { get; set; }
}

/// <summary>Kinds of <see cref="AutoPlayEvent"/>.</summary>
public static class AutoPlayEventKind
{
    public const string Scene = "scene";
    public const string StoryScene = "storyScene";
    public const string Chapter = "chapter";
    public const string Adventure = "adventure";
    public const string AdventureCompleted = "adventureCompleted";
    public const string AdventureFailed = "adventureFailed";
    public const string FightStarted = "fightStarted";
    public const string FightEnded = "fightEnded";
    public const string Death = "death";
    public const string LevelUp = "levelUp";
    public const string Choices = "choices";
    public const string ChoicesFailed = "choicesFailed";
    /// <summary>A rule-system action applied (rest, items, XP…) or a move.</summary>
    public const string Action = "action";
    public const string Roll = "roll";
    /// <summary>The model declined to answer an input (its safety classifiers): the engine never offers that input again.</summary>
    public const string Refusal = "refusal";
    /// <summary>An action refused by the engine or the rule system.</summary>
    public const string Refused = "refused";
    /// <summary>A continuity net of the engine sent the answer back (missed intent, item or companion, scene change).</summary>
    public const string Net = "net";
    public const string RepeatedReward = "repeatedReward";
    public const string Found = "found";
    /// <summary>Planned rewards of a scene left without them.</summary>
    public const string RewardsForgone = "rewardsForgone";
    public const string Condensed = "condensed";
    public const string ModelFailure = "modelFailure";
    /// <summary>Something a companion did out of fights (an action or a roll "by" them).</summary>
    public const string CompanionAction = "companionAction";
    /// <summary>The party's state after a fight (each member's summary), in a game with companions.</summary>
    public const string Party = "party";
    /// <summary>A scene written for the game out of the adventure's frame.</summary>
    public const string GeneratedScene = "generatedScene";
    /// <summary>The texts of an accepted quest fitted to the game by the author model, or left as they were.</summary>
    public const string QuestRewritten = "questRewritten";
    /// <summary>A quest the author model wrote for the game: its brief, then the whole once accepted.</summary>
    public const string QuestTailored = "questTailored";
    public const string MapWritten = "mapWritten";
    /// <summary>The model's server cut the GM's prompt to fit its context (<see cref="PromptTruncated"/>).</summary>
    public const string PromptTruncated = "promptTruncated";
}

/// <summary>Something notable during the game, after input number <see cref="Input"/>, in the game's language.</summary>
public sealed record AutoPlayEvent(int Input, string Kind, string Text);

/// <summary>Why an automatic game stopped (<see cref="AutoPlayStopReason"/>) and where the story stood.</summary>
public sealed record AutoPlayStop(string Reason, string Detail, int Input, string? Adventure, string? Scene, string? Place, DateTimeOffset At);

public static class AutoPlayStopReason
{
    /// <summary>The adventure (or the campaign's last one) is completed.</summary>
    public const string Completed = "completed";
    public const string Died = "died";
    public const string MaxInputs = "maxInputs";
    public const string ModelFailures = "modelFailures";
    /// <summary>Nothing moves (an encounter refusing its automatic turn, an endless fight).</summary>
    public const string Stuck = "stuck";
    /// <summary>
    /// Every input the automatic player could send was declined by the model (<see cref="Rpg.AI.LlmFailure.Refused"/>): a
    /// human player would reword or change model, which an automatic player cannot do.
    /// </summary>
    public const string NothingToSay = "nothingToSay";
    public const string Cancelled = "cancelled";
    /// <summary>An unexpected error (a bug): see the detail.</summary>
    public const string Error = "error";
}

/// <summary>Totals of a report.</summary>
public sealed record AutoPlaySummary(
    int Inputs, int Rolls, int EncounterCommands, int ChoicesMade,
    int Calls, int FailedCalls, int RejectedAnswers, int Corrections, int Fallbacks, double CorrectionsPer10Inputs,
    double MedianSeconds, double MaxSeconds, double TotalSeconds, int MaxPromptCharacters, int MaxPromptMessages,
    int RefusedActions, IReadOnlyDictionary<string, int> Nets, IReadOnlyDictionary<string, int> InputSources,
    int ScenesReached, int AdventuresStarted, int AdventuresCompleted, int Fights, int LevelUps, bool Died,
    IReadOnlyList<AutoPlayRoleSummary> Roles)
{
    /// <summary>Actions and rolls made by companions out of fights.</summary>
    public int CompanionActions { get; init; }

    /// <summary>Companions in the party / those who died.</summary>
    public int Companions { get; init; }

    public int CompanionsDead { get; init; }

    /// <summary>Scenes written for the game out of the adventure's frame.</summary>
    public int GeneratedScenes { get; init; }

    /// <summary>GM prompts shortened to fit the model's context, sections left out (count per section), prompts cut by the server.</summary>
    public int PromptsTrimmed { get; init; }

    public IReadOnlyDictionary<string, int> TrimmedSections { get; init; } = new Dictionary<string, int>();

    public int PromptsTruncated { get; init; }

    public static AutoPlaySummary Of(AutoPlayReport report)
    {
        var calls = report.Calls;
        var durations = calls.Select(c => c.Seconds).ToList();
        var rejected = calls.Count(c => c.Rejected);
        var events = report.Events;
        return new(
            report.Inputs.Count, report.Rolls, report.EncounterCommands, report.ChoicesMade,
            calls.Count, calls.Count(c => c.Failure is not null), rejected, calls.Count(c => c.Correction), calls.Count(c => c.Fallback),
            report.Inputs.Count == 0 ? 0 : Math.Round(rejected * 10.0 / report.Inputs.Count, 2),
            Median(durations), durations.Count == 0 ? 0 : durations.Max(), Math.Round(durations.Sum(), 1),
            calls.Count == 0 ? 0 : calls.Max(c => c.PromptCharacters), calls.Count == 0 ? 0 : calls.Max(c => c.Messages),
            events.Count(e => e.Kind == AutoPlayEventKind.Refused),
            calls.SelectMany(c => c.Nets).GroupBy(n => n).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count()),
            report.Inputs.GroupBy(i => i.Source).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count()),
            events.Count(e => e.Kind == AutoPlayEventKind.Scene), events.Count(e => e.Kind == AutoPlayEventKind.Adventure),
            events.Count(e => e.Kind == AutoPlayEventKind.AdventureCompleted), events.Count(e => e.Kind == AutoPlayEventKind.FightStarted),
            events.Count(e => e.Kind == AutoPlayEventKind.LevelUp), events.Any(e => e.Kind == AutoPlayEventKind.Death),
            [.. calls.GroupBy(c => c.Role).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => new AutoPlayRoleSummary(
                g.Key, g.Count(), Median([.. g.Select(c => c.Seconds)]), g.Max(c => c.Seconds), Math.Round(g.Sum(c => c.Seconds), 1),
                g.Max(c => c.PromptCharacters), g.Max(c => c.Messages), g.Count(c => c.Rejected), g.Count(c => c.Failure is not null)))])
        {
            CompanionActions = events.Count(e => e.Kind == AutoPlayEventKind.CompanionAction),
            Companions = report.Party.Count(p => p.Companion),
            CompanionsDead = report.Party.Count(p => p.Companion && p.Dead),
            GeneratedScenes = events.Count(e => e.Kind == AutoPlayEventKind.GeneratedScene),
            PromptsTrimmed = report.PromptsTrimmed,
            TrimmedSections = new SortedDictionary<string, int>(report.TrimmedSections, StringComparer.Ordinal),
            PromptsTruncated = report.PromptsTruncated,
        };
    }

    private static double Median(List<double> values)
    {
        if (values.Count == 0)
            return 0;
        var sorted = values.Order().ToList();
        int middle = sorted.Count / 2;
        return Math.Round(sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2, 2);
    }
}

public sealed record AutoPlayRoleSummary(string Role, int Calls, double MedianSeconds, double MaxSeconds, double TotalSeconds,
    int MaxPromptCharacters, int MaxPromptMessages, int Rejected, int Failed);
