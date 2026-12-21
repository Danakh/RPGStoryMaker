using Rpg.AI;
using Rpg.Game;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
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

    /// <summary>A companion who leaves (companion_leaves) is an NPC of the world again, where the party stands; the hero cannot leave.</summary>
    [Fact]
    public async Task ACompanionWhoLeaves_StaysInTheWorld()
    {
        var session = CampaignGame(Language.English);
        var gm = new QueueGm(
            """{ "narration": "Garran nods.", "actions": [ { "type": "recruit_companion", "name": "Garran Fell", "class": "Fighter" } ] }""",
            """{ "narration": "Garran shakes his head and goes.", "actions": [ { "type": "companion_leaves", "name": "Garran Fell" } ] }""");
        var engine = new GameEngine(session, Rules, gm);

        await engine.PlayAsync("Garran, will you come with me?");
        Assert.Single(engine.Companions);
        var outputs = (await engine.PlayAsync("We part ways.")).Outputs.Select(o => o.Text.English).ToList();

        Assert.Empty(engine.Companions);
        Assert.Single(session.Party);
        Assert.Contains("Garran Fell leaves the party.", outputs);
        Assert.True(session.World.FindNpc("Garran Fell") is { Companion: false, Following: false } garran && garran.LocationId == session.World.CurrentLocationId);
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

    /// <summary>A lone Pip with <paramref name="gold"/> GP at the Leaning Willow Inn, where Garran Fell asks 5 GP to join.</summary>
    private static (GameSession Session, Srd521PlayerCharacter Hero) PricedGame(int gold)
    {
        var library = new SettingLibrary(Rules, new Rpg.Game.Storage.MemoryDocumentStore());
        var (setting, adventure) = library.Setup(null, "willow-vale-chronicles", null);
        var hero = Rules.CreateCharacter(Pregenerated.OfClass("rogue")! with { Purse = new Money(gold * 100L) });
        var session = GameSession.Create("g", "G", Rules, hero, Language.English, 1, adventure: adventure, setting: setting);
        session.World.FindNpc("Garran Fell")!.RecruitCost = GmAction.Create(Srd521GameRules.TakeMoney, new { amount = 5, currency = "gp" });
        return (session, hero);
    }

    private const string RecruitGarran = """{ "narration": "Garran nods.", "actions": [ { "type": "recruit_companion", "name": "Garran Fell", "class": "Fighter" } ] }""";

    /// <summary>A recruit with a price: the GM is told it, and the engine takes it from the hero when they join.</summary>
    [Fact]
    public async Task ARecruitsPrice_IsTakenByTheEngine()
    {
        var (session, _) = PricedGame(20);
        var gm = new QueueGm(RecruitGarran, """{ "narration": "The inn is quiet.", "actions": [] }""");
        var engine = new GameEngine(session, Rules, gm);

        var outputs = (await engine.PlayAsync("Garran, here are your 5 gold pieces.")).Outputs.Select(o => o.Text.English).ToList();

        Assert.Contains("Garran Fell (Fighter; his meals paid and a fair share of what is found; price: 5 GP, taken by the engine)", gm.Requests[0].Messages[^1].Content);
        Assert.Contains("Price of the hire: 5 gp, taken by the engine with recruit_companion", gm.Requests[0].Messages[0].Content);
        Assert.Contains(outputs, o => o.StartsWith("Garran Fell joins the party as a companion: ", StringComparison.Ordinal) && o.EndsWith("Price of the hire: −5 GP (purse: 15 GP).", StringComparison.Ordinal));
        Assert.Equal(new Money(1500), ((Srd521PlayerCharacter)engine.Character).Sheet.Purse);
    }

    /// <summary>The GM pays the price itself in the answer that recruits: the engine drops that payment, the price is paid once.</summary>
    [Fact]
    public async Task APricePaidByTheGm_InTheRecruitingAnswer_IsPaidOnce()
    {
        var (session, _) = PricedGame(20);
        var gm = new QueueGm(
            """{ "narration": "You hand Garran 5 gold pieces.", "actions": [ { "type": "take_money", "amount": 5, "currency": "gp" }, { "type": "recruit_companion", "name": "Garran Fell", "class": "Fighter" } ] }""",
            """{ "narration": "The inn is quiet.", "actions": [] }""");
        var engine = new GameEngine(session, Rules, gm);

        await engine.PlayAsync("I pay Garran.");

        Assert.True(session.World.FindNpc("Garran Fell") is { Companion: true });
        Assert.Equal(new Money(1500), ((Srd521PlayerCharacter)engine.Character).Sheet.Purse);
        Assert.Contains(session.Log, e => e is ActionRejected { Type: Srd521GameRules.TakeMoney });
    }

    /// <summary>
    /// Paid in an earlier answer of the scene, the price is not taken again when the GM recruits; paid again afterwards, the
    /// answer is sent back once.
    /// </summary>
    [Fact]
    public async Task APricePaidBefore_IsNotTakenAgain_AndPayingItAfter_IsSentBack()
    {
        var (session, _) = PricedGame(20);
        const string pay = """{ "narration": "You hand Garran 5 gold pieces.", "actions": [ { "type": "take_money", "amount": 5, "currency": "gp" } ] }""";
        var gm = new QueueGm(pay, RecruitGarran, pay, """{ "narration": "Garran pockets nothing more.", "actions": [] }""");
        var engine = new GameEngine(session, Rules, gm);
        Srd521PlayerCharacter Hero() => (Srd521PlayerCharacter)engine.Character;

        await engine.PlayAsync("I give Garran 5 gold pieces.");
        Assert.Equal(new Money(1500), Hero().Sheet.Purse);
        var outputs = (await engine.PlayAsync("Come with me, Garran.")).Outputs.Select(o => o.Text.English).ToList();
        Assert.Contains(outputs, o => o.EndsWith("Hire already paid (5 GP).", StringComparison.Ordinal));
        Assert.Equal(new Money(1500), Hero().Sheet.Purse);

        await engine.PlayAsync("I give Garran his pay.");

        Assert.Contains("take_money pays Garran Fell's hire again: the engine already took their price (5 GP)", gm.Requests[^1].Messages[^1].Content);
        Assert.Equal(new Money(1500), Hero().Sheet.Purse);
    }

    /// <summary>A hero who cannot pay the price: the recruit is refused with the reason, nothing is paid.</summary>
    [Fact]
    public async Task ARecruitTheHeroCannotPay_IsRefused()
    {
        var (session, _) = PricedGame(2);
        var gm = new QueueGm(RecruitGarran, """{ "narration": "Garran shakes his head.", "actions": [] }""");
        var engine = new GameEngine(session, Rules, gm);

        await engine.PlayAsync("Garran, will you come with me?");

        Assert.Contains("Garran Fell asks 5 GP to join the party, and the character cannot pay (", gm.Requests[1].Messages[^1].Content);
        Assert.False(session.World.FindNpc("Garran Fell")!.Companion);
        Assert.Equal(new Money(200), ((Srd521PlayerCharacter)engine.Character).Sheet.Purse);
    }

    /// <summary>A recruit's price is the system's payment: take_money with a valid sum.</summary>
    [Fact]
    public void ARecruitsPrice_IsValidated()
    {
        var library = new SettingLibrary(Rules, new Rpg.Game.Storage.MemoryDocumentStore());
        var (setting, _) = library.Setup(null, "willow-vale-chronicles", null);
        ResolvedSetting With(object cost) => new(setting!.World! with
        {
            Npcs = [.. setting.World!.Npcs.Select(n => n.Id == "garran-fell"
                ? n with { Recruit = n.Recruit! with { Cost = System.Text.Json.JsonSerializer.SerializeToElement(cost) } } : n)],
        }, setting.Campaign);

        Assert.Contains(With(new { type = "give_money", amount = 5, currency = "gp" }).Validate(Rules), e => e.Contains("garran-fell: A recruit's price is take_money, not give_money.", StringComparison.Ordinal));
        Assert.Contains(With(new { type = "take_money", amount = 5, currency = "ducats" }).Validate(Rules), e => e.Contains("garran-fell: Invalid price", StringComparison.Ordinal));
        Assert.Empty(With(new { type = "take_money", amount = 5, currency = "gp" }).Validate(Rules));
        Assert.NotNull(setting!.World!.Npcs.Single(n => n.Id == "odo-fenrick").Recruit!.Price());
    }

    /// <summary>willowford-shrine where Old Wenna, in the first scene, would join for <paramref name="cost"/> (a recruit written by the adventure).</summary>
    private static Rpg.Game.Adventures.Adventure WennaRecruits(System.Text.Json.JsonElement? cost = null, string englishClass = "Ranger") =>
        Rules.Adventures.Single(a => a.Id == "willowford-shrine") is var adventure
            ? adventure with
            {
                Npcs = [.. adventure.Npcs.Select(n => n.Id == "wenna"
                    ? n with { Recruit = new SettingRecruit(new("Rôdeur", englishClass), new("une dernière chasse", "one last hunt"), cost) } : n)],
            }
            : throw new InvalidOperationException();

    /// <summary>An adventure's recruit is validated like a world's: its class in each language, its price.</summary>
    [Fact]
    public void AnAdventuresRecruit_IsValidated()
    {
        var library = new SettingLibrary(Rules, new Rpg.Game.Storage.MemoryDocumentStore());
        var (setting, _) = library.Setup(null, null, "willowford-shrine");

        Assert.Empty(WennaRecruits(System.Text.Json.JsonSerializer.SerializeToElement(new { type = "take_money", amount = 3, currency = "gp" })).Validate(Rules, setting!.Resolve()!));
        var errors = WennaRecruits(System.Text.Json.JsonSerializer.SerializeToElement(new { type = "give_money", amount = 3, currency = "gp" }), "Necromancer").Validate(Rules, setting.Resolve()!);
        Assert.Contains(errors, e => e.Contains("willowford-shrine: NPC \"wenna\": unknown recruit class \"Necromancer\" (English)", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("willowford-shrine: NPC \"wenna\": A recruit's price is take_money, not give_money.", StringComparison.Ordinal));
    }

    /// <summary>
    /// A recruit written by the adventure, in the current scene and not introduced yet: the GM is told of them in the scene and
    /// in the reminder, and recruit_companion brings them into the world as a companion with the content's class and price.
    /// </summary>
    [Fact]
    public async Task AnAdventuresRecruit_IsOffered_AndJoinsThroughTheSamePath()
    {
        var library = new SettingLibrary(Rules, new Rpg.Game.Storage.MemoryDocumentStore());
        var (setting, _) = library.Setup(null, null, "willowford-shrine");
        var adventure = WennaRecruits(System.Text.Json.JsonSerializer.SerializeToElement(new { type = "take_money", amount = 3, currency = "gp" }));
        setting = new GameSetting { World = setting!.World, Campaign = setting.Campaign, Adventures = [adventure] };
        var hero = Rules.CreateCharacter(Pregenerated.OfClass("rogue")! with { Purse = new Money(1000) });
        var session = GameSession.Create("g", "G", Rules, hero, Language.English, 1, adventure: adventure, setting: setting);
        Assert.Null(session.World.FindNpc("Old Wenna"));
        var gm = new QueueGm(
            """{ "narration": "Wenna grins and takes her bow.", "actions": [ { "type": "recruit_companion", "name": "Old Wenna", "class": "Fighter" } ], "scene": "The Leaning Willow", "check": "none", "fight": "none", "rewards": [] }""",
            """{ "narration": "The inn is quiet.", "actions": [], "scene": "The Leaning Willow", "check": "none", "fight": "none", "rewards": [] }""");
        var engine = new GameEngine(session, Rules, gm);

        var outputs = (await engine.PlayAsync("Wenna, one last hunt?")).Outputs.Select(o => o.Text.English).ToList();

        var request = gm.Requests[0];
        Assert.Contains("- Old Wenna [indifferent] : An old huntress by the fire, one-eyed and talkative when offered a drink. Would join the party as a companion if asked (recruit_companion, Ranger): one last hunt. Price of the hire: 3 gp", request.Messages[0].Content);
        Assert.Contains("Old Wenna (Ranger; one last hunt; price: 3 GP, taken by the engine)", request.Messages[^1].Content);
        Assert.Contains(outputs, o => o.StartsWith("Old Wenna joins the party as a companion: ", StringComparison.Ordinal) && o.Contains("Ranger") && o.EndsWith("Price of the hire: −3 GP (purse: 7 GP).", StringComparison.Ordinal));
        Assert.True(session.World.FindNpc("Old Wenna") is { Companion: true, Met: true, SourceId: "wenna" });
        Assert.Equal("Old Wenna", Assert.Single(engine.Companions).Name);
    }
}
