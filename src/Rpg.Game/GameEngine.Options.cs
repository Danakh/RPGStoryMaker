using Rpg.Game.GameMaster;
using Rpg.Game.Story;
using Rpg.Localization;

namespace Rpg.Game;

/// <summary>The game's options (<see cref="GameOptions"/>): changed during play, no GM call.</summary>
public sealed partial class GameEngine
{
    /// <summary>
    /// Sets an option of the game (<paramref name="value"/>: "on"/"off" for a toggle — also true/false, oui/non —, a choice's id,
    /// a text). Logged and shown when it changes; the same value again changes nothing. Returns what the player sees (empty
    /// when nothing changed).
    /// </summary>
    /// <param name="attested">The player attested what the option asks (<see cref="GameOptionDefinition.RequiresAttestation"/>).</param>
    /// <exception cref="LocalizedException">Unknown option or value, a missing attestation, or a one-way option turned off.</exception>
    public LocalizedText SetOption(string id, string value, bool attested = false)
    {
        var option = GameOptions.Find(id);
        option.CheckFor(_rules);
        value = value.Trim();
        if (option.Kind == GameOptionKind.Toggle)
            value = World.WorldState.SameName(value, "true") || World.WorldState.SameName(value, "oui") || World.WorldState.SameName(value, "yes") || World.WorldState.SameName(value, "activé")
                ? GameOptions.On
                : World.WorldState.SameName(value, "false") || World.WorldState.SameName(value, "non") || World.WorldState.SameName(value, "no") || World.WorldState.SameName(value, "désactivé")
                    ? GameOptions.Off
                    : value.ToLowerInvariant();
        else if (option.Kind == GameOptionKind.Choice)
            value = option.Choices.FirstOrDefault(c => World.WorldState.SameName(c.Id, value) || World.WorldState.SameName(c.Name.French, value)
                || World.WorldState.SameName(c.Name.English, value))?.Id ?? value;
        option.Check(value, attested);
        if (option.Get(Session.Options) == value)
            return LocalizedText.Empty;
        if (option.OneWay && option.IsOn(Session.Options))
            throw new LocalizedException(
                $"L'option « {option.Name.French} » ne peut plus être désactivée.", $"The option \"{option.Name.English}\" cannot be turned off.");
        option.Set(Session.Options, value);
        PartyRules.Configure(Session.Options);
        SyncThreats();
        _actions = BuildActions();
        _schema = GmResponse.Schema(_actions, decisions: _decisions, suggestions: _options.SuggestActions, rolls: GmResponse.RollChoices(Language));
        bool on = option.IsOn(Session.Options);
        var note = option.Kind == GameOptionKind.Toggle
            ? LocalizedText.Create(l => l.Pick($"Option « {option.Name[l]} » {(on ? "activée" : "désactivée")}.", $"Option \"{option.Name[l]}\" {(on ? "on" : "off")}."))
            : LocalizedText.Create(l => l.Pick(
                $"Option « {option.Name[l]} » : {(on ? option.ValueName(Session.Options, l) : "aucune")}.",
                $"Option \"{option.Name[l]}\": {(on ? option.ValueName(Session.Options, l) : "none")}."));
        if (option.Id == GameOptions.AdultId && on && !AdultContentActive)
        {
            var plain = note;
            note = LocalizedText.Create(l => plain[l] + " " + AdultModelMissing[l]);
        }
        Log(new OptionChanged(option.Id, on, note) { Value = value });
        // The GM learns it at once: its prompt says the options in force (session zero), and a change in play is news.
        if (Session.IsStarted && SessionZeroChange(option) is { } told)
            Scene.Transcript.Add(new Story.TranscriptEntry(Story.TranscriptRole.Engine, told));
        return note;
    }

    /// <summary>Turns a toggle on or off (<see cref="SetOption(string, string, bool)"/>).</summary>
    public LocalizedText SetOption(string id, bool enabled, bool attested = false) =>
        SetOption(id, enabled ? GameOptions.On : GameOptions.Off, attested);

    /// <summary>What the GM is told when a session zero setting changes during the game (null: nothing to tell).</summary>
    private string? SessionZeroChange(GameOptionDefinition option) =>
        option.Id is GameOptions.ToneId or GameOptions.PaceId or GameOptions.LinesId or GameOptions.VeilsId or GameOptions.LethalityId
            or GameOptions.DifficultyId or GameOptions.IsekaiId or GameOptions.AdultId
            ? Language.Pick(
                $"{GameMaster.GmPrompts.EngineTag(Language)} Le joueur a changé un réglage de la partie : {option.Name[Language]} = {(option.IsOn(Session.Options) ? option.ValueName(Session.Options, Language) : "aucun")}. Tiens-en compte dès maintenant.",
                $"{GameMaster.GmPrompts.EngineTag(Language)} The player changed a setting of the game: {option.Name[Language]} = {(option.IsOn(Session.Options) ? option.ValueName(Session.Options, Language) : "none")}. Take it into account from now on.")
            : null;
}

public sealed partial class GameEngine
{
    /// <summary>
    /// The hero just died and the game's lethality spares them (<see cref="GameOptions.Lethality"/> not standard): the system
    /// brings them back to the edge of life (<see cref="Rules.IPartyRules.SpareHero"/>), the player sees it, and the GM is told
    /// what befell them (captured, left for dead, saved by the story). Returns whether the hero was spared.
    /// </summary>
    private bool SpareHero(TurnOutputs outputs)
    {
        if (Session.Options.Lethality == GameLethality.Standard || !Character.IsDead || PartyRules.SpareHero() is not { } note)
            return false;
        var lethality = Session.Options.Lethality;
        Log(new HeroSpared(lethality, note));
        outputs.Add(new GameOutput(GameOutputKind.Note, note));
        Sync();
        Scene.Transcript.Add(new Story.TranscriptEntry(Story.TranscriptRole.Engine, GameMaster.SessionZero.Spared(Language, Character.Name, lethality)));
        return true;
    }
}

public sealed partial class GameEngine
{
    /// <summary>Longest beginning of a struck narration kept (<see cref="Story.StoryState.XCards"/>).</summary>
    public const int XCardExcerpt = 240;

    /// <summary>
    /// Adult content is on (<see cref="GameOptions.Adult"/>, the player attested their majority) and the game master's model is declared
    /// fit for it (<see cref="Rpg.AI.ILlmProvider.AllowsAdultContent"/>): only then is the GM told it may; the absolute prohibitions
    /// always hold, and the judge checks them in such games.
    /// </summary>
    public bool AdultContentActive => Session.Options.Adult && _models.For(Rpg.AI.ModelRole.GameMaster).AllowsAdultContent;

    /// <summary>Why adult content stays off although the option is on.</summary>
    public static readonly LocalizedText AdultModelMissing = new(
        "Le modèle du MJ n'est pas déclaré compatible avec le contenu adulte (case à cocher dans ses réglages, jamais Server Test Model) : la partie reste tout public.",
        "The GM's model is not declared fit for adult content (a box in its settings, never Server Test Model): the game stays suitable for all audiences.");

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
        ThrowIfOver();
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
            response = await AskGmAsync(warnings, narrationOnly: true, cancellationToken);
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
        return Finish(outputs);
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
