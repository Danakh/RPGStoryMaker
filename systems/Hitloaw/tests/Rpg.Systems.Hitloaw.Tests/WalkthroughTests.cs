using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.AutoPlay;
using Rpg.Game.GameMaster;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>The shipped adventure played from its first scene to its last without a model, planned checks, fights and rewards included.</summary>
public class WalkthroughTests
{
    private static readonly HitloawGameRules Rules = HitloawGameRules.Instance;

    [Theory]
    [InlineData("Maren", Language.French, 1)]
    [InlineData("Sive", Language.English, 2)]
    [InlineData("Dorrik", Language.French, 3)]
    [InlineData("Ilwen", Language.English, 4)]
    public Task TheAdventure_IsPlayedToItsEnd(string name, Language language, int seed) => Walk("the-well-of-threewells", name, language, seed);

    /// <summary>Every other shipped adventure, by a pregenerated party raised to its level (and as many companions as it advises).</summary>
    [Theory]
    [InlineData("the-thousand-steps", "Sive", Language.English, 5)]
    [InlineData("the-thousand-steps", "Maren", Language.French, 6)]
    [InlineData("the-old-gullet", "Dorrik", Language.English, 7)]
    [InlineData("the-old-gullet", "Ilwen", Language.French, 8)]
    [InlineData("the-saltgrave", "Sive", Language.French, 9)]
    [InlineData("the-saltgrave", "Maren", Language.English, 10)]
    [InlineData("the-briarpit", "Ilwen", Language.English, 11)]
    [InlineData("the-briarpit", "Dorrik", Language.French, 12)]
    [InlineData("the-north-road-outlaw", "Maren", Language.English, 13)]
    [InlineData("the-north-road-outlaw", "Sive", Language.French, 14)]
    [InlineData("the-winter-ledger", "Dorrik", Language.French, 15)]
    [InlineData("the-winter-ledger", "Ilwen", Language.English, 16)]
    [InlineData("the-pilgrims-road", "Sive", Language.English, 17)]
    [InlineData("the-pilgrims-road", "Maren", Language.French, 18)]
    public Task EveryAdventure_IsPlayedToItsEnd(string adventure, string name, Language language, int seed) => Walk(adventure, name, language, seed);

    [Theory]
    [InlineData("the-siege-of-threewells", "Maren", Language.French, 19)]
    [InlineData("the-siege-of-threewells", "Ilwen", Language.English, 20)]
    [InlineData("the-heart-of-the-low-maw", "Maren", Language.English, 21)]
    [InlineData("the-heart-of-the-low-maw", "Sive", Language.French, 22)]
    public Task TheAdventureOfAnEvent_IsPlayedToItsEnd(string adventure, string name, Language language, int seed) => Walk(adventure, name, language, seed);

    /// <summary>The open world, by a hero alone: an event gives them a first companion, a slave of theirs or someone free, before long.</summary>
    [Theory]
    [InlineData("Maren", Language.French, 1)]
    [InlineData("Sive", Language.English, 2)]
    [InlineData("Dorrik", Language.French, 3)]
    [InlineData("Ilwen", Language.English, 4)]
    [InlineData("Maren", Language.English, 5)]
    [InlineData("Sive", Language.French, 6)]
    public async Task ALoneHero_GetsAFirstCompanion_InTheOpenWorld(string name, Language language, int seed)
    {
        var (setting, start) = new SettingLibrary(Rules, new MemoryDocumentStore()).Setup(null, "arvance-hunters", null);
        var session = GameSession.Create("walk", "Walk", Rules, new HitloawCharacter(Pregenerated.All.Single(c => c.Name == name)), language, (ulong)seed, adventure: start, setting: setting);
        Assert.True(session.Options.StoryEvents);
        Assert.DoesNotContain(session.World.Npcs, n => n.SourceId is "sanna" or "ivo" or "elswyth");
        var save = GameRepository.Serialize(session);
        // Without the fights: the labyrinths are not made for one.
        var gm = new WalkthroughGameMaster { Fights = false };
        var report = new AutoPlayReport { GameId = session.Id, Language = language };
        var recorder = new AutoPlayRecorder(report);
        var recorded = recorder.Record(gm, "gm");
        using var found = new CancellationTokenSource();
        var player = new AutoPlayer(
            () => gm.Engine = new GameEngine(GameRepository.Deserialize(save), Rules, recorded, options: new GameEngineOptions { NarrateEncounterHighlights = false }),
            s =>
            {
                save = GameRepository.Serialize(s);
                if (s.Party.Count > 1)
                    found.Cancel();
            }, new SuggestionPolicy((ulong)seed), recorder, new AutoPlayerOptions { MaxConsecutiveFailures = 1, MaxInputs = 120 });

        var stop = await player.RunAsync(found.Token);

        var described = $"{stop.Reason} {stop.Detail}\n" + AutoPlayReportWriter.Markdown(report, gm.Engine!.Session);
        Assert.True(gm.Engine.Session.Party.Count > 1, described);
        var companion = ((HitloawCharacter)gm.Engine.Party.Members[1].Character).Sheet;
        Assert.True(companion.Level >= 5, described);
        // Slave or free, as the content says, whatever the GM writes.
        Assert.Equal(companion.Name == "Elswyth" ? null : Rpg.Game.Rules.Party.HeroId, companion.Owner);
    }

    internal static CharacterSheet AtLevel(CharacterSheet sheet, int level) =>
        sheet.Level >= level ? sheet : sheet with { Jobs = new Dictionary<string, JobLevel>(sheet.Jobs) { [sheet.ActiveJob] = new(level) }, Money = Math.Max(sheet.Money, level * Terms.CopperPerGold) };

    /// <summary>The party an adventure advises for <paramref name="hero"/>: its level, and as many other pregenerated characters as it needs.</summary>
    internal static (CharacterSheet Hero, List<CharacterSheet> Others) PartyFor(Adventure adventure, CharacterSheet hero) =>
        (AtLevel(hero, adventure.Level),
         adventure.PartySize <= 2 ? [AtLevel(Pregenerated.CompanionFor(hero), adventure.Level)]
             : [.. Pregenerated.All.Where(c => c.Name != hero.Name).Select(c => AtLevel(c, adventure.Level)).Take(adventure.PartySize - 1)]);
    private static async Task Walk(string adventure, string name, Language language, int seed)
    {
        var (setting, start) = new SettingLibrary(Rules, new MemoryDocumentStore()).Setup(null, null, adventure);
        int level = start!.Level;
        var (hero, others) = PartyFor(start, Pregenerated.All.Single(c => c.Name == name));
        var session = GameSession.Create("walk", "Walk", Rules, new HitloawCharacter(hero), language, (ulong)seed, adventure: start, setting: setting,
            companions: [.. others.Select(c => new NewCompanion(new HitloawCharacter(c)))]);
        var save = GameRepository.Serialize(session);
        var gm = new WalkthroughGameMaster();
        var report = new AutoPlayReport { GameId = session.Id, Language = language };
        var recorder = new AutoPlayRecorder(report);
        var recorded = recorder.Record(gm, "gm");
        var player = new AutoPlayer(
            () => gm.Engine = new GameEngine(GameRepository.Deserialize(save), Rules, recorded, options: new GameEngineOptions { NarrateEncounterHighlights = false }),
            s => save = GameRepository.Serialize(s), new SuggestionPolicy((ulong)seed), recorder, new AutoPlayerOptions { MaxConsecutiveFailures = 1, MaxInputs = 200 });

        var stop = await player.RunAsync();

        var described = $"{stop.Reason} {stop.Detail}\n" + AutoPlayReportWriter.Markdown(report, gm.Engine!.Session);
        Assert.True(stop.Reason == AutoPlayStopReason.Completed, described);
        Assert.All(gm.Engine.Session.Log.OfType<GmAnswerRejected>(), r => Assert.NotEmpty(r.Nets));
        var sheet = ((HitloawCharacter)gm.Engine.Character).Sheet;
        Assert.True(sheet.ManaStone > 0 || sheet.Level > level || sheet.Jobs[sheet.ActiveJob].Experience > 0, described);
    }
}
