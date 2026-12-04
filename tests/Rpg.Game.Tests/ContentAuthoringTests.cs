using System.Text.Json;
using Rpg.Game.Adventures;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Game.Tests;

public sealed class ContentAuthoringTests : IDisposable
{
    private static readonly WorldDefinition Vale = JsonSerializer.Deserialize<WorldDefinition>("""
        {
          "id": "vale", "title": { "fr": "Le Val", "en": "The Vale" }, "summary": { "fr": "Une vallée.", "en": "A valley." },
          "description": { "fr": "Paisible.", "en": "Quiet." },
          "locations": [ { "id": "inn", "name": { "fr": "L'auberge", "en": "The inn" }, "description": { "fr": "Bruyante.", "en": "Noisy." } } ]
        }
        """, Adventure.JsonOptions)!;

    private static readonly FakeRules Rules = new() { Worlds = [Vale] };

    private readonly string _saves = Path.Combine(Path.GetTempPath(), "rpg-authoring-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_saves))
            Directory.Delete(_saves, recursive: true);
    }

    private SettingLibrary Library => new(Rules, new Rpg.Storage.SavesDatabase(_saves).Space("test"));

    private const string IsleAnswer = """
        Voici ton monde !

        ```json
        {
          "id": "isle",
          "language": "fr",
          "title": "L'île aux brumes",
          "summary": "Une île de pêcheurs.",
          "description": "Brumeuse et superstitieuse.",
          "locations": [
            { "id": "isle", "kind": "region", "name": "L'île", "description": "Des falaises." },
            { "id": "port", "kind": "settlement", "parent": "isle", "name": "Le port", "description": "Des barques.",
              "links": [ { "to": "lighthouse", "travel": "une heure à pied" } ] },
            { "id": "lighthouse", "kind": "site", "parent": "isle", "name": "Le phare", "description": "Éteint depuis des années.", "secret": "Un culte s'y réunit." }
          ],
          "npcs": [ { "id": "keeper", "name": "Maëlle", "description": "La gardienne du port.", "location": "port", "attitude": "friendly", "creature": "wolf" } ],
          "facts": [ "Le phare est éteint." ]
        }
        ```

        Bon jeu !
        """;

    /// <summary>The player's own content to change: the prompt holds it, asks to keep its id, and gives no example.</summary>
    [Fact]
    public void Prompt_ToReviseTheirOwnWorld_HoldsIt_AndKeepsItsId()
    {
        ContentAuthoring.Save(ContentAuthoring.Import(ContentKind.World, IsleAnswer, Language.French, Rules, Library), Library);

        var prompt = ContentAuthoring.Prompt(new AuthoringRequest(ContentKind.World, Language.French, "Ajoute deux villages", Revise: "isle"), Rules, Library);

        Assert.Contains("Modifie un monde existant", prompt);
        Assert.Contains("## Modification demandée" + Environment.NewLine + "Ajoute deux villages", prompt);
        Assert.Contains("## Contenu à modifier (\"isle\")", prompt);
        Assert.Contains("Garde l'id \"isle\"", prompt);
        Assert.Contains("\"secret\": \"Un culte s'y réunit.\"", prompt);
        Assert.DoesNotContain("## Exemple", prompt);
        Assert.Throws<LocalizedException>(() => ContentAuthoring.Prompt(new AuthoringRequest(ContentKind.World, Language.English, Revise: "isle"), Rules, Library));
        Assert.Throws<LocalizedException>(() => ContentAuthoring.Prompt(new AuthoringRequest(ContentKind.World, Language.French, Revise: "nowhere"), Rules, Library));
    }

    /// <summary>The game's own content is copied as a variant: new id, in the request's language.</summary>
    [Fact]
    public void Prompt_ToReviseTheGamesWorld_AsksForANewId()
    {
        var prompt = ContentAuthoring.Prompt(new AuthoringRequest(ContentKind.World, Language.English, Revise: "vale"), Rules, Library);

        Assert.Contains("give the file a new id and a title that tells it apart", prompt);
        Assert.Contains("Complete and enrich this content", prompt);
        Assert.Contains("\"name\": \"The inn\"", prompt);
    }

    /// <summary>Importing a revision lists what changed, removals marked.</summary>
    [Fact]
    public void Import_OfARevision_ListsTheChanges()
    {
        ContentAuthoring.Save(ContentAuthoring.Import(ContentKind.World, IsleAnswer, Language.French, Rules, Library), Library);
        var revised = IsleAnswer
            .Replace("\"description\": \"Brumeuse et superstitieuse.\"", "\"description\": \"Brumeuse, superstitieuse et pauvre.\"")
            .Replace("\"secret\": \"Un culte s'y réunit.\" }", "\"secret\": \"Un culte s'y réunit.\" }, { \"id\": \"mill\", \"kind\": \"site\", \"parent\": \"isle\", \"name\": \"Le moulin\", \"description\": \"Sur la lande.\" }")
            .Replace("\"description\": \"La gardienne du port.\"", "\"description\": \"La gardienne du port, borgne.\"")
            .Replace("\"facts\": [ \"Le phare est éteint.\" ]", "\"facts\": [ ]");

        var import = ContentAuthoring.Import(ContentKind.World, revised, Language.French, Rules, Library);

        Assert.True(import.IsValid, string.Join("; ", import.Errors));
        Assert.True(import.Replaces);
        Assert.Equal(
        [
            "Champs modifiés : description",
            "lieux : 1 ajouté(s) (mill)",
            "PNJ : 1 modifié(s) (keeper)",
            "faits : 1 supprimé(s)",
        ], import.Changes.Select(c => c.French));
        // A new content: nothing to compare.
        Assert.Empty(ContentAuthoring.Import(ContentKind.World, IsleAnswer.Replace("\"id\": \"isle\",", "\"id\": \"isle-2\","), Language.French, Rules, Library).Changes);
    }

    [Fact]
    public void Diff_MarksRemovedEntities()
    {
        var before = System.Text.Json.Nodes.JsonNode.Parse("""{ "npcs": [ { "id": "a" }, { "id": "b" } ], "level": 1 }""")!;
        var after = System.Text.Json.Nodes.JsonNode.Parse("""{ "npcs": [ { "id": "a" } ], "level": 2 }""")!;

        Assert.Equal(["Fields changed: level", "NPCs: ⚠ 1 removed (b)"], ContentDiff.Compare(before, after).Select(c => c.English));
    }

    [Fact]
    public void Kinds_ParseInBothLanguages()
    {
        Assert.True(ContentKinds.TryParse("Monde", out var world) && world == ContentKind.World);
        Assert.True(ContentKinds.TryParse("campaign", out var campaign) && campaign == ContentKind.Campaign);
        Assert.True(ContentKinds.TryParse("scénario", out var adventure) && adventure == ContentKind.Adventure);
        Assert.False(ContentKinds.TryParse("dragon", out _));
    }

    [Fact]
    public void Schema_DescribesPlainTextsAndRequiredFields()
    {
        var schema = ContentAuthoring.Schema(ContentKind.World).ToJsonString();
        var world = JsonDocument.Parse(schema).RootElement;

        Assert.Equal("string", world.GetProperty("properties").GetProperty("title").GetProperty("type").GetString());
        Assert.Contains("description", world.GetProperty("required").EnumerateArray().Select(e => e.GetString()));
        Assert.Contains("\"fr\"", schema);
        Assert.Contains("\"settlement\"", schema);
        Assert.Contains("\"scenes\"", ContentAuthoring.Schema(ContentKind.Adventure).ToJsonString());
    }

    [Fact]
    public void Prompt_ForAWorld_HoldsRulesSchemaAndExample()
    {
        var prompt = ContentAuthoring.Prompt(new AuthoringRequest(ContentKind.World, Language.French, "Une île nordique"), Rules, Library);

        Assert.Contains("Écris un monde au format JSON", prompt);
        Assert.Contains("Une île nordique", prompt);
        Assert.Contains("## Format (schéma JSON)", prompt);
        // The example is the system's world, in one language.
        Assert.Contains("\"title\": \"Le Val\"", prompt);
        Assert.DoesNotContain("The Vale", prompt);
        Assert.Contains("\"language\": \"fr\"", prompt);
        Assert.EndsWith("avec \"language\": \"fr\".", prompt.TrimEnd());
    }

    [Fact]
    public void Prompt_ForACampaign_NeedsAWorld_AndShowsIt()
    {
        Assert.Throws<LocalizedException>(() => ContentAuthoring.Prompt(new AuthoringRequest(ContentKind.Campaign, Language.English), Rules, Library));

        var prompt = ContentAuthoring.Prompt(new AuthoringRequest(ContentKind.Campaign, Language.English, World: "vale"), Rules, Library);

        Assert.Contains("## The campaign's world (\"world\": \"vale\")", prompt);
        Assert.Contains("\"name\": \"The inn\"", prompt);
        Assert.Contains("None: leave \"adventures\" empty", prompt);
    }

    [Fact]
    public void Import_FindsTheJson_AndAcceptsAValidWorld()
    {
        var import = ContentAuthoring.Import(ContentKind.World, IsleAnswer, Language.French, Rules, Library);

        Assert.True(import.IsValid, string.Join("\n", import.Errors));
        Assert.Equal(("isle", "L'île aux brumes"), (import.Id, import.Title));
        Assert.False(import.Replaces);
        Assert.Null(import.Correction);

        ContentAuthoring.Save(import, Library);
        var saved = Library.FindWorld("isle");
        Assert.Equal(Language.French, saved.Language);
        Assert.Equal("Un culte s'y réunit.", saved.Locations[2].Secret!.French);
        Assert.True(ContentAuthoring.Import(ContentKind.World, IsleAnswer, Language.French, Rules, Library).Replaces);
    }

    [Fact]
    public void Import_WithoutFence_TakesTheOuterBraces_AndForcesTheLanguage()
    {
        var json = IsleAnswer[(IsleAnswer.IndexOf('{'))..(IsleAnswer.LastIndexOf('}') + 1)].Replace("\"language\": \"fr\",", "");

        var import = ContentAuthoring.Import(ContentKind.World, "Bien sûr : " + json + " Voilà.", Language.French, Rules, Library);

        Assert.True(import.IsValid, string.Join("\n", import.Errors));
        Assert.Equal(Language.French, ((WorldDefinition)import.Content!).Language);
    }

    [Fact]
    public void Import_ReportsErrors_WithACorrectionMessage()
    {
        var broken = IsleAnswer.Replace("\"parent\": \"isle\", \"name\": \"Le port\"", "\"parent\": \"atlantis\", \"name\": \"Le port\"").Replace("\"creature\": \"wolf\"", "\"creature\": \"kraken\"");

        var import = ContentAuthoring.Import(ContentKind.World, broken, Language.French, Rules, Library);

        Assert.False(import.IsValid);
        Assert.Contains(import.Errors, e => e.Contains("unknown parent place \"atlantis\""));
        Assert.Contains(import.Errors, e => e.Contains("unknown creature kraken"));
        Assert.StartsWith("Le moteur du jeu a refusé ce fichier.", import.Correction);
        Assert.Contains("- isle/port: unknown parent place \"atlantis\".", import.Correction);
        Assert.Throws<LocalizedException>(() => ContentAuthoring.Save(import, Library));
    }

    [Theory]
    [InlineData("Je n'ai pas de JSON.", "No JSON object found")]
    [InlineData("```json\n{ \"id\": \"x\", \"title\": \"x\" \n```", "Invalid JSON")]
    [InlineData("{ \"id\": \"x\", \"title\": \"x\", \"summary\": \"x\" }", "missing required properties")]
    [InlineData("{ \"id\": \"x\", \"title\": \"x\", \"summary\": \"x\", \"description\": \"x\", \"locatons\": [] }", "locatons")]
    public void Import_UnreadableAnswers_SayWhy(string answer, string expected)
    {
        var import = ContentAuthoring.Import(ContentKind.World, answer, Language.French, Rules, Library);

        Assert.Null(import.Content);
        Assert.Contains(expected, Assert.Single(import.Errors));
        Assert.NotNull(import.Correction);
    }

    [Fact]
    public void Import_RefusesTheGamesOwnIds_AndAnotherLanguage()
    {
        var english = ContentAuthoring.Import(ContentKind.World, IsleAnswer, Language.English, Rules, Library);
        Assert.Contains(english.Errors, e => e.Contains("\"language\" must be \"en\""));

        var clash = ContentAuthoring.Import(ContentKind.World, IsleAnswer.Replace("\"id\": \"isle\"", "\"id\": \"vale\""), Language.French, Rules, Library);
        Assert.Contains(clash.Errors, e => e.Contains("\"vale\" is already used by the game's own content"));
        Assert.False(clash.Replaces);
    }

    /// <summary>A variant must not take the title of the content it copies: lists would show them alike.</summary>
    [Fact]
    public void Import_RefusesATitleAlreadyTaken()
    {
        var twin = ContentAuthoring.Import(ContentKind.World, IsleAnswer.Replace("\"L'île aux brumes\"", "\"Le val\""), Language.French, Rules, Library);

        Assert.Contains(twin.Errors, e => e.Contains("already titled \"Le val\""));
        Assert.True(ContentAuthoring.Import(ContentKind.World, IsleAnswer.Replace("\"L'île aux brumes\"", "\"The Vale\""), Language.French, Rules, Library).IsValid);
    }

    [Fact]
    public void Import_ChecksACampaignAgainstItsWorld()
    {
        var answer = """
            { "id": "mists", "world": "vale", "title": "Brumes", "summary": "Une campagne.", "start": "nowhere", "adventures": ["missing"] }
            """;

        var import = ContentAuthoring.Import(ContentKind.Campaign, answer, Language.French, Rules, Library);

        Assert.Contains(import.Errors, e => e.Contains("unknown starting place \"nowhere\""));
        Assert.Contains(import.Errors, e => e.Contains("unknown adventure \"missing\""));
    }

    [Fact]
    public async Task Generator_SendsErrorsBack_UntilTheContentIsValid()
    {
        var broken = IsleAnswer.Replace("\"creature\": \"wolf\"", "\"creature\": \"kraken\"");
        var model = new Rpg.AI.ScriptedProvider([broken, IsleAnswer]);
        var attempts = new List<(int, bool)>();

        var generation = await ContentGenerator.GenerateAsync(model, new AuthoringRequest(ContentKind.World, Language.French, "Une île"), Rules, Library,
            attempted: (n, import) => attempts.Add((n, import.IsValid)));

        Assert.True(generation.Import.IsValid);
        Assert.Equal(2, generation.Attempts);
        Assert.Equal([(1, false), (2, true)], attempts);
        // First call: the instructions, constrained by the world's schema.
        var first = model.Requests[0];
        Assert.Contains("Une île", Assert.Single(first.Messages).Content);
        Assert.Equal("world", first.JsonSchema!.Name);
        Assert.True(first.JsonSchema.Schema.GetProperty("properties").TryGetProperty("locations", out _));
        // Second call: the answer and the correction.
        var second = model.Requests[1].Messages;
        Assert.Equal(3, second.Count);
        Assert.Equal(Rpg.AI.LlmRole.Assistant, second[1].Role);
        Assert.Contains("unknown creature kraken", second[2].Content);
        // Nothing is saved by the generator.
        Assert.DoesNotContain(Library.Worlds, w => w.Id == "isle");
    }

    [Fact]
    public async Task Generator_StopsAfterTheLastCorrection()
    {
        var model = new Rpg.AI.ScriptedProvider(["pas de JSON", "toujours rien"]);

        var generation = await ContentGenerator.GenerateAsync(model, new AuthoringRequest(ContentKind.World, Language.French), Rules, Library,
            useSchema: false, maxCorrections: 1);

        Assert.False(generation.Import.IsValid);
        Assert.Equal(("toujours rien", 2), (generation.Text, generation.Attempts));
        Assert.Null(model.Requests[0].JsonSchema);
    }

    [Fact]
    public void ToLanguage_CollapsesBilingualTexts()
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse("""{ "a": { "fr": "un", "en": "one" }, "b": [ { "fr": "deux", "en": "two" } ], "c": { "fr": "x", "en": "y", "z": 1 } }""")!;

        var english = ContentAuthoring.ToLanguage(node, Language.English).ToJsonString();

        Assert.Equal("""{"a":"one","b":["two"],"c":{"fr":"x","en":"y","z":1}}""", english);
    }
}
