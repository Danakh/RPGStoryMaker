using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.AutoPlay;
using Rpg.Game.GameMaster;
using Rpg.Game.Settings;
using Rpg.Game.Practice;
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
}
