using Rpg.Game.AutoPlay;

namespace Rpg.Game.Evaluation;

/// <summary>
/// The engine's measures of a bench game: nothing depends on the narration's text, only on what the engine counted —
/// answers sent back (by net), refused actions, scenes reached, rewards lost, model failures, latency.
/// </summary>
/// <param name="Nets">Rejections per net (<see cref="GmAnswerRejected.AllNets"/>, zeros included).</param>
public sealed record BenchMetrics(
    int Inputs, int Calls, int FailedCalls, int RejectedAnswers, int Corrections, int Fallbacks, double RejectionsPer10Inputs,
    IReadOnlyDictionary<string, int> Nets, int RefusedActions, int ScenesReached, int AdventuresCompleted, int RewardsForgone,
    int Fights, bool Died, double MedianSeconds, double TotalSeconds, int MaxPromptCharacters, string Stop)
{
    public static BenchMetrics Of(AutoPlayReport report, GameSession? session)
    {
        var summary = AutoPlaySummary.Of(report);
        var nets = GmAnswerRejected.AllNets.Concat(summary.Nets.Keys).Distinct(StringComparer.Ordinal)
            .ToDictionary(n => n, n => summary.Nets.GetValueOrDefault(n), StringComparer.Ordinal);
        // The labels lost, from the game's log when there is one (a report event joins them).
        int forgone = session?.Log.OfType<RewardsForgone>().Sum(r => r.Labels.Count)
            ?? report.Events.Count(e => e.Kind == AutoPlayEventKind.RewardsForgone);
        return new BenchMetrics(
            summary.Inputs, summary.Calls, summary.FailedCalls, summary.RejectedAnswers, summary.Corrections, summary.Fallbacks,
            summary.CorrectionsPer10Inputs, nets, summary.RefusedActions, summary.ScenesReached, summary.AdventuresCompleted, forgone,
            summary.Fights, summary.Died, summary.MedianSeconds, summary.TotalSeconds, summary.MaxPromptCharacters, report.Stop?.Reason ?? "");
    }
}
