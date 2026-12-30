using Rpg.Contracts;
using Rpg.Game;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Hosting;

/// <summary>
/// What the player sees of their game beyond the play page: the journal and the world map, built from
/// <see cref="PlayerKnowledge"/> only (never from the world itself, which holds the GM's secrets).
/// </summary>
public static class PlayerViews
{
    public static JournalDto Journal(PlayerJournal journal, Language l) => new(
        GameHost.CampaignGlossary(journal.Glossary, l),
        [.. journal.Quests.Select(q => new JournalQuestDto(q.Id, q.Title, q.Status.ToString().ToLowerInvariant(), WorldActions.Label(q.Status)[l], q.Notes, q.Facts,
            q.Tasks.Count == 0 ? null : [.. q.Tasks.Select(t => new JournalTaskDto(t.Title, t.State.ToString().ToLowerInvariant(), t.StateLabel[l]))]))],
        journal.Chronicle,
        journal.ChronicledChapters,
        [.. journal.Chapters.Select(c => new JournalChapterDto(c.Number, c.Title, c.Summary, c.Digest, c.DigestedScenes,
            [.. c.Scenes.Select(s => new JournalSceneDto(s.Number, s.Title, s.Summary, s.StartedAt is { } at ? GameTime.Describe(at)[l] : null))]))],
        Notes(journal.Notes, l),
        GameTime.Describe(journal.Time)[l],
        journal.Situation.IsEmpty ? null : Situation(journal.Situation, l));

    private static SituationDto Situation(PlayerSituation situation, Language l) => new(
        [.. situation.Goals.Select(g => new SituationGoalDto(g.Title, g.Summary, g.Final, g.Status.ToString().ToLowerInvariant(), g.StatusLabel[l]))],
        [.. situation.Standings.Select(s => new GaugeDto(l.Pick($"{s.Name} : {s.Level}", $"{s.Name}: {s.Level}"), s.Value, s.Max))],
        [.. situation.Reputations.Select(r => new SituationLineDto(r.Faction, Rpg.Game.World.Threat.ReputationLabel(r.Value)[l]))],
        [.. situation.Deadlines.Select(d => new SituationLineDto(d.Quest, Rpg.Game.GameMaster.AdventureActions.Deadline(d.Due)[l]))],
        situation.Rumors);

    public static IReadOnlyList<PlayerNoteDto> Notes(IReadOnlyList<Rpg.Game.Story.PlayerNote> notes, Language l) =>
        [.. notes.Select((n, i) => new PlayerNoteDto(i, n.Text, GameTime.Describe(n.Time)[l]))];

    /// <summary>The player's map of a game, with the journeys they may set out on.</summary>
    public static WorldMapDto Map(GameEngine engine, Language l)
    {
        var map = Map(PlayerKnowledge.Map(engine.Session), engine.Rules, l);
        var journeys = engine.JourneyOffers.ToLookup(o => o.To);
        return map with
        {
            Places = [.. map.Places.Select(p => journeys[p.Id].ToList() is not { Count: > 0 } offers ? p : p with
            {
                Journeys = [.. offers.Select(o => new JourneyDto(o.Id, o.Pace[l], NullIfEmpty(o.Duration[l]), NullIfEmpty(o.Effect[l])))],
                Through = offers[0].Through,
            })],
        };
    }

    /// <summary>The map of a world's content, every place on it (library pages).</summary>
    public static WorldMapDto Map(IReadOnlyList<SettingLocation> locations, IGameRules rules, Language l)
    {
        var positions = WorldCartographer.Draw(WorldCartographer.Chart(locations));
        var byId = locations.DistinctBy(p => p.Id).ToDictionary(p => p.Id, StringComparer.Ordinal);
        return Map(new PlayerMap(
            [.. byId.Values.Select(p => new MapPlace(p.Id, p.Name[l], p.Kind, Visited: true, Here: false, Destroyed: false,
                p.Parent is { } parent && byId.ContainsKey(parent) ? parent : null, positions.GetValueOrDefault(p.Id))
            {
                Description = p.Description[l],
                Terrain = p.Terrain,
            })],
            [.. byId.Values.SelectMany(p => p.Links.Where(k => byId.ContainsKey(k.To)).Select(k => new MapWay(p.Id, k.To, k.Travel[l])))
                .DistinctBy(w => string.CompareOrdinal(w.From, w.To) < 0 ? (w.From, w.To) : (w.To, w.From))],
            Here: null), rules, l);
    }

    private static string? NullIfEmpty(string text) => text.Length == 0 ? null : text;

    private static WorldMapDto Map(PlayerMap map, IGameRules rules, Language l) => new(
        [.. map.Places.Select(p => new MapPlaceDto(p.Id, p.Name, p.Kind.ToString().ToLowerInvariant(), ContentViews.KindLabel(p.Kind)[l], p.Visited, p.Here, p.Destroyed, p.Within,
            p.Position?.X, p.Position?.Y)
        {
            Description = p.Description,
            Terrain = rules.Terrains.FirstOrDefault(t => t.Id == p.Terrain)?.Name[l],
            Color = rules.Terrains.FirstOrDefault(t => t.Id == p.Terrain)?.Color,
        })],
        [.. map.Ways.Select(w => new MapWayDto(w.From, w.To, w.Travel))],
        map.Here);

    public static IReadOnlyList<MerchantDto> Merchants(GameEngine engine)
    {
        if (engine.Rules.Trade is not { } trade)
            return [];
        var l = engine.Session.Language;
        return [.. engine.MerchantsHere().Select(n => new MerchantDto(n.Name,
            [.. n.Shop!.Stock.Where(s => s.Quantity is null or > 0).Select(s => trade.FindItem(s.Item) is { } item
                ? new MerchantItemDto(item.Name[l], trade.DescribeMoney(item.Price)[l], s.Quantity) : null).OfType<MerchantItemDto>()],
            n.Shop.Services)
        {
            Offers = [.. n.Shop.Offers.Select(o => trade.FindService(o.Service) is { } service
                ? new MerchantItemDto(service.Name[l], trade.DescribeMoney(service.Price)[l] + (service.PerMember ? l.Pick(" par personne", " per person") : ""), null) : null)
                .OfType<MerchantItemDto>()],
        })];
    }
}
