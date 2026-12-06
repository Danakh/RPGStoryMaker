using Rpg.Contracts;
using Rpg.Game;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Hosting;

/// <summary>
/// A turn followed for the web client: the engine's <see cref="IGameObserver"/> calls become <see cref="IGameTurnEvents"/>
/// in the language asked. Used by the game hub (which sends them over SignalR) and by Soroto in the browser (the engine runs
/// in the page: the play page gets them directly).
/// </summary>
public sealed class TurnEventsObserver(IGameTurnEvents events, Language language) : IGameObserver
{
    public void NarrationDelta(string text) => events.NarrationDelta(text);

    public void NarrationDiscarded() => events.NarrationDiscarded();

    public void NarrationRetried() => events.NarrationRetried();

    public void NarrationWithheld() => events.NarrationWithheld();

    public void EncounterUpdated(IEncounter encounter, IPlayerCharacter character) =>
        events.EncounterUpdated(new EncounterUpdateDto(GameHost.Encounter(encounter, language), GameHost.Sheet(character.View(), language)));

    public void Output(GameOutput output) =>
        events.Output(new GameOutputDto(output.Kind.ToString().ToLowerInvariant(), output.Text[language]));
}
