using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.AutoPlay;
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

    private LocalizedText? Missed(IPlayerCharacter hero, string input, IReadOnlyList<GmAction>? actions = null, params string[] remaining) =>
        PartyOf(hero).MissedIntent(input, actions ?? [], remaining);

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

    /// <summary>
    /// The kinds of the intents say whether the player rests, whatever the words: "lay the dead to rest" and "where he means to
    /// spend the night" were taken for rests 17 times in saved games.
    /// </summary>
    [Fact]
    public void ARest_IsReadInTheKindsOfTheIntents_NotInTheWords()
    {
        var party = PartyOf(Hero(hurt: true));

        Assert.Null(party.MissedIntent("Go down into the crypt to lay the dead to rest", [], [], [new("go down into the crypt", GmIntent.Go), new("lay the dead to rest", GmIntent.Other)]));
        Assert.Null(party.MissedIntent("Ask Giles where he means to spend the night", [], [], [new("ask Giles where he sleeps", GmIntent.Talk)]));
        // Words no list holds, a rest all the same.
        GmIntent[] nap = [new("fermer les yeux un moment", GmIntent.Rest)];
        Assert.NotNull(party.MissedIntent("Je ferme les yeux un moment, adossé au mur.", [], [], nap));
        Assert.Null(party.MissedIntent("Je ferme les yeux un moment, adossé au mur.", [RestAction(night: false)], [], nap));
        Assert.Null(party.MissedIntent("Je ferme les yeux un moment, adossé au mur.", [], ["fermer les yeux un moment"], nap));
        GmIntent[] night = [new("make camp until dawn", GmIntent.Sleep)];
        Assert.NotNull(party.MissedIntent("We make camp until dawn.", [RestAction(night: false)], [], night));
        Assert.Null(party.MissedIntent("We make camp until dawn.", [RestAction(night: true)], [], night));
        // A night passes even when nothing is to be recovered, a short rest is not asked for.
        var whole = PartyOf(Hero(hurt: false));
        Assert.NotNull(whole.MissedIntent("We make camp until dawn.", [], [], night));
        Assert.Null(whole.MissedIntent("Je ferme les yeux un moment, adossé au mur.", [], [], nap));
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

    [Theory]
    [InlineData("Je récupère un peu d'énergie avant de repartir.")]
    [InlineData("Je me repose contre le mur de la crypte.")]
    [InlineData("Je prends un peu de repos.")]
    [InlineData("Je panse mes blessures.")]
    [InlineData("Je fais une pause d'une heure.")]
    [InlineData("I take a short rest by the fire.")]
    [InlineData("I take a break and tend the wounds.")]
    public void ARestNarratedWithoutTheAction_IsReported(string input)
    {
        Assert.NotNull(Missed(Hero(hurt: true), input));
        Assert.NotNull(Missed(Hero(hurt: true), input, null, "ouvrir la porte"));
        Assert.Null(Missed(Hero(hurt: true), input, [RestAction(night: false)]));
        Assert.Null(Missed(Hero(hurt: true), input, null, "me reposer une heure"));
        // A fight interrupts it, and nothing to recover needs no rest.
        Assert.Null(Missed(Hero(hurt: true), input, [Fight()]));
        Assert.Null(Missed(Hero(hurt: false), input));
    }

    [Theory]
    [InlineData("Je mange un repas et je vais me coucher. Le lendemain, je vais voir le marchand.")]
    [InlineData("Nous passons la nuit à l'auberge.")]
    [InlineData("Je me couche.")]
    [InlineData("I eat and go to bed.")]
    [InlineData("We spend the night at the inn.")]
    public void ANightNarratedWithoutTheAction_IsReported_EvenInFullHealth(string input)
    {
        Assert.NotNull(Missed(Hero(hurt: false), input));
        Assert.Null(Missed(Hero(hurt: false), input, [RestAction(night: true)]));
    }

    [Fact]
    public void ANightStillToCome_IsNotReported() =>
        Assert.Null(Missed(Hero(hurt: false), "Je bois une chope avant d'aller dormir."));

    [Fact]
    public void ANightTakenAsAShortBreak_IsReported()
    {
        const string input = "Je panse mes blessures et je dors sur place jusqu'au matin.";
        Assert.NotNull(Missed(Hero(hurt: true), input, [RestAction(night: false)]));
        Assert.Null(Missed(Hero(hurt: true), input, [RestAction(night: true)]));
    }

    [Theory]
    [InlineData("Je repose le calice sur l'autel pour rendre le repos aux morts.")]
    [InlineData("Je récupère le calice.")]
    [InlineData("I take the rest of the gold.")]
    [InlineData("I look for a break in the wall.")]
    [InlineData("I climb up the stairs to the attic.")]
    [InlineData("La nuit tombe : je presse le pas.")]
    public void WhatIsNotARest_IsNotReported(string input) => Assert.Null(Missed(Hero(hurt: true), input));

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
}
