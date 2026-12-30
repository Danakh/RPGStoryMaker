using System.Text.Json.Serialization;
using Rpg.Localization;

namespace Rpg.Game;

/// <summary>
/// Append-only log of everything that happened in a game, for debugging, replay and golden tests
/// (same seed + same model answers ⇒ same log).
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "event")]
[JsonDerivedType(typeof(PlayerActed), "playerActed")]
[JsonDerivedType(typeof(GmNarrated), "gmNarrated")]
[JsonDerivedType(typeof(GmAnswerRejected), "gmAnswerRejected")]
[JsonDerivedType(typeof(ActionApplied), "actionApplied")]
[JsonDerivedType(typeof(ActionRejected), "actionRejected")]
[JsonDerivedType(typeof(RollRequested), "rollRequested")]
[JsonDerivedType(typeof(RollResolved), "rollResolved")]
[JsonDerivedType(typeof(SceneEnded), "sceneEnded")]
[JsonDerivedType(typeof(ChapterEnded), "chapterEnded")]
[JsonDerivedType(typeof(StoryCondensed), "storyCondensed")]
[JsonDerivedType(typeof(EncounterStarted), "encounterStarted")]
[JsonDerivedType(typeof(EncounterActed), "encounterActed")]
[JsonDerivedType(typeof(EncounterEnded), "encounterEnded")]
[JsonDerivedType(typeof(AdventureSceneStarted), "adventureSceneStarted")]
[JsonDerivedType(typeof(AdventureCompleted), "adventureCompleted")]
[JsonDerivedType(typeof(AdventureFailed), "adventureFailed")]
[JsonDerivedType(typeof(AdventureStarted), "adventureStarted")]
[JsonDerivedType(typeof(TownStarted), "townStarted")]
[JsonDerivedType(typeof(CharacterDied), "characterDied")]
[JsonDerivedType(typeof(InputDeferred), "inputDeferred")]
[JsonDerivedType(typeof(ChoicesMade), "choicesMade")]
[JsonDerivedType(typeof(CharacterCommanded), "characterCommanded")]
[JsonDerivedType(typeof(ItemsFound), "itemsFound")]
[JsonDerivedType(typeof(TravelEventHappened), "travelEvent")]
[JsonDerivedType(typeof(RewardsForgone), "rewardsForgone")]
[JsonDerivedType(typeof(SceneGenerated), "sceneGenerated")]
[JsonDerivedType(typeof(IntroductionWritten), "introductionWritten")]
[JsonDerivedType(typeof(QuestRewritten), "questRewritten")]
[JsonDerivedType(typeof(QuestTailored), "questTailored")]
[JsonDerivedType(typeof(MapWritten), "mapWritten")]
[JsonDerivedType(typeof(ProgressForced), "progressForced")]
[JsonDerivedType(typeof(PromptTrimmed), "promptTrimmed")]
[JsonDerivedType(typeof(PromptTruncated), "promptTruncated")]
[JsonDerivedType(typeof(OracleAnswered), "oracleAnswered")]
[JsonDerivedType(typeof(RandomEventDrawn), "randomEventDrawn")]
[JsonDerivedType(typeof(StoryEventBegun), "storyEventBegun")]
[JsonDerivedType(typeof(StoryEventClosed), "storyEventClosed")]
[JsonDerivedType(typeof(OptionChanged), "optionChanged")]
[JsonDerivedType(typeof(HeroSpared), "heroSpared")]
[JsonDerivedType(typeof(NewsTold), "newsTold")]
[JsonDerivedType(typeof(NarrationReplaced), "narrationReplaced")]
[JsonDerivedType(typeof(ThreatCreated), "threatCreated")]
[JsonDerivedType(typeof(ThreatAdvanced), "threatAdvanced")]
[JsonDerivedType(typeof(ReputationChanged), "reputationChanged")]
[JsonDerivedType(typeof(WorldEffectApplied), "worldEffectApplied")]
[JsonDerivedType(typeof(MemoryCorrected), "memoryCorrected")]
public abstract record GameEvent
{
    /// <summary>Number of player inputs so far (0 for the opening).</summary>
    public int Turn { get; init; }

    /// <summary>Game time when the event was logged (<see cref="Story.StoryState.Time"/>); null in older saves.</summary>
    public long? Time { get; init; }
}

public sealed record PlayerActed(string Text) : GameEvent;

/// <summary>The player had the engine move a stalled adventure scene on (<see cref="GameEngine.ForceProgressAsync"/>): <paramref name="Option"/> is the <see cref="ProgressOption.Id"/>.</summary>
public sealed record ProgressForced(string Option, LocalizedText Note) : GameEvent;

/// <summary>A scene written during the game for an input out of the adventure's frame, added to the game's copy of the adventure.</summary>
public sealed record SceneGenerated(string AdventureId, string SceneId, string Title, string Intent) : GameEvent;

/// <summary>The people of the hero's introduction were added to the world before the opening: each name, with their tie to the hero.</summary>
public sealed record IntroductionWritten(IReadOnlyList<string> People) : GameEvent;

/// <summary>The author model drew the map of a place for a fight (<see cref="Settings.MapWriter"/>), or failed to (<see cref="Written"/> false).</summary>
public sealed record MapWritten(string LocationId, bool Written, int Attempts, IReadOnlyList<string> Errors) : GameEvent;

/// <summary>The author model was asked to fit an accepted quest to the game: <paramref name="Texts"/> new ones, 0 when it failed and the engine's stayed; <paramref name="Errors"/>: what was sent back to it.</summary>
public sealed record QuestRewritten(string AdventureId, int Texts, int Attempts, IReadOnlyList<string> Errors) : GameEvent;

/// <summary>
/// The author model was asked for a quest written for this game (<see cref="Quests.QuestAuthor"/>): its brief, or the <paramref name="Whole"/> once accepted.
/// <paramref name="Title"/> is null when it failed; <paramref name="Errors"/>: what was sent back to it. <paramref name="Personal"/>: it is a goal of
/// the character's own (<see cref="Quests.PersonalGoal"/>); without a title nor an error, the author only said so.
/// </summary>
public sealed record QuestTailored(string AdventureId, bool Whole, string? Title, int Attempts, IReadOnlyList<string> Errors, bool Personal = false) : GameEvent;

public sealed record GmNarrated(string Narration) : GameEvent;

/// <summary>
/// The GM's prompt did not fit the model's context: <paramref name="Sections"/> (<see cref="GameMaster.PromptBudget"/>) were left out
/// of it, <paramref name="Entries"/> of them being the oldest exchanges of the scene. <paramref name="Tokens"/> = estimated size sent.
/// </summary>
public sealed record PromptTrimmed(IReadOnlyList<string> Sections, int Entries, int Tokens, int ContextTokens) : GameEvent;

/// <summary>
/// The model's server read the GM's prompt much shorter than it was sent: it cut it to fit its context (LM Studio does so
/// silently). <paramref name="Sent"/> = estimated tokens, <paramref name="Read"/> = tokens the server counted.
/// </summary>
public sealed record PromptTruncated(int Sent, int Read) : GameEvent;

/// <summary>A GM answer that failed parsing or validation and was sent back for correction (or dropped).</summary>
public sealed record GmAnswerRejected(int Attempt, IReadOnlyList<string> Errors, string Content) : GameEvent
{
    /// <summary>A rejection by the engine's one-shot continuity nets (absent from older saves): what the player asked for and the
    /// answer forgot (<see cref="Rules.IPartyRules.MissedIntent"/>).</summary>
    public const string MissedIntent = "missedIntent";
    /// <summary>An item the narration moved without its action (<see cref="GameMaster.ContinuityChecks"/>); before 2026-12-27, an NPC joining or leaving too.</summary>
    public const string Continuity = "continuity";
    /// <summary>A departure to an adventure exit narrated while the scene stays put (<see cref="GameMaster.AdventureActions.MissedSceneChange"/>).</summary>
    public const string MissedSceneChange = "missedSceneChange";
    /// <summary>A move to another adventure scene while the player only acts on the spot (<see cref="GameMaster.AdventureActions.EarlySceneChange"/>).</summary>
    public const string EarlySceneChange = "earlySceneChange";
    /// <summary>A narration that copies an earlier one of the scene (<see cref="GameMaster.Likeness.Copies"/>).</summary>
    public const string CopiedNarration = "copiedNarration";
    /// <summary>A reward already applied in the adventure, granted again (one per such action).</summary>
    public const string RepeatedReward = "repeatedReward";
    /// <summary>A departure from an adventure scene leaving planned rewards neither given nor lost (<see cref="Adventures.AdventureReward"/>).</summary>
    public const string MissedRewards = "missedRewards";
    /// <summary>A planned fight of the scene that already took place, started again by hand (<see cref="GameMaster.AdventureActions.RepeatedFight"/>).</summary>
    public const string RepeatedFight = "repeatedFight";
    /// <summary>The foes of an exit scene's planned fight started by hand in a scene with no planned fight left (<see cref="GameMaster.AdventureActions.FightAhead"/>).</summary>
    public const string FightAhead = "fightAhead";
    /// <summary>Narration written partly in another script than the game's language (stray tokens of a model).</summary>
    public const string ForeignScript = "foreignScript";
    /// <summary>A roll and its result written into the narration while the engine rolled nothing (<see cref="GameMaster.DiceLines"/>).</summary>
    public const string InventedRoll = "inventedRoll";
    /// <summary>A peaceful action (a rest) applied while a hostile creature is here (<see cref="Rules.GmActionDefinition.Peaceful"/>).</summary>
    public const string PeacefulNearFoe = "peacefulNearFoe";
    /// <summary>A catalog item bought by hand (an item given and money taken) while a merchant is here: buy_item does it.</summary>
    public const string HandPurchase = "handPurchase";
    /// <summary>A planned check the player attempts, resolved without its roll: a net removed on 2026-12-27, kept for the reports of older games.</summary>
    public const string SkippedCheck = "skippedCheck";
    /// <summary>An NPC of an exit scene speaking or acting on the spot while the scene stays put (<see cref="GameMaster.AdventureActions.ElsewhereNpc"/>, medium quality).</summary>
    public const string ElsewhereNpc = "elsewhereNpc";
    /// <summary>An NPC introduced with create_npc whom the narration does not show (<see cref="GameMaster.ContinuityChecks.UnseenNpc"/>).</summary>
    public const string UnseenNpc = "unseenNpc";
    /// <summary>An NPC the narration makes vanish for good without update_npc (<see cref="GameMaster.ContinuityChecks.VanishedNpc"/>).</summary>
    public const string VanishedNpc = "vanishedNpc";
    /// <summary>An NPC waiting to join as a companion (<see cref="World.Npc.RecruitClass"/>) made to follow with npc_follow instead of recruit_companion.</summary>
    public const string RecruitFollow = "recruitFollow";
    /// <summary>Someone joining, or going along to fight, in an answer that takes money, where nobody is hired (<see cref="Rules.IGameRules.RefusesHire"/>).</summary>
    public const string PaidHire = "paidHire";
    /// <summary>A journey the player set out on from the map (<see cref="GameEngine.TravelAsync"/>), answered without moving the character.</summary>
    public const string MissedJourney = "missedJourney";
    /// <summary>A quest paid or closed outside an adventure, left active or with those who came along for it still following.</summary>
    public const string QuestPaid = "questPaid";
    /// <summary>In an open world's town or a free game, a quest offered there opened in the journal while "scene" takes none.</summary>
    public const string QuestNotTaken = "questNotTaken";
    /// <summary>In a free game, a quest of the GM's own opened in the journal (<see cref="Engine.QuestDirector.Unwritten"/>).</summary>
    public const string QuestUnwritten = "questUnwritten";
    /// <summary>"roll" announces dice or a fight that nothing in the answer asks for: the narration stops at its setup and nothing follows.</summary>
    public const string UnaskedRoll = "unaskedRoll";
    /// <summary>The judge model found the narration contradicting the oracle's answer or the session zero's lines and veils (option judge-checks).</summary>
    public const string Judge = "judge";

    /// <summary>Every net name, for tables that list them all (zeros included).</summary>
    public static IReadOnlyList<string> AllNets { get; } =
        [MissedIntent, Continuity, MissedSceneChange, EarlySceneChange, RepeatedReward, MissedRewards, RepeatedFight, FightAhead, ForeignScript, InventedRoll, PeacefulNearFoe, HandPurchase, SkippedCheck, ElsewhereNpc, UnseenNpc, VanishedNpc, RecruitFollow, PaidHire, MissedJourney, QuestPaid, QuestNotTaken, QuestUnwritten, UnaskedRoll, Judge];

    /// <summary>Which engine checks caused the rejection, among the constants above (for reports); empty for other errors.</summary>
    public IReadOnlyList<string> Nets { get; init; } = [];
}

public sealed record ActionApplied(string Type, LocalizedText Note) : GameEvent
{
    /// <summary>The action itself (absent from older saves): lets the engine spot the same reward granted twice.</summary>
    public Rules.GmAction? Action { get; init; }
}

public sealed record ActionRejected(string Type, LocalizedText Reason) : GameEvent;

/// <summary>Planned rewards of an adventure scene the character left without them (<see cref="Adventures.AdventureReward"/>).</summary>
public sealed record RewardsForgone(string Scene, IReadOnlyList<LocalizedText> Labels) : GameEvent;

public sealed record RollRequested(string Type, LocalizedText Description) : GameEvent;

public sealed record RollResolved(string Type, LocalizedText Detail, bool? Success) : GameEvent
{
    /// <summary>The action that asked for the roll (absent from older saves): lets the GM name a check it rolled (a haggle).</summary>
    public Rules.GmAction? Action { get; init; }
}

public sealed record SceneEnded(int Number, string Title, string Summary) : GameEvent;

public sealed record ChapterEnded(int Number, string Title, string Summary) : GameEvent;

/// <summary>Old summaries folded into one (<see cref="Story.StoryMemory"/>): scenes <paramref name="First"/> to <paramref name="Last"/>
/// of the current chapter (<paramref name="Chapters"/> false), or chapters <paramref name="First"/> to <paramref name="Last"/>.</summary>
public sealed record StoryCondensed(bool Chapters, int First, int Last, string Summary) : GameEvent;

public sealed record EncounterStarted(IReadOnlyList<LocalizedText> Descriptions, IReadOnlyList<LocalizedText> Lines) : GameEvent;

/// <summary>A command of the player during an encounter and what followed.</summary>
public sealed record EncounterActed(string Command, IReadOnlyList<LocalizedText> Lines) : GameEvent;

public sealed record EncounterEnded(LocalizedText Report) : GameEvent;

/// <summary>The story moved on to another scene of the written adventure.</summary>
public sealed record AdventureSceneStarted(string SceneId, LocalizedText Title) : GameEvent;

public sealed record AdventureCompleted(string AdventureId) : GameEvent;

/// <summary>An adventure was failed, under way or before it began.</summary>
public sealed record AdventureFailed(string AdventureId, Adventures.AdventureFailure Why, LocalizedText Note) : GameEvent;

/// <summary>The campaign moved on to its next adventure, after the previous one was completed.</summary>
public sealed record AdventureStarted(string AdventureId, LocalizedText Title) : GameEvent;

/// <summary>An open-world campaign is in town (the game starts there, or the character came back from an adventure): the quests posted on the board.</summary>
public sealed record TownStarted(IReadOnlyList<string> Board) : GameEvent;

/// <summary>The player character died: the game is over.</summary>
public sealed record CharacterDied(string Name) : GameEvent;

/// <summary>The GM left part of the player's input for later (shown to the player, who may send it again).</summary>
public sealed record InputDeferred(IReadOnlyList<string> Remaining) : GameEvent;

/// <summary>The player made the character's pending choices (<see cref="Rules.IPlayerCharacter.PendingChoices"/>), e.g. after gaining a level.</summary>
public sealed record ChoicesMade(IReadOnlyList<IReadOnlyList<string>> Answers, LocalizedText Note) : GameEvent;

/// <summary>A command of the player on their character, without the GM (<see cref="GameEngine.CharacterCommand"/>: equip an item…).</summary>
public sealed record CharacterCommanded(string Command, LocalizedText Note) : GameEvent;

/// <summary>Hidden items found (searching their spot, or a planned check).</summary>
public sealed record ItemsFound(LocalizedText Note) : GameEvent;

/// <summary>Something happened on a journey, on the way to <paramref name="Stage"/> (<see cref="Rules.TravelEvent"/>); <paramref name="Encounter"/>: a fight followed.</summary>
public sealed record TravelEventHappened(string Stage, LocalizedText Description, bool Encounter) : GameEvent;

/// <summary>
/// The player asked the solo oracle a closed question (<see cref="Story.Oracle"/>): the d100 <paramref name="Roll"/> gave
/// <paramref name="Answer"/>, which the GM narrates; <see cref="RandomEvent"/>: a random event drawn with it.
/// </summary>
public sealed record OracleAnswered(string Question, Story.OracleLikelihood Likelihood, int Roll, Story.OracleAnswer Answer, LocalizedText Note) : GameEvent
{
    public LocalizedText? RandomEvent { get; init; }
}

/// <summary>A random event the engine drew at the start of a scene (<see cref="GameOptions.RandomEvents"/>), for the GM to weave in.</summary>
public sealed record RandomEventDrawn(LocalizedText Note) : GameEvent;

/// <summary>A step of a written event began (<see cref="GameOptions.StoryEvents"/>).</summary>
public sealed record StoryEventBegun(string EventId, string Step, LocalizedText Note) : GameEvent;

/// <summary>A step of a written event is over, with its outcome; null: it was left without one.</summary>
public sealed record StoryEventClosed(string EventId, string Step, LocalizedText? Outcome) : GameEvent;

/// <summary>The player turned an option of the game on or off (<see cref="GameOptions"/>).</summary>
public sealed record OptionChanged(string Option, bool Enabled, LocalizedText Note) : GameEvent
{
    /// <summary>The option's new value ("on"/"off", a choice's id, a text); null in events written before options had values.</summary>
    public string? Value { get; init; }
}

/// <summary>The hero died and the game's lethality spared them (<see cref="GameOptions.Lethality"/>).</summary>
public sealed record HeroSpared(GameLethality Lethality, LocalizedText Note) : GameEvent;

/// <summary>The rules told the player something by themselves (<see cref="Rules.IPartyRules.TakeNews"/>).</summary>
public sealed record NewsTold(LocalizedText Note) : GameEvent;

/// <summary>
/// The GM's last narration was told again (<see cref="GameEngine.RewriteNarrationAsync"/>): <see cref="Narration"/> takes its
/// place in what the player sees. <see cref="XCard"/>: the player struck it with the X card (its subject never comes back).
/// </summary>
public sealed record NarrationReplaced(string Narration, bool XCard) : GameEvent;

/// <summary>The GM gave a faction a threat (option threats); not shown to the player.</summary>
public sealed record ThreatCreated(string Faction, string Name, IReadOnlyList<string> Steps) : GameEvent;

/// <summary>A faction's threat reached a step (option threats); told to the GM only.</summary>
public sealed record ThreatAdvanced(string Faction, string Threat, int Reached, string Step) : GameEvent;

/// <summary>The character's reputation with a faction changed by <paramref name="Change"/> (0 in older saves), as the GM decided (option threats).</summary>
public sealed record ReputationChanged(string Faction, int Reputation, int Chapter, int Scene, LocalizedText Note, int Change = 0) : GameEvent;

/// <summary>An effect written in the content changed the world (option threats), its subject now at <paramref name="Value"/>; what the player saw of it is in the action it came with.</summary>
public sealed record WorldEffectApplied(Settings.WorldEffect Effect, int Value) : GameEvent;

/// <summary>
/// The player corrected what the GM remembers (option memory-editing, <see cref="GameEngine.CorrectMemory"/>): <see cref="Text"/>
/// null = forgotten. The latest are given to the GM as the truth.
/// </summary>
public sealed record MemoryCorrected(string Entry, string Label, string Before, string? Text, LocalizedText Note) : GameEvent;
