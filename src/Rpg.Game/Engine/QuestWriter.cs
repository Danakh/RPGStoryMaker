using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Quests;
using Rpg.Game.Settings;
using Rpg.Game.Story;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// The author model's part in the quests of a free game: a generic one the player just accepted has its texts fitted to the game
/// (<see cref="QuestRewriter"/>, <see cref="GameEngineOptions.RewriteQuests"/>); when none suits, it writes one (<see cref="QuestAuthor"/>,
/// <see cref="GameEngineOptions.WriteQuests"/>), a brief first. The long calls come once accepted, so that the wait is only for quests that are played.
/// </summary>
internal sealed class QuestWriter(GameEngine engine) : EnginePart(engine)
{
    /// <summary>The latest exchanges given to the author.</summary>
    private const int RecentEntries = 8;

    /// <summary>The latest exchanges of the scene, read before it ends with the departure.</summary>
    public IReadOnlyList<string> Recent() => !Options.RewriteQuests && !Options.WriteQuests ? [] :
        [.. Scene.Transcript.Where(e => e.Role != TranscriptRole.Engine).TakeLast(RecentEntries)
            .Select(e => e.Role == TranscriptRole.Player ? Language.Pick("Joueur : ", "Player: ") + e.Content : Language.Pick("MJ : ", "GM: ") + Told(e.Content))];

    /// <summary>What the player read of a GM's answer: its narration, without the fields and actions around it.</summary>
    private static string Told(string answer) => GmResponse.TryParse(answer, out var read, out _) && read.Narration.Length > 0 ? read.Narration : answer;

    /// <summary>The brief of a quest for what the player is after, with the quest it gives as it stands; null when the model fails.</summary>
    public async Task<TailoredWriting?> WriteBriefAsync(TurnOutputs outputs, string id, IReadOnlyList<string> known, IReadOnlyList<string> busy, ulong seed, CancellationToken cancellationToken)
    {
        outputs.Note(new("Une quête s'écrit pour ce que vous cherchez…", "A quest is being written for what you are after…"));
        var request = Request(id, Session.World.CurrentLocation!.Id, known, busy, [.. Party.Living.Select(m => m.Character.Level ?? 1)], seed, null, Recent())
            with
            {
                Wish = Scene.Transcript.LastOrDefault(e => e.Role == TranscriptRole.Player)?.Content,
                Told = Scene.Transcript.LastOrDefault(e => e.Role == TranscriptRole.GameMaster) is { } told ? Told(told.Content) : null,
            };
        var writing = await AskAsync(author => QuestAuthor.BriefAsync(author, request, Rules, cancellationToken: cancellationToken));
        Log(new QuestTailored(id, false, writing.Brief?.Title, writing.Attempts, writing.Errors, writing.Personal));
        if (writing.Quest is not null || writing.Personal)
            return writing;
        outputs.Warn(new($"Aucune quête n'a pu être écrite ({Shown(writing)}).", $"No quest could be written ({Shown(writing)})."));
        return null;
    }

    /// <summary>The brief of the goal the player sets their character, or <paramref name="earlier"/> corrected; null when the model fails.</summary>
    /// <param name="text">What the player typed; null: the latest exchanges say it.</param>
    public async Task<QuestBrief?> WriteGoalAsync(TurnOutputs outputs, string id, string? text, QuestBrief? earlier, IReadOnlyList<string> known, CancellationToken cancellationToken)
    {
        outputs.Note(new("Votre but se prépare : le résumé vous sera montré avant que rien ne commence…", "Your goal is being prepared: its brief will be shown to you before anything begins…"));
        var request = Request(id, Session.World.CurrentLocationId!, known, [], [.. Party.Living.Select(m => m.Character.Level ?? 1)], Quests.NextSeed(), null, Recent()) with { Wish = text, Earlier = earlier };
        var writing = await AskAsync(author => QuestAuthor.GoalAsync(author, request, Rules, cancellationToken: cancellationToken));
        Log(new QuestTailored(id, false, writing.Brief?.Title, writing.Attempts, writing.Errors, Personal: true));
        if (writing.Brief is { } brief)
            return brief;
        outputs.Warn(new($"Votre but n'a pas pu être préparé ({Shown(writing)}).", $"Your goal could not be prepared ({Shown(writing)})."));
        return null;
    }

    /// <summary>The whole of an accepted quest, put in the game's copy of the content; what its brief alone gave when the model fails.</summary>
    public async Task<Adventure> WriteWholeAsync(TurnOutputs outputs, Adventure quest, QuestBrief brief, IReadOnlyList<string> recent, CancellationToken cancellationToken)
    {
        // Said before the call: it is the longest one of the game.
        outputs.Note(new("La quête s'écrit en entier, pour vous seul : cela peut prendre quelques minutes…", "The quest is being written in full, for you alone: this may take a few minutes…"));
        var request = Request(quest.Id, brief.Start, [], [], brief.Levels, brief.Seed, quest, recent);
        var writing = await AskAsync(author => QuestAuthor.WholeAsync(author, request, brief, Rules, cancellationToken: cancellationToken));
        Log(new QuestTailored(quest.Id, true, writing.Quest is null ? null : brief.Title, writing.Attempts, writing.Errors, brief.Goal is not null));
        if (writing.Quest is not { } written)
        {
            outputs.Warn(new($"La quête se joue d'après son seul résumé ({Shown(writing)}).", $"The quest is played from its brief alone ({Shown(writing)})."));
            return quest;
        }
        Replace(written);
        return written;
    }

    private QuestAuthorRequest Request(string id, string here, IReadOnlyList<string> known, IReadOnlyList<string> busy, IReadOnlyList<int> levels, ulong seed, Adventure? quest, IReadOnlyList<string> recent) =>
        new(id, PlayedWorld.Of(Session), Session.World, QuestRewriter.Describe(Session, Character, quest, recent), [.. Party.Members.Select(m => m.Character.Name)], known, busy, here, levels, seed, Language);

    private async Task<TailoredWriting> AskAsync(Func<ILlmProvider, Task<TailoredWriting>> ask)
    {
        try
        {
            return await ask(Models.For(ModelRole.Author));
        }
        catch (LlmException ex)
        {
            return new TailoredWriting(null, null, 0, [ex.Text[Language]]);
        }
    }

    private static string Shown(TailoredWriting writing) => string.Join(" ; ", writing.Errors.Take(3));

    private void Replace(Adventure written)
    {
        var adventures = Session.Setting!.Adventures;
        adventures[adventures.FindIndex(a => a.Id == written.Id)] = written;
    }

    /// <summary>The quest with its new texts, put in the game's copy of the content; the engine's own when the model fails.</summary>
    public async Task<Adventure> RewriteAsync(TurnOutputs outputs, Adventure quest, IReadOnlyList<string> recent, CancellationToken cancellationToken)
    {
        if (!Options.RewriteQuests || Engine.SettingOf(quest) is not { } setting)
            return quest;
        // Said before the call: it is a long one.
        outputs.Note(new("La quête se prépare : ses textes s'accordent à votre partie…", "The quest is being prepared: its texts are being fitted to your game…"));
        QuestRewrite rewrite;
        try
        {
            var request = new QuestRewriteRequest(quest, setting, QuestRewriter.Describe(Session, Character, quest, recent), Language);
            rewrite = await QuestRewriter.RewriteAsync(Models.For(ModelRole.Author), request, Rules, cancellationToken: cancellationToken);
        }
        catch (LlmException ex)
        {
            rewrite = new QuestRewrite(null, 0, 0, [ex.Text[Language]]);
        }
        Log(new QuestRewritten(quest.Id, rewrite.Changed, rewrite.Attempts, rewrite.Errors));
        if (rewrite.Quest is not { } written)
        {
            var errors = rewrite.Errors.Take(3).ToList();
            outputs.Warn(new($"La quête garde ses textes d'origine ({string.Join(" ; ", errors)}).", $"The quest keeps its original texts ({string.Join("; ", errors)})."));
            return quest;
        }
        Replace(written);
        return written;
    }
}
