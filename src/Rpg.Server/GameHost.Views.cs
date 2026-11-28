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
using Rpg.Server.Data;

namespace Rpg.Server;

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
            Sheet(engine.Character.View(), language),
            session.World.CurrentLocation?.Name,
            Outputs(history.Skip(earlier), language),
            session.PendingRolls.Select(r => r.Description[language]).ToList(),
            engine.Encounter is { } encounter ? Encounter(encounter, language) : null,
            engine.Adventure is { } adventure && session.Adventure is { } progress
                ? new AdventureProgressDto(adventure.Title[language], progress.Visited.Count, adventure.Scenes.Count, progress.Completed,
                    session.Setting?.CampaignPosition(adventure.Id)?.Number, session.Setting?.CampaignPosition(adventure.Id)?.Count)
                : null,
            engine.IsOver,
            engine.AwaitsPlayer ? [.. session.Remaining] : [],
            engine.AwaitsPlayer ? [.. session.Suggestions] : [],
            engine.IsOver ? null : engine.Character.PendingChoices?.Title[language],
            engine.Companions.Count == 0 ? null : engine.Companions.Select(c => new CompanionDto(c.Id, c.Character.Name, c.Character.Summary[language], c.Tactics,
                TacticsName(engine, c.Tactics, language), c.Character.IsDead, Sheet(c.Character.View(), language))).ToList(),
            Rpg.Game.World.GameTime.Describe(session.Story.Time)[language],
            recap.Length == 0 ? null : recap,
            earlier,
            engine.ProgressOptions.Select(o => new ProgressOptionDto(o.Id, o.Label[language], o.Hint?[language])).ToList(),
            games.CanUndo(session));
    }

    internal static CampaignGlossaryDto CampaignGlossary(Rpg.Game.World.CampaignGlossary glossary, Language l) => new(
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

    internal static CharacterViewDto Sheet(CharacterView view, Language l) => new(
        view.Subtitle[l],
        view.Gauges.Select(g => new GaugeDto(g.Label[l], g.Value, g.Maximum)).ToList(),
        Entries(view.Stats, l),
        view.Sections.Select(s => new SheetSectionDto(s.Title[l], Entries(s.Entries, l))).ToList());

    private static List<SheetEntryDto> Entries(IEnumerable<SheetEntry> entries, Language l) =>
        entries.Select(e => new SheetEntryDto(e.Label[l], e.Value[l], e.Hint?[l],
            e.Commands.Count == 0 ? null : [.. e.Commands.Select(c => new SheetCommandDto(c.Label[l], c.Command, c.Hint?[l], ColorName(c.Color)))])).ToList();

    internal static EncounterDto Encounter(IEncounter encounter, Language l)
    {
        var view = encounter.View;
        return new EncounterDto(
            encounter.Status[l],
            encounter.Help[l],
            view.Title[l],
            view.Participants.Select(p => new EncounterParticipantDto(p.Name[l], p.IsPlayer, p.HitPoints, p.MaxHitPoints, p.State[l], p.IsActive, p.IsDown)).ToList(),
            Entries(view.Resources, l),
            view.Commands.Select(g => new EncounterCommandGroupDto(g.Title[l],
                g.Commands.Select(c => new EncounterCommandDto(c.Label[l], c.Command, c.Hint?[l], ColorName(c.Color))).ToList())).ToList());
    }

    private static string? ColorName(CommandColor color) => color == CommandColor.None ? null : color.ToString().ToLowerInvariant();

    private static List<GameOutputDto> Outputs(IEnumerable<GameOutput> outputs, Language language) =>
        outputs.Select(o => new GameOutputDto(o.Kind.ToString().ToLowerInvariant(), o.Text[language])).ToList();
}
