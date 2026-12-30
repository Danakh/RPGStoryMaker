using Rpg.AI;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.Story;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// A part of the game engine: a class with its own state. It reads the game in play through <see cref="GameEngine"/>, which keeps
/// it in step with the save, and asks the other parts by name. The members below only shorten what every part reads.
/// </summary>
internal abstract class EnginePart(GameEngine engine)
{
    protected GameEngine Engine { get; } = engine;

    // The game in play.
    protected GameSession Session => Engine.Session;
    protected IGameRules Rules => Engine.Rules;
    protected GameEngineOptions Options => Engine.Options;
    protected IModelSet Models => Engine.Models;
    protected SeededRandomSource Random => Engine.Random;
    protected IPlayerCharacter Character => Engine.Character;
    protected Party Party => Engine.Party;
    protected IPartyRules PartyRules => Engine.PartyRules;
    protected Adventure? Adventure => Engine.Adventure;
    protected IEncounter? Encounter => Engine.Encounter;
    protected IGameObserver? Observer => Engine.Observer;
    protected Language Language => Session.Language;
    protected Scene Scene => Session.Story.CurrentScene;
    protected bool AwaitsPlayer => Engine.AwaitsPlayer;
    protected bool IsOver => Engine.IsOver;

    /// <summary>The engine asks more of the GM model (<see cref="GmQuality.Medium"/>).</summary>
    protected bool Medium => Options.Quality >= GmQuality.Medium;

    protected void Log(GameEvent gameEvent) => Engine.Log(gameEvent);
    protected void TellGm(string text) => Engine.TellGm(text);
    protected void Sync() => Engine.Sync();
    protected LocalizedText Perceive() => Engine.Perceive();

    // The other parts.
    protected ActionCatalog Catalog => Engine.Catalog;
    protected Recruits Recruits => Engine.Recruits;
    protected TradeFamily Trading => Engine.Trading;
    protected ThreatFamily Threats => Engine.Threats;
    protected WorldForces Forces => Engine.Forces;
    protected GoalDirector Goals => Engine.Goals;
    protected StoryEventFamily Events => Engine.Events;
    protected GmDialogue Dialogue => Engine.Dialogue;
    protected AnswerReader Reader => Engine.Reader;
    protected AnswerNets Nets => Engine.Nets;
    protected NarrationJudge Judge => Engine.Judge;
    protected IntentReader Intents => Engine.Intents;
    protected AnswerApplier Applier => Engine.Applier;
    protected RollResolver Rolls => Engine.Rolls;
    protected EncounterRunner Fights => Engine.Fights;
    protected HeroFate Fate => Engine.Fate;
    protected StoryKeeper Keeper => Engine.Keeper;
    protected GameClock Clock => Engine.Clock;
    protected Journeys Journeys => Engine.Journeys;
    protected AdventureDirector Director => Engine.Director;
    protected TownDirector Town => Engine.Town;
    protected QuestDirector Quests => Engine.Quests;
    protected PersonalGoalDirector PersonalGoals => Engine.PersonalGoals;
    protected DetourWriter Detours => Engine.Detours;
    protected SoloOracle SoloOracle => Engine.SoloOracle;
    protected InputOffers Inputs => Engine.Inputs;
}
