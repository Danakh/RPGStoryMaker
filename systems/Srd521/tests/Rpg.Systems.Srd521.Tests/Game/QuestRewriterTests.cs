using System.Text.Json;
using Rpg.AI;
using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Quests;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>The author model fits the texts of an accepted generic quest to the game, and nothing but its texts.</summary>
public sealed class QuestRewriterTests
{
    private static readonly Srd521GameRules Rules = new(ContentLoader.LoadSrd());
    private static readonly ResolvedSetting Setting = new(Rules.Worlds.First(w => w.Id == "sunreach-lands"), null);

    private static QuestRewriteRequest Request(string frame, Language language = Language.English)
    {
        var quest = QuestFiller.Fill(Rules.Quests.Frames.First(f => f.Id == frame), Rules,
            new QuestRequest(Setting, WorldState.From(Setting, Language.English), "highcairn", [3], 3, "quest-test-1"))!.Adventure;
        return new QuestRewriteRequest(quest, Setting, "The rain has not stopped for a week.", language);
    }

    private static string Answer(params (string Id, string Text)[] texts) => JsonSerializer.Serialize(new { texts = texts.Select(t => new { id = t.Id, text = t.Text }) });

    public static TheoryData<string> Frames() => [.. Rules.Quests.Frames.Select(f => f.Id)];

    [Theory]
    [MemberData(nameof(Frames))]
    public async Task EveryTextRewritten_KeepsTheStructureTheBriefAndTheOtherLanguage(string frame)
    {
        var request = Request(frame);
        var texts = QuestRewriter.Texts(request.Quest, Language.English);
        var author = new ScriptedProvider([Answer([.. texts.Select(t => (t.Key, "In the rain: " + t.Value))])]);

        var rewrite = await QuestRewriter.RewriteAsync(author, request, Rules);

        var quest = rewrite.Quest!;
        Assert.Equal((texts.Count, 1), (rewrite.Changed, rewrite.Attempts));
        Assert.All(QuestRewriter.Texts(quest, Language.English).Values, t => Assert.StartsWith("In the rain: ", t));
        Assert.Equal(QuestRewriter.Texts(request.Quest, Language.French), QuestRewriter.Texts(quest, Language.French));
        // With the engine's texts back, nothing else moved.
        Assert.Equal(JsonSerializer.Serialize(request.Quest, Adventure.JsonOptions), JsonSerializer.Serialize(QuestRewriter.Apply(quest, texts, Language.English), Adventure.JsonOptions));
        // The author read the game, then every text by id.
        var prompt = author.Requests[0].Messages[^1].Content;
        Assert.Contains("has not stopped for a week", prompt);
        // Where each scene happens: Claude Haiku moved the first one from the temple to a shop.
        Assert.Contains($", place: {Setting.FindLocation(request.Quest.Scenes[0].Place!)!.Name.English}. ", prompt);
        Assert.All(texts, t => Assert.Contains($"[{t.Key}] {t.Value}", prompt));
    }

    [Fact]
    public async Task ATextThatLosesAName_ASum_OrAnAction_IsSentBack_AndTheOthersKept()
    {
        var request = Request("theft");
        var texts = QuestRewriter.Texts(request.Quest, Language.English);
        var author = new ScriptedProvider([
            Answer(("background", "It rains. " + texts["background"]), ("hook", "Someone lost something, for 900 GP."), ("verdict.notes", "They all meet again."), ("title", "The Rain")),
            Answer(("hook", "It rains. " + texts["hook"]), ("verdict.notes", "It rains. " + texts["verdict.notes"])),
        ]);

        var rewrite = await QuestRewriter.RewriteAsync(author, request, Rules);

        Assert.Equal((3, 2), (rewrite.Changed, rewrite.Attempts));
        var errors = author.Requests[1].Messages[^1].Content;
        Assert.Contains($"\"{request.Quest.FindNpc("quest-test-1-victim")!.Name.English}\"", errors);
        Assert.Contains("the figures 50 are missing", errors);
        Assert.Contains("added figures 900", errors);
        Assert.Contains("\"change_location\"", errors);
        Assert.Contains("unknown id \"title\"", errors);
        Assert.DoesNotContain("- background:", errors);
        Assert.StartsWith("It rains. ", rewrite.Quest!.Background.English);
    }

    [Theory]
    [InlineData("theft")]
    [InlineData("haunting")]
    public void APersonMayBeNamedByAPartOfTheirName(string frame)
    {
        var request = Request(frame);
        var texts = QuestRewriter.Texts(request.Quest, Language.English);
        var name = request.Quest.Npcs.First(n => n.Name.English.Contains(' ')).Name.English;
        var (id, text) = texts.First(t => t.Value.Contains(name));
        var last = name.Split(' ')[^1];
        Assert.Empty(QuestRewriter.Check(Answer((id, text.Replace(name, last))), request).Errors);
        Assert.NotEmpty(QuestRewriter.Check(Answer((id, text.Replace(name, "someone"))), request).Errors);
    }

    private static async Task<(GameEngine Engine, TurnOutcome Outcome, ProgressOption Taken)> Accept(ILlmProvider author, bool rewrite = true)
    {
        var hero = Builds.AtLevel(Pregenerated.OfClass("fighter")!, 3, Rules.Catalog);
        var session = GameSession.Create("free", "Free", Rules, Rules.CreateCharacter(hero), Language.English, 4, setting: new GameSetting { World = Setting.World });
        // No written quest begins there (WrittenQuests): those keep their own texts.
        session.World.CurrentLocationId = "slateport";
        var gm = new WalkthroughGameMaster { Fights = false };
        var engine = new GameEngine(session, Rules, new ModelSet(gm, author: author), new GameEngineOptions { WriteIntroduction = false, RewriteQuests = rewrite });
        gm.Engine = engine;
        await engine.StartAsync();
        var offers = engine.ProgressOptions;
        // The walkthrough GM takes the first quest offered as soon as the player speaks.
        var outcome = await engine.PlayAsync("I tell the innkeeper about the wolves I met on the way.");
        Assert.StartsWith("quest-", engine.Adventure!.Id);
        return (engine, outcome, offers.First(o => o.Id == "quest:" + engine.Adventure!.Id));
    }

    /// <summary>Puts words before every text it is given.</summary>
    private sealed class RainyAuthor : ILlmProvider
    {
        public string? Prompt { get; private set; }

        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
        {
            Prompt = request.Messages[^1].Content;
            var texts = System.Text.RegularExpressions.Regex.Matches(Prompt, @"^\[([\w.-]+)\] (.+)$", System.Text.RegularExpressions.RegexOptions.Multiline);
            return Task.FromResult(new LlmResponse(Answer([.. texts.Select(m => (m.Groups[1].Value, "It rains. " + m.Groups[2].Value.Trim()))]), "stop", null));
        }

        public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return (await CompleteAsync(request, cancellationToken)).Content;
        }

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    [Fact]
    public async Task AcceptingAQuest_HasItRewritten_FromWhatWasSaid_AndSaved()
    {
        var author = new RainyAuthor();
        var (engine, outcome, taken) = await Accept(author);

        Assert.Contains("the wolves I met on the way", author.Prompt);
        Assert.Contains("Slateport", author.Prompt);
        Assert.StartsWith("It rains. ", engine.Adventure!.Scenes[0].Notes.English);
        Assert.Equal(taken.Label, engine.Adventure.Title);
        Assert.Contains(outcome.Outputs, o => o.Kind == GameOutputKind.Note && o.Text.English.Contains("being prepared"));
        Assert.True(engine.Session.Log.OfType<QuestRewritten>().Single().Texts > 0);
        var back = GameRepository.Deserialize(GameRepository.Serialize(engine.Session));
        Assert.StartsWith("It rains. ", back.Setting!.FindAdventure(engine.Adventure.Id)!.Background.English);
    }

    [Fact]
    public async Task WhenTheAuthorFails_TheQuestIsPlayedWithItsOwnTexts()
    {
        var (engine, outcome, taken) = await Accept(new ScriptedProvider(["no JSON", "still none"]));

        Assert.Equal(taken.Label, engine.Adventure!.Title);
        Assert.Contains(outcome.Outputs, o => o.Kind == GameOutputKind.Warning && o.Text.English.Contains("original texts"));
        Assert.Equal(0, engine.Session.Log.OfType<QuestRewritten>().Single().Texts);
    }

    [Fact]
    public async Task WithTheOptionOff_TheAuthorIsNotAsked()
    {
        var author = new ScriptedProvider([]);
        var (engine, _, _) = await Accept(author, rewrite: false);
        Assert.NotNull(engine.Adventure);
        Assert.Empty(author.Requests);
    }
}
