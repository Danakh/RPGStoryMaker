using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Game.Rules;

/// <summary>
/// What a rule system contributes to the game master loop: rules guidance for the GM prompt, the system's own
/// GM actions (checks, items, experience…) and the player character. The generic engine (<see cref="GameEngine"/>)
/// handles the story, the world state and the GM conversation; everything mechanical is delegated here.
/// </summary>
public interface IGameRules
{
    /// <summary>Id of the <c>IRuleSystem</c> these rules belong to.</summary>
    string SystemId { get; }

    /// <summary>System name as shown to the GM, e.g. "SRD 5.2.1".</summary>
    LocalizedText Name { get; }

    /// <summary>
    /// The license statement of the system's content (its <c>IRuleSystem.Attribution</c>), put at the end of what a game
    /// shares outside the application (the game as a story); null: none to show.
    /// </summary>
    LocalizedText? Attribution => null;

    /// <summary>The pictures shipped with the system: its creatures and the named characters of its content. None by default.</summary>
    Images.ShippedPictures Pictures => Images.ShippedPictures.None;

    /// <summary>Rules reminders for the GM prompt (difficulty scale, when to ask for which roll…).</summary>
    LocalizedText GmGuidelines { get; }

    /// <summary>
    /// Short system-specific reminder appended to the end of the conversation, after the generic one
    /// (small models follow recent instructions better). Empty by default.
    /// </summary>
    LocalizedText GmReminder => LocalizedText.Empty;

    /// <summary>
    /// GM actions provided by the system, described in <paramref name="language"/>
    /// (enum values of the parameters use the system's official terms in that language).
    /// </summary>
    IReadOnlyList<GmActionDefinition> Actions(Language language);

    /// <summary>
    /// The system's GM actions for a game in <paramref name="context"/>: the enums of their parameters may be narrowed to what
    /// the party may meet (creatures within its strength, those the content names). The engine asks again whenever the
    /// context changes. By default the whole catalog (<see cref="Actions(Language)"/>).
    /// </summary>
    IReadOnlyList<GmActionDefinition> Actions(Language language, GmContext context) => Actions(language);

    /// <summary>The guidelines of <see cref="GmGuidelines"/> for a game in <paramref name="context"/> (the creatures listed narrowed as in <see cref="Actions(Language, GmContext)"/>).</summary>
    LocalizedText Guidelines(GmContext context) => GmGuidelines;

    /// <summary>
    /// Required fields the system adds to every GM answer (e.g. whether the character rests), in <paramref name="language"/>.
    /// Empty by default.
    /// </summary>
    IReadOnlyList<GmDecision> Decisions(Language language) => [];

    /// <summary>
    /// The travel paces the GM may choose for a journey (the travel action's "pace" parameter, offered when there are several),
    /// the first being the default. By default one: the durations written on the links, 8 hours a day.
    /// </summary>
    IReadOnlyList<TravelPace> TravelPaces => [TravelPace.Normal];

    /// <summary>
    /// The kinds of land the content may give its places and links (<see cref="Settings.SettingLocation.Terrain"/>); a terrain
    /// that is not listed is a content error. Empty by default: the system knows no terrain.
    /// </summary>
    IReadOnlyList<Terrain> Terrains => [];

    /// <summary>
    /// The light under the sky at <paramref name="time"/> (minutes since midnight of day 1, <see cref="World.GameTime"/>): a
    /// place whose terrain is outdoors is never brighter. Bright at any hour by default.
    /// </summary>
    World.LightLevel AmbientLight(long time) => World.LightLevel.Bright;

    /// <summary>
    /// The light sources an NPC following the hero may carry lit (the engine's <c>npc_light</c> action), named in
    /// <paramref name="language"/>; the system counts them in what the party sees (<see cref="IPartyRules.Perceive"/>) and in
    /// fights. Empty by default: no such action.
    /// </summary>
    IReadOnlyList<string> LightSources(Language language) => [];

    /// <summary>
    /// The classes (or archetypes) an NPC recruited as a companion may get, named in <paramref name="language"/> (the engine's
    /// <c>recruit_companion</c> action). Empty by default: no recruiting.
    /// </summary>
    IReadOnlyList<string> RecruitClasses(Language language) => [];

    /// <summary>
    /// What the GM says of a recruit besides their name and class, so that the sheet looks like the NPC (SRD: species,
    /// background): extra required parameters of <c>recruit_companion</c>, read back in <see cref="Recruit.Options"/>. None by default.
    /// </summary>
    IReadOnlyList<GmActionParameter> RecruitParameters(Language language) => [];

    /// <summary>
    /// Checks the system's own parameters of a recruit (<see cref="RecruitParameters"/>); null when they are valid.
    /// </summary>
    LocalizedText? ValidateRecruit(Recruit recruit) => null;

    /// <summary>
    /// A character sheet generated for an NPC who becomes a companion (<paramref name="recruit"/>: name, class among
    /// <see cref="RecruitClasses"/> in either language, the hero's level, the NPC's description, the system's own parameters),
    /// with the system's own choices — as close to the NPC as the system can (what they carry after their description). Null
    /// when the system cannot make one.
    /// </summary>
    IPlayerCharacter? CreateCompanion(Recruit recruit) => null;

    /// <summary>
    /// What an NPC who only goes along may fight as, named in <paramref name="language"/> (npc_follow's <c>fights_as</c>): the
    /// system then plays them in the party's fights. Empty by default: only the followers the content gives a creature fight.
    /// </summary>
    IReadOnlyList<string> FollowerRoles(Language language) => [];

    /// <summary>
    /// The creature (<see cref="World.Npc.Creature"/>) of a follower fighting as <paramref name="role"/> (one of
    /// <see cref="FollowerRoles"/>) beside a hero of <paramref name="heroLevel"/>; null when it is none: they do not fight.
    /// </summary>
    string? FollowerCreature(string role, int heroLevel) => null;

    /// <summary>Restores a player character saved with <see cref="IPlayerCharacter.Save"/>.</summary>
    IPlayerCharacter LoadCharacter(JsonElement state);

    /// <summary>
    /// The system's answers about <paramref name="party"/> as a whole (what it sees, time, travel, encounters), built by the
    /// engine after loading the game and whenever the party changes. By default the system has none (<see cref="SoloPartyRules"/>).
    /// </summary>
    IPartyRules Party(Party party) => new SoloPartyRules(party);

    /// <summary>The player's characters kept in <paramref name="store"/> (and those shipped with the system), to start games.</summary>
    ICharacterStore Characters(Storage.IDocumentStore store);

    /// <summary>Written adventures shipped with the system (validated), to start a game with.</summary>
    IReadOnlyList<Adventure> Adventures => [];

    /// <summary>Worlds shipped with the system (validated). Players' own worlds are in their saves (<see cref="SettingLibrary"/>).</summary>
    IReadOnlyList<WorldDefinition> Worlds => [];

    /// <summary>Campaigns shipped with the system (validated), in its worlds, playing its adventures.</summary>
    IReadOnlyList<CampaignDefinition> Campaigns => [];

    /// <summary>Generic quests, filled by the engine for a place of the world and the party (<see cref="Quests.QuestFiller"/>); null: the system has none.</summary>
    Quests.IQuestRules? Quests => null;

    /// <summary>What the rules may make of the hero that a campaign can read and give consequences to (<see cref="Settings.StateRule"/>): an outlaw… None by default.</summary>
    IReadOnlyList<HeroState> HeroStates => [];

    /// <summary>
    /// The system's reference content for the player to browse (classes, spells, creatures…), by category. Empty by default:
    /// the system has no glossary.
    /// </summary>
    IReadOnlyList<GlossaryCategory> Glossary => [];

    /// <summary>The article of the entry <paramref name="id"/> of the glossary category <paramref name="category"/>; null when unknown.</summary>
    GlossaryArticle? GlossaryArticle(string category, string id) => null;

    /// <summary>
    /// The glossary terms <paramref name="text"/> names, so an interface can offer their articles (a line of a fight naming
    /// a condition, a sheet line naming an item). Empty by default: the system links nothing.
    /// </summary>
    IReadOnlyList<CompendiumLink> CompendiumLinks(LocalizedText text) => [];

    /// <summary>
    /// For authors of worlds, campaigns and adventures (a chatbot given <see cref="Settings.ContentAuthoring.Prompt"/>): the
    /// system's part of the format, in its official terms — creatures with their strength, how to write a planned roll,
    /// distances, encounter balance. Empty by default.
    /// </summary>
    LocalizedText AuthoringGuide => LocalizedText.Empty;

    /// <summary>
    /// The part of <see cref="AuthoringGuide"/> an open campaign written step by step needs (<see cref="Settings.CampaignAssistant"/>): the creatures its
    /// people may be, its recruits, the hero's states; no encounter, planned roll nor item, which its quests get later. Short: it goes with the world and
    /// the whole campaign in the context of a local model.
    /// </summary>
    LocalizedText CampaignGuide => AuthoringGuide;

    /// <summary>
    /// Error in the values of a planned roll of an adventure (<see cref="AdventureCheck.Roll"/>: unknown skill, DC out of range…),
    /// checked without a character. Null when valid or not checked.
    /// </summary>
    LocalizedText? ValidateRoll(GmAction roll) => null;

    /// <summary>
    /// Error in an action granted by a planned reward of an adventure (<see cref="AdventureReward.Grants"/>: an action that is
    /// not a reward, an amount out of range…), checked without a character. Null when valid or not checked.
    /// </summary>
    LocalizedText? ValidateReward(GmAction grant) => null;

    /// <summary>Prices and the actions of trade (buy_item, sell_item, merchants' stock); null: the system has no trade.</summary>
    ITradeRules? Trade => null;

    /// <summary>
    /// Error in a recruit's price (<see cref="Settings.SettingRecruit.Cost"/>: the system's action by which the hero pays the
    /// hire, e.g. the SRD's take_money), checked without a character. Null when valid; by default no price is accepted.
    /// </summary>
    LocalizedText? ValidateHire(GmAction price) =>
        new($"Ce système ne prévoit pas de prix d'embauche ({price.Type}).", $"This system has no hire price ({price.Type}).");

    /// <summary>
    /// Why <paramref name="recruit"/> (null: someone who only goes along to fight) does not join for money, in a world where
    /// nobody is hired: an answer that takes money and makes them join is sent back once (net <c>paidHire</c>), and the GM's
    /// actions speak of no price. A clause without a final period; null by default: people may be hired.
    /// </summary>
    LocalizedText? RefusesHire(Recruit? recruit) => null;

    /// <summary>
    /// A system action written in the content, in words for the library (SRD: a hazard, "Danger : 1d6 contondants"); null when
    /// the system does not describe it.
    /// </summary>
    LocalizedText? DescribeAction(GmAction action) => null;

    /// <summary>
    /// Error in an action applied when a planned check fails (<see cref="AdventureCheck.OnFailure"/>: SRD, a hazard), checked
    /// without a character. Null when valid; by default no action is accepted.
    /// </summary>
    LocalizedText? ValidateConsequence(GmAction consequence) =>
        new($"Ce système ne prévoit pas de conséquence d'échec ({consequence.Type}).", $"This system has no consequence on failure ({consequence.Type}).");

    /// <summary>
    /// Error in a place's own data for this system (<see cref="Settings.SettingLocation.Rules"/>). Null when valid; by default
    /// a system reads no such data, and refuses it.
    /// </summary>
    LocalizedText? ValidatePlace(JsonElement data) =>
        new("Ce système ne lit pas de données propres aux lieux (« rules »).", "This system reads no data of its own on places (\"rules\").");

    /// <summary>Error when an adventure's foe does not exist in this system (unknown creature, invalid distance). Null when valid.</summary>
    LocalizedText? ValidateFoe(AdventureFoe foe) => null;

    /// <summary>Why these foes cannot be fought together (each one passed <see cref="ValidateFoe"/>): e.g. too many. Null when they can.</summary>
    LocalizedText? ValidateEncounter(IReadOnlyList<AdventureFoe> foes) => null;

    /// <summary>
    /// Bounds of a scene written during a game by the author model (<see cref="Settings.SceneGenerator"/>) when the player
    /// leaves the adventure's frame: its planned fights within what a party of these <paramref name="levels"/> may face, its
    /// planned rewards within a bonus budget (smaller than the adventure's own). The errors, empty when the scene fits.
    /// Content checks (<see cref="ValidateFoe"/>, <see cref="ValidateReward"/>) apply too.
    /// </summary>
    IReadOnlyList<LocalizedText> ValidateGeneratedScene(AdventureScene scene, IReadOnlyList<int> levels) => [];

    /// <summary>For the author model writing such a scene: the bounds of <see cref="ValidateGeneratedScene"/>, in words.</summary>
    LocalizedText GeneratedSceneGuide(IReadOnlyList<int> levels) => LocalizedText.Empty;

    /// <summary>
    /// A foe of an adventure for the GM prompt, in the system's terms: name, strength and how to start the fight
    /// (e.g. the parameters of the system's combat action).
    /// </summary>
    LocalizedText DescribeFoe(AdventureFoe foe) => LocalizedText.Invariant($"{foe.Count} × {foe.Creature}");

    /// <summary>A creature of the system for the player reading content (name and strength, e.g. "Wolf (CR 1/4, 50 XP)"); its id by default.</summary>
    LocalizedText DescribeCreature(string creature) => LocalizedText.Invariant(creature);

    /// <summary>
    /// The ids of the creatures content may name (a foe, an NPC's statistics), weakest first: the content editor offers them
    /// in a list (labels from <see cref="DescribeCreature"/>). Empty: the editor leaves a free text.
    /// </summary>
    IReadOnlyList<string> Creatures => [];

    /// <summary>
    /// The system's GM action starting a fight against an adventure's foe (e.g. start_combat), with parameters in
    /// <paramref name="language"/>; null when the system cannot start one (the GM then handles the fight itself).
    /// </summary>
    /// <param name="name">
    /// Name of the NPC the foe is (<see cref="AdventureFoe.Npc"/>): the fight shows it, and reports it in
    /// <see cref="IEncounter.Defeated"/> when it kills the NPC.
    /// </param>
    /// <param name="surprise">Who the fight catches off guard (<see cref="AdventureProgress.FightSurprise"/>); null: nobody.</param>
    GmAction? FoeAction(AdventureFoe foe, Language language, string? name = null, Surprised? surprise = null) => null;

    /// <summary>
    /// A fight emitted by the GM (e.g. start_combat) against <paramref name="creature"/>, the creature of an NPC who is here:
    /// the actions that start it with one of those foes being that NPC (named <paramref name="name"/>, as with
    /// <see cref="FoeAction"/>, so that its death is recorded). Null when <paramref name="action"/> is not such a fight or
    /// already names its foes.
    /// </summary>
    IReadOnlyList<GmAction>? NameFoe(GmAction action, string creature, string name) => null;

    /// <summary>
    /// Ready-made tactics for the player character's companions (<see cref="PartyMember"/>), the first being the default;
    /// empty when the system has no companions.
    /// </summary>
    IReadOnlyList<CompanionTacticsOption> CompanionTactics => [];

    /// <summary>
    /// The player may take companions along when creating a game. False: the hero starts alone, and companions only join during the
    /// game (checked by the applications, <see cref="GameSession.CheckStartingCompanions"/>).
    /// </summary>
    bool StartsWithCompanions => true;

    /// <summary>
    /// Ids of the per-system options (<see cref="GameOptionDefinition.PerSystem"/>) this system plays: offered to the player in its games
    /// only, told to its party by <see cref="IPartyRules.Configure"/>.
    /// </summary>
    IReadOnlyList<string> OwnOptions => [];

    /// <summary>Error in a companion's tactics (a preset id or the system's own format), or null when valid.</summary>
    LocalizedText? ValidateTactics(string tactics) => CompanionTactics.Any(t => t.Id == tactics)
        ? null
        : LocalizedText.Create(l => l.Pick($"Tactique inconnue : « {tactics} ».", $"Unknown tactics: \"{tactics}\"."));
}

/// <summary>Ready-made tactics of a companion (<see cref="IGameRules.CompanionTactics"/>).</summary>
public sealed record CompanionTacticsOption(string Id, LocalizedText Name, LocalizedText Description);

/// <summary>An NPC recruited as a companion (the engine's <c>recruit_companion</c>), for <see cref="IGameRules.CreateCompanion"/>.</summary>
/// <param name="Description">What the world says of the NPC (their look, their gear), in the game's language.</param>
/// <param name="Options">The values of the system's own parameters (<see cref="IGameRules.RecruitParameters"/>), by parameter name.</param>
public sealed record Recruit(string Name, string Class, int Level, string Description, IReadOnlyDictionary<string, string> Options)
{
    /// <summary>The value of the system's parameter <paramref name="name"/>, or null.</summary>
    public string? Option(string name) => Options.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;
}
