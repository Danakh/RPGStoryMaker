using Rpg.Contracts;
using Rpg.Game;
using Rpg.Game.GameMaster;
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
        [.. journal.Quests.Select(q => new JournalQuestDto(q.Id, q.Title, q.Status.ToString().ToLowerInvariant(), WorldActions.Label(q.Status)[l], q.Notes, q.Facts))],
        journal.Chronicle,
        journal.ChronicledChapters,
        [.. journal.Chapters.Select(c => new JournalChapterDto(c.Number, c.Title, c.Summary, c.Digest, c.DigestedScenes,
            [.. c.Scenes.Select(s => new JournalSceneDto(s.Number, s.Title, s.Summary, s.StartedAt is { } at ? GameTime.Describe(at)[l] : null))]))],
        Notes(journal.Notes, l),
        GameTime.Describe(journal.Time)[l]);

    public static IReadOnlyList<PlayerNoteDto> Notes(IReadOnlyList<Rpg.Game.Story.PlayerNote> notes, Language l) =>
        [.. notes.Select((n, i) => new PlayerNoteDto(i, n.Text, GameTime.Describe(n.Time)[l]))];

    public static WorldMapDto Map(PlayerMap map, Language l) => new(
        [.. map.Places.Select(p => new MapPlaceDto(p.Id, p.Name, p.Kind.ToString().ToLowerInvariant(), ContentViews.KindLabel(p.Kind)[l], p.Visited, p.Here, p.Destroyed, p.Within,
            p.Position?.X, p.Position?.Y))],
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
