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
