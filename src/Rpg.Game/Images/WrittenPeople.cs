using Rpg.Game.Adventures;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Images;

/// <summary>A named character as a world, a campaign or an adventure writes them.</summary>
/// <param name="Subject">Who to draw, in the content's language.</param>
public sealed record WrittenPerson(string Id, PortraitSubject Subject);

/// <summary>Where a named character is written: the content, and their id there.</summary>
public sealed record WrittenIn(ContentKind Kind, string Content, string Npc);

/// <summary>The named characters of the content, and which of them an NPC of a game is: whose portrait they have.</summary>
public static class WrittenPeople
{
    /// <summary>The characters <paramref name="id"/> writes itself (not those of its world). Throws <see cref="LocalizedException"/> when it is unknown.</summary>
    public static IReadOnlyList<WrittenPerson> Of(SettingLibrary library, ContentKind kind, string id, Language language)
    {
        switch (kind)
        {
            case ContentKind.World:
                var world = library.FindWorld(id);
                return [.. world.Npcs.Select(n => Person(n.Id, n.Name, n.Description, world))];
            case ContentKind.Campaign:
                var campaign = library.FindCampaign(id);
                return [.. campaign.Npcs.Select(n => Person(n.Id, n.Name, n.Description, World(campaign.World)))];
            default:
                var adventure = library.FindAdventure(id);
                return [.. adventure.Npcs.Select(n => Person(n.Id, n.Name, n.Description, World(adventure.World)))];
        }

        WorldDefinition? World(string? worldId) => library.Worlds.FirstOrDefault(w => w.Id == worldId);

        WrittenPerson Person(string npc, LocalizedText name, LocalizedText description, WorldDefinition? world) => new(npc,
            new PortraitSubject(name[language], description[language], Context: world is null ? null : $"{world.Title[language]}. {world.Summary[language]}"));
    }

    /// <summary>
    /// Where an NPC of a game may be written, the nearest first: the adventure played, the other adventures of the game, its
    /// campaign, its world. Empty for an NPC made up in play.
    /// </summary>
    public static IEnumerable<WrittenIn> Origins(GameSession session, Npc npc)
    {
        if (session.Setting is not { } setting)
            yield break;
        foreach (var adventure in setting.Adventures.OrderByDescending(a => a.Id == session.Adventure?.AdventureId))
            // An adventure's NPC may have entered the world by its name alone (create_npc).
            foreach (var written in adventure.Npcs.Where(n => WorldState.SameName(n.Name[session.Language], npc.Name)))
                yield return new(ContentKind.Adventure, adventure.Id, written.Id);
        if (npc.SourceId is not { } source)
            yield break;
        if (setting.Campaign is { } campaign && campaign.Npcs.Any(n => n.Id == source))
            yield return new(ContentKind.Campaign, campaign.Id, source);
        if (setting.World is { } world && world.Npcs.Any(n => n.Id == source))
            yield return new(ContentKind.World, world.Id, source);
    }
}
