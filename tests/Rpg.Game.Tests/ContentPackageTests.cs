using System.Text.Json.Nodes;
using Rpg.Game.Adventures;
using Rpg.Game.Settings;
using Rpg.Localization;
using Rpg.Game.Storage;

namespace Rpg.Game.Tests;

/// <summary>Files exchanged between players (export, import) and the version numbers of worlds and campaigns.</summary>
public sealed class ContentPackageTests : IDisposable
{
    private const string System = "test-system";
    private static readonly FakeRules Rules = new();

    private readonly string _saves = Path.Combine(Path.GetTempPath(), "rpg-package-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _otherSaves = Path.Combine(Path.GetTempPath(), "rpg-package-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        foreach (var directory in new[] { _saves, _otherSaves }.Where(Directory.Exists))
            Directory.Delete(directory, recursive: true);
    }

    private static string WorldJson(string version) => $$"""
        {
          "id": "isle", "language": "fr", "version": "{{version}}", "title": "L'île", "summary": "Une île.", "description": "Brumeuse.",
          "locations": [ { "id": "port", "name": "Le port", "description": "Des barques." } ]
        }
        """;

    private const string AdventureJson = """
        {
          "id": "rat-hunt", "language": "fr", "world": "isle", "title": "Le rat", "summary": "Un rat.", "hook": "Accroche.", "background": "Fond.",
          "scenes": [ { "id": "a", "title": "A", "goal": "But.", "notes": "Notes.", "place": "port" } ]
        }
        """;

    private static string CampaignJson(string? worldVersion) => $$"""
        {
          "id": "isle-tales", "language": "fr", "version": "2", "world": "isle", {{(worldVersion is null ? "" : $"\"worldVersion\": \"{worldVersion}\",")}}
          "title": "Contes de l'île", "summary": "Des contes.", "start": "port", "adventures": [ "rat-hunt" ]
        }
        """;

    /// <summary>Saves a world, an adventure and a campaign in <paramref name="saves"/>.</summary>
    private static SettingLibrary Install(string saves, string worldVersion = "1.0", string? campaignWorldVersion = "1.0")
    {
        var library = new SettingLibrary(Rules, new Rpg.Storage.SavesDatabase(saves).Space("test"));
        foreach (var (kind, json) in new[] { (ContentKind.World, WorldJson(worldVersion)), (ContentKind.Adventure, AdventureJson), (ContentKind.Campaign, CampaignJson(campaignWorldVersion)) })
        {
            var import = ContentAuthoring.Import(kind, json, Language.French, Rules, library);
            Assert.True(import.IsValid, string.Join("; ", import.Errors));
            // The library holds what it saved: the campaign finds the world and the adventure saved just before.
            ContentAuthoring.Save(import, library);
        }
        return library;
    }

    [Fact]
    public void Versions_AreKept_AndChecked()
    {
        var library = Install(_saves);
        Assert.Equal("1.0", new SettingLibrary(Rules, new Rpg.Storage.SavesDatabase(_saves).Space("test")).Worlds.Single().Version);
        Assert.Equal("1.0", library.Campaigns.Single().WorldVersion);
        Assert.Equal("2", library.Campaigns.Single().Version);

        var bad = ContentAuthoring.Import(ContentKind.World, WorldJson("1 0"), Language.French, Rules, library);
        Assert.Contains(bad.Errors, e => e.Contains("version \"1 0\""));
    }

    [Fact]
    public void Export_Campaign_WithoutItsWorld_HoldsTheCampaignAndTheAdventures()
    {
        var library = Install(_saves);

        var package = ContentPackages.Export(library, System, ContentKind.Campaign, "isle-tales");
        Assert.Empty(package.Worlds);
        Assert.Equal("isle-tales", package.Campaigns.Single().Id);
        Assert.Equal("rat-hunt", package.Adventures.Single().Id);
        Assert.Equal("isle-tales-v2.json", ContentPackages.FileName(package, ContentKind.Campaign, "isle-tales"));

        var withWorld = ContentPackages.Export(library, System, ContentKind.Campaign, "isle-tales", withWorld: true);
        Assert.Equal("isle", withWorld.Worlds.Single().Id);

        var json = JsonNode.Parse(package.ToJson())!;
        Assert.Equal("rpg-content", (string?)json["format"]);
        Assert.Equal(System, (string?)json["system"]);
        Assert.Equal("1.0", (string?)json["campaigns"]![0]!["worldVersion"]);
        // Texts as the player writes them: plain strings.
        Assert.Equal("Contes de l'île", (string?)json["campaigns"]![0]!["title"]);
    }

    [Fact]
    public void Export_TheGamesOwnContent_IsRefused()
    {
        var rules = new FakeRules { Adventures = [Adventure.Parse("""
            { "id": "shipped", "title": { "fr": "A", "en": "A" }, "summary": { "fr": "A", "en": "A" }, "hook": { "fr": "A", "en": "A" }, "background": { "fr": "A", "en": "A" },
              "scenes": [ { "id": "a", "title": { "fr": "A", "en": "A" }, "goal": { "fr": "A", "en": "A" }, "notes": { "fr": "A", "en": "A" } } ] }
            """)] };
        var library = new SettingLibrary(rules, new Rpg.Storage.SavesDatabase(_saves).Space("test"));
        Assert.Throws<LocalizedException>(() => ContentPackages.Export(library, System, ContentKind.Adventure, "shipped"));
    }

    [Fact]
    public void Import_AllExported_IntoAnotherInstallation_SavesEverythingInOrder()
    {
        var package = ContentPackages.ExportAll(Install(_saves), System).ToJson();
        var other = new SettingLibrary(Rules, new Rpg.Storage.SavesDatabase(_otherSaves).Space("test"));

        var import = ContentPackages.Import(package, System, Language.English, Rules, other);
        Assert.True(import.IsValid, string.Join("; ", import.Items.SelectMany(i => i.Errors)));
        Assert.Equal([ContentKind.World, ContentKind.Adventure, ContentKind.Campaign], import.Items.Select(i => i.Kind));
        // Checking writes nothing.
        Assert.Empty(new SettingLibrary(Rules, new Rpg.Storage.SavesDatabase(_otherSaves).Space("test")).PlayerContent);

        ContentPackages.Save(import, other);
        var reloaded = new SettingLibrary(Rules, new Rpg.Storage.SavesDatabase(_otherSaves).Space("test"));
        Assert.Equal(3, reloaded.PlayerContent.Count);
        Assert.Empty(reloaded.Errors);
        Assert.Equal(Language.French, reloaded.Campaigns.Single().Language);
    }

    [Fact]
    public void Import_CampaignWithoutItsWorld_UsesTheInstalledWorld_AndWarnsOnAnotherVersion()
    {
        var campaign = ContentPackages.Export(Install(_saves), System, ContentKind.Campaign, "isle-tales").ToJson();

        // Same version installed: no warning.
        Install(_otherSaves);
        var same = ContentPackages.Import(campaign, System, Language.French, Rules, new SettingLibrary(Rules, new Rpg.Storage.SavesDatabase(_otherSaves).Space("test")));
        Assert.True(same.IsValid);
        Assert.All(same.Items, i => Assert.Empty(i.Warnings));
        Assert.All(same.Items, i => Assert.True(i.Replaces));

        // The other player has version 1.1 of the world: still valid, with a warning.
        var newer = new SettingLibrary(Rules, new Rpg.Storage.SavesDatabase(_otherSaves).Space("test"));
        ContentAuthoring.Save(ContentAuthoring.Import(ContentKind.World, WorldJson("1.1"), Language.French, Rules, newer), newer);
        var import = ContentPackages.Import(campaign, System, Language.French, Rules, new SettingLibrary(Rules, new Rpg.Storage.SavesDatabase(_otherSaves).Space("test")));
        Assert.True(import.IsValid);
        var warning = Assert.Single(import.Items.Single(i => i.Kind == ContentKind.Campaign).Warnings);
        Assert.Contains("version 1.0", warning.French);
        Assert.Contains("la 1.1", warning.French);
    }

    [Fact]
    public void Import_CampaignWithoutItsWorld_WhenTheWorldIsMissing_SavesNothing()
    {
        var campaign = ContentPackages.Export(Install(_saves), System, ContentKind.Campaign, "isle-tales").ToJson();
        var other = new SettingLibrary(Rules, new Rpg.Storage.SavesDatabase(_otherSaves).Space("test"));

        var import = ContentPackages.Import(campaign, System, Language.French, Rules, other);
        Assert.False(import.IsValid);
        Assert.Contains(import.Items.SelectMany(i => i.Errors), e => e.Contains("unknown world \"isle\""));
        Assert.Throws<LocalizedException>(() => ContentPackages.Save(import, other));
        Assert.Empty(new SettingLibrary(Rules, new Rpg.Storage.SavesDatabase(_otherSaves).Space("test")).PlayerContent);
    }

    [Fact]
    public void Import_RejectsAnotherSystem_ANewerFormat_AndDuplicates()
    {
        var library = new SettingLibrary(Rules, new Rpg.Storage.SavesDatabase(_otherSaves).Space("test"));
        var world = JsonNode.Parse(WorldJson("1"))!;

        string Package(string system, int formatVersion, params JsonNode[] worlds) =>
            new JsonObject { ["format"] = "rpg-content", ["formatVersion"] = formatVersion, ["system"] = system, ["worlds"] = new JsonArray([.. worlds]) }.ToJsonString();

        Assert.Contains("other-system", ContentPackages.Import(Package("other-system", 1, world.DeepClone()), System, Language.French, Rules, library).Errors.Single().English);
        Assert.Contains("newer version", ContentPackages.Import(Package(System, 99, world.DeepClone()), System, Language.French, Rules, library).Errors.Single().English);
        Assert.Contains("twice", ContentPackages.Import(Package(System, 1, world.DeepClone(), world.DeepClone()), System, Language.French, Rules, library).Errors.Single().English);
        Assert.False(ContentPackages.Import("not json", System, Language.French, Rules, library).IsValid);
        Assert.False(ContentPackages.Import(Package(System, 1), System, Language.French, Rules, library).IsValid);
    }

    [Fact]
    public void Import_ASingleContentFile_Works()
    {
        var library = new SettingLibrary(Rules, new Rpg.Storage.SavesDatabase(_otherSaves).Space("test"));
        var import = ContentPackages.Import(WorldJson("3"), System, Language.French, Rules, library);
        Assert.True(import.IsValid);
        ContentPackages.Save(import, library);
        Assert.Equal("3", new SettingLibrary(Rules, new Rpg.Storage.SavesDatabase(_otherSaves).Space("test")).Worlds.Single().Version);
    }

    [Fact]
    public void Prompt_ForACampaign_AsksForTheWorldsVersion()
    {
        var library = Install(_saves);
        var prompt = ContentAuthoring.Prompt(new AuthoringRequest(ContentKind.Campaign, Language.French, World: "isle"), Rules, library);
        Assert.Contains("\"worldVersion\": \"1.0\"", prompt);
    }
}
