using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.Quests;
using Rpg.Game.Settings;
using Rpg.Game.Story;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// A generic quest the player just accepted, its texts fitted by the author model to the game (<see cref="QuestRewriter"/>,
/// <see cref="GameEngineOptions.RewriteQuests"/>). Done once accepted, so that the wait is only for quests that are played.
/// </summary>
internal sealed class QuestWriter(GameEngine engine) : EnginePart(engine)
{
    /// <summary>The latest exchanges given to the author.</summary>
    private const int RecentEntries = 8;

    /// <summary>The latest exchanges of the scene, read before it ends with the departure.</summary>
    public IReadOnlyList<string> Recent() => !Options.RewriteQuests ? [] :
        [.. Scene.Transcript.Where(e => e.Role != TranscriptRole.Engine).TakeLast(RecentEntries)
            .Select(e => (e.Role == TranscriptRole.Player ? Language.Pick("Joueur : ", "Player: ") : Language.Pick("MJ : ", "GM: ")) + e.Content)];

    /// <summary>The quest with its new texts, put in the game's copy of the content; the engine's own when the model fails.</summary>
    public async Task<Adventure> RewriteAsync(TurnOutputs outputs, Adventure quest, IReadOnlyList<string> recent, CancellationToken cancellationToken)
    {
        if (!Options.RewriteQuests || Session.Setting?.Resolve() is not { } setting)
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
        var adventures = Session.Setting.Adventures;
        adventures[adventures.FindIndex(a => a.Id == quest.Id)] = written;
        return written;
    }
}
