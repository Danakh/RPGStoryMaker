using Rpg.Game.GameMaster;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// The game's options (<see cref="GameOptions"/>) changed during play, no GM call; whether adult content is active.
/// </summary>
internal sealed class OptionSetter(GameEngine engine) : EnginePart(engine)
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
        option.CheckFor(Rules);
        value = value.Trim();
        if (option.Kind == GameOptionKind.Toggle)
            value = WorldState.SameName(value, "true") || WorldState.SameName(value, "oui") || WorldState.SameName(value, "yes") || WorldState.SameName(value, "activé")
                ? GameOptions.On
                : WorldState.SameName(value, "false") || WorldState.SameName(value, "non") || WorldState.SameName(value, "no") || WorldState.SameName(value, "désactivé")
                    ? GameOptions.Off
                    : value.ToLowerInvariant();
        else if (option.Kind == GameOptionKind.Choice)
            value = option.Choices.FirstOrDefault(c => WorldState.SameName(c.Id, value) || WorldState.SameName(c.Name.French, value)
                || WorldState.SameName(c.Name.English, value))?.Id ?? value;
        option.Check(value, attested);
        if (option.Get(Session.Options) == value)
            return LocalizedText.Empty;
        if (option.OneWay && option.IsOn(Session.Options))
            throw new LocalizedException(
                $"L'option « {option.Name.French} » ne peut plus être désactivée.", $"The option \"{option.Name.English}\" cannot be turned off.");
        option.Set(Session.Options, value);
        PartyRules.Configure(Session.Options);
        Threats.SyncThreats();
        Catalog.Refresh();
        bool on = option.IsOn(Session.Options);
        var note = option.Kind == GameOptionKind.Toggle
            ? LocalizedText.Create(l => l.Pick($"Option « {option.Name[l]} » {(on ? "activée" : "désactivée")}.", $"Option \"{option.Name[l]}\" {(on ? "on" : "off")}."))
            : LocalizedText.Create(l => l.Pick(
                $"Option « {option.Name[l]} » : {(on ? option.ValueName(Session.Options, l) : "aucune")}.",
                $"Option \"{option.Name[l]}\": {(on ? option.ValueName(Session.Options, l) : "none")}."));
        if (option.Id == GameOptions.AdultId && on && !Engine.AdultContentActive)
        {
            var plain = note;
            note = LocalizedText.Create(l => plain[l] + " " + SessionZero.AdultModelMissing[l]);
        }
        Log(new OptionChanged(option.Id, on, note) { Value = value });
        // The GM learns it at once: its prompt says the options in force (session zero), and a change in play is news.
        if (Session.IsStarted && SessionZeroChange(option) is { } told)
            Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, told));
        return note;
    }

    /// <summary>What the GM is told when a session zero setting changes during the game (null: nothing to tell).</summary>
    private string? SessionZeroChange(GameOptionDefinition option) =>
        option.Id is GameOptions.ToneId or GameOptions.PaceId or GameOptions.LinesId or GameOptions.VeilsId or GameOptions.LethalityId
            or GameOptions.DifficultyId or GameOptions.IsekaiId or GameOptions.AdultId
            ? Language.Pick(
                $"{GmPrompts.EngineTag(Language)} Le joueur a changé un réglage de la partie : {option.Name[Language]} = {(option.IsOn(Session.Options) ? option.ValueName(Session.Options, Language) : "aucun")}. Tiens-en compte dès maintenant.",
                $"{GmPrompts.EngineTag(Language)} The player changed a setting of the game: {option.Name[Language]} = {(option.IsOn(Session.Options) ? option.ValueName(Session.Options, Language) : "none")}. Take it into account from now on.")
            : null;
}
