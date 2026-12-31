using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.AutoPlay;
using Rpg.Game.GameMaster;
using Rpg.Game.Settings;
using Rpg.Game.Practice;
using Rpg.Game.Quests;
using Rpg.Game.Rules;
using Rpg.Game.Storage;
using Rpg.Localization;

namespace Rpg.RuleSystem.Contract;

/// <summary>
/// What the engine expects of every rule system, whatever its rules: each system's test project inherits this class. A bug found
/// in one system that another could have is tested here, not in the system's own tests, so that it is fixed for all of them.
/// </summary>
public abstract class RuleSystemContract
{
    protected abstract IGameRules Rules { get; }

    /// <summary>A living character with nothing to recover or, when <paramref name="hurt"/>, one a short break would help.</summary>
    protected abstract IPlayerCharacter Hero(bool hurt);

    /// <summary>The system's rest action: a night's sleep, or a short break.</summary>
    protected abstract GmAction RestAction(bool night);

    /// <summary>An ordinary item of the system's catalog, carried by the piece.</summary>
    protected abstract LocalizedText CommonItem { get; }

    private IPartyRules PartyOf(IPlayerCharacter hero) => Rules.Party(new Party(hero));

    /// <summary>A creature the system lets four of be fought at once.</summary>
    protected virtual string Creature => Rules.Creatures[0];

    private AdventureFoe Foe(int count = 1) => new(Creature, count);

    private GmAction Fight(int count = 1, string? name = null) => Rules.FoeAction(Foe(count), Language.English, name)!;

    private static GmAction Action(string type, object parameters) => GmAction.Create(type, parameters);

    // ───── Actions ─────

    /// <summary>The engine's texts name these actions.</summary>
    [Theory]
    [InlineData(Language.French)]
    [InlineData(Language.English)]
    public void TheActionsTheEngineNames_Exist(Language language)
    {
        var types = Rules.Actions(language).Select(a => a.Type).ToHashSet();
        Assert.All([GmActionNames.RequestCheck, GmActionNames.StartCombat, GmActionNames.AwardXp, GmActionNames.Rest,
            GmActionNames.GiveItem, GmActionNames.TakeItem, GmActionNames.GiveMoney, GmActionNames.TakeMoney], name => Assert.Contains(name, types));
    }

    [Theory]
    [InlineData("XP")]
    [InlineData("XP (trail reward)")]
    [InlineData("Award: 25 XP (Toby's trail found)")]
    [InlineData("Points d'expérience")]
    [InlineData("gold")]
    [InlineData("Pièces d'or")]
    [InlineData("silver coins")]
    [InlineData("argent")]
    [InlineData("Dix pièces d'argent")]
    [InlineData("10 d'argent")]
    [InlineData("ten silver coins")]
    [InlineData("A few gold pieces")]
    public void ExperienceAndMoney_AreNotItems(string name) =>
        Assert.NotNull(Hero(false).Validate(Action(GmActionNames.GiveItem, new { item = name, quantity = 25 })));

    [Theory]
    [InlineData("Gold Ring")]
    [InlineData("Dix anneaux d'argent")]
    [InlineData("Bourse de pièces anciennes")]
    public void AnItemMadeOfGold_IsAnItem(string name) =>
        Assert.Null(Hero(false).Validate(Action(GmActionNames.GiveItem, new { item = name, quantity = 1 })));

    /// <summary>What is left of a quest's reward once an advance is taken off is paid to the coin (<c>QuestAdvance</c>).</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(70)]
    [InlineData(800)]
    [InlineData(1234)]
    public void APayment_GivesItsAmount(long amount)
    {
        var payment = Rules.Trade!.Payment(amount);
        Assert.Equal(amount, Rules.Trade.MoneyGained(payment));
        Assert.Null(Rules.ValidateReward(payment));
        Assert.Null(Rules.Trade.MoneyGained(Rules.Trade.MoneyAction(amount, gain: false)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void AQuantityBelowOne_IsRefused(int quantity)
    {
        var hero = Hero(false);
        hero.Apply(Action(GmActionNames.GiveItem, new { item = "Old Key", quantity = 2 }));
        Assert.NotNull(hero.Validate(Action(GmActionNames.GiveItem, new { item = "Old Key", quantity })));
        Assert.NotNull(hero.Validate(Action(GmActionNames.TakeItem, new { item = "Old Key", quantity })));
        Assert.Null(hero.Validate(Action(GmActionNames.TakeItem, new { item = "old key", quantity = 2 })));
        Assert.NotNull(hero.Validate(Action(GmActionNames.TakeItem, new { item = "old key", quantity = 3 })));
    }

    /// <summary>"Rations (x3)" adds three rations to those carried, not a new item; a place keeps the count it was left with.</summary>
    [Fact]
    public void ACountInTheNameOfAnItem_IsAQuantity()
    {
        var hero = Hero(false);
        var item = CommonItem.English;
        var counted = $"{item} (x3)";
        hero.Receive(item, 1);
        int had = Enumerable.Range(1, 200).Last(n => hero.CanRelease(item, n) is null);
        int names = hero.CarriedItems.Count;

        var given = Assert.IsType<GmActionApplied>(hero.Apply(Action(GmActionNames.GiveItem, new { item = counted, quantity = 1 })));
        var gained = Assert.Single(given.ItemsGained);
        Assert.Equal((CommonItem.English, 3), (gained.Name.English, gained.Quantity));
        Assert.Equal((counted, 1), (gained.Told!.Name.English, gained.Told.Quantity));
        Assert.Equal(names, hero.CarriedItems.Count);
        Assert.Null(hero.CanRelease(item, had + 3));
        Assert.NotNull(hero.CanRelease(item, had + 4));

        // Given up and taken back under that name: the same three.
        Assert.Equal(counted, hero.Release(counted, 1).English);
        Assert.NotNull(hero.CanRelease(item, had + 1));
        hero.Receive(counted, 1);
        Assert.Null(hero.CanRelease(item, had + 3));
        Assert.NotNull(hero.CanRelease(item, had + 4));
    }

    /// <summary>A night begun by day ends in the morning, a short break after its hour (<see cref="GmActionApplied.UntilMorning"/>).</summary>
    [Fact]
    public void ANightsSleep_LastsUntilTheMorning_AShortBreakDoesNot()
    {
        var night = Assert.IsType<GmActionApplied>(Hero(hurt: false).Apply(RestAction(night: true)));
        Assert.True(night is { UntilMorning: true, Elapsed: 8 * 60 });
        Assert.False(Assert.IsType<GmActionApplied>(Hero(hurt: false).Apply(RestAction(night: false))).UntilMorning);
    }

    // ───── Rests announced by the player ─────

    [Fact]
    public void ARestNarratedWithoutTheAction_IsReported()
    {
        var party = PartyOf(Hero(hurt: true));
        GmIntent[] rest = [new("me reposer un moment", GmIntent.Rest)];

        Assert.NotNull(party.MissedIntent(rest, [], []));
        Assert.NotNull(party.MissedIntent(rest, [], ["ouvrir la porte"]));
        Assert.Null(party.MissedIntent(rest, [RestAction(night: false)], []));
        Assert.Null(party.MissedIntent(rest, [], ["me reposer un moment"]));
        // A fight interrupts it, and nothing to recover needs no rest.
        Assert.Null(party.MissedIntent(rest, [Fight()], []));
        Assert.Null(PartyOf(Hero(hurt: false)).MissedIntent(rest, [], []));
    }

    [Fact]
    public void ANightNarratedWithoutTheAction_IsReported_EvenInFullHealth()
    {
        var party = PartyOf(Hero(hurt: false));
        GmIntent[] night = [new("eat a meal", GmIntent.Other), new("make camp until dawn", GmIntent.Sleep)];

        Assert.NotNull(party.MissedIntent(night, [], []));
        Assert.Null(party.MissedIntent(night, [RestAction(night: true)], []));
        // Taken as a short break.
        Assert.NotNull(party.MissedIntent(night, [RestAction(night: false)], []));
    }

    /// <summary>Only the kind tells a rest: "lay the dead to rest" was taken for one in saved games.</summary>
    [Fact]
    public void WhatIsNotARest_IsNotReported()
    {
        var party = PartyOf(Hero(hurt: true));

        Assert.Null(party.MissedIntent([new("lay the dead to rest", GmIntent.Other), new("ask where he spends the night", GmIntent.Talk)], [], []));
        // Only a companion lies down: the party does not rest.
        Assert.Null(party.MissedIntent([new("dormir", GmIntent.Sleep, "Mira")], [], []));
    }

    // ───── Fights ─────

    [Fact]
    public void AFightAgainstTheCreatureOfAnNpc_CanNameThem()
    {
        var creature = Creature;
        var named = Assert.Single(Rules.NameFoe(Fight(), creature, "Varek")!);
        Assert.Equal("Varek", named.GetText(FoeGroups.Name));
        Assert.Null(Hero(false).Validate(named));

        var split = Rules.NameFoe(Fight(3), creature, "Varek")!;
        Assert.Equal([1, 2], split.Select(a => a.GetInt(FoeGroups.Count)!.Value));
        Assert.Equal(["Varek", null], split.Select(a => a.GetText(FoeGroups.Name)));

        Assert.Null(Rules.NameFoe(Fight(), Rules.Creatures[^1], "Varek"));
        Assert.Null(Rules.NameFoe(Fight(1, "Hugo"), creature, "Varek"));
        Assert.Null(Rules.NameFoe(Action(GmActionNames.AwardXp, new { amount = 10, reason = "x" }), creature, "Varek"));
    }

    [Theory]
    [InlineData(GameDifficulty.Standard, 3)]
    [InlineData(GameDifficulty.Easier, 2)]
    [InlineData(GameDifficulty.Harder, 4)]
    public void TheDifficultyOption_ChangesTheNumberOfFoes(GameDifficulty difficulty, int expected)
    {
        var party = PartyOf(Hero(false));
        party.Configure(new GameOptions { Difficulty = difficulty });
        Assert.Equal(expected, party.StartEncounter([Fight(3)], new SeededRandomSource(1)).View.Participants.Count(p => !p.IsPlayer));
        Assert.Single(party.StartEncounter([Fight(1, "Varek")], new SeededRandomSource(1)).View.Participants, p => !p.IsPlayer);
    }

    // ───── Characters ─────

    [Theory]
    [InlineData("Élise d'Arc")]
    [InlineData("Ёлка")]
    [InlineData("李")]
    [InlineData("…")]
    public void ACreatedCharacter_IsSaved_UnderAnIdOfItsOwn(string name)
    {
        var documents = new MemoryDocumentStore();
        var store = Rules.Characters(documents);
        var answers = AutoChoices.Answer(store.Creator!.Next)!;
        answers[0] = [name];

        var (first, second) = (store.Creator.Create(answers), store.Creator.Create(answers));

        Assert.NotEqual(first.Id, second.Id);
        Assert.All([first.Id, second.Id], id => Assert.True(DocumentIds.IsValid(id), id));
        Assert.Equal(name, store.Load(second.Id).Name);
        Assert.Equal(name, store.Load(name.ToUpperInvariant()).Name);
        Assert.Equal([first.Id, second.Id], store.List().Where(c => !c.Pregenerated).Select(c => c.Id).Order());
        Assert.Throws<LocalizedException>(() => store.Load("nobody"));
    }

    /// <summary>A player who keeps whatever is proposed gets a character: no suggestion is refused, whichever world they come from.</summary>
    [Theory]
    [InlineData("native", null)]
    [InlineData("isekai", "reincarnated")]
    [InlineData("isekai", "transported")]
    [InlineData("isekai", "summoned")]
    public void EverySuggestionOfTheCreation_IsAccepted(string world, string? way)
    {
        var creator = Rules.Characters(new MemoryDocumentStore()).Creator!;
        var answers = new List<IReadOnlyList<string>>();
        while (creator.Next(answers) is { Question: { } question })
        {
            Assert.True(answers.Count < 200, "The creation never ends.");
            Assert.All(question.Suggestions, s => Assert.Null(creator.Next([.. answers, [s.French]]).Error));
            Assert.All(question.Suggestions, s => Assert.Null(creator.Next([.. answers, [s.English]]).Error));
            var origin = question.Options.FirstOrDefault(o => o.Id == world || o.Id == way)?.Id;
            var proposed = question.Suggested
                ?? (origin ?? question.Default ?? question.Suggestions.FirstOrDefault()?.English) switch { { } one => [one], null => null };
            if (question.Kind is CreationInputKind.Text)
                Assert.NotNull(proposed);
            if (proposed is not null)
            {
                Assert.Null(creator.Next([.. answers, proposed]).Error);
                answers.Add(proposed);
                continue;
            }
            // Nothing proposed: the first options the rules accept.
            answers.Add(Enumerable.Range(0, question.Options.Count)
                .Select(n => (IReadOnlyList<string>)[.. question.Options.Skip(n).Take(question.Count).Select(o => o.Id)])
                .First(a => creator.Next([.. answers, a]).Error is null));
        }
        Assert.NotNull(creator.Create(answers));
    }

    [Fact]
    public void AnUnfinishedCreation_CreatesNothing()
    {
        var documents = new MemoryDocumentStore();
        var creator = Rules.Characters(documents).Creator!;
        Assert.NotNull(creator.Next([]).Question);
        Assert.NotNull(creator.Next([["Anna"], ["no such option"]]).Error);
        Assert.Throws<LocalizedException>(() => creator.Create([["Anna"]]));
        Assert.Empty(documents.List(Collections.Characters));
    }

    [Fact]
    public void EveryPregeneratedCharacter_SurvivesItsSave_AndHasACompanion()
    {
        var store = Rules.Characters(new MemoryDocumentStore());
        Assert.All(store.List(), summary =>
        {
            Assert.True(summary.Pregenerated);
            var character = store.Load(summary.Id);
            var again = Rules.LoadCharacter(JsonDocument.Parse(character.Save().GetRawText()).RootElement);
            Assert.Equal(character.Describe()[Language.French], again.Describe()[Language.French]);
            Assert.All(store.SuggestedCompanions(summary.Id), id => Assert.NotEqual(summary.Id, store.Load(id).Name));
        });
    }

    // ───── Practice fights ─────

    /// <summary>A fight tried outside any game, in every way the system has, kept between two commands as in a save.</summary>
    [Fact]
    public void APracticeFight_IsPlayedToItsEnd_InEveryMode()
    {
        var hero = Hero(false);
        var before = hero.Save().GetRawText();
        foreach (var mode in PracticeFight.Modes(Rules).Select(m => (string?)m.Id).Append(null))
        {
            var fight = PracticeFight.Start(Rules, new PracticeSetup([new("anyone", hero.Save())], [], [Foe()], mode, Rested: true), Language.English, seed: 3);
            Assert.NotEmpty(fight.State.Lines);
            for (int turn = 0; !fight.IsOver; turn++)
            {
                Assert.True(turn < 300, $"{mode ?? "ordinary"}: the fight never ends.");
                var saved = JsonSerializer.Serialize(fight.State, GameRepository.JsonOptions);
                fight = PracticeFight.Resume(Rules, JsonSerializer.Deserialize<PracticeState>(saved, GameRepository.JsonOptions)!);
                fight.Act(fight.Encounter!.AutoCommand!);
            }
            Assert.True(fight.Encounter!.IsOver);
            Assert.Throws<LocalizedException>(() => fight.Act("auto"));
            Assert.Null(PracticeFight.Resume(Rules, fight.State).Encounter);
        }
        Assert.Equal(before, hero.Save().GetRawText());
    }

    [Fact]
    public void APracticeFight_NeedsTwoSides_AndNobodyTwice()
    {
        var someone = new PracticeMember("a", Hero(false).Save());
        void Refused(PracticeSetup setup) => Assert.Throws<LocalizedException>(() => PracticeFight.Start(Rules, setup, Language.English, 1));
        Refused(new([], [], [Foe()]));
        Refused(new([someone], [], []));
        Refused(new([someone, someone], [], [Foe()]));
        Refused(new([someone], [], [Foe(0)]));
        Refused(new([someone], [], [Foe(PracticeFight.MaxFoes + 1)]));
        Refused(new([someone], [], [new AdventureFoe("no-such-creature")]));
        Refused(new([someone], [], [Foe()], Option: "no-such-mode"));
        Refused(new([someone], [], [Foe()], Terrain: "no-such-land"));
    }

    // ───── Content ─────

    /// <summary>Content is checked when loaded: reading the lists is the test.</summary>
    [Fact]
    public void TheShippedContent_IsValid()
    {
        Assert.NotEmpty(Rules.Worlds);
        Assert.NotEmpty(Rules.Adventures);
        Assert.All(Rules.Campaigns, c => Assert.NotEmpty(c.Id));
        Assert.All(Rules.Creatures, id => Assert.Null(Rules.ValidateFoe(new AdventureFoe(id))));
    }

    // ───── Pictures ─────

    private string PicturesFolder()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Rpg.slnx")))
            directory = directory.Parent;
        var project = Rules.GetType().Assembly.GetName().Name!;
        return Directory.EnumerateDirectories(Path.Combine(directory!.FullName, "systems")).Select(s => Path.Combine(s, "src", project, "wwwroot", "portraits")).Single(Directory.Exists);
    }

    /// <summary>A prompt without its picture is a broken image in the page; a picture without its prompt is never shown.</summary>
    [Fact]
    public void ThePictures_AreThoseTheirPromptsAnnounce()
    {
        var folder = PicturesFolder();
        var drawn = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/'));
        Assert.Equal(Rules.Pictures.Files.Order(StringComparer.Ordinal), drawn.Order(StringComparer.Ordinal));
    }

    /// <summary>Content added without its portraits: write their prompts (pictures/prompts.json), then run tools/pictures.py.</summary>
    [Fact]
    public void EveryNamedCharacterOfTheContent_HasTheirPortrait()
    {
        var written = Rules.Worlds.SelectMany(w => w.Npcs.Select(n => $"npcs/{w.Id}/{n.Id}.webp"))
            .Concat(Rules.Campaigns.SelectMany(c => c.Npcs.Select(n => $"npcs/{c.Id}/{n.Id}.webp")))
            .Concat(Rules.Adventures.SelectMany(a => a.Npcs.Select(n => $"npcs/{a.Id}/{n.Id}.webp")));
        Assert.Equal(written.Order(StringComparer.Ordinal), Rules.Pictures.Files.Where(f => f.StartsWith("npcs/", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    /// <summary>The ready-made characters come with their portrait, light enough for the assembly the page downloads.</summary>
    [Fact]
    public void EveryPregeneratedCharacter_HasTheirPortrait()
    {
        var characters = Rules.Characters(new MemoryDocumentStore());
        var shipped = characters.List().Where(c => c.Pregenerated).ToList();
        Assert.NotEmpty(shipped);
        Assert.All(shipped, c =>
        {
            var portrait = characters.ShippedPortrait(c.Id);
            Assert.True(portrait is not null, c.Id);
            Assert.Equal(portrait.MediaType, Rpg.AI.ImageProviders.MediaType(portrait.Bytes));
            Assert.InRange(portrait.Bytes.Length, 10_000, 120_000);
        });
        Assert.Null(characters.ShippedPortrait("somebody-else"));
    }

    [Fact]
    public void InAFight_TheCreaturesShowThePictureOfTheirKind_NotTheHeroes()
    {
        var encounter = PartyOf(Hero(false)).StartEncounter([Fight()], new SeededRandomSource(3));
        var folder = $"_content/{Rules.GetType().Assembly.GetName().Name}/portraits/";
        Assert.All(encounter.View.Participants, p => Assert.Equal(p.IsPlayer, p.Picture is null));
        Assert.All(encounter.View.Participants.Where(p => !p.IsPlayer), p => Assert.True(File.Exists(Path.Combine(PicturesFolder(), p.Picture![folder.Length..])), p.Picture));
    }

    // ───── Quests of a free game ─────

    private async Task<(AutoPlayStop Stop, GameEngine Engine)> Walk(GameSession session, int quests = 1)
    {
        var games = new GameRepository(new MemoryDocumentStore());
        games.Save(session);
        // Without the fights: what is tested is the way in and out of the quests. Loaded from its save again after each step.
        var gm = new WalkthroughGameMaster { Fights = false };
        var recorder = new AutoPlayRecorder(new AutoPlayReport { GameId = session.Id, Language = session.Language });
        var recorded = recorder.Record(gm, "gm");
        GameEngine Load() => gm.Engine = new GameEngine(games.Find(session.Id), Rules, recorded, options: new GameEngineOptions { RewriteQuests = false });
        var player = new AutoPlayer(Load, games.Save, new SuggestionPolicy(4), recorder, new AutoPlayerOptions { MaxConsecutiveFailures = 1, MaxInputs = 160, Quests = quests });
        var stop = await player.RunAsync();
        Assert.True(stop.Reason == AutoPlayStopReason.Completed, AutoPlayReportWriter.Markdown(recorder.Report, gm.Engine!.Session));
        return (stop, Load());
    }

    /// <summary>Nobody wrote the world: the quests are set in the village the GM invented, and a save made in the middle of one is read again.</summary>
    [Theory]
    [InlineData(Language.French)]
    [InlineData(Language.English)]
    public async Task AGameWithoutAWorld_HasQuests_InTheVillageTheGmInvented(Language language)
    {
        var session = GameSession.Create("free", "Free", Rules, Hero(false), language, 4);
        // The game opens in an inn: the village is only named.
        Assert.IsType<GmActionApplied>(WorldActions.Apply(Action(WorldActions.ChangeLocation, new { location = "Le Coq rouge", description = "Une auberge.", settlement = "Aubeval" }), session.World));

        var (_, engine) = await Walk(session, quests: 2);

        Assert.Equal(2, engine.QuestsCompleted);
        Assert.NotEmpty(engine.QuestOffers);
        var first = engine.Session.Setting!.FindAdventure(engine.Session.Quests.Taken[0])!;
        Assert.Equal(PlayedWorld.Unwritten, first.World);
        Assert.Contains("Aubeval", first.Summary[language] + first.Hook[language] + first.Background[language]);

        // Reloaded in the middle of a quest, its places are still those of the game.
        var option = engine.ProgressOptions[0];
        await engine.ForceProgressAsync(option.Id);
        var again = new GameEngine(GameRepository.Deserialize(GameRepository.Serialize(engine.Session)), Rules, new WalkthroughGameMaster());
        Assert.Equal(engine.Adventure!.Scenes.Select(s => s.Location?.Name[language]), again.Adventure!.Scenes.Select(s => s.Location?.Name[language]));
        Assert.Contains(again.Adventure.Scenes, s => s.Place is not null && s.Location is not null);
    }

    /// <summary>The GM's own answer is enough: it names the village, and the quests are there at the end of the turn.</summary>
    [Fact]
    public async Task TheVillageNamedByTheGm_BringsItsQuests()
    {
        var session = GameSession.Create("free", "Free", Rules, Hero(false), Language.English, 4);
        var provider = new Rpg.AI.ScriptedProvider([JsonSerializer.Serialize(new
        {
            narration = "Rain drums on the roof of the Red Cock.",
            actions = new[] { new { type = WorldActions.ChangeLocation, location = "The Red Cock", description = "An inn.", settlement = "Dawnvale" } },
        })]);
        var engine = new GameEngine(session, Rules, provider, options: new GameEngineOptions { WriteIntroduction = false });
        await engine.StartAsync();
        Assert.Equal("The Red Cock", session.World.CurrentLocation!.Name);
        Assert.NotEmpty(engine.QuestOffers);
        Assert.All(engine.QuestOffers, q => Assert.Contains("Dawnvale", q.Summary.English + q.Hook.English + q.Background.English));
        // Whoever asks is described with the offer: the GM would otherwise make up who they are.
        var reminder = QuestPrompts.Reminder(Language.English, "Dawnvale", engine.QuestOffers);
        Assert.All(engine.QuestOffers, q => Assert.Contains(q.Npcs, n => reminder.Contains($"({n.Name.English}: {n.Description.English})")));
    }

    /// <summary>The adventure the game was created for is over: the player is free, with quests where they are.</summary>
    [Fact]
    public async Task AfterAWrittenAdventure_TheGameGoesOnWithQuests()
    {
        var (adventure, world) = Rules.Adventures.Select(a => (a, World: Rules.Worlds.FirstOrDefault(w => w.Id == a.World)))
            .First(a => a.World is not null && a.a.Scenes[^1] is { IsFinal: true, Fails: false, Place: { } place } && InSettlement(a.World, place));
        var session = GameSession.Create("written", "Written", Rules, Hero(false), Language.English, 4, setting: new GameSetting { World = world, Adventures = [adventure] }, adventure: adventure);

        var (_, engine) = await Walk(session);

        Assert.Equal([adventure.Id], engine.Session.CompletedAdventures);
        Assert.Empty(engine.Session.Quests.Taken);
        Assert.Null(engine.Session.Adventure);
        Assert.NotEmpty(engine.QuestOffers);
        Assert.DoesNotContain(engine.QuestOffers, q => q.Id == adventure.Id);

        static bool InSettlement(WorldDefinition world, string place)
        {
            for (var at = world.Locations.FirstOrDefault(l => l.Id == place); at is not null; at = world.Locations.FirstOrDefault(l => l.Id == at.Parent))
                if (at.Kind == LocationKind.Settlement)
                    return true;
            return false;
        }
    }

    // ───── Quests the author model writes for one game ─────

    private static string Answer(string narration, string scene) => JsonSerializer.Serialize(new { narration, scene, actions = Array.Empty<object>() });

    private static readonly string Brief = JsonSerializer.Serialize(new
    {
        title = "The Bell Under the Lake",
        giver = new { name = "Oda Fenn", description = "A ferrywoman with a rope-burnt voice, who counts everything twice." },
        place = new { name = "The Drowned Chapel", description = "A steeple that comes out of the lake when the water is low." },
        truth = "The bell rings because Tam Fenn, her brother, hides there with what he stole.",
        objective = "Find out who rings the bell of the Drowned Chapel.",
        summary = "Oda Fenn wants to know who rings the bell of the Drowned Chapel at night. Nobody dares to row there.",
    });

    private object PlanOf(string objectivePlace = "The Drowned Chapel", string skill = "")
    {
        var rules = Rules.Quests!.Tailored!;
        skill = skill.Length > 0 ? skill : rules.Skills[0].English;
        object Try(bool avoids) => new { action = "Listening at the water's edge", skill, difficulty = "medium", success = "someone is up there", failure = "only the wind", avoidsFight = avoids };
        object none = new { foe = "-", followers = "-", who = "", leader = "", avoid = "" };
        return new
        {
            background = "Tam Fenn rings the bell to keep people away from {what} he stole.",
            people = new[] { new { name = "Tam Fenn", description = "A thin man, always wet.", attitude = "hostile", secret = "He owes money to the boatmen." } },
            hook = "Oda Fenn unties her boat.",
            opening = new { title = "The Ferry", goal = "Hear Oda Fenn out.", notes = "She tells of the bell", checks = new[] { Try(false) } },
            scenes = new object[]
            {
                new { title = "The Shore", goal = "Find a boat.", place = "The Reed Bank", placeDescription = "Reeds and mud.", notes = "A boat is missing.", people = Array.Empty<string>(), checks = new[] { Try(false) }, clue = "Fresh footprints.", fight = none },
                new { title = "The Steeple", goal = "Learn who rings.", place = objectivePlace, placeDescription = "Green stones.", notes = "Tam Fenn is there with his friends.", people = new[] { "Tam Fenn" }, checks = new[] { Try(true) }, clue = "",
                    fight = new { foe = rules.Foes([1])[0].Name.English, followers = "-", who = "The bell ringers", leader = "Tam Fenn", avoid = "talk of his sister" } },
            },
            ending = new { title = "Back Ashore", notes = "Oda Fenn listens.", question = "Does Oda learn that it was her brother?", one = "Tell her", two = "Keep it quiet" },
        };
    }

    private async Task<(GameEngine Engine, Rpg.AI.ScriptedProvider Gm, Rpg.AI.ScriptedProvider Author, TurnOutcome Outcome)> AskForAQuest(bool settlement, IEnumerable<string> author, params string[] more)
    {
        var session = GameSession.Create("free", "Free", Rules, Hero(false), Language.English, 4);
        session.World.CurrentLocationId = null;
        Assert.IsType<GmActionApplied>(WorldActions.Apply(settlement
            ? Action(WorldActions.ChangeLocation, new { location = "The Red Cock", description = "An inn.", settlement = "Dawnvale" })
            : Action(WorldActions.ChangeLocation, new { location = "The Old Camp", description = "Ashes and stones." }), session.World));
        var gm = new Rpg.AI.ScriptedProvider([Answer("The evening falls.", QuestPrompts.FreeLabel.English),
            Answer("Heads turn at the word.", QuestPrompts.AskLabel.English), Answer("Oda Fenn comes to you and tells of the bell.", QuestPrompts.FreeLabel.English), .. more]);
        var writer = new Rpg.AI.ScriptedProvider(author);
        var engine = new GameEngine(session, Rules, new Rpg.AI.ModelSet(gm, author: writer), new GameEngineOptions { WriteIntroduction = false, RewriteQuests = false, WriteQuests = true });
        await engine.StartAsync();
        var outcome = await engine.PlayAsync("I ask about the bell I heard over the lake.");
        return (engine, gm, writer, outcome);
    }

    /// <summary>None of the quests offered is what the player is after, or there is none (a camp): one is written, offered, saved, accepted and played to its end.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenNoQuestSuits_OneIsWritten_AndPlayedToItsEnd(bool settlement)
    {
        var (engine, gm, author, _) = await AskForAQuest(settlement, [Brief, JsonSerializer.Serialize(PlanOf())]);

        Assert.Equal(settlement, engine.QuestOffers.Count > 1);
        var offer = engine.QuestOffers[0];
        Assert.Equal("The Bell Under the Lake", offer.Title.English);
        Assert.Contains("last words: \"I ask about the bell I heard over the lake.\"", author.Requests[0].Messages[^1].Content);
        Assert.Contains("Oda Fenn", gm.Requests[^1].Messages[^1].Content);
        // The truth is the author's until the player accepts, and one quest at a time is asked for.
        Assert.DoesNotContain("hides there", string.Concat(gm.Requests[^1].Messages.Select(m => m.Content)));
        Assert.DoesNotContain(QuestPrompts.AskLabel.English, gm.Requests[^1].JsonSchema!.Schema.GetRawText());

        var saved = GameRepository.Deserialize(GameRepository.Serialize(engine.Session));
        var walker = new WalkthroughGameMaster { Fights = false };
        var again = walker.Engine = new GameEngine(saved, Rules, new Rpg.AI.ModelSet(walker, author: author), new GameEngineOptions { WriteIntroduction = false, RewriteQuests = false, WriteQuests = true });
        await again.ForceProgressAsync(again.ProgressOptions[0].Id);
        Assert.Contains("hides there", author.Requests[1].Messages[^1].Content);

        var quest = again.Adventure!;
        Assert.Equal((offer.Id, offer.Title, offer.Summary, offer.Quest), (quest.Id, quest.Title, quest.Summary, quest.Quest));
        Assert.Equal(["start", "step1", "step2", "end"], quest.Scenes.Select(s => s.Id));
        Assert.Contains("from what he stole", quest.Background.English);
        Assert.Contains("Does Oda learn", quest.Scenes[^1].Notes.English);
        Assert.Equal(3, quest.Scenes[^1].PlannedRewards.Count);
        var fight = Assert.Single(quest.Scenes[2].Encounters);
        Assert.Equal("Tam Fenn", quest.FindNpc(fight.Foes[0].Npc!)!.Name.English);
        // The end stays closed until the objective is reached, by a reward of its own beside the fight's.
        Assert.Equal(2, quest.Scenes[2].PlannedRewards.Count);
        Assert.True(quest.Scenes[2].PlannedRewards[0].Achieves);
        Assert.Equal("Find out who rings the bell of the Drowned Chapel", Assert.Single(quest.Tasks).Title.English);
        Assert.NotNull(Assert.Single(quest.Scenes[2].Exits).Needs);

        for (int i = 0; i < 40 && again.QuestsCompleted == 0; i++)
        {
            while (saved.PendingRolls.Count > 0)
                await again.RollAsync();
            if (again.QuestsCompleted == 0)
                await again.PlayAsync(saved.Suggestions.FirstOrDefault() ?? "I go on.");
        }
        Assert.Equal(1, again.QuestsCompleted);
        Assert.Empty(saved.Quests.Briefs);
        // Closed in the journal by the engine when the GM does not do it.
        Assert.Equal(Rpg.Game.World.QuestStatus.Completed, saved.World.Quests.Single(q => q.Title == "The Bell Under the Lake").Status);
    }

    [Fact]
    public async Task ABadBrief_IsSentBack_AndNothingIsOffered_WhenItNeverHolds()
    {
        var bad = Brief.Replace("Nobody dares", "She pays 50 coins. Nobody dares");
        var (engine, _, author, outcome) = await AskForAQuest(true, [bad, Brief]);
        Assert.Contains("summary: no figure", author.Requests[1].Messages[^1].Content);
        Assert.Equal("The Bell Under the Lake", engine.QuestOffers[0].Title.English);
        Assert.DoesNotContain(outcome.Outputs, o => o.Kind == GameOutputKind.Warning);

        (engine, var gm, _, outcome) = await AskForAQuest(true, [bad, bad, bad]);
        Assert.DoesNotContain(engine.QuestOffers, q => q.Title.English == "The Bell Under the Lake");
        Assert.Contains(outcome.Outputs, o => o.Kind == GameOutputKind.Warning);
        // The GM is not called again: what it told stands.
        Assert.Equal(2, gm.Requests.Count);
    }

    /// <summary>Someone of another town asks for nothing here, and the author is told so at once; unless the story has just sent the player to them.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AGiverElsewhere_IsTakenOnlyWhenTheStorySendsThere(bool sent)
    {
        var session = GameSession.Create("free", "Free", Rules, Hero(false), Language.English, 4);
        session.World.CurrentLocationId = null;
        foreach (var action in new[] {
            Action(WorldActions.ChangeLocation, new { location = "The Long Pier", description = "Planks and nets.", settlement = "Marrowford" }),
            Action(WorldActions.CreateNpc, new { name = "Oda Fenn", description = "A ferrywoman.", attitude = "friendly" }),
            Action(WorldActions.ChangeLocation, new { location = "The Red Cock", description = "An inn.", settlement = "Dawnvale" }) })
            Assert.IsType<GmActionApplied>(WorldActions.Apply(action, session.World));
        var free = QuestPrompts.FreeLabel.English;
        var gm = new Rpg.AI.ScriptedProvider([Answer("The evening falls.", free), Answer(sent ? "\"See Oda Fenn, on the Long Pier.\"" : "Heads turn at the word.", QuestPrompts.AskLabel.English), Answer("They tell you more.", free)]);
        var author = new Rpg.AI.ScriptedProvider([Brief, Brief.Replace("Oda Fenn", "Ilse Marn")]);
        var engine = new GameEngine(session, Rules, new Rpg.AI.ModelSet(gm, author: author), new GameEngineOptions { WriteIntroduction = false, RewriteQuests = false, WriteQuests = true });
        await engine.StartAsync();
        await engine.PlayAsync("I ask about the bell I heard over the lake.");

        Assert.Equal(sent ? 1 : 2, author.Requests.Count);
        Assert.Equal(!sent, author.Requests[0].Messages[^1].Content.Contains("too far away to ask for anything here: Oda Fenn."));
        Assert.Contains(sent ? "Oda Fenn wants" : "Ilse Marn wants", engine.QuestOffers[0].Summary.English);
        Assert.Equal(sent, gm.Requests[^1].Messages.Any(m => m.Content.Contains("whoever asks is at \"The Long Pier\", not here")));
        if (sent)
            Assert.Equal(session.World.Locations.Single(p => p.Name == "The Long Pier").Id, engine.QuestOffers[0].Scenes[0].Place);
    }

    /// <summary>The GM does not ask for it: the player may, once they have said something. Nobody already in a quest on offer gives it.</summary>
    [Fact]
    public async Task ThePlayerMayAskForAQuestThemselves()
    {
        var session = GameSession.Create("free", "Free", Rules, Hero(false), Language.English, 4);
        Assert.IsType<GmActionApplied>(WorldActions.Apply(Action(WorldActions.ChangeLocation, new { location = "The Red Cock", description = "An inn.", settlement = "Dawnvale" }), session.World));
        var free = QuestPrompts.FreeLabel.English;
        var gm = new Rpg.AI.ScriptedProvider([Answer("The evening falls.", free), Answer("Heads turn.", free), Answer("Oda Fenn comes to you.", free)]);
        var author = new Rpg.AI.ScriptedProvider([]);
        var engine = new GameEngine(session, Rules, new Rpg.AI.ModelSet(gm, author: author), new GameEngineOptions { WriteIntroduction = false, RewriteQuests = false, WriteQuests = true });
        await engine.StartAsync();
        Assert.Equal(engine.QuestOffers.Count, engine.ProgressOptions.Count);
        await engine.PlayAsync("I ask about the bell I heard over the lake.");
        var taken = engine.QuestOffers[0].Npcs[0].Name.English;

        author = new Rpg.AI.ScriptedProvider([Brief.Replace("Oda Fenn", taken), Brief]);
        engine = new GameEngine(session, Rules, new Rpg.AI.ModelSet(gm, author: author), new GameEngineOptions { WriteIntroduction = false, RewriteQuests = false, WriteQuests = true });
        await engine.ForceProgressAsync(engine.ProgressOptions[^1].Id);

        Assert.Contains("already has a part in another quest", author.Requests[1].Messages[^1].Content);
        Assert.Equal("The Bell Under the Lake", engine.QuestOffers[0].Title.English);
        Assert.Equal(engine.QuestOffers.Count, engine.ProgressOptions.Count);
        // It alone is on the GM's mind when it is offered.
        Assert.DoesNotContain(engine.QuestOffers[1].Title.English, gm.Requests[^1].Messages[^1].Content);
    }

    // ───── A goal the player sets their own character ─────

    private static readonly string Goal = JsonSerializer.Serialize(new
    {
        goal = "find my brother",
        firstStep = false,
        place = new { name = "The Drowned Chapel", description = "A steeple that comes out of the lake when the water is low." },
        truth = "Tam hides there, because he saw who sinks the boats.",
        title = "The Brother's Trail",
        objective = "Find Tam at the Drowned Chapel.",
        lead = "A boatman wears Tam's scarf. Ask him where he found it.",
        assumes = new[] { "The character's brother is called Tam.", "They have not seen each other for two winters." },
    });

    private async Task<(GameEngine Engine, Rpg.AI.ScriptedProvider Gm, Rpg.AI.ScriptedProvider Author)> InFreePlay(Language language, bool settlement, IEnumerable<string> author, params string[] more)
    {
        var session = GameSession.Create("free", "Free", Rules, Hero(false), language, 4);
        session.World.CurrentLocationId = null;
        Assert.IsType<GmActionApplied>(WorldActions.Apply(settlement
            ? Action(WorldActions.ChangeLocation, new { location = "The Red Cock", description = "An inn.", settlement = "Dawnvale" })
            : Action(WorldActions.ChangeLocation, new { location = "The Old Camp", description = "Ashes and stones." }), session.World));
        var (gm, writer) = (new Rpg.AI.ScriptedProvider([Answer("The evening falls.", QuestPrompts.FreeLabel[language]), .. more]), new Rpg.AI.ScriptedProvider(author));
        var engine = Writing(session, gm, writer);
        await engine.StartAsync();
        return (engine, gm, writer);
    }

    private GameEngine Writing(GameSession session, Rpg.AI.ILlmProvider gm, Rpg.AI.ILlmProvider author) =>
        new(session, Rules, new Rpg.AI.ModelSet(gm, author: author), new GameEngineOptions { WriteIntroduction = false, RewriteQuests = false, WriteQuests = true });

    /// <summary>Typed by the player or heard in the story, the goal is shown to them first; confirmed, it is played to its end with nobody asking nor paying, for the XP of a paid quest.</summary>
    [Theory]
    [InlineData(Language.English, true, false)]
    [InlineData(Language.French, false, false)]
    [InlineData(Language.English, false, true)]
    public async Task AGoalOfThePlayersOwn_IsConfirmed_ThenPlayedToItsEnd(Language language, bool settlement, bool heard)
    {
        var plan = JsonSerializer.Serialize(PlanOf()).Replace("\"checks\"", "\"people\":[],\"checks\"").Replace("Does Oda learn that it was her brother?", "Does Tam come home?");
        var (engine, gm, author) = await InFreePlay(language, settlement, heard ? ["""{ "whose": "character" }""", Goal, plan] : [Goal, plan], Answer("Your hand closes on the scarf.", QuestPrompts.AskLabel[language]));
        var session = engine.Session;
        int offers = engine.QuestOffers.Count;
        if (heard)
            await engine.PlayAsync("I want to find my brother.");
        else
            await engine.SetGoalAsync("Find my brother.");

        // The player reads it; the GM knows nothing of it, and nothing has begun.
        var brief = engine.PersonalGoal!;
        Assert.Equal(("The Brother's Trail", 2, offers), (brief.Title, brief.Goal!.Assumes.Count, engine.QuestOffers.Count));
        Assert.Contains("ind my brother.", author.Requests[^1].Messages[^1].Content);
        Assert.Equal(heard ? 2 : 1, gm.Requests.Count);
        Assert.Empty(session.World.Facts);

        var saved = GameRepository.Deserialize(GameRepository.Serialize(session));
        var walker = new WalkthroughGameMaster { Fights = false };
        var again = walker.Engine = Writing(saved, walker, author);
        await again.ForceProgressAsync(GameEngine.ConfirmGoal);

        Assert.Null(again.PersonalGoal);
        Assert.Contains("called Tam", author.Requests[^1].Messages[^1].Content);
        Assert.Equal(brief.Goal.Assumes, saved.World.Facts.Select(f => f.Text));
        var quest = again.Adventure!;
        Assert.Equal(("The Brother's Trail", brief.Summary, brief.Objective), (quest.Title[language], quest.Summary[language], quest.Quest!.Goal[language]));
        Assert.Equal(["start", "step1", "step2", "end"], quest.Scenes.Select(s => s.Id));
        Assert.Equal(saved.Quests.Taken, [quest.Id]);
        Assert.Contains("called Tam", quest.Background[language]);
        // It ends where the goal is reached.
        Assert.Equal("The Drowned Chapel", quest.Scenes[^1].Location!.Name[language]);
        Assert.Equal(3, quest.Scenes[^1].PlannedRewards.Count);
        Assert.Contains("Does Tam come home?", quest.Scenes[^1].Notes[language]);
        // Neither a giver nor money anywhere, in either language.
        Assert.Equal(["Tam Fenn"], quest.Npcs.Select(n => n.Name[language]));
        Assert.All(quest.Scenes.SelectMany(s => s.PlannedRewards).SelectMany(r => r.Grants), g => Assert.False(Rules.Trade?.MoneyGained(new GmAction(g.GetProperty("type").GetString()!, g)) > 0));
        Assert.Contains(GameMasterTold(saved), t => t.Contains(language.Pick("personne ne le lui demande", "nobody asks them for it")));

        for (int i = 0; i < 40 && again.QuestsCompleted == 0; i++)
        {
            while (saved.PendingRolls.Count > 0)
                await again.RollAsync();
            if (again.QuestsCompleted == 0)
                await again.PlayAsync(saved.Suggestions.FirstOrDefault() ?? "I go on.");
        }
        Assert.Equal(1, again.QuestsCompleted);
        Assert.True(again.MaySetGoal);
    }

    private static IEnumerable<string> GameMasterTold(GameSession session) =>
        session.Story.Chapters.SelectMany(c => c.Scenes).SelectMany(s => s.Transcript).Where(e => e.Role == Rpg.Game.Story.TranscriptRole.Engine).Select(e => e.Content);

    /// <summary>The player corrects what they read, as often as they like, or drops it: nothing of it stays.</summary>
    [Fact]
    public async Task AGoal_IsCorrected_OrDropped()
    {
        var sister = Goal.Replace("The Brother", "The Sister").Replace("Tam", "Ysa");
        var (engine, gm, author) = await InFreePlay(Language.English, true, [Goal, sister, "{}", "{}", "{}"]);
        Assert.True(engine.MaySetGoal);
        engine.Session.Suggestions.Add("Look around.");
        await engine.SetGoalAsync("Find my brother.");
        await engine.SetGoalAsync("She is my sister, and her name is Ysa.");

        Assert.Equal("The Sister's Trail", engine.PersonalGoal!.Title);
        var asked = author.Requests[1].Messages[^1].Content;
        Assert.Contains("The Brother's Trail", asked);
        Assert.Contains("She is my sister", asked);

        // A correction the author cannot write leaves the goal as it was.
        var failed = await engine.SetGoalAsync("Make it harder.");
        Assert.Contains(failed.Outputs, o => o.Kind == GameOutputKind.Warning);
        Assert.Equal("The Sister's Trail", engine.PersonalGoal!.Title);

        var offers = engine.QuestOffers.Count;
        await engine.ForceProgressAsync(GameEngine.DropGoal);
        // All of it out of the story: what the GM offered last still stands.
        Assert.Contains("Look around.", engine.Session.Suggestions);
        Assert.Null(engine.PersonalGoal);
        Assert.Null(engine.Adventure);
        Assert.Empty(engine.Session.World.Facts);
        Assert.Equal(offers, engine.QuestOffers.Count);
        Assert.Single(gm.Requests);
        await Assert.ThrowsAsync<LocalizedException>(() => engine.ForceProgressAsync(GameEngine.ConfirmGoal));
    }

    /// <summary>A figure or too much taken for granted is sent back; during a quest, no goal is set, and the one that waited comes back after it.</summary>
    [Fact]
    public async Task AGoal_IsChecked_AndWaitsForFreePlay()
    {
        var bad = Goal.Replace("two winters", "2 winters").Replace("\"assumes\":[", "\"assumes\":[" + string.Concat(Enumerable.Range(0, 5).Select(i => $"\"A memory {(char)('a' + i)}.\",")));
        var (engine, _, author) = await InFreePlay(Language.English, true, [bad, Goal]);
        await engine.SetGoalAsync("Find my brother.");
        var errors = author.Requests[1].Messages[^1].Content;
        Assert.Contains("assumes[6]: no figure", errors);
        Assert.Contains("assumes: 7 of them", errors);
        await Assert.ThrowsAsync<LocalizedException>(() => engine.SetGoalAsync("  "));

        var walker = new WalkthroughGameMaster { Fights = false };
        var again = walker.Engine = Writing(engine.Session, walker, new Rpg.AI.ScriptedProvider([]));
        Assert.Equal(GameEngine.ConfirmGoal, again.ProgressOptions[0].Id);
        await again.ForceProgressAsync(again.ProgressOptions.First(o => o.Id.StartsWith("quest:", StringComparison.Ordinal)).Id);
        Assert.NotNull(again.Adventure);
        Assert.Equal((false, null), (again.MaySetGoal, again.PersonalGoal));
        await Assert.ThrowsAsync<LocalizedException>(() => again.SetGoalAsync("Find my brother."));
        Assert.NotNull(again.Session.Quests.Goal);
    }

    /// <summary>A goal of the player's own is worth the XP of a paid quest, at any level: no reason to prefer the other.</summary>
    [Fact]
    public void AGoal_EarnsTheExperienceOfAPaidQuest()
    {
        foreach (var levels in new int[][] { [1], [3, 3], [5, 5, 5], [9], [20, 20] })
        {
            var values = Rules.Quests!.Values(Rules.Quests.Frames[0] with { Fights = [] }, levels, new Rpg.Core.Dice.SeededRandomSource(1));
            GmAction[] Grants(string slot) => [.. values[$"grants.{slot}"].AsArray().Select(g => JsonSerializer.SerializeToElement(g)).Select(g => new GmAction(g.GetProperty("type").GetString()!, g))];
            int Sum(IEnumerable<GmAction> grants) => grants.Sum(g => g.GetInt("amount") ?? 0);
            GmAction[] goal = [.. Grants("goal"), .. Grants("way")];
            Assert.All(goal, g => Assert.True(Rules.Trade!.MoneyGained(g) is null or 0));
            Assert.Equal(Sum(Grants("bounty").Where(g => Rules.Trade!.MoneyGained(g) is null or 0)), Sum(goal));
        }
    }

    private static string Opening(string narration, string scene, string quest) => JsonSerializer.Serialize(new
    {
        narration, scene, actions = new[] { new { type = WorldActions.UpdateQuest, title = quest, status = "active", note = "To be done." } },
    });

    private (GameEngine Engine, Rpg.AI.ScriptedProvider Gm, Rpg.AI.ScriptedProvider Author) InTheVillage(params string[] more)
    {
        var session = GameSession.Create("free", "Free", Rules, Hero(false), Language.English, 4);
        Assert.IsType<GmActionApplied>(WorldActions.Apply(Action(WorldActions.ChangeLocation, new { location = "The Red Cock", description = "An inn.", settlement = "Dawnvale" }), session.World));
        var (gm, author) = (new Rpg.AI.ScriptedProvider(more), new Rpg.AI.ScriptedProvider([Brief]));
        return (new GameEngine(session, Rules, new Rpg.AI.ModelSet(gm, author: author), new GameEngineOptions { WriteIntroduction = false, RewriteQuests = false, WriteQuests = true }), gm, author);
    }

    /// <summary>A quest the GM makes up is never in the journal: sent back once, it is dropped for a passing moment, or written by the author when it stands.</summary>
    [Theory]
    [InlineData("dropped")]
    [InlineData("asked")]
    [InlineData("kept")]
    public async Task AQuestTheGmMakesUp_IsNotOpened(string answer)
    {
        var (free, ask) = (QuestPrompts.FreeLabel.English, QuestPrompts.AskLabel.English);
        var made = Opening("The miller wants his cat back.", free, "The Miller's Cat");
        string[] offered = answer == "dropped" ? [] : [Answer("Oda Fenn comes to you and tells of the bell.", free)];
        var (engine, gm, author) = InTheVillage([Answer("The evening falls.", free), made,
            answer switch { "dropped" => Answer("The miller looks for his cat.", free), "asked" => Answer("Heads turn.", ask), _ => Opening("The miller will have his cat back.", free, "The Miller's Cat") }, .. offered]);
        await engine.StartAsync();
        await engine.PlayAsync("I ask the miller what is wrong.");

        Assert.Empty(engine.Session.World.Quests);
        var rejected = Assert.Single(engine.Session.Log.OfType<GmAnswerRejected>());
        Assert.Equal([GmAnswerRejected.QuestUnwritten], rejected.Nets);
        Assert.Contains(engine.QuestOffers[^1].Title.English, rejected.Errors[0]);
        Assert.Equal(answer == "dropped" ? 0 : 1, author.Requests.Count);
        Assert.Equal(answer != "dropped", engine.QuestOffers[0].Title.English == "The Bell Under the Lake");
        Assert.Equal(answer == "dropped" ? 3 : 4, gm.Requests.Count);
    }

    /// <summary>A quest on offer is written in the journal when it is taken, not when it is only told of.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AQuestOnOffer_OpensOnceAccepted(bool accepted)
    {
        var free = QuestPrompts.FreeLabel.English;
        var (engine, gm, _) = InTheVillage(Answer("The evening falls.", free));
        await engine.StartAsync();
        var quest = engine.QuestOffers[0];
        var opened = Opening("They tell you about it.", free, quest.Title.English);
        var again = new GameEngine(engine.Session, Rules, new Rpg.AI.ScriptedProvider(accepted
            ? [opened, Answer("You shake on it.", quest.Title.English), "They met.", "They met.", Answer("Off you go.", quest.Scenes[0].Title.English)] : [opened, opened]),
            options: new GameEngineOptions { WriteIntroduction = false, RewriteQuests = false });
        await again.PlayAsync(accepted ? "I accept." : "I will think about it.");

        Assert.Equal([GmAnswerRejected.QuestNotTaken], Assert.Single(engine.Session.Log.OfType<GmAnswerRejected>()).Nets);
        Assert.Equal(accepted ? quest.Id : null, again.Adventure?.Id);
        Assert.Equal(accepted ? 1 : 0, engine.Session.World.Quests.Count);
    }

    /// <summary>The whole never holds: the quest is played from its brief, with the same offer.</summary>
    [Fact]
    public async Task WhenTheWholeCannotBeWritten_TheBriefIsPlayed()
    {
        var elsewhere = JsonSerializer.Serialize(PlanOf(objectivePlace: "The Mill"));
        var (engine, _, author, _) = await AskForAQuest(true, [Brief, elsewhere, JsonSerializer.Serialize(PlanOf(skill: "Juggling")), "{}"],
            Answer("You shake on it.", "The Bell Under the Lake"), "They met.", "They met.", Answer("Oda Fenn unties her boat.", "Oda Fenn's Request"));
        var outcome = await engine.PlayAsync("I accept.");
        Assert.Contains("The Drowned Chapel", author.Requests[2].Messages[^1].Content);
        Assert.Contains("\"Juggling\" is not in the list", author.Requests[3].Messages[^1].Content);
        Assert.Contains(outcome.Outputs, o => o.Kind == GameOutputKind.Warning);
        Assert.Equal("The Bell Under the Lake", engine.Adventure!.Title.English);
        Assert.Equal(["start", "step1", "end"], engine.Adventure.Scenes.Select(s => s.Id));
    }

    /// <summary>A place named a little differently, an extra nobody listed, a full stop too many: the engine sets them right, writing it all again takes minutes.</summary>
    [Fact]
    public async Task ASlipInTheWhole_IsNotSentBack()
    {
        var plan = JsonSerializer.Serialize(PlanOf(objectivePlace: "Chapel of the Drowned Bell")).Replace("[\"Tam Fenn\"]", "[\"Tam Fenn\",\"A lookout\"]").Replace("The bell ringers", "The bell ringers.").Replace("Find a boat.", "").Replace("Hear Oda Fenn out.", "").Replace("She tells of the bell", "").Replace("Oda Fenn listens.", "").Replace("A boat is missing.", "A boat has been missing for 3 days.").Replace("\"only the wind\"", "\"\"").Replace("Keep it quiet", "Keep it quiet: " + new string('x', 180));
        var (engine, _, author, _) = await AskForAQuest(true, [Brief, plan], Answer("You shake on it.", "The Bell Under the Lake"), "They met.", "They met.", Answer("Oda Fenn unties her boat.", "The Ferry"));
        await engine.PlayAsync("I accept.");
        Assert.Equal(2, author.Requests.Count);
        var scene = engine.Adventure!.Scenes[2];
        Assert.Equal("The Drowned Chapel", scene.Location!.Name.English);
        Assert.Equal(["Learn what is asked, and where to begin.", "The Shore"], engine.Adventure.Scenes.Take(2).Select(s => s.Goal!.English));
        // What the brief says stands in for the notes of the two ends, and a check half written is left out.
        Assert.Contains("shows the way to \"The Drowned Chapel\"", engine.Adventure.Scenes[0].Notes.English);
        Assert.Contains("missing for three days", engine.Adventure.Scenes[1].Notes.English);
        Assert.Contains("listens to the character's account", engine.Adventure.Scenes[^1].Notes.English);
        Assert.All(engine.Adventure.Scenes, s => Assert.Empty(s.Checks));
        Assert.Equal("Fight: The bell ringers", scene.Encounters[0].Name!.English);
        // The foes are given by kind.
        var foes = Rules.Quests!.Tailored!.Foes([1]);
        Assert.All(foes.GroupBy(f => f.Kind.English), g => Assert.Contains($"- {g.Key}: {string.Join(", ", g.Select(f => f.Name.English))}", author.Requests[1].Messages[^1].Content));
        Assert.All(foes, f => Assert.All(Languages.All, l => Assert.NotEmpty(f.Kind[l])));
    }

    /// <summary>The GM names the reward and pays it by hand too, in the currency as its language writes it: it is given once.</summary>
    [Theory]
    [InlineData(Language.French)]
    [InlineData(Language.English)]
    public async Task ARewardAlsoPaidByHand_IsGivenOnce_InEitherLanguage(Language language)
    {
        var trade = Rules.Trade!;
        var session = GameSession.Create("free", "Free", Rules, Hero(false), language, 4);
        Assert.IsType<GmActionApplied>(WorldActions.Apply(Action(WorldActions.ChangeLocation, new { location = "Dawnvale", description = "A village.", settlement = "Dawnvale" }), session.World));
        var walker = new WalkthroughGameMaster();
        var engine = walker.Engine = new GameEngine(session, Rules, walker, options: new GameEngineOptions { WriteIntroduction = false, RewriteQuests = false });
        await engine.StartAsync();
        await engine.ForceProgressAsync(engine.ProgressOptions[0].Id);
        var end = engine.Adventure!.Scenes[^1];
        session.Adventure!.SceneId = end.Id;
        var bounty = end.PlannedRewards.First(r => r.Choice is null && r.Grants.Any(g => trade.MoneyGained(new GmAction(g.GetProperty("type").GetString()!, g)) > 0));
        var grant = bounty.Grants.Select(g => new GmAction(g.GetProperty("type").GetString()!, g)).First(g => trade.MoneyGained(g) > 0);
        long sum = trade.MoneyGained(grant)!.Value;
        // The currency as the GM's own schema writes it.
        var currencies = Rules.Actions(language).First(a => a.Type == grant.Type).Parameters.First(p => p.Name == "currency").Schema["enum"]!.AsArray().Select(c => c!.GetValue<string>());
        var currency = currencies.First(c => trade.MoneyGained(Action(grant.Type, new { amount = grant.GetInt("amount"), currency = c })) == sum);
        var paid = JsonSerializer.Serialize(new { narration = "The purse changes hands.", scene = end.Title[language], rewards = new[] { bounty.Label[language] },
            actions = new[] { new { type = grant.Type, amount = grant.GetInt("amount"), currency } } });
        engine = new GameEngine(session, Rules, new Rpg.AI.ScriptedProvider([paid, paid]), options: new GameEngineOptions { WriteIntroduction = false, RewriteQuests = false });

        int before = session.Log.Count;
        await engine.PlayAsync("I report back.");

        Assert.Equal(sum, session.Log.Skip(before).OfType<ActionApplied>().Sum(a => a.Action is { } done ? trade.MoneyGained(done) ?? 0 : 0));
    }

    /// <summary>The author takes someone of the world into the quest: they stay who they are, under either language's name, and the whole is not refused for it (Qwen4, 2026-12-30).</summary>
    [Theory]
    [InlineData(Language.English, true)]
    [InlineData(Language.French, true)]
    [InlineData(Language.French, false)]
    public void SomeoneOfTheWorld_PlaysTheirPartInAWrittenQuest(Language language, bool personal)
    {
        var world = Rules.Worlds.First(w => w.Npcs.Count > 0);
        var session = GameSession.Create("free", "Free", Rules, Hero(false), language, 4, setting: new GameSetting { World = world });
        Assert.IsType<GmActionApplied>(WorldActions.Apply(Action(WorldActions.ChangeLocation, new { location = "The Old Camp", description = "Ashes and stones." }), session.World));
        var here = session.World.CurrentLocationId!;
        var known = world.Npcs.First(n => n.Name.French.Length > 0);
        var name = known.Name[language];
        var brief = new QuestBrief("Title", personal ? "" : "Oda", personal ? "" : "A ferrywoman.", null, here, "Find Tam.", "A lead.", "The Drowned Chapel", "Stones.", "Truth.", here, [1], 7,
            personal ? new PersonalGoal("find my brother", "A lead.", ["Their brother is called Tam."], false) : null);
        var foe = Rules.Quests!.Tailored!.Foes([1])[0].Name[language];
        var plan = TailoredQuest.Outline(brief, language) with
        {
            People = [new(name, "Someone else entirely.", "hostile", "Saw Tam leave at night."), new("Tam Fenn", "A thin man.", "friendly", "")],
            Scenes = [new("Scene", "Goal", "The Drowned Chapel", "Stones", "Notes", [name, "Tam Fenn"], [], "", new("They", name, foe, "-", "words"))],
        };
        var quest = TailoredQuest.Make("quest-goal-1", brief, plan, Rules, PlayedWorld.Of(session), session.World)!;

        Assert.Contains(known.Id, quest.Scenes[1].Npcs);
        Assert.DoesNotContain(quest.Npcs, n => n.Name[language] == name);
        Assert.Contains(quest.Npcs, n => n.Name[language] == "Tam Fenn");
        Assert.Null(quest.Scenes[1].Encounters[0].Foes[0].Npc);
        Assert.Contains("Saw Tam leave at night.", quest.Background[language]);
    }

    /// <summary>The author may leave the order of the scenes to the player, or have one of them be enough: each is a task, with its fight and its reward.</summary>
    [Theory]
    [InlineData(TailoredQuest.AnyOrder)]
    [InlineData(TailoredQuest.OneWay)]
    [InlineData(TailoredQuest.InOrder)]
    public async Task AWrittenQuest_MayLeaveTheOrderToThePlayer(string course)
    {
        var plan = JsonSerializer.SerializeToNode(PlanOf())!.AsObject();
        plan["course"] = course;
        plan["scenes"]![0]!["task"] = "Search the shore.";
        // Going back to whoever pays is the ending: as a scene, and a task, it is left out.
        var back = plan["scenes"]![0]!.DeepClone();
        (back["title"], back["task"], back["place"], back["people"]) = ("Back to Oda Fenn", "Tell Oda Fenn", "The Red Cock", new System.Text.Json.Nodes.JsonArray("Oda Fenn"));
        plan["scenes"]!.AsArray().Add(back);
        var (engine, _, author, _) = await AskForAQuest(true, [Brief, plan.ToJsonString()]);
        // What the player asked for is still said when the whole is written, turns later.
        Assert.EndsWith("the lake.", engine.Session.Quests.Briefs.Values.Single().Wish);
        var saved = GameRepository.Deserialize(GameRepository.Serialize(engine.Session));
        var walker = new WalkthroughGameMaster { Fights = false };
        var again = walker.Engine = new GameEngine(saved, Rules, new Rpg.AI.ModelSet(walker, author: author), new GameEngineOptions { WriteIntroduction = false, RewriteQuests = false, WriteQuests = true });
        await again.ForceProgressAsync(again.ProgressOptions[0].Id);
        Assert.Contains("\"course\"", author.Requests[1].JsonSchema!.Schema.GetRawText());

        var quest = again.Adventure!;
        Assert.Equal(["start", "step1", "step2", "end"], quest.Scenes.Select(s => s.Id));
        if (course == TailoredQuest.InOrder)
            Assert.Single(quest.Tasks);
        else
        {
            // What the player reads: the author's words, or the scene's title.
            Assert.Equal(["Search the shore", "The Steeple"], quest.Tasks.Select(t => t.Title.English));
            Assert.All(quest.Tasks, t => Assert.Equal(course == TailoredQuest.OneWay, t.Choice is not null));
            Assert.Equal(["step1", "step2"], quest.Scenes[0].Exits.Select(e => e.Scene));
            Assert.Equal(["step1", "end"], quest.Scenes[2].Exits.Select(e => e.Scene));
        }

        for (int i = 0; i < 40 && again.QuestsCompleted == 0; i++)
        {
            while (saved.PendingRolls.Count > 0)
                await again.RollAsync();
            if (again.QuestsCompleted == 0)
                await again.PlayAsync(saved.Suggestions.FirstOrDefault() ?? "I go on.");
        }
        Assert.Equal(1, again.QuestsCompleted);
    }

    /// <summary>The objective is reached and the GM pays the bounty by hand one scene early, even when told not to: the last scene does not pay it again.</summary>
    [Fact]
    public async Task ABountyPaidByHandBeforeTheEnd_IsNotPaidAgain()
    {
        var trade = Rules.Trade!;
        var (engine, _, author, _) = await AskForAQuest(true, [Brief, JsonSerializer.Serialize(PlanOf())]);
        var session = GameRepository.Deserialize(GameRepository.Serialize(engine.Session));
        var walker = new WalkthroughGameMaster { Fights = false };
        var again = walker.Engine = new GameEngine(session, Rules, new Rpg.AI.ModelSet(walker, author: author), new GameEngineOptions { WriteIntroduction = false, RewriteQuests = false, WriteQuests = true });
        await again.ForceProgressAsync(again.ProgressOptions[0].Id);
        var quest = again.Adventure!;
        session.Adventure!.SceneId = quest.Scenes[^2].Id;
        long owed = QuestAdvance.Promised(quest, trade);
        var grant = quest.Scenes[^1].PlannedRewards.SelectMany(r => r.Grants).Select(g => new GmAction(g.GetProperty("type").GetString()!, g)).First(g => trade.MoneyGained(g) == owed);
        var paid = JsonSerializer.Serialize(new { narration = "\"As agreed.\" The purse changes hands.", scene = quest.Scenes[^2].Title.English,
            rewards = new[] { quest.Scenes[^2].PlannedRewards.First(r => r.Achieves).Label.English }, actions = new[] { grant.Arguments } });
        again = new GameEngine(session, Rules, new Rpg.AI.ScriptedProvider([paid, paid, paid]), options: new GameEngineOptions { WriteIntroduction = false, RewriteQuests = false });

        int before = session.Log.Count;
        await again.PlayAsync("I give her what I found.");

        Assert.Equal(owed, session.Log.Skip(before).OfType<ActionApplied>().Sum(a => a.Action is { } done ? trade.MoneyGained(done) ?? 0 : 0));
        Assert.Equal(owed, session.Quests.Advances[quest.Id]);
        Assert.DoesNotContain(again.Adventure!.Scenes[^1].PlannedRewards.Where(r => r.Choice is null).SelectMany(r => r.Grants),
            g => trade.MoneyGained(new GmAction(g.GetProperty("type").GetString()!, g)) > 0);
    }

    // ───── The quests of a campaign, written with it as briefs ─────

    private static CampaignBrief OwnQuest(string id, string title, string giver) => new()
    {
        Id = id, Title = new(title, title), Giver = new(new(giver, giver), new("Une passeuse.", "A ferrywoman with a rope-burnt voice.")),
        Place = new(new("The Drowned Chapel", "The Drowned Chapel"), new("Un clocher.", "A steeple that comes out of the lake.")),
        Truth = new("Tam Fenn s'y cache.", "Tam Fenn hides there with what he stole."), Objective = new("Savoir qui sonne.", "Find out who rings the bell."),
        Summary = new($"{giver} veut savoir qui sonne la cloche.", $"{giver} wants to know who rings the bell at night."),
    };

    private (WorldDefinition World, CampaignDefinition Campaign) CampaignOf(params GenericQuestRule[] briefs) =>
        (new() { Id = "lake", Title = new("Le Lac", "The Lake"), Summary = new("Un lac.", "A lake."), Description = new("Un lac.", "A lake."),
            Locations = [new() { Id = "dawnvale", Name = new("Aubeval", "Dawnvale"), Description = new("Un bourg.", "A village."), Kind = LocationKind.Settlement }] },
        new() { Id = "bells", World = "lake", Title = new("Les cloches", "The Bells"), Summary = new("Des cloches.", "Bells."), Start = "dawnvale", Options = ["threats"], Level = Hero(false).Level ?? 1,
            Standings = [new() { Id = "trust", Name = new("Confiance", "Trust"), Levels = [new(0, new("inconnu", "stranger")), new(5, new("ami", "friend"))] }],
            OpenWorld = new("dawnvale", Board: 3, Generic: new() { Posted = 3, Briefs = briefs }) });

    private static GenericQuestRule[] TwoBells => [
        new() { Brief = OwnQuest("bell", "The Bell Under the Lake", "Oda Fenn"), OnSuccess = [new() { Standing = "trust", Add = 2 }] },
        new() { Brief = OwnQuest("same-giver", "The Lost Oar", "Oda Fenn") },
        new() { Brief = OwnQuest("after", "The Second Bell", "Ivo Marsh"), When = [new() { Quest = "bell" }] }];

    /// <summary>
    /// The campaign's own quests come first on the board, one per person; the one taken is written in full, or played from its brief when no quest
    /// is written. It changes the world, does not come back, and opens the one that waits for it.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACampaignsOwnQuests_ArePostedAsBriefs_WrittenWhenTaken_AndPlayedOnce(bool written)
    {
        var (world, campaign) = CampaignOf(TwoBells);
        Assert.Empty(campaign.Validate(world, _ => null, Rules));
        var session = GameSession.Create("bells", "Bells", Rules, Hero(false), Language.English, 4, setting: new GameSetting { World = world, Campaign = campaign });
        var author = new Rpg.AI.ScriptedProvider(written ? [JsonSerializer.Serialize(PlanOf())] : []);
        var walker = new WalkthroughGameMaster { Fights = false };
        var options = new GameEngineOptions { WriteIntroduction = false, RewriteQuests = false, WriteQuests = written };
        var engine = walker.Engine = new GameEngine(session, Rules, new Rpg.AI.ModelSet(walker, author: author), options);
        await engine.StartAsync();

        Assert.Equal("bell", engine.Quests.BriefOf(session.Board[0]));
        // The two others of the board are the system's: one waits for the bell, the other's giver has a quest here already.
        Assert.All(session.Board.Skip(1), id => Assert.Null(engine.Quests.BriefOf(id)));
        var offer = engine.TownChoices[0].Adventure;
        Assert.Contains("who rings the bell", offer.Summary.English);
        // The truth is not the GM's before the quest is taken.
        Assert.DoesNotContain("hides there", engine.Town.TownReminder());

        session = GameRepository.Deserialize(GameRepository.Serialize(session));
        engine = walker.Engine = new GameEngine(session, Rules, new Rpg.AI.ModelSet(walker, author: author), options);
        await engine.ForceProgressAsync("town:" + offer.Id);
        Assert.Equal(written ? 1 : 0, author.Requests.Count);
        Assert.Equal(written ? 4 : 3, engine.Adventure!.Scenes.Count);
        if (written)
            Assert.Contains("hides there", author.Requests[0].Messages[^1].Content);

        for (int i = 0; i < 40 && session.CompletedAdventures.Count == 0; i++)
        {
            while (session.PendingRolls.Count > 0)
                await engine.RollAsync();
            if (session.CompletedAdventures.Count == 0)
                await engine.PlayAsync(session.Suggestions.FirstOrDefault() ?? "I go on.");
        }
        Assert.Equal([offer.Id], session.CompletedAdventures);
        Assert.Equal(2, session.World.Standings.Single().Value);
        var next = session.Board.Select(engine.Quests.BriefOf).OfType<string>().ToList();
        Assert.Equal(["same-giver", "after"], next);
        Assert.Equal(next.Count, session.Quests.Briefs.Count);
        Assert.Equal(next.Count, session.Quests.Given.Count);
    }

    [Fact]
    public void ACampaignsBrief_IsChecked()
    {
        IReadOnlyList<string> Errors(params GenericQuestRule[] briefs) => CampaignOf(briefs) is var (world, campaign) ? campaign.Validate(world, _ => null, Rules) : [];
        var bell = OwnQuest("bell", "The Bell", "Oda Fenn");
        // A number alone is written in words by the engine, a sum is not.
        Assert.Empty(Errors(new GenericQuestRule { Brief = bell with { Truth = new("Depuis 3 jours.", "For 3 days.") } }));
        Assert.Contains(Errors(new GenericQuestRule { Brief = bell with { Objective = new("Payé 50po.", "Paid 50gp.") } }), e => e.Contains("objective: no figure"));
        Assert.Contains(Errors(new GenericQuestRule { Brief = bell with { Summary = new("Quelqu'un demande.", "Someone asks.") } }), e => e.Contains("name who asks, \"Oda Fenn\""));
        Assert.Contains(Errors(new GenericQuestRule { Frame = Rules.Quests!.Frames[0].Id }), e => e.Contains("needs a \"brief\""));
        Assert.Contains(Errors(new() { Brief = bell }, new() { Brief = bell }), e => e.Contains("two quests have the id \"bell\""));
        Assert.Contains(Errors(new GenericQuestRule { Brief = bell, When = [new() { Quest = "nothing" }] }), e => e.Contains("nor briefs"));
    }

    /// <summary>Whoever asks died or joined the party: their quest is not posted.</summary>
    [Fact]
    public async Task ACampaignsBrief_NeedsWhoeverAsksForIt()
    {
        var (world, campaign) = CampaignOf(new GenericQuestRule { Brief = OwnQuest("bell", "The Bell", "Oda Fenn") });
        campaign = campaign with { Npcs = [new() { Id = "oda", Name = new("Oda Fenn", "Oda Fenn"), Description = new("Une passeuse.", "A ferrywoman."), Location = "dawnvale", Attitude = Rpg.Game.World.NpcAttitude.Friendly }] };
        var session = GameSession.Create("bells", "Bells", Rules, Hero(false), Language.English, 4, setting: new GameSetting { World = world, Campaign = campaign });
        var walker = new WalkthroughGameMaster { Fights = false };
        var engine = walker.Engine = new GameEngine(session, Rules, walker, options: new GameEngineOptions { WriteIntroduction = false, RewriteQuests = false });
        await engine.StartAsync();
        Assert.Equal("oda", session.Quests.Briefs.Values.Single().GiverId);
        session.World.Npcs.Single(n => n.SourceId == "oda").Status = Rpg.Game.World.NpcStatus.Dead;
        engine.Town.DrawBoard();
        Assert.Empty(session.Quests.Briefs);
        Assert.Empty(session.Quests.Given);
        Assert.NotEmpty(session.Board);
    }

    /// <summary>An event forces one of the campaign's own quests on the hero: the GM knows what is announced of it, and it comes once.</summary>
    [Fact]
    public async Task AnEvent_GivesOneOfTheCampaignsOwnQuests()
    {
        var (world, campaign) = CampaignOf();
        var event1 = new SettingEvent
        {
            Id = "oda-comes", Title = new("Oda", "Oda"), Due = true, When = [new() { Measure = WorldMeasure.Level, Min = 1 }],
            Steps = [new() { Id = "asks", Moments = [EventMoment.Town], Text = new("Elle entre.", "She walks in."), Outcomes = [new(new("elle demande", "she asks"), Input: new("l'écouter", "listen to her"),
                Imposed: new(Days: 8), Generic: new() { Brief = OwnQuest("bell", "The Bell Under the Lake", "Oda Fenn"), OnFailure = [new() { Standing = "trust", Add = 1 }] })] }],
        };
        campaign = campaign with { Options = ["threats", "story-events"], Events = [event1] };
        Assert.Empty(campaign.Validate(world, _ => null, Rules));
        Assert.Contains((campaign with { Events = [event1 with { RepeatDays = 3 }] }).Validate(world, _ => null, Rules), e => e.Contains("is played once"));

        var session = GameSession.Create("bells", "Bells", Rules, Hero(false), Language.English, 4, setting: new GameSetting { World = world, Campaign = campaign });
        var gm = new Rpg.AI.ScriptedProvider([Answer("Dawnvale.", TownPrompts.StayLabel.English), Answer("She asks.", TownPrompts.StayLabel.English)]);
        var engine = new GameEngine(session, Rules, gm, options: new GameEngineOptions { WriteIntroduction = false, RewriteQuests = false });
        await engine.StartAsync();
        engine.Events.Reach(EventMoment.Town, new TurnOutputs(null));
        var told = session.Story.CurrentScene.Transcript[^1].Content;
        Assert.Contains("wants to know who rings the bell", told);
        Assert.DoesNotContain("hides there", told);
        await engine.PlayAsync("listen to her");
        var forced = engine.TownChoices[0];
        Assert.Equal(("bell", true), (engine.Quests.BriefOf(forced.Adventure.Id), forced.Imposed));
        engine.Town.DrawBoard();
        Assert.Equal(forced.Adventure.Id, engine.TownChoices[0].Adventure.Id);
        await engine.ForceProgressAsync("refuse:" + forced.Adventure.Id);
        Assert.Equal(1, session.World.Standings.Single().Value);
        Assert.False(engine.Quests.CanGive(event1.GenericQuests.Single()));
    }

    /// <summary>Every skill, every difficulty and every foe the author may choose gives a quest the system accepts, at any level.</summary>
    [Fact]
    public void EveryChoiceLeftToTheAuthor_IsOneTheSystemPlays()
    {
        var rules = Rules.Quests!.Tailored!;
        var session = GameSession.Create("free", "Free", Rules, Hero(false), Language.English, 4);
        Assert.IsType<GmActionApplied>(WorldActions.Apply(Action(WorldActions.ChangeLocation, new { location = "Dawnvale", description = "A village." }), session.World));
        var none = Array.Empty<PlanCheck>();
        foreach (var levels in new int[][] { [1], [3, 3], [5, 5, 5], [9], [14, 14], [20, 20, 20] })
        {
            var foes = rules.Foes(levels);
            Assert.NotEmpty(foes);
            Assert.All(Languages.All, l => Assert.Equal(foes.Count, foes.Select(f => f.Name[l]).Distinct().Count()));
            var brief = new QuestBrief("Title", "Oda", "A ferrywoman.", null, session.World.CurrentLocationId!, "Objective.", "Oda asks.", "The Chapel", "Stones.", "Truth.", session.World.CurrentLocationId!, levels, 7);
            var checks = rules.Skills.SelectMany(s => Enum.GetNames<QuestDifficulty>().Select(d => new PlanCheck("Try", s.French, d, "Yes", "No", false))).ToList();
            foreach (var foe in foes)
            {
                var plan = TailoredQuest.Outline(brief, Language.English) with { Scenes = [new("Scene", "Goal", "The Chapel", "Stones", "Notes", [], foe == foes[0] ? checks : none, "", new("They", "", foe.Name.French, foe.Name.English, "words"))] };
                var quest = TailoredQuest.Make("quest-tailored-1", brief, plan, Rules, PlayedWorld.Of(session), session.World)!;
                Assert.Equal(foe.Id, quest.Scenes[1].Encounters[0].Foes[0].Creature.Split('-') is var parts && Rules.SystemId == "lih99" ? parts[0] : quest.Scenes[1].Encounters[0].Foes[0].Creature);
            }
        }
    }
}
