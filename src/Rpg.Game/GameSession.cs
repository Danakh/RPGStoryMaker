using System.Text.Json;
using System.Text.Json.Serialization;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game;

/// <summary>A roll requested by the GM, waiting for the player's confirmation.</summary>
public sealed record PendingRoll(GmAction Action, LocalizedText Description)
{
    /// <summary>The quest's reward this roll haggles over; null for any other roll.</summary>
    public RewardBargain? Bargain { get; init; }
}

/// <summary>What the player asks for a quest (<see cref="Engine.QuestFamily"/>).</summary>
/// <param name="Quest">Id of its adventure.</param>
/// <param name="Total">The whole reward asked for, in the system's smallest coin.</param>
public sealed record RewardBargain(string Quest, long Total);

/// <summary>Foes left standing by a lost encounter (<see cref="IEncounter.Survivors"/>), where and when it was lost.</summary>
public sealed record LostEncounter(int Chapter, int Scene, string? LocationId, JsonElement Survivors);

/// <summary>A member of the hero's party in a game (<see cref="PartyMember"/>), as saved: the player character or a companion.</summary>
public sealed class MemberState
{
    /// <summary>Id in the game: <see cref="Rules.Party.HeroId"/> for the player character, a slug of the name for a companion.</summary>
    public required string Id { get; init; }
    /// <summary>Id of a companion's NPC in the world (<see cref="Npc.Companion"/>), through which the GM sees them; null for the hero.</summary>
    public string? NpcId { get; init; }
    /// <summary>The member's character, in the rule system's own format (<see cref="IPlayerCharacter.Save"/>).</summary>
    public required JsonElement Character { get; set; }
    /// <summary>How a companion fights (<see cref="PartyMember.Tactics"/>); null: the system's default.</summary>
    public string? Tactics { get; set; }
}

/// <summary>A companion for a new game: a character of the rule system (a copy), and how it fights.</summary>
public sealed record NewCompanion(IPlayerCharacter Character, string? Tactics = null);

/// <summary>The quests of a free game, written or generic: the adventures themselves are in <see cref="GameSetting.Adventures"/>.</summary>
public sealed class QuestState
{
    /// <summary>Ids of the quests the character may take in <see cref="Settlement"/>, filled before the GM speaks of them.</summary>
    public List<string> Offers { get; init; } = [];
    public string? Settlement { get; set; }
    /// <summary>The living party they were filled for (members and levels).</summary>
    public string? Party { get; set; }
    /// <summary>Quests filled so far: numbers their ids and draws the next ones.</summary>
    public int Filled { get; set; }
    /// <summary>Ids of the quests taken, the current one included.</summary>
    public List<string> Taken { get; init; } = [];
    /// <summary>The variants of the frames already met (<see cref="Quests.FilledQuest.Drawn"/>), or the campaign's brief it was made from, by quest id: those of an offer nobody took are forgotten.</summary>
    public Dictionary<string, IReadOnlyList<string>> Drawn { get; init; } = [];
    /// <summary>The quests written for this game or its campaign (<see cref="Quests.TailoredQuest"/>), still a brief: on offer or given by an event, by id.</summary>
    public Dictionary<string, Quests.QuestBrief> Briefs { get; init; } = [];
    /// <summary>The goal the player set their character (<see cref="Quests.PersonalGoal"/>), as they read it: it waits for their answer.</summary>
    public Quests.QuestBrief? Goal { get; set; }
    /// <summary>The turn the last one was asked for.</summary>
    public int? BriefedAt { get; set; }
    /// <summary>The quests an event gave and the campaign's own (<see cref="Quests.CampaignBrief"/>), not over yet, by id, with what they change in the world (<see cref="SettingEventOutcome.Generic"/>).</summary>
    public Dictionary<string, GenericQuestRule> Given { get; init; } = [];
    /// <summary>What was paid in advance on a quest's reward, by adventure id, in the system's smallest coin (<see cref="QuestAdvance"/>).</summary>
    public Dictionary<string, long> Advances { get; init; } = [];
    /// <summary>The reward of the quests haggled over, by adventure id, in the smallest coin: raised, or the same after a failure (one attempt each).</summary>
    public Dictionary<string, long> Agreed { get; init; } = [];
}

/// <summary>Where the goals of the campaign stand (<see cref="CampaignGoal"/>), by id: their progress is read from the world, only what is settled is kept.</summary>
public sealed class GoalState
{
    public List<string> Reached { get; init; } = [];
    public List<string> Lost { get; init; } = [];
    /// <summary>The setbacks suffered, "goal/index".</summary>
    public List<string> Setbacks { get; init; } = [];
    /// <summary>The campaign's epilogue was told.</summary>
    public bool Told { get; set; }
}

/// <summary>Everything persisted about a game. Serialized as one JSON file by <see cref="GameRepository"/>.</summary>
public sealed class GameSession
{
    /// <summary>Format of the save (<see cref="SaveMigrations"/>): older saves are upgraded when read.</summary>
    public int Format { get; init; } = SaveMigrations.Current;

    public required string Id { get; init; }
    public required string SystemId { get; init; }
    public required string Title { get; init; }
    /// <summary>Language of the story: the GM writes in it and its prompts are in it.</summary>
    public required Language Language { get; init; }
    /// <summary>A branch (option branches): the game it was branched from, and that game's turn then; null otherwise.</summary>
    public string? ParentGame { get; init; }
    public int? ParentTurn { get; init; }
    /// <summary>Optional starting situation given by the player.</summary>
    public string? Premise { get; init; }
    public required ulong Seed { get; init; }

    /// <summary>Dice generator state, so a loaded game continues the exact same sequence.</summary>
    public required RandomState Random { get; set; }

    /// <summary>
    /// The hero's party: the player character first (<see cref="Rules.Party.HeroId"/>), then their companions in order (each
    /// also an NPC of the world).
    /// </summary>
    public List<MemberState> Party { get; init; } = [];

    /// <summary>The player character, in the rule system's own format: the first member of <see cref="Party"/>.</summary>
    [JsonIgnore]
    public JsonElement Character
    {
        get => Party.Count > 0 ? Party[0].Character : throw new InvalidDataException("The saved game has no player character.");
        set
        {
            if (Party.Count == 0)
                Party.Add(new MemberState { Id = Rules.Party.HeroId, Character = value });
            else
                Party[0].Character = value;
        }
    }

    /// <summary>How many companions may go along with the character.</summary>
    public const int MaxCompanions = 3;

    /// <summary>
    /// Refuses the companions a player asks for at the creation of a game when the system has none then
    /// (<see cref="IGameRules.StartsWithCompanions"/>). Called by the applications, not by <see cref="Create"/>: tests build larger parties.
    /// </summary>
    public static void CheckStartingCompanions(IGameRules rules, int companions)
    {
        if (companions > 0 && !rules.StartsWithCompanions)
            throw new LocalizedException("Dans ce système, une partie commence sans compagnon : ils rejoignent le personnage en cours de jeu.",
                "In this system, a game starts without companions: they join the character during play.");
    }

    /// <summary>The player character's companions, in order: the members after the hero.</summary>
    [JsonIgnore]
    public IReadOnlyList<MemberState> Companions => Party.Skip(1).ToList();

    public WorldState World { get; init; } = new();
    public StoryState Story { get; init; } = new();

    /// <summary>The game's options (solo play tools), all off unless chosen (<see cref="GameOptions"/>; older saves have none).</summary>
    public GameOptions Options { get; init; } = new();
    public List<GameEvent> Log { get; init; } = [];
    public List<PendingRoll> PendingRolls { get; init; } = [];

    /// <summary>
    /// Reports for the GM of the rolls already resolved when a later one was held (<see cref="GmRollResolution.Held"/>): sent
    /// with the others once every roll is final. Empty most of the time (older saves have none).
    /// </summary>
    public List<string> HeldReports { get; init; } = [];

    /// <summary>Encounter in progress (a fight), in the rule system's own format (<see cref="IEncounter.Save"/>); null otherwise.</summary>
    public JsonElement? Encounter { get; set; }

    /// <summary>
    /// The foes left standing by an encounter the character lost and survived (<see cref="IEncounter.Survivors"/>): a fight
    /// started again in the same scene and place resumes against them. Null otherwise.
    /// </summary>
    public LostEncounter? LostEncounter { get; set; }

    /// <summary>
    /// Written adventure followed by the GM (<see cref="IGameRules.Adventures"/>); null for free play. Replaced by the next
    /// adventure of the campaign once it is completed.
    /// </summary>
    public AdventureProgress? Adventure { get; set; }

    /// <summary>Ids of the adventures completed in this game, in order (the current one once completed included).</summary>
    public List<string> CompletedAdventures { get; init; } = [];

    /// <summary>Ids of the adventures failed, given up or refused in this game, in order: not offered again. None in older saves.</summary>
    public List<string> FailedAdventures { get; init; } = [];

    /// <summary>States the rules put the hero in whose consequences were applied (<see cref="Settings.StateRule"/>), to tell when one comes or goes.</summary>
    public List<string> HeroStates { get; init; } = [];

    /// <summary>
    /// In an open-world campaign (<see cref="OpenWorldDefinition"/>): the ids of the quests posted on the guild's board while the
    /// character is in town between two adventures, drawn when the town scene starts. Empty otherwise.
    /// </summary>
    public List<string> Board { get; init; } = [];

    /// <summary>
    /// The living party the <see cref="Board"/> was drawn for (members and levels, <see cref="Engine.TownDirector.PartyKey"/>): a recruit joining
    /// in town, a companion lost or a level gained there draws the board again for the party as it now stands. Null: not drawn yet.
    /// </summary>
    public string? BoardParty { get; set; }

    /// <summary>The generic quests of a free game (<see cref="Engine.QuestDirector"/>): those offered now and what was played; none in older saves.</summary>
    public QuestState Quests { get; init; } = new();

    /// <summary>The goals of the open-world campaign settled so far; none in older saves.</summary>
    public GoalState Goals { get; init; } = new();

    /// <summary>In an open world, id of the place the hero now comes back to; null: the campaign's own (<see cref="OpenWorldDefinition.Hub"/>).</summary>
    public string? Hub { get; set; }

    /// <summary>The written events that began in this game (<see cref="SettingEvent"/>); none in older saves.</summary>
    public EventState Events { get; init; } = new();

    /// <summary>
    /// Frozen copy of the world, campaign and adventures the game was created with; null for free play without a world
    /// (and for games saved before worlds existed, whose adventure is found in the rule system).
    /// </summary>
    [JsonInclude]
    public GameSetting? Setting { get; internal set; }

    /// <summary>What the store this game was read from, or last saved to, holds of it (<see cref="GameRepository"/>); null for a game never saved.</summary>
    internal StoredGame? Stored { get; set; }

    /// <summary>
    /// What the GM's latest answer left for later in the player's last input (<see cref="GameMaster.GmResponse.Remaining"/>),
    /// offered to the player again; cleared by the next input.
    /// </summary>
    public List<string> Remaining { get; init; } = [];

    /// <summary>
    /// Short actions the GM's latest answer suggests (<see cref="GameMaster.GmResponse.Suggestions"/>, without what is already
    /// in <see cref="Remaining"/>); cleared by the next input.
    /// </summary>
    public List<string> Suggestions { get; init; } = [];

    /// <summary>Number of player inputs so far.</summary>
    public int Turn { get; set; }

    /// <summary>
    /// True once the GM's opening has been played, whatever it produced: a narration, a roll or an encounter (whose
    /// narration is dropped). Derived from the event log, so older saves count too; rejected answers (an opening that
    /// then failed) and what the player may do without the GM (character commands, choices), and the people written before it, do not count.
    /// </summary>
    public bool IsStarted => Log.Any(e => e is not (GmAnswerRejected or CharacterCommanded or ChoicesMade or IntroductionWritten));

    /// <param name="adventure">Written adventure to follow; its quest is added to the world. Defaults to the campaign's first adventure.</param>
    /// <param name="setting">World and campaign to play in (copied into the save), and the campaign's adventures.</param>
    /// <param name="companions">Characters going along with the player character (copies), see <see cref="Companions"/>.</param>
    public static GameSession Create(string id, string title, IGameRules rules, IPlayerCharacter character, Language language, ulong seed,
        string? premise = null, Adventure? adventure = null, GameSetting? setting = null, IReadOnlyList<NewCompanion>? companions = null,
        GameOptions? options = null)
    {
        companions ??= [];
        options?.CheckFor(rules);
        if (companions.Count > MaxCompanions)
            throw new LocalizedException($"{MaxCompanions} compagnons au plus.", $"{MaxCompanions} companions at most.");
        if (companions.Count > 0 && rules.CompanionTactics.Count == 0)
            throw new LocalizedException("Ce système de règles ne gère pas les compagnons.", "This rule system has no companions.");
        if (companions.Select(c => TextKeys.Normalize(c.Character.Name)).Append(TextKeys.Normalize(character.Name)).Distinct().Count() != companions.Count + 1)
            throw new LocalizedException("Le personnage et ses compagnons doivent avoir des noms différents.", "The character and their companions must have different names.");
        if (companions.Select(c => c.Tactics is { } tactics ? rules.ValidateTactics(tactics) : null).FirstOrDefault(e => e is not null) is { } invalid)
            throw new LocalizedException(invalid);
        // An open world starts in town, where the player chooses their first adventure.
        if (setting is not null && setting.Campaign?.OpenWorld is null)
            adventure ??= setting.Adventures.FirstOrDefault();
        if (adventure is not null && setting?.FindAdventure(adventure.Id) is null)
            setting = new GameSetting { World = setting?.World, Campaign = setting?.Campaign, Adventures = [.. setting?.Adventures ?? [], adventure] };
        foreach (var unsupported in new[] { setting?.World?.Supports(language), setting?.Campaign?.Supports(language), adventure?.Supports(language) })
        {
            if (unsupported == false)
                throw new LocalizedException(
                    $"Ce contenu n'est pas écrit en {language.Pick("français", "anglais")} : choisissez la langue dans laquelle il a été écrit.",
                    $"This content is not written in {language.Pick("French", "English")}: choose the language it was written in.");
        }
        if (!(options?.Adult ?? false) && (setting?.World?.Adult == true || setting?.Campaign?.Adult == true || adventure?.Adult == true || setting?.Adventures.Any(a => a.Adult) == true))
            throw new LocalizedException(
                "Ce contenu est réservé aux adultes : activez l'option « contenu adulte » (en attestant votre majorité) pour le jouer.",
                "This content is for adults: turn the \"adult content\" option on (attesting your majority) to play it.");

        var world = setting?.Resolve() is { } resolved ? WorldState.From(resolved, language) : new WorldState();
        if (adventure is not null)
        {
            AddQuest(world, adventure, language);
            AddKnown(world, adventure.Bind(setting?.Resolve()), language);
        }
        var companionStates = new List<MemberState>();
        foreach (var companion in companions)
        {
            var npc = new Npc
            {
                Id = WorldState.NewId(companion.Character.Name, world.Npcs.Select(n => n.Id)),
                Name = companion.Character.Name,
                Description = companion.Character.Summary[language],
                Attitude = NpcAttitude.Friendly,
                Following = true,
                Companion = true,
                LocationId = world.CurrentLocationId,
            };
            world.Npcs.Add(npc);
            companionStates.Add(new MemberState
            {
                Id = WorldState.NewId(companion.Character.Name, [Rules.Party.HeroId, .. companionStates.Select(c => c.Id)]),
                NpcId = npc.Id,
                Character = companion.Character.Save(),
                Tactics = companion.Tactics,
            });
        }
        List<string> board = setting?.Campaign?.OpenWorld is { } open && adventure is null
            ? [.. open.DrawBoard(setting, character.Level ?? 1, [], OpenWorldDefinition.BoardRandom(seed, 0)).Select(a => a.Id)]
            : [];
        return new GameSession
        {
            Board = board,
            Options = (options ?? new GameOptions()).Requesting([.. setting?.Campaign?.Options ?? [], .. adventure?.Options ?? []]),
            Party = [new MemberState { Id = Rules.Party.HeroId, Character = character.Save() }, .. companionStates],
            Id = id,
            SystemId = rules.SystemId,
            Title = title,
            Language = language,
            Premise = string.IsNullOrWhiteSpace(premise) ? null : premise.Trim(),
            Seed = seed,
            Random = new SeededRandomSource(seed).GetState(),
            World = world,
            Setting = setting,
            Adventure = adventure is null ? null : AdventureProgress.Start(adventure),
        };
    }

    /// <summary>
    /// What the character knows of when <paramref name="adventure"/> starts (<see cref="Adventure.Known"/>, the adventure bound
    /// to the game's world): the world's places and NPCs become known; the adventure's NPCs and the places of its scenes enter
    /// the world unmet / unvisited, known — the GM's create_npc and change_location with their exact name meet and reach them.
    /// </summary>
    internal static void AddKnown(WorldState world, Adventure adventure, Language language)
    {
        foreach (var id in adventure.Known)
        {
            if (adventure.FindNpc(id) is { FromWorld: false } written)
            {
                var name = written.Name[language];
                if (world.FindNpc(name) is { } same)
                    same.Known = true;
                else
                {
                    var npc = new Npc
                    {
                        Id = WorldState.NewId(name, world.Npcs.Select(n => n.Id)),
                        SourceId = written.Id,
                        Name = name,
                        Description = written.Description[language],
                        Attitude = written.Attitude,
                        Creature = written.Creature,
                        Secret = written.Secret?[language],
                        Met = false,
                        Known = true,
                    };
                    npc.TakeRecruit(written.Recruit, language);
                    npc.TakeShop(written.Shop, language);
                    world.Npcs.Add(npc);
                }
            }
            else if (adventure.FindScene(id) is { Place: null, Location: { } place })
            {
                var name = place.Name[language];
                if (world.FindLocation(name) is { } same)
                    same.Known = true;
                else
                    world.Locations.Add(new Location
                    {
                        Id = WorldState.NewId(name, world.Locations.Select(l => l.Id)),
                        Name = name,
                        Description = place.Description[language],
                        Visited = false,
                        Known = true,
                    });
            }
            else if (adventure.FindScene(id) is { Place: { } worldPlace })
                CampaignGlossary.KnowAtStart(world, [worldPlace]);
            else
                CampaignGlossary.KnowAtStart(world, [id]);
        }
    }

    /// <summary>Adds the adventure's quest (if any) to the world, unless a quest of that title is already there.</summary>
    internal static void AddQuest(WorldState world, Adventure adventure, Language language)
    {
        if (adventure.Quest is not { } quest || world.Quests.Any(q => WorldState.SameName(q.Title, quest.Title[language])))
            return;
        world.Quests.Add(new Quest
        {
            Id = WorldState.NewId(quest.Title[language], world.Quests.Select(q => q.Id)),
            Title = quest.Title[language],
            Notes = [quest.Goal[language]],
        });
    }
}
