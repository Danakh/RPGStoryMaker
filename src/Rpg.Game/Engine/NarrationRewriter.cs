using Rpg.Game.GameMaster;
using Rpg.Game.Story;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// The last narration told again: another telling of the same moment, or without what the player struck with the X card.
/// </summary>
internal sealed class NarrationRewriter(GameEngine engine) : EnginePart(engine)
{
    /// <summary>Longest beginning of a struck narration kept (<see cref="Story.StoryState.XCards"/>).</summary>
    private const int XCardExcerpt = 240;

    /// <summary>Whether the last narration may be told again now: a narration in the current scene, the player's turn, not in iron mode.</summary>
    public bool CanRewriteNarration => !Session.Options.IronMode && AwaitsPlayer && LastNarration() is not null;

    /// <summary>Whether the X card may strike the last narration now (option <see cref="GameOptions.XCard"/>, even in iron mode).</summary>
    public bool CanStrikeNarration => Session.Options.XCard && AwaitsPlayer && LastNarration() is not null;

    /// <summary>
    /// Tells the GM's last narration of the scene again, by a narration-only call (its actions stay applied, nothing is undone):
    /// <paramref name="xCard"/> = the player struck it with the X card (option <see cref="GameOptions.XCard"/>; its beginning is
    /// kept so that its subject never comes back), otherwise the player only wants another telling of the same moment (refused
    /// in iron mode). The new narration takes the old one's place in the transcript and in what the player sees (logged as
    /// <see cref="NarrationReplaced"/>).
    /// </summary>
    /// <exception cref="LocalizedException">Option off, iron mode, nothing to rewrite, or not the player's turn.</exception>
    public async Task<TurnOutcome> RewriteNarrationAsync(bool xCard, CancellationToken cancellationToken = default)
    {
        Fate.ThrowIfOver();
        if (xCard && !Session.Options.XCard)
            throw new LocalizedException("La carte X n'est pas activée dans les options de la partie.", "The X card is not on in the game's options.");
        if (!xCard && Session.Options.IronMode)
            throw new LocalizedException("Mode fer : pas de retour en arrière.", "Iron mode: no going back.");
        if (!AwaitsPlayer)
            throw new LocalizedException("Pas maintenant : la partie attend un jet ou un combat est en cours.", "Not now: the game waits for a roll or a fight is going on.");
        if (LastNarration() is not var (index, narration))
            throw new LocalizedException("Aucune narration à reprendre dans cette scène.", "No narration to tell again in this scene.");

        var outputs = new TurnOutputs(Observer);
        if (xCard)
            Session.Story.XCards.Add(narration.Length <= XCardExcerpt ? narration : narration[..XCardExcerpt] + "…");
        // The GM sees the scene as it was before that narration, then the engine's request.
        var removed = Scene.Transcript[index];
        Scene.Transcript.RemoveAt(index);
        var request = Language.Pick(
            xCard
                ? $"{GmPrompts.EngineTag(Language)} Le joueur a joué la carte X sur ta dernière narration, qui commençait par : « {Session.Story.XCards[^1]} ». Raconte de nouveau ce moment en retirant ce qui l'a mis mal à l'aise (devine-le : le plus violent ou dérangeant) ; ce sujet ne revient plus jamais. Ce qui s'est passé reste vrai, sans ce détail."
                : $"{GmPrompts.EngineTag(Language)} Le joueur demande une autre narration de ce moment : raconte de nouveau ce qui vient de se passer, autrement, sans rien changer aux faits (ce que ta narration précédente a établi reste vrai).",
            xCard
                ? $"{GmPrompts.EngineTag(Language)} The player played the X card on your last narration, which began: \"{Session.Story.XCards[^1]}\". Tell this moment again removing what made them uncomfortable (guess it: the most violent or disturbing element); this subject never comes back. What happened stays true, without that detail."
                : $"{GmPrompts.EngineTag(Language)} The player asks for another telling of this moment: narrate again what just happened, differently, without changing any fact (what your previous narration established stays true).");
        if (!xCard)
            Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.GameMaster, removed.Content));
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, request));
        var warnings = new List<GameOutput>();
        GmResponse response;
        try
        {
            response = await Dialogue.AskGmAsync(warnings, new GmCall(), narrationOnly: true, cancellationToken);
        }
        catch
        {
            // A failed call leaves the scene as it was (the host does not save it anyway).
            Scene.Transcript.RemoveAt(Scene.Transcript.Count - 1);
            if (!xCard)
                Scene.Transcript.RemoveAt(Scene.Transcript.Count - 1);
            Scene.Transcript.Insert(index, removed);
            if (xCard)
                Session.Story.XCards.RemoveAt(Session.Story.XCards.Count - 1);
            throw;
        }
        // The new narration takes the old one's place: the request and the old telling leave the transcript.
        Scene.Transcript.RemoveAt(Scene.Transcript.Count - 1);
        if (!xCard)
            Scene.Transcript.RemoveAt(Scene.Transcript.Count - 1);
        var kept = GmResponse.TryParse(removed.Content, out var old, out _) ? old with { Narration = response.Narration } : response;
        Scene.Transcript.Insert(index, new TranscriptEntry(TranscriptRole.GameMaster, kept.ToJson()));
        if (xCard)
            Scene.Transcript.Insert(index + 1, new TranscriptEntry(TranscriptRole.Engine, Language.Pick(
                $"{GmPrompts.EngineTag(Language)} (Carte X : la narration ci-dessus a été réécrite ; ce que le joueur a écarté ne revient pas.)",
                $"{GmPrompts.EngineTag(Language)} (X card: the narration above was rewritten; what the player set aside does not come back.)")));
        Log(new NarrationReplaced(response.Narration, xCard));
        outputs.Add(new GameOutput(GameOutputKind.Narration, LocalizedText.Invariant(response.Narration)));
        outputs.AddRange(warnings);
        return Engine.Finish(outputs);
    }

    /// <summary>The last GM answer of the scene with a narration, and where it is in the transcript; null when none.</summary>
    private (int Index, string Narration)? LastNarration()
    {
        for (int i = Scene.Transcript.Count - 1; i >= 0; i--)
            if (Scene.Transcript[i].Role == TranscriptRole.GameMaster
                && GmResponse.TryParse(Scene.Transcript[i].Content, out var answer, out _) && answer.Narration.Length > 0)
                return (i, answer.Narration);
        return null;
    }
}
