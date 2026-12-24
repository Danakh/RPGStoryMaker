using System.Text.Json;
using Rpg.Cli.Abstractions;
using Rpg.Game.Adventures;
using Rpg.Game.Quests;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Cli.Commands;

/// <summary>Generic quests from the command line: shown as the engine fills them, or played at once (<c>--quest</c>).</summary>
internal static class QuestCommands
{
    /// <summary>rpg play quests [frame] --world w --place p [--levels 3,3] [--seed N] [--json]</summary>
    public static int Show(CliArgs cli, IGameRules rules, SettingLibrary library, Language l)
    {
        var setting = library.Setup(cli.Get("world"), null, null).Setting;
        var levels = (cli.Get("levels") ?? "1").Split(',', StringSplitOptions.TrimEntries).Select(int.Parse).ToList();
        var frame = cli.Positional.ElementAtOrDefault(2);
        foreach (var one in Frames(rules).Where(f => frame is null || f.Id == frame))
        {
            var quest = Fill(cli, rules, setting, one, levels, cli.GetULong("seed") ?? 1);
            Console.WriteLine($"{one.Id} — " + (quest is null ? l.Pick("ne convient pas ici", "does not suit this place") : $"{quest.Title[l]}\n    {quest.Summary[l]}"));
            if (quest is not null && cli.HasFlag("json"))
                Console.WriteLine(JsonSerializer.Serialize(quest, Adventure.JsonOptions));
        }
        return 0;
    }

    /// <summary>The setting and the adventure of a game starting with the quest <c>--quest</c> at <c>--place</c>.</summary>
    public static (GameSetting Setting, Adventure Adventure) Fill(CliArgs cli, IGameRules rules, GameSetting? setting, IReadOnlyList<IPlayerCharacter> party, ulong seed)
    {
        var id = cli.Get("quest");
        var frame = Frames(rules).FirstOrDefault(f => f.Id == id)
            ?? throw new LocalizedException($"Gabarit de quête inconnu : « {id} » ({string.Join(", ", Frames(rules).Select(f => f.Id))}).",
                $"Unknown quest frame: \"{id}\" ({string.Join(", ", Frames(rules).Select(f => f.Id))}).");
        var quest = Fill(cli, rules, setting, frame, [.. party.Select(c => c.Level ?? 1)], seed)
            ?? throw new LocalizedException("Cette quête ne convient pas à ce lieu ou à ce groupe.", "This quest does not suit this place or this party.");
        return (new GameSetting { World = setting!.World, Adventures = [quest] }, quest);
    }

    private static IReadOnlyList<QuestFrame> Frames(IGameRules rules) => rules.Quests?.Frames ?? [];

    private static Adventure? Fill(CliArgs cli, IGameRules rules, GameSetting? setting, QuestFrame frame, IReadOnlyList<int> levels, ulong seed)
    {
        if (setting?.Resolve() is not { } resolved)
            throw new LocalizedException("Une quête générique se joue dans un monde : --world <id>.", "A generic quest is played in a world: --world <id>.");
        var world = WorldState.From(resolved, Language.English);
        var place = cli.Get("place");
        if (place is null || world.LocationById(place) is not { Kind: LocationKind.Settlement })
        {
            var places = string.Join(", ", world.Locations.Where(p => p.Kind == LocationKind.Settlement).Select(p => p.Id));
            throw new LocalizedException($"Localité attendue : --place <id> ({places}).", $"Settlement expected: --place <id> ({places}).");
        }
        return QuestFiller.Fill(frame, rules, new QuestRequest(resolved, world, place, levels, seed, $"quest-{frame.Id}-1", Destination: cli.Get("to")))?.Adventure;
    }
}
