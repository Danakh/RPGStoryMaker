using Rpg.Game.GameMaster;
using Rpg.Game.Story;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// What becomes of a hero who falls: spared by the game's lethality, or the end of the game told by the GM.
/// </summary>
internal sealed class HeroFate(GameEngine engine) : EnginePart(engine)
{
    private LocalizedText GameOverText => LocalizedText.Create(l => l.Pick(
        $"Partie terminée : {Character.Name} a succombé.", $"Game over: {Character.Name} is dead."));

    public void ThrowIfOver()
    {
        if (IsOver)
            throw new LocalizedException(GameOverText);
    }

    /// <summary>
    /// The hero just died and the game's lethality spares them (<see cref="GameOptions.Lethality"/> not standard): the system
    /// brings them back to the edge of life (<see cref="Rules.IPartyRules.SpareHero"/>), the player sees it, and the GM is told
    /// what befell them (captured, left for dead, saved by the story). Returns whether the hero was spared.
    /// </summary>
    public bool SpareHero(TurnOutputs outputs)
    {
        if (Session.Options.Lethality == GameLethality.Standard || !Character.IsDead || PartyRules.SpareHero() is not { } note)
            return false;
        var lethality = Session.Options.Lethality;
        Log(new HeroSpared(lethality, note));
        outputs.Add(new GameOutput(GameOutputKind.Note, note));
        Sync();
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, SessionZero.Spared(Language, Character.Name, lethality)));
        return true;
    }

    /// <summary>
    /// The character died from an action applied without dice (a sixth level of Exhaustion) and no epilogue was told yet:
    /// the GM narrates it. Returns whether the game is over.
    /// </summary>
    public async Task<bool> DiedByActionAsync(TurnOutputs outputs, CancellationToken cancellationToken)
    {
        SpareHero(outputs);
        if (!IsOver)
            return false;
        if (!Session.Log.OfType<CharacterDied>().Any())
            await NarrateDeathAsync(outputs, LocalizedText.Create(l => l.Pick($"{Character.Name} a succombé.", $"{Character.Name} died."))[Language], cancellationToken);
        return true;
    }

    /// <summary>The character died: an epilogue without actions, then the game is over.</summary>
    public async Task NarrateDeathAsync(TurnOutputs outputs, string report, CancellationToken cancellationToken)
    {
        await Dialogue.NarrateOnlyAsync(outputs, GmPrompts.CharacterDied(Language, report, Character.Name), GmTurnKind.Ending, cancellationToken);
        Log(new CharacterDied(Character.Name));
        outputs.Add(new GameOutput(GameOutputKind.Note, GameOverText));
    }
}
