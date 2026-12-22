using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game;

/// <summary>
/// What the player may take next in the town of an open-world campaign (<see cref="GameEngine.TownChoices"/>): a quest of the
/// guild's board, or the next floor of the dungeon (<paramref name="Floor"/>, its number).
/// </summary>
public sealed record TownChoice(Adventure Adventure, int? Floor);

// Open-world campaigns (OpenWorldDefinition): between two adventures the character lives in town, a slice-of-life scene the GM
// plays freely, and the player takes a quest of the guild's board or the next floor of the dungeon (the "scene" field, or the
// engine's choices through ProgressOptions).
public sealed partial class GameEngine
{
    private OpenWorldDefinition? OpenWorld => Session.Setting?.Campaign?.OpenWorld;

    /// <summary>An adventure the GM's answer took in town ("scene" field), started once the turn leaves the player free.</summary>
    private Adventure? _townPick;

    /// <summary>The character is in the town of an open-world campaign, between two adventures (no adventure followed).</summary>
    public bool InTown => OpenWorld is not null && Session.Adventure is null;

    /// <summary>
    /// What the player may take next while <see cref="InTown"/>: the next floor of the dungeon first when the hero has its level,
    /// then the quests of the board, then the floor when it is above the hero's level. Empty outside the town.
    /// </summary>
    public IReadOnlyList<TownChoice> TownChoices
    {
        get
        {
            if (!InTown || OpenWorld is not { } open || Session.Setting is not { } setting)
                return [];
            int level = Character.Level ?? 1;
            var quests = Session.Board.Select(setting.FindAdventure).OfType<Adventure>().Select(a => new TownChoice(a, null)).ToList();
            if (open.NextFloor(setting, Session.CompletedAdventures) is not { } floor)
                return quests;
            var delve = new TownChoice(floor, open.FloorNumber(floor.Id));
            return floor.Level <= level && PartyRules.ChallengeOf(floor) != Challenge.Deadly ? [delve, .. quests] : [.. quests, delve];
        }
    }

    /// <summary>
    /// The open world is done: the last floor of the dungeon is delved and the character is back in town (the game goes on in
    /// town, with the quests left). False outside an open world.
    /// </summary>
    public bool OpenWorldDone => InTown && OpenWorld is { Floors.Count: > 0 } open && open.NextFloor(Session.Setting!, Session.CompletedAdventures) is null
        || InTown && TownChoices.Count == 0;

    /// <summary>Player inputs since the character came back to town (or since the game started there).</summary>
    public int TownInputs
    {
        get
        {
            int from = Session.Log.FindLastIndex(e => e is TownStarted) + 1;
            return Session.Log.Skip(from).Count(e => e is PlayerActed);
        }
    }

    /// <summary>Values of the "scene" field in town: staying, then the title of each choice.</summary>
    public IReadOnlyList<string> TownSceneChoices => [TownPrompts.StayLabel[Language], .. TownChoices.Select(c => c.Adventure.Title[Language])];

    private string TownName => OpenWorld is { } open && Session.World.LocationById(open.Hub) is { } hub ? hub.Name
        : Session.World.CurrentLocation?.Name ?? Language.Pick("la ville", "town");

    private IReadOnlyList<string> TownChoiceTexts() => [.. TownChoices.Select(c => TownPrompts.Choice(c.Adventure, c.Floor, Language, PartyRules.ChallengeOf(c.Adventure)))];

    /// <summary>The living party as a key (members and levels): the board is drawn again when it changes in town.</summary>
    private string PartyKey => string.Join(",", Party.Living.Select(m => $"{m.Id}:{m.Character.Level}"));

    /// <summary>The engine message opening the town scene (<paramref name="first"/>: the game starts there).</summary>
    private string TownOpening(bool first, string? recovered = null) =>
        TownPrompts.Opening(Language, TownName, TownChoiceTexts(), OpenWorld?.Life?[Language], first, recovered);

    /// <summary>The reminder in town, or null outside it.</summary>
    private string? TownReminder() => InTown ? TownPrompts.Reminder(Language, TownName, TownChoiceTexts()) : null;

    /// <summary>The engine's suggestion in town (<see cref="TownPrompts.LookAtBoard"/>).</summary>
    private string BoardInput => TownPrompts.LookAtBoard[Language];

    /// <summary>The player looked at the board's quests since the character came back to town (or since the game started there).</summary>
    private bool BoardLooked
    {
        get
        {
            int from = Session.Log.FindLastIndex(e => e is TownStarted) + 1;
            return Session.Log.Skip(from).OfType<PlayerActed>().Any(p => WorldState.SameName(p.Text, BoardInput));
        }
    }

    /// <summary>
    /// In town, models seldom suggest setting off (Claude Haiku ignored a reminder asking for it): while the guild's board has
    /// quests, looking at them is suggested first until the player does; then accepting the first choice
    /// (<see cref="TownChoices"/>: the floor of the hero's level, else the board's best quest), which the GM takes through the
    /// "scene" field.
    /// </summary>
    private void SuggestBoard()
    {
        if (!InTown || !TownChoices.Any(c => c.Floor is null))
            return;
        var input = BoardLooked ? TownPrompts.Accept(TownChoices[0].Adventure, TownChoices[0].Floor, Language) : BoardInput;
        Session.Suggestions.RemoveAll(s => WorldState.SameName(s, input));
        Session.Suggestions.Insert(0, input);
    }

    /// <summary>The way to take a choice in town as a <see cref="ProgressOption"/>.</summary>
    private const string TownOption = "town:";

    private IReadOnlyList<ProgressOption> TownOptions()
    {
        int level = Character.Level ?? 1;
        var guild = OpenWorld?.Guild is { } id ? Session.World.LocationById(id)?.Name : null;
        return [.. TownChoices.Select(c =>
        {
            var title = c.Adventure.Title;
            var summary = c.Adventure.Summary;
            int recommended = c.Adventure.Level;
            var challenge = PartyRules.ChallengeOf(c.Adventure);
            var label = c.Floor is { } floor
                ? LocalizedText.Create(l => l.Pick($"Donjon, niveau {floor} : {title[l]}", $"Dungeon, floor {floor}: {title[l]}"))
                : LocalizedText.Create(l => (guild ?? l.Pick("Guilde", "Guild")) + l.Pick(" : ", ": ") + title[l]);
            var hint = LocalizedText.Create(l => $"{summary[l]} " + l.Pick($"Niveau conseillé : {recommended}.", $"Recommended level: {recommended}.")
                + (challenge is { } fit ? l.Pick($" Difficulté pour le groupe : {fit.Name()[l]}.", $" Challenge for the party: {fit.Name()[l]}.")
                    : recommended > level ? l.Pick(" Plus dangereux que le niveau du personnage.", " More dangerous than the character's level.") : ""));
            return new ProgressOption(TownOption + c.Adventure.Id, label, hint);
        })];
    }

    /// <summary>The GM's answer in town named a choice in its "scene" field: it starts once the turn leaves the player free.</summary>
    private void TakeTownPick(GmResponse response)
    {
        if (!InTown || response.Scene is not { } scene || WorldState.SameName(scene, TownPrompts.StayLabel[Language]))
            return;
        _townPick = TownChoices.FirstOrDefault(c => WorldState.SameName(c.Adventure.Title[Language], scene))?.Adventure;
    }

    /// <summary>
    /// After a turn of an open-world campaign: an adventure just completed sends the character back to town (a slice-of-life
    /// scene, the board drawn again); in town, the adventure the GM's answer took starts.
    /// </summary>
    private async Task ContinueOpenWorldAsync(TurnOutputs outputs, CancellationToken cancellationToken)
    {
        if (!AwaitsPlayer)
            return;
        if (Session.Adventure is { Completed: true })
        {
            await ReturnToTownAsync(outputs, cancellationToken);
            return;
        }
        if (_townPick is { } pick)
        {
            _townPick = null;
            if (TownChoices.FirstOrDefault(c => c.Adventure.Id == pick.Id) is { } choice)
            {
                await LeaveTownAsync(outputs, choice, cancellationToken);
                return;
            }
        }
        if (InTown && Session.BoardParty is { } drawnFor && drawnFor != PartyKey)
        {
            // A recruit joined, a companion fell or a level was gained in town: the guild's board suits the party as it now stands.
            DrawBoard();
            outputs.Add(new GameOutput(GameOutputKind.Note, new LocalizedText("Le groupe a changé : le tableau de la guilde est refait pour lui.",
                "The party has changed: the guild's board is drawn again for it.")));
            AnnounceBoard(outputs);
        }
    }

    /// <summary>The adventure is over: its chapter ends, the party goes back to town, rests a few days, and the GM opens the town scene.</summary>
    private async Task ReturnToTownAsync(TurnOutputs outputs, CancellationToken cancellationToken)
    {
        await EndChapterAsync(outputs, Adventure?.Title[Language], cancellationToken);
        LeaveAdventureCompanions(outputs);
        Session.Adventure = null;
        Adventure = null;
        _plannedTypes = PlannedTypes(null);
        Session.Remaining.Clear();
        Session.Suggestions.Clear();
        if (OpenWorld is { } open && Session.World.LocationById(open.Hub) is { } hub)
        {
            hub.Visited = true;
            Session.World.CurrentLocationId = hub.Id;
            foreach (var npc in Session.World.Party)
                npc.LocationId = hub.Id;
        }
        PassTime(GameTime.MinutesPerDay, inScene: false);
        string? recovered = null;
        if (PartyRules.Downtime() is { } downtime && downtime[Language].Length > 0)
        {
            Sync();
            outputs.Add(new GameOutput(GameOutputKind.Note, downtime));
            Log(new ActionApplied(DowntimeType, downtime));
            recovered = downtime[Language];
        }
        DrawBoard();
        AnnounceBoard(outputs);
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, TownOpening(first: false, recovered)));
        await OpeningStepAsync(outputs, Opening.NextAdventure, cancellationToken);
    }

    /// <summary>The quests of the board are drawn for the hero's level (<see cref="OpenWorldDefinition.DrawBoard"/>) and told to the player.</summary>
    private void DrawBoard()
    {
        if (OpenWorld is not { } open || Session.Setting is not { } setting)
            return;
        Session.Board.Clear();
        Session.Board.AddRange(open.DrawBoard(setting, Character.Level ?? 1, Session.CompletedAdventures,
            OpenWorldDefinition.BoardRandom(Session.Seed, Session.CompletedAdventures.Count), PartyRules.ChallengeOf).Select(a => a.Id));
        Session.BoardParty = PartyKey;
        Log(new TownStarted([.. Session.Board]));
    }

    /// <summary>Note for the player: what the town offers now.</summary>
    private LocalizedText BoardNote()
    {
        var choices = TownChoices;
        return LocalizedText.Create(l => l.Pick("En ville — à faire ensuite : ", "In town — what to do next: ")
            + (choices.Count == 0 ? l.Pick("rien pour l'instant", "nothing for now")
                : string.Join(l.Pick(" ; ", "; "), choices.Select(c => c.Floor is { } floor
                    ? l.Pick($"donjon, niveau {floor} : « {c.Adventure.Title[l]} »", $"dungeon, floor {floor}: \"{c.Adventure.Title[l]}\"")
                    : l.Pick($"quête « {c.Adventure.Title[l]} » (niveau {c.Adventure.Level}", $"quest \"{c.Adventure.Title[l]}\" (level {c.Adventure.Level}")
                        + (PartyRules.ChallengeOf(c.Adventure) is { } fit ? l.Pick($", {fit.Name()[l]} pour le groupe)", $", {fit.Name()[l]} for the party)") : ")")))));
    }

    private void AnnounceBoard(TurnOutputs outputs) => outputs.Add(new GameOutput(GameOutputKind.Note, BoardNote()));

    /// <summary>The player takes <paramref name="choice"/>: the town's chapter ends and the adventure starts, presented by the GM.</summary>
    private async Task LeaveTownAsync(TurnOutputs outputs, TownChoice choice, CancellationToken cancellationToken)
    {
        await EndChapterAsync(outputs, TownName, cancellationToken);
        Session.Board.Clear();
        BeginAdventure(outputs, choice.Adventure);
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, TownPrompts.Departure(choice.Adventure, choice.Floor, Language)));
        await OpeningStepAsync(outputs, Opening.NextAdventure, cancellationToken);
    }

    /// <summary>
    /// The player takes a choice of the town through the engine (<see cref="ProgressOptions"/>, id <c>town:&lt;adventure&gt;</c>)
    /// instead of telling the GM: the adventure starts at once.
    /// </summary>
    private async Task<TurnOutcome> TakeTownOptionAsync(string optionId, CancellationToken cancellationToken)
    {
        var choice = optionId.StartsWith(TownOption, StringComparison.Ordinal)
            ? TownChoices.FirstOrDefault(c => c.Adventure.Id == optionId[TownOption.Length..])
            : null;
        if (choice is null)
            throw new LocalizedException("Ce choix n'est plus proposé.", "This choice is not offered any more.");
        Session.Turn++;
        Session.Remaining.Clear();
        _previousSuggestions = [.. Session.Suggestions];
        Session.Suggestions.Clear();
        var label = TownOptions().First(o => o.Id == optionId).Label;
        var note = LocalizedText.Create(l => l.Pick($"Le personnage quitte la ville — {label[l]}", $"The character leaves town — {label[l]}"));
        Log(new ProgressForced(optionId, note));
        var outputs = new TurnOutputs(Observer);
        outputs.Add(new GameOutput(GameOutputKind.Note, note));
        await LeaveTownAsync(outputs, choice, cancellationToken);
        return Finish(outputs);
    }
}
