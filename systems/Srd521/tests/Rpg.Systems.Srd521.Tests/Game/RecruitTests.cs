using Rpg.AI;
using Rpg.Game;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>
/// NPCs of the world waiting at an inn or in a village for a party to join (<see cref="SettingNpc.Recruit"/>): the GM is told
/// when the party is short of the one the adventure is written for, and recruits them with the class the content gives.
/// </summary>
public class RecruitTests
{
    private static readonly Srd521GameRules Rules = Srd521GameRules.Instance;

    /// <summary>Answers in order, the last one repeated; narrations of decisive moments are empty answers.</summary>
    private sealed class QueueGm(params string[] answers) : ILlmProvider
    {
        private int _calls;

        public List<LlmRequest> Requests { get; } = [];

        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            var content = request.JsonSchema?.Name == GmResponse.NarrationSchema.Name ? """{ "narration": "…", "actions": [] }"""
                : answers[Math.Min(_calls++, answers.Length - 1)];
            return Task.FromResult(new LlmResponse(content, "stop", null));
        }

        public IAsyncEnumerable<string> StreamAsync(LlmRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    private static GameSession CampaignGame(Language language)
    {
        var library = new SettingLibrary(Rules, new Rpg.Game.Storage.MemoryDocumentStore());
        var (setting, adventure) = library.Setup(null, "willow-vale-chronicles", null);
        return GameSession.Create("g", "G", Rules, Rules.CreateCharacter(Pregenerated.OfClass("rogue")!), language, 1, adventure: adventure, setting: setting);
    }

    /// <summary>
    /// A lone hero at the Leaning Willow Inn (the campaign is written for two): the GM is told that Garran Fell would join;
    /// recruited unmet, he gets the content's class whatever the GM wrote, and the reminder stops once the party is complete.
    /// </summary>
    [Fact]
    public async Task AWaitingRecruit_IsOffered_ThenJoinsWithTheContentsClass()
    {
        var session = CampaignGame(Language.English);
        var gm = new QueueGm(
            """{ "narration": "Garran nods and picks up his sword.", "actions": [ { "type": "recruit_companion", "name": "Garran Fell", "class": "Wizard" } ] }""",
            """{ "narration": "The inn is quiet.", "actions": [] }""");
        var engine = new GameEngine(session, Rules, gm);

        var outputs = (await engine.PlayAsync("Garran, will you come with me?")).Outputs.Select(o => o.Text.English).ToList();

        var reminder = gm.Requests[0].Messages[^1].Content;
        Assert.Contains("The party has 1 member(s) of the 2 the adventure is written for. Here, Garran Fell (Fighter; his meals paid and a fair share of what is found) would join", reminder);
        Assert.Contains(outputs, o => o.StartsWith("Garran Fell joins the party as a companion: ", StringComparison.Ordinal) && o.Contains("Fighter"));
        Assert.True(session.World.FindNpc("Garran Fell") is { Companion: true, Met: true, Following: true });

        await engine.PlayAsync("I look around.");
        Assert.DoesNotContain("The party has", gm.Requests[^1].Messages[^1].Content);
    }

    /// <summary>
    /// A recruit made to follow with npc_follow is sent back once (net <c>recruitFollow</c>): corrected with recruit_companion
    /// he joins as a companion; resent unchanged, he only follows.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARecruitMadeToFollow_IsSentBackOnce(bool corrected)
    {
        var session = CampaignGame(Language.English);
        const string follow = """{ "narration": "Garran picks up his sword and follows you.", "actions": [ { "type": "npc_follow", "name": "Garran Fell", "party": "joins the character" } ] }""";
        const string recruit = """{ "narration": "Garran picks up his sword and follows you.", "actions": [ { "type": "recruit_companion", "name": "Garran Fell", "class": "Fighter" } ] }""";
        var gm = new QueueGm(follow, corrected ? recruit : follow);
        var engine = new GameEngine(session, Rules, gm);

        await engine.PlayAsync("Garran, will you come with me?");

        var rejected = Assert.Single(session.Log.OfType<GmAnswerRejected>());
        Assert.Equal([GmAnswerRejected.RecruitFollow], rejected.Nets);
        Assert.Contains("npc_follow only makes Garran Fell (Fighter) follow, without a sheet", gm.Requests[1].Messages[^1].Content);
        var garran = session.World.FindNpc("Garran Fell")!;
        Assert.True(garran.Following);
        Assert.Equal(corrected, garran.Companion);
        Assert.Equal(corrected ? 1 : 0, engine.Companions.Count);
    }

    /// <summary>Away from the inn, the GM is told where the waiting recruits are (known places only).</summary>
    [Fact]
    public async Task AwayFromTheInn_TheReminderSaysWhereRecruitsWait()
    {
        var session = CampaignGame(Language.French);
        session.World.CurrentLocationId = "willowford-mill";
        var gm = new QueueGm("""{ "narration": "Le moulin tourne.", "actions": [] }""");
        var engine = new GameEngine(session, Rules, gm);

        await engine.PlayAsync("J'écoute le moulin.");

        var reminder = gm.Requests[0].Messages[^1].Content;
        Console.WriteLine("REMINDER " + reminder + " INN " + session.World.LocationById("leaning-willow-inn") + " " + session.World.LocationById("leaning-willow-inn")?.InGlossary);
        Assert.Contains("Le groupe compte 1 membre(s) sur les 2 prévus par l'aventure. Des compagnons attendent un groupe à rejoindre : Garran Fell (Guerrier ; ses repas payés et une juste part de ce qu'on trouve) à Auberge du Saule Penché", reminder);
        Assert.DoesNotContain("Hesk Marrow", reminder);
    }

    /// <summary>A recruit's class must be one the system can recruit, in each language of the content.</summary>
    [Fact]
    public void ARecruitWithAnUnknownClass_FailsValidation()
    {
        var library = new SettingLibrary(Rules, new Rpg.Game.Storage.MemoryDocumentStore());
        var (setting, _) = library.Setup(null, "willow-vale-chronicles", null);
        var world = setting!.World! with
        {
            Npcs = [.. setting.World!.Npcs.Select(n => n.Id == "garran-fell" ? n with { Recruit = new SettingRecruit(new("Nécromancien", "Necromancer")) } : n)],
        };

        var errors = new ResolvedSetting(world, setting.Campaign).Validate(Rules);

        Assert.Contains(errors, e => e.Contains("garran-fell: unknown recruit class \"Necromancer\" (English)", StringComparison.Ordinal));
        Assert.Empty(setting.Resolve()!.Validate(Rules));
    }

    /// <summary>
    /// Three companions, one of them dead: the dead one no longer takes a place, Garran Fell joins (a fourth member saved), and
    /// the dead companion stays in the party's save.
    /// </summary>
    [Fact]
    public async Task ADeadCompanion_FreesTheirPlace()
    {
        var library = new SettingLibrary(Rules, new Rpg.Game.Storage.MemoryDocumentStore());
        var (setting, adventure) = library.Setup(null, "willow-vale-chronicles", null);
        var others = Pregenerated.All.Where(p => p.ClassId != "rogue").Take(3).ToList();
        var session = GameSession.Create("g", "G", Rules, Rules.CreateCharacter(Pregenerated.OfClass("rogue")!), Language.English, 1,
            adventure: adventure, setting: setting,
            companions: [.. others.Select((sheet, i) => new NewCompanion(Rules.CreateCharacter(i == 0 ? sheet with { Dead = true, CurrentHitPoints = 0 } : sheet)))]);
        var gm = new QueueGm(
            """{ "narration": "Garran nods.", "actions": [ { "type": "recruit_companion", "name": "Garran Fell", "class": "Fighter" } ] }""",
            """{ "narration": "The inn is quiet.", "actions": [] }""");
        var engine = new GameEngine(session, Rules, gm);

        var outputs = (await engine.PlayAsync("Garran, will you come with me?")).Outputs.Select(o => o.Text.English).ToList();

        Assert.Contains(outputs, o => o.StartsWith("Garran Fell joins the party as a companion: ", StringComparison.Ordinal));
        Assert.Equal(4, session.Companions.Count);
        Assert.True(engine.Companions[0].Character.IsDead);
    }
}
