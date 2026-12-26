using System.Text.Json;
using Rpg.Game.Adventures;
using Rpg.Game.Settings;
using Rpg.Localization;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>Content written by a chatbot for the SRD: the instructions it gets and the checks of its answer.</summary>
public sealed class AuthoringTests : IDisposable
{
    private static readonly Srd521GameRules Rules = Srd521GameRules.Instance;

    private readonly string _saves = Path.Combine(Path.GetTempPath(), "rpg-srd-authoring-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_saves))
            Directory.Delete(_saves, recursive: true);
    }

    private SettingLibrary Library => new(Rules, new Rpg.Storage.SavesDatabase(_saves).Space("srd-5.2.1"));

    [Fact]
    public void AdventurePrompt_HoldsTheSystemsGuide_AndTheWorld()
    {
        var prompt = ContentAuthoring.Prompt(new AuthoringRequest(ContentKind.Adventure, Language.French, "Une enquête au moulin", World: "sunreach-lands"), Rules, Library);

        Assert.Contains("- goblin-warrior : Combattant gobelin", prompt);
        Assert.Contains("\"type\": \"request_check\"", prompt);
        Assert.Contains("Discrétion", prompt);
        Assert.Contains("niveau 1 : 50 / 75 / 100 PX", prompt);
        Assert.Contains("## Le monde où se joue l'aventure", prompt);
        Assert.Contains("\"name\": \"Auberge du Saule Penché\"", prompt);
        // The example is the shipped adventure, in French only.
        Assert.Contains("\"title\": \"Le sanctuaire du Gué-aux-Saules\"", prompt);
        Assert.DoesNotContain("The Willowford Shrine", prompt);
    }

    /// <summary>The shipped adventure, as a chatbot would write it in French under another id, is accepted.</summary>
    [Fact]
    public void AnAdventureInOneLanguage_IsAccepted()
    {
        var import = ContentAuthoring.Import(ContentKind.Adventure, FrenchCopy("mill-mystery"), Language.French, Rules, Library);

        Assert.True(import.IsValid, string.Join("\n", import.Errors));
        ContentAuthoring.Save(import, Library);
        Assert.Contains(Library.Adventures, a => a.Id == "mill-mystery" && a.Language == Language.French);
    }

    /// <summary>The game's campaigns cannot be changed: adding an adventure makes the player's own copy, in one language, still valid.</summary>
    [Theory]
    [InlineData(Language.French)]
    [InlineData(Language.English)]
    public void AnAdventureAddedToAShippedCampaign_GoesToACopyOfThePlayers(Language language)
    {
        var library = Library;
        foreach (var shipped in Rules.Campaigns)
        {
            var added = Rules.Adventures.First(a => (a.World is null || a.World == shipped.World) && !shipped.AllAdventures().Contains(a.Id));

            var copy = ContentAuthoring.AddToCampaign(shipped.Id, added.Id, language, library);

            Assert.Equal((shipped.Id + "-mine", language), (copy.Id, copy.Language));
            Assert.Equal([.. shipped.AllAdventures(), added.Id], copy.AllAdventures());
            // An open world gets one more quest, its sequence of adventures is unchanged.
            Assert.Equal(shipped.OpenWorld is null, copy.Adventures.Contains(added.Id));
            Assert.DoesNotContain(added.Id, library.FindCampaign(shipped.Id).AllAdventures());
            Assert.Equal(shipped.Id + "-mine-2", ContentAuthoring.AddToCampaign(shipped.Id, added.Id, language, library).Id);
            Assert.Throws<LocalizedException>(() => ContentAuthoring.AddToCampaign(copy.Id, added.Id, language, library));
        }
        var reloaded = Library;
        Assert.Empty(reloaded.Errors);
        Assert.Equal(2 * Rules.Campaigns.Count, reloaded.PlayerContent.Count);
    }

    /// <summary>An adventure written for a campaign is saved with it, once; one that does not suit it is refused.</summary>
    [Fact]
    public void AnAdventureWrittenForACampaign_IsSavedWithIt()
    {
        var shipped = Rules.Campaigns.First(c => c.World == "sunreach-lands");
        var import = ContentAuthoring.Import(ContentKind.Adventure, FrenchCopy("mill-mystery"), Language.French, Rules, Library, shipped.Id);
        Assert.True(import.IsValid, string.Join("\n", import.Errors));
        Assert.DoesNotContain(Library.Adventures, a => a.Id == "mill-mystery");
        ContentAuthoring.Save(import, Library);
        var mine = Library.FindCampaign(import.Campaign!.Id);
        Assert.Equal("mill-mystery", mine.Adventures[^1]);

        // Saved again (a correction): the campaign keeps it once.
        var again = ContentAuthoring.Import(ContentKind.Adventure, FrenchCopy("mill-mystery"), Language.French, Rules, Library, mine.Id);
        ContentAuthoring.Save(again, Library);
        Assert.Equal(mine.Adventures, Library.FindCampaign(mine.Id).Adventures);

        var english = FrenchCopy("mill-in-english").Replace("\"language\":\"fr\"", "\"language\":\"en\"");
        var refused = ContentAuthoring.Import(ContentKind.Adventure, english, Language.English, Rules, Library, mine.Id);
        Assert.Contains(refused.Errors, e => e.Contains("is written in en only"));
    }

    [Fact]
    public void PlannedRolls_AreCheckedByTheSystem()
    {
        var answer = FrenchCopy("mill-mystery")
            .Replace("\"test\":\"Stealth\",\"dc\":12", "\"test\":\"Jonglage\",\"dc\":12")
            .Replace("\"test\":\"Investigation\",\"dc\":10", "\"test\":\"Investigation\",\"dc\":99");

        var import = ContentAuthoring.Import(ContentKind.Adventure, answer, Language.French, Rules, Library);

        Assert.Contains(import.Errors, e => e.Contains("Invalid value for \"test\": \"Jonglage\""));
        Assert.Contains(import.Errors, e => e.Contains("Invalid value for \"dc\": \"99\""));
    }

    private static string FrenchCopy(string id)
    {
        var adventure = Rules.Adventures.Single(a => a.Id == "willowford-shrine");
        var node = ContentAuthoring.ToLanguage(JsonSerializer.SerializeToNode(adventure, Adventure.JsonOptions)!, Language.French);
        node["id"] = id;
        node["title"] = $"Copie {id}";
        node["language"] = "fr";
        return "```json\n" + node.ToJsonString(new JsonSerializerOptions { WriteIndented = false }) + "\n```";
    }
}
