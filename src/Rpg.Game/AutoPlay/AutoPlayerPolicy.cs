using Rpg.Game.Engine;
using Rpg.Game.Rules;
using Rpg.Localization;

using Rpg.Game.GameMaster;

namespace Rpg.Game.AutoPlay;

/// <summary>An input chosen by an automatic player, and where it comes from (<see cref="AutoPlayInputSource"/>).</summary>
public sealed record AutoPlayerInput(string Text, string Source);

/// <summary>Where an automatic player's input comes from.</summary>
public static class AutoPlayInputSource
{
    /// <summary>What the GM left for later in the previous input (<see cref="GameSession.Remaining"/>).</summary>
    public const string Remaining = "remaining";
    /// <summary>One of the GM's suggestions (<see cref="GameSession.Suggestions"/>).</summary>
    public const string Suggestion = "suggestion";
    /// <summary>A generic input when the GM offered nothing new.</summary>
    public const string Fallback = "fallback";
    /// <summary>Heading for an exit of the current adventure scene, when the GM offered nothing new.</summary>
    public const string Exit = "exit";
    /// <summary>A request to a companion (<see cref="SuggestionPolicy.CompanionRequests"/>), once per scene.</summary>
    public const string Companion = "companion";
    /// <summary>What the character's situation calls for (<see cref="Rules.IPartyRules.SuggestedInputs"/>), sent again in a scene.</summary>
    public const string Character = "character";
    /// <summary>Not an input to the GM: the engine moved a stalled scene on (<see cref="AutoPlayerOptions.ForceProgressAfter"/>).</summary>
    public const string Progress = "progress";
}

/// <summary>
/// How an automatic player decides (<see cref="AutoPlayer"/>): what to say to the GM when free to act, and how to answer the
/// character's pending choices. Rolls and encounters are handled by the runner itself.
/// </summary>
public interface IAutoPlayerPolicy
{
    /// <summary>
    /// The next input to the GM; called only when the player may act (<see cref="GameEngine.AwaitsPlayer"/>). Null: nothing
    /// left to say (every candidate was declined by the model, <see cref="GameEngine.IsRefusedInput"/>), and the game stops.
    /// </summary>
    Task<AutoPlayerInput?> ChooseInputAsync(GameEngine engine, CancellationToken cancellationToken = default);

    /// <summary>Complete answers to the character's pending choices (a new level…), or null when none could be found.</summary>
    IReadOnlyList<IReadOnlyList<string>>? AnswerChoices(GameEngine engine, ICharacterChoices choices);
}

/// <summary>
/// Follows the GM: what it left for later first, else one of its suggestions (the first, or with <paramref name="vary"/> one
/// picked from the seed and the turn) — in both cases only inputs not already sent in the current adventure scene (or among
/// the last <see cref="RecentInputs"/> outside adventures), so a GM going round in circles does not hold the player; once per
/// scene, after its first input, a request to a companion comes before the suggestions —, else
/// a generic input, once per scene, then heading for an exit of the adventure scene (each in turn). Pending choices take the first valid
/// option of each question (rotated from the seed with <paramref name="vary"/>). Deterministic: the same game state and seed
/// give the same decisions, across resumed runs.
/// </summary>
public sealed class SuggestionPolicy(ulong seed, bool vary = false) : IAutoPlayerPolicy
{
    public Task<AutoPlayerInput?> ChooseInputAsync(GameEngine engine, CancellationToken cancellationToken = default)
    {
        var session = engine.Session;
        var sent = SentInScene(engine);
        // An input the model declined is never sent again: it would be declined again (the engine keeps them).
        bool Fresh(string input) => !sent.Contains(TextKeys.Normalize(input)) && !engine.IsRefusedInput(input);
        static Task<AutoPlayerInput?> Chosen(string text, string source) => Task.FromResult<AutoPlayerInput?>(new AutoPlayerInput(text, source));
        // Free play with quests at hand: the player asks for work, then takes the first quest.
        if (engine.QuestOffers is [var quest, ..])
            foreach (var input in new[] { QuestPrompts.LookForWork, QuestPrompts.Accept(quest) })
                if (Fresh(input[session.Language]))
                    return Chosen(input[session.Language], AutoPlayInputSource.Suggestion);
        var remaining = session.Remaining.FirstOrDefault(Fresh);
        if (remaining is not null)
            return Chosen(remaining, AutoPlayInputSource.Remaining);
        // What the character's situation calls for (a torch burnt out in the dark…) may come back in a scene: sent again,
        // unless it was the last input (the GM did not act on it) or already sent MaxRepeats times there.
        var inputs = session.Log.OfType<PlayerActed>().Select(p => TextKeys.Normalize(p.Text)).ToList();
        var last = inputs.LastOrDefault();
        var needed = engine.PartyRules.SuggestedInputs.Select(i => i[session.Language])
            .FirstOrDefault(i => TextKeys.Normalize(i) is var key && sent.Contains(key) && key != last
                && inputs.Skip(SceneStart(engine)).Count(k => k == key) < MaxRepeats && !engine.IsRefusedInput(i));
        if (needed is not null)
            return Chosen(needed, AutoPlayInputSource.Character);
        if (sent.Count > 0 && CompanionInput(engine, sent) is { } request && !engine.IsRefusedInput(request))
            return Chosen(request, AutoPlayInputSource.Companion);
        var fresh = session.Suggestions.Where(Fresh).ToList();
        if (fresh.Count > 0)
        {
            int index = vary ? (int)(Mix(seed, (ulong)session.Turn) % (ulong)fresh.Count) : 0;
            return Chosen(fresh[index], AutoPlayInputSource.Suggestion);
        }
        // The generic input once in the scene, then its exits.
        var fallback = FallbackInput(session.Language);
        if ((sent.Contains(TextKeys.Normalize(fallback)) || engine.IsRefusedInput(fallback)) && ExitInput(engine, sent, engine.IsRefusedInput) is { } exit)
            return Chosen(exit, AutoPlayInputSource.Exit);
        // Everything left was declined by the model: there is nothing to say that it would answer.
        return Task.FromResult(engine.IsRefusedInput(fallback) ? null : new AutoPlayerInput(fallback, AutoPlayInputSource.Fallback));
    }

    /// <summary>Inputs looked at outside adventures (or once completed) to avoid repeating an input.</summary>
    public const int RecentInputs = 12;

    /// <summary>Most times an input the character's situation calls for is sent in one scene.</summary>
    public const int MaxRepeats = 3;

    private static bool InAdventure(GameEngine engine) => engine.Adventure is not null && engine.Session.Adventure is { Completed: false };

    /// <summary>Index, among the player's inputs, of the first one of the current adventure scene (else of the last <see cref="RecentInputs"/>).</summary>
    private static int SceneStart(GameEngine engine)
    {
        var log = engine.Session.Log;
        int count = log.OfType<PlayerActed>().Count();
        if (!InAdventure(engine))
            return Math.Max(0, count - RecentInputs);
        return count - log.SinceAdventureScene().OfType<PlayerActed>().Count();
    }

    /// <summary>Normalized inputs already sent in the current adventure scene (else the last <see cref="RecentInputs"/>).</summary>
    private static HashSet<string> SentInScene(GameEngine engine) =>
        [.. engine.Session.Log.OfType<PlayerActed>().Skip(SceneStart(engine)).Select(p => TextKeys.Normalize(p.Text))];

    /// <summary>"Je me mets en route : Le sentier des Ronces." for the first exit of the current scene not headed for yet.</summary>
    private static string? ExitInput(GameEngine engine, HashSet<string> sent, Func<string, bool> refused)
    {
        if (engine.Adventure is not { } adventure || engine.Session.Adventure is not { Completed: false } progress
            || adventure.FindScene(progress.SceneId) is null)
            return null;
        var l = engine.Session.Language;
        return Adventures.AdventureTasks.WithinReach(adventure, progress)
            .Select(e => adventure.FindScene(e.Scene)?.Title[l])
            .OfType<string>()
            .Select(title => l.Pick($"Je me mets en route : {title}.", $"I set out: {title}."))
            .FirstOrDefault(input => !sent.Contains(TextKeys.Normalize(input)) && !refused(input));
    }

    /// <summary>
    /// A request to a living companion, once per adventure scene (or among the recent inputs outside adventures), after the
    /// player's first input there: the companions take part out of fights too. The companion and the request turn with the turn.
    /// </summary>
    private static string? CompanionInput(GameEngine engine, HashSet<string> sent)
    {
        var session = engine.Session;
        var names = session.Companions
            .Select(c => session.World.Npcs.FirstOrDefault(n => n.Id == c.NpcId))
            .Where(n => n is { Status: World.NpcStatus.Alive })
            .Select(n => n!.Name).ToList();
        if (names.Count == 0)
            return null;
        var requests = names.SelectMany(name => CompanionRequests(session.Language, name)).ToList();
        if (requests.Any(r => sent.Contains(TextKeys.Normalize(r))))
            return null;
        return requests[(int)((ulong)session.Turn % (ulong)requests.Count)];
    }

    /// <summary>What the automatic player asks a companion.</summary>
    public static IReadOnlyList<string> CompanionRequests(Language language, string name) =>
    [
        language.Pick($"Je demande à {name} d'observer les environs et de me dire ce qui attire son attention.",
            $"I ask {name} to look around and tell me what catches their eye."),
        language.Pick($"Je demande à {name} ce qu'il faut faire maintenant, à son avis.",
            $"I ask {name} what we should do now, in their view."),
    ];

    public IReadOnlyList<IReadOnlyList<string>>? AnswerChoices(GameEngine engine, ICharacterChoices choices) =>
        AutoChoices.Answer(choices.Next, vary ? (int)(Mix(seed, (ulong)engine.Session.Turn + 7919) % 997) : 0);

    /// <summary>The input sent when the GM offers nothing.</summary>
    public static string FallbackInput(Language language) =>
        language.Pick("Je continue d'avancer vers mon objectif.", "I keep moving toward my goal.");

    /// <summary>SplitMix64 of the seed and a counter: a well spread number, the same for the same pair.</summary>
    private static ulong Mix(ulong seed, ulong counter)
    {
        ulong z = seed + (counter + 1) * 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}

/// <summary>Answers creation-like questions (<see cref="CreationStep"/>) without a player.</summary>
public static class AutoChoices
{
    /// <summary>
    /// Answers every question: the first option (rotated by <paramref name="offset"/>), and when the rule system refuses an answer,
    /// the next one. Assign questions place the values on the options in order; Numbers questions start at the minimum, or spread
    /// their total (<see cref="CreationQuestion.Total"/>).
    /// Returns null when no accepted answers were found.
    /// </summary>
    /// <param name="next">The questions (<see cref="ICharacterChoices.Next"/>, <see cref="ICharacterCreator.Next"/>).</param>
    public static List<IReadOnlyList<string>>? Answer(Func<IReadOnlyList<IReadOnlyList<string>>, CreationStep> next, int offset = 0, int maxSteps = 500)
    {
        var answers = new List<IReadOnlyList<string>>();
        var attempts = new Dictionary<int, int>();
        for (int guard = 0; guard < maxSteps; guard++)
        {
            var step = next(answers);
            if (step.AnswerIndex < answers.Count)
                answers.RemoveRange(step.AnswerIndex, answers.Count - step.AnswerIndex);
            int index = answers.Count;
            if (step.Error is not null)
            {
                attempts[index] = attempts.GetValueOrDefault(index) + 1;
                foreach (var later in attempts.Keys.Where(k => k > index).ToList())
                    attempts.Remove(later);
            }
            if (step.Question is not { } question)
                return step.Error is null ? answers : null;
            int attempt = attempts.GetValueOrDefault(index);
            if (attempt > MaxAttempts(question))
                return null;
            answers.Add(Pick(question, attempt + offset));
        }
        return null;
    }

    /// <summary>How many answers are tried again on a question before giving up.</summary>
    internal static int MaxAttempts(CreationQuestion question) => Math.Max(question.Options.Count, question.Maximum - question.Minimum + 1) + 1;

    /// <summary>The <paramref name="n"/>th answer tried on a question.</summary>
    internal static IReadOnlyList<string> Pick(CreationQuestion question, int n)
    {
        var options = question.Options;
        List<CreationOption> Rotated() => options.Count == 0 ? [] : [.. options.Skip(n % options.Count), .. options.Take(n % options.Count)];
        return question.Kind switch
        {
            CreationInputKind.Choice when options.Count > 0 => [options[n % options.Count].Id],
            CreationInputKind.MultiChoice => [.. Rotated().Take(question.Count).Select(o => o.Id)],
            CreationInputKind.Assign => [.. Rotated().Take(question.Values.Count).Select(o => o.Id)],
            CreationInputKind.Numbers when question.Total is { } total => Spread(question, total, n),
            CreationInputKind.Numbers => [.. options.Select(_ => Math.Clamp(question.Minimum + n, question.Minimum, Math.Max(question.Minimum, question.Maximum)).ToString(System.Globalization.CultureInfo.InvariantCulture))],
            _ => ["Auto"],
        };
    }

    /// <summary>The minimum everywhere, then one more to each option in turn from the <paramref name="n"/>th until the total is reached.</summary>
    private static IReadOnlyList<string> Spread(CreationQuestion question, int total, int n)
    {
        var numbers = Enumerable.Repeat(question.Minimum, question.Options.Count).ToArray();
        int left = total - numbers.Sum();
        for (int i = n; left > 0 && numbers.Any(v => v < question.Maximum); i++)
            if (numbers[i % numbers.Length] < question.Maximum)
            {
                numbers[i % numbers.Length]++;
                left--;
            }
        return [.. numbers.Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture))];
    }
}
