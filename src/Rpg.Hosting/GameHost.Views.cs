using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Localization;

namespace Rpg.Hosting;

// What the web client is sent about a game: state, character sheet, encounter, outputs.
public sealed partial class GameHost
{
    /// <summary>Outputs of a game sent at most (the last ones): a long game keeps its start in the recap.</summary>
    public const int MaxHistoryOutputs = 400;

    /// <param name="games">Where the game is saved: whether its last turn can be undone.</param>
    private static GameStateDto State(GameEngine engine, Language language, GameRepository games)
    {
        var session = engine.Session;
        var history = GameHistory.Replay(session);
        int earlier = Math.Max(0, history.Count - MaxHistoryOutputs);
        var recap = GameHistory.Recap(session)[language];
        return new GameStateDto(
            session.SystemId,
            session.Id,
            session.Title,
            session.Language.Code(),
            session.IsStarted,
            engine.Character.Name,
            engine.Character.Describe()[language],
            Sheet(engine.Character.View(), language, engine.Rules),
            session.World.CurrentLocation?.Name,
            Outputs(history.Skip(earlier), language, engine.Rules),
            session.PendingRolls.Select(r => r.Description[language]).ToList(),
            engine.Encounter is { } encounter ? Encounter(encounter, language, engine.Rules) : null,
            engine.Adventure is { } adventure && session.Adventure is { } progress
                ? new AdventureProgressDto(adventure.Title[language], progress.Visited.Count, adventure.Scenes.Count, progress.Completed,
                    session.Setting?.CampaignPosition(adventure.Id)?.Number, session.Setting?.CampaignPosition(adventure.Id)?.Count)
                : null,
            engine.IsOver,
            engine.AwaitsPlayer ? [.. session.Remaining] : [],
            engine.AwaitsPlayer ? [.. session.Suggestions] : [],
            engine.IsOver ? null : engine.Character.PendingChoices?.Title[language],
            engine.Companions.Count == 0 ? null : engine.Companions.Select(c => new CompanionDto(c.Id, c.Character.Name, c.Character.Summary[language], c.Tactics,
                TacticsName(engine, c.Tactics, language), c.Character.IsDead, Sheet(OfCompanion(c.Character.View()), language, engine.Rules))).ToList(),
            Rpg.Game.World.GameTime.Describe(session.Story.Time)[language],
            recap.Length == 0 ? null : recap,
            earlier,
            engine.ProgressOptions.Select(o => new ProgressOptionDto(o.Id, o.Label[language], o.Hint?[language], o.GivesUp)).ToList(),
            games.CanUndo(session),
            OptionViews(session.Options, engine.Rules, language),
            engine.CanRewriteNarration,
            engine.CanStrikeNarration,
            engine.Character.PendingChoices?.Optional ?? false,
            engine.MaySetGoal,
            Goal(engine));
    }

    /// <summary>The goal waiting for the player's answer: all of its brief but the hidden truth.</summary>
    private static PersonalGoalDto? Goal(GameEngine engine) => engine.PersonalGoal is not { Goal: { } goal } brief ? null
        : new(brief.Title, brief.Objective, goal.Lead, goal.Assumes, goal.FirstStep ? goal.Wish : null, GameEngine.ConfirmGoal, GameEngine.DropGoal);

    /// <summary>Every option of a game of these rules, on or off, in the language asked.</summary>
    public static IReadOnlyList<GameOptionDto> OptionViews(GameOptions options, IGameRules rules, Language language) =>
        [.. GameOptions.For(rules).Select(d => new GameOptionDto(d.Id, d.Name[language], d.Description[language], d.IsOn(options),
            d.Kind.ToString().ToLowerInvariant(), d.Get(options), d.Kind == GameOptionKind.Choice ? [.. d.Choices.Select(c => new GameOptionChoiceDto(c.Id, c.Name[language]))] : null,
            d.Group[language], d.OneWay, d.RequiresAttestation))];

    public static CampaignGlossaryDto CampaignGlossary(Rpg.Game.World.CampaignGlossary glossary, Language l) => new(
        [.. glossary.Places.Select(p => new GlossaryPlaceDto(p.Id, p.Name, p.Description, ContentViews.KindLabel(p.Kind)[l], p.Visited, p.Here, p.Destroyed, p.Within,
            [.. p.Ways.Select(w => w.Travel is null ? w.Place : $"{w.Place} ({w.Travel})")], p.Contains, p.Npcs, p.Facts))],
        [.. glossary.Npcs.Select(n => new GlossaryNpcDto(n.Id, n.Name, n.Description, n.Met, NpcState(n, l), n.Status == Rpg.Game.World.NpcStatus.Alive, n.SeenAt, n.Told, n.Facts))]);

    /// <summary>What the character knows of an NPC's state: "compagnon", "avec vous", "mort", "amical"…; null when only heard of.</summary>
    private static string? NpcState(Rpg.Game.World.GlossaryNpc npc, Language l) =>
        npc.Status != Rpg.Game.World.NpcStatus.Alive ? Rpg.Game.GameMaster.WorldActions.Label(npc.Status)[l]
        : npc.Companion ? l.Pick("compagnon", "companion")
        : npc.WithCharacter ? l.Pick("vous accompagne", "goes along with you")
        : npc.Attitude is { } attitude ? Rpg.Game.GameMaster.WorldActions.Label(attitude)[l]
        : null;

    /// <summary>A companion's tactics in words: the preset's name, "custom", or the default preset's name.</summary>
    private static string TacticsName(GameEngine engine, string? tactics, Language language)
    {
        var presets = engine.Rules.CompanionTactics;
        return (tactics is null ? presets.FirstOrDefault() : presets.FirstOrDefault(p => p.Id == tactics))?.Name[language]
            ?? language.Pick("personnalisée", "custom");
    }

    public static CharacterViewDto Sheet(CharacterView view, Language l, IGameRules? rules = null) => new(
        view.Subtitle[l],
        view.Gauges.Select(g => new GaugeDto(g.Label[l], g.Value, g.Maximum, g.Hint?[l])).ToList(),
        Entries(view.Stats, l, rules),
        view.Sections.Select(s => new SheetSectionDto(s.Title[l], Entries(s.Entries, l, rules), s.HintTips)).ToList());

    /// <summary>A companion's sheet: only the commands that name them are left, the others act on the hero.</summary>
    private static CharacterView OfCompanion(CharacterView view) => view with
    {
        Sections = [.. view.Sections.Select(s => s with { Entries = [.. s.Entries.Select(e => e with { Commands = [.. e.Commands.Where(c => c.NamesMember)] })] })],
    };

    private static List<SheetEntryDto> Entries(IEnumerable<SheetEntry> entries, Language l, IGameRules? rules) =>
        entries.Select(e => new SheetEntryDto(e.Label[l], e.Value[l], e.Hint?[l],
            e.Commands.Count == 0 ? null : [.. e.Commands.Select(c => new SheetCommandDto(c.Label[l], c.Command, c.Hint?[l], ColorName(c.Color)))],
            Links(rules, l, e.Label, e.Value, e.Hint))).ToList();

    public static EncounterDto Encounter(IEncounter encounter, Language l, IGameRules? rules = null)
    {
        var view = encounter.View;
        return new EncounterDto(
            encounter.Status[l],
            encounter.Help[l],
            view.Title[l],
            view.Participants.Select(p => new EncounterParticipantDto(p.Name[l], p.IsPlayer, p.HitPoints, p.MaxHitPoints, p.State[l], p.IsActive, p.IsDown,
                Links(rules, l, p.Name, p.State), p.Row == EncounterRow.None ? null : p.Row.ToString().ToLowerInvariant())
            {
                Id = p.Id, Turn = p.Turn, Power = p.Power is { } power ? new GaugeDto(power.Label[l], power.Value, power.Maximum, power.Hint?[l]) : null,
                Picture = p.Picture,
            }).ToList(),
            Entries(view.Resources, l, rules),
            view.Commands.Select(g => new EncounterCommandGroupDto(g.Title[l],
                g.Commands.Select(c => new EncounterCommandDto(c.Label[l], c.Command, c.Hint?[l], ColorName(c.Color), c.Cells, c.Area is { } area ? Area(area) : null) { Target = c.Target, Action = c.Action?[l] }).ToList(), g.Token)
            {
                Note = g.Note?[l],
            }).ToList(),
            view.Menus,
            view.Map is { } map ? Map(map, l) : null);
    }

    private static EncounterSquareDto At(string text) => Rpg.Tactics.Cell.TryParse(text, out var cell) ? new(cell.X, cell.Y) : throw new FormatException($"Not a square: \"{text}\".");

    private static EncounterAreaDto Area(EncounterArea area)
    {
        var from = At(area.Cell);
        return new(area.Shape, area.Size, area.Width, area.FromSelf, area.Range, from.X, from.Y, area.Side, area.Untouched, area.Spared);
    }

    private static EncounterMapDto Map(EncounterMap map, Language l)
    {
        return new(map.Rows,
            [.. map.Tokens.Select(t => (Token: t, Square: At(t.Cell))).Select(t => new EncounterTokenDto(t.Token.Id, t.Token.Name[l], t.Token.Mark, t.Square.X, t.Square.Y, t.Token.Side,
                t.Token.IsPlayer, t.Token.IsActive, t.Token.IsDown, t.Token.HitPoints, t.Token.MaxHitPoints) { Height = t.Token.Height?[l], Picture = t.Token.Picture })],
            [.. map.Moves.Select(m => new EncounterMoveDto(m.Cell, m.Cost[l], m.Path, [.. m.Warnings.Select(w => w[l])], m.Command))],
            [.. map.Lights.Select(At)], [.. map.Areas.Select(At)])
        {
            Features = [.. map.Features.Select(f => new EncounterFeatureDto(f.Name[l], [.. f.Cells.Select(At)]))],
        };
    }

    private static string? ColorName(CommandColor color) => color == CommandColor.None ? null : color.ToString().ToLowerInvariant();

    internal static List<GameOutputDto> Outputs(IEnumerable<GameOutput> outputs, Language language, IGameRules? rules = null) =>
        outputs.Select(o => new GameOutputDto(o.Kind.ToString().ToLowerInvariant(), o.Text[language],
            // The player's own words are left alone; everything the game writes offers the terms it names.
            o.Kind == GameOutputKind.Player ? null : Links(rules, language, o.Text))).ToList();

    /// <summary>
    /// The glossary terms <paramref name="texts"/> name (<see cref="IGameRules.CompendiumLinks"/>), with each term as it is
    /// written in the language asked, for the interface to link; null when there is none to offer.
    /// </summary>
    private static List<CompendiumLinkDto>? Links(IGameRules? rules, Language l, params IEnumerable<LocalizedText?> texts)
    {
        if (rules is null)
            return null;
        var links = texts.OfType<LocalizedText>().SelectMany(rules.CompendiumLinks)
            .GroupBy(link => link.Reference).Select(g => g.First())
            .Select(link => new CompendiumLinkDto(link.Category, link.Id, link.Name[l])).ToList();
        return links.Count == 0 ? null : links;
    }
}
