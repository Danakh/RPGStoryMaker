using System.Text.Json;
using Rpg.AI;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>
/// An open-world campaign: the game starts in town, the player takes a quest of the board or the dungeon's next floor, and comes
/// back to town once it is completed.
/// </summary>
public class OpenWorldTests
{
    private const string WorldJson = """
        {
          "id": "vale",
          "title": { "fr": "Le Val", "en": "The Vale" },
          "summary": { "fr": "Une vallée.", "en": "A valley." },
          "description": { "fr": "Un val paisible.", "en": "A quiet vale." },
          "locations": [
            { "id": "town", "kind": "settlement", "name": { "fr": "Moulinet", "en": "Millton" }, "description": { "fr": "Un bourg.", "en": "A town." } },
            { "id": "guild", "kind": "building", "parent": "town", "name": { "fr": "La Guilde", "en": "The Guild" }, "description": { "fr": "Une halle.", "en": "A hall." } },
            { "id": "pit", "kind": "site", "name": { "fr": "Le Puits", "en": "The Pit" }, "description": { "fr": "Un gouffre.", "en": "A chasm." } }
          ]
        }
        """;

    private const string CampaignJson = """
        {
          "id": "vale-guild",
          "world": "vale",
          "title": { "fr": "La guilde du Val", "en": "The Vale Guild" },
          "summary": { "fr": "Un monde ouvert.", "en": "An open world." },
          "start": "guild",
          "adventures": ["deep-1", "rat", "wolf", "bear", "deep-2"],
          "openWorld": {
            "hub": "town", "guild": "guild", "dungeonPlace": "pit", "dungeon": ["deep-1", "deep-2"], "board": 2,
            "life": { "fr": "Le marché est ouvert.", "en": "The market is open." }
          }
        }
        """;

    private static Adventure OneScene(string id, string fr, string en, string scene, int level = 1) => Adventure.Parse($$"""
        {
          "id": "{{id}}",
          "level": {{level}},
          "title": { "fr": "{{fr}}", "en": "{{en}}" },
          "summary": { "fr": "Résumé de {{fr}}.", "en": "Summary of {{en}}." },
          "hook": { "fr": "Accroche de {{fr}}.", "en": "Hook of {{en}}." },
          "background": { "fr": "Fond.", "en": "Background." },
          "quest": { "title": { "fr": "Quête {{fr}}", "en": "Quest {{en}}" }, "goal": { "fr": "Réussir.", "en": "Succeed." } },
          "scenes": [ { "id": "only", "title": { "fr": "{{scene}}", "en": "{{scene}}" }, "goal": { "fr": "But.", "en": "Goal." }, "notes": { "fr": "Notes.", "en": "Notes." } } ]
        }
        """);

    private static readonly Adventure Deep1 = OneScene("deep-1", "Les caves", "The cellars", "La cave");
    private static readonly Adventure Rat = OneScene("rat", "Le rat", "The rat", "Le moulin");
    private static readonly Adventure Wolf = OneScene("wolf", "Le loup", "The wolf", "La forêt");
    private static readonly Adventure Bear = OneScene("bear", "L'ours", "The bear", "La montagne", level: 2);
    private static readonly Adventure Deep2 = OneScene("deep-2", "Le gouffre", "The chasm", "Le fond", level: 2);
    private static readonly FakeRules Rules = new() { Adventures = [Deep1, Rat, Wolf, Bear, Deep2] };

    private static GameSetting Setting() => new()
    {
        World = JsonSerializer.Deserialize<WorldDefinition>(WorldJson, Adventure.JsonOptions),
        Campaign = JsonSerializer.Deserialize<CampaignDefinition>(CampaignJson, Adventure.JsonOptions),
        Adventures = [Deep1, Rat, Wolf, Bear, Deep2],
    };

    private static GameSession NewGame() =>
        GameSession.Create("open", "Open", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))),
            Language.French, seed: 5, setting: Setting());

    private static string Gm(string narration, params object[] actions) => JsonSerializer.Serialize(new { narration, actions });

    private static string GmIn(string scene, string narration, params object[] actions) => JsonSerializer.Serialize(new { narration, actions, scene });

    [Fact]
    public void TheOpenWorld_IsValidated()
    {
        var setting = Setting();
        Assert.Empty(setting.Campaign!.Validate(setting.World, id => Rules.Adventures.FirstOrDefault(a => a.Id == id), Rules));

        var wrong = setting.Campaign with { OpenWorld = new OpenWorldDefinition("nowhere", Dungeon: ["deep-1", "lost"], Board: 0) };
        var errors = wrong.Validate(setting.World, id => Rules.Adventures.FirstOrDefault(a => a.Id == id), Rules);
        Assert.Contains(errors, e => e.Contains("unknown hub place \"nowhere\""));
        Assert.Contains(errors, e => e.Contains("dungeon floor \"lost\" is not one of the campaign's adventures"));
        Assert.Contains(errors, e => e.Contains("board 0 must be between 1 and 8"));
        Assert.Contains(errors, e => e.Contains("starting place \"guild\" must be the hub or a place inside it"));
        // No order: an open world never chains its adventures by itself.
        Assert.Null(setting.NextAdventure("deep-1", []));
        Assert.Null(setting.CampaignPosition("rat"));
    }

    /// <summary>The quests are independent adventures, listed apart from the campaign's own: the same board as when an older campaign mixes them.</summary>
    [Fact]
    public void TheQuests_AreListedApartFromTheCampaignsAdventures()
    {
        var older = Setting();
        var campaign = older.Campaign! with { Adventures = ["deep-1", "deep-2"], OpenWorld = older.Campaign.OpenWorld! with { Quests = ["rat", "wolf", "bear"] } };
        IReadOnlyList<string> Errors(CampaignDefinition c) => c.Validate(older.World, id => Rules.Adventures.FirstOrDefault(a => a.Id == id), Rules);
        Assert.Empty(Errors(campaign));
        Assert.Empty(Errors(campaign with { Adventures = [], OpenWorld = campaign.OpenWorld with { Dungeon = null } }));
        Assert.Contains(Errors(campaign with { OpenWorld = campaign.OpenWorld with { Quests = ["rat", "lost"] } }), e => e.Contains("unknown adventure \"lost\""));
        Assert.Contains(Errors(campaign with { OpenWorld = campaign.OpenWorld with { Quests = ["rat", "deep-1"] } }), e => e.Contains("\"deep-1\" listed twice"));

        var setting = new GameSetting { World = older.World, Campaign = campaign, Adventures = older.Adventures };
        Assert.Equal(["rat", "wolf", "bear"], campaign.OpenWorld.BoardQuests(campaign));
        Assert.Equal(older.Campaign.OpenWorld!.DrawBoard(older, 1, [], new SeededRandomSource(1)), campaign.OpenWorld.DrawBoard(setting, 1, [], new SeededRandomSource(1)));
    }

    [Fact]
    public void TheBoard_PostsQuestsOfTheHerosLevelFirst_AndNeverTheDungeon()
    {
        var setting = Setting();
        var open = setting.Campaign!.OpenWorld!;

        var level1 = open.DrawBoard(setting, 1, [], new SeededRandomSource(1)).Select(a => a.Id).ToList();
        Assert.Equal(2, level1.Count);
        Assert.Subset(new HashSet<string> { "rat", "wolf" }, level1.ToHashSet());
        // The quests of the hero's level go first, those below after; one level above only fills the room left.
        Assert.Equal(["bear", "rat"], open.DrawBoard(setting, 2, ["wolf"], new SeededRandomSource(1)).Select(a => a.Id));
        Assert.Equal(["bear"], open.DrawBoard(setting, 1, ["rat", "wolf"], new SeededRandomSource(1)).Select(a => a.Id));
        Assert.Empty(open.DrawBoard(setting, 5, ["rat", "wolf", "bear"], new SeededRandomSource(1)));
        Assert.Equal("deep-2", open.NextFloor(setting, ["deep-1"])!.Id);
        Assert.Equal(2, open.FloorNumber("deep-2"));
        Assert.Null(open.FloorNumber("rat"));
        // The same game draws the same board.
        Assert.Equal(open.DrawBoard(setting, 1, [], OpenWorldDefinition.BoardRandom(9, 0)), open.DrawBoard(setting, 1, [], OpenWorldDefinition.BoardRandom(9, 0)));
    }

    [Fact]
    public void TheBoard_OffersTheQuestsThatSuitTheParty_First()
    {
        var setting = Setting();
        var open = setting.Campaign!.OpenWorld!;


        // A weak party: the wolf is hard for it, the rat moderate, the bear (one level up) deadly.
        Challenge? Weak(Adventure a) => a.Id switch { "rat" => Challenge.Moderate, "wolf" => Challenge.High, _ => Challenge.Deadly };
        Assert.Equal(["rat", "wolf"], open.DrawBoard(setting, 1, [], new SeededRandomSource(1), Weak).Select(a => a.Id));
        // A strong party: the next level's quest is easy for it and comes first.
        Challenge? Strong(Adventure a) => Challenge.Low;
        Assert.Equal("bear", open.DrawBoard(setting, 1, [], new SeededRandomSource(1), Strong)[0].Id);
        // A quest one level up that is not easy only fills the room left.
        Challenge? Even(Adventure a) => Challenge.Moderate;
        Assert.DoesNotContain("bear", open.DrawBoard(setting, 1, [], new SeededRandomSource(1), Even).Select(a => a.Id));
    }

    [Fact]
    public async Task TheBoard_IsDrawnForTheParty_AndAgainWhenItChangesInTown()
    {
        // The wolf is hard for this party: the rat comes first, and the choices tell how hard each quest is.
        var rules = new FakeRules { Adventures = Rules.Adventures, Challenge = (_, a) => a.Id switch { "wolf" => Challenge.High, "bear" => Challenge.Deadly, _ => Challenge.Low } };
        var session = GameSession.Create("open", "Open", rules, rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))),
            Language.French, seed: 5, setting: Setting());
        var engine = new GameEngine(session, rules, new ScriptedProvider([Gm("Moulinet s'éveille."), Gm("Le marché bruisse.")]));

        await engine.StartAsync();

        Assert.Equal(["rat", "wolf"], session.Board);
        Assert.NotNull(session.BoardParty);
        Assert.Contains("Difficulté pour le groupe : difficile.", engine.ProgressOptions.Single(o => o.Id == "town:wolf").Hint!.French);
        Assert.Contains("Difficulté pour le groupe : facile.", engine.ProgressOptions.Single(o => o.Id == "town:rat").Hint!.French);

        // The party changed in town (a recruit, a fallen companion, a level): the board is drawn again for it.
        session.BoardParty = "someone else";
        var outcome = await engine.PlayAsync("Je flâne au marché.");

        Assert.Contains(outcome.Outputs, o => o.Text.French.StartsWith("Le groupe a changé : le tableau de la guilde est refait"));
        Assert.Equal(2, session.Log.OfType<TownStarted>().Count());
    }

    [Fact]
    public async Task AnOpenWorldGame_StartsInTown_WithTheBoardAndTheDungeon()
    {
        var session = NewGame();
        Assert.Null(session.Adventure);
        Assert.Equal("guild", session.World.CurrentLocationId);
        Assert.Equal(2, session.Board.Count);
        var provider = new ScriptedProvider([JsonSerializer.Serialize(new { narration = "Moulinet s'éveille.", actions = Array.Empty<object>(), scene = "(rester en ville)" })]);
        var engine = new GameEngine(session, Rules, provider);

        var outcome = await engine.StartAsync();

        Assert.True(engine.InTown);
        Assert.Equal(["deep-1", .. session.Board], engine.TownChoices.Select(c => c.Adventure.Id));
        Assert.Equal(1, engine.TownChoices[0].Floor);
        Assert.Contains(outcome.Outputs, o => o.Text.French.StartsWith("En ville — à faire ensuite : donjon, niveau 1 : « Les caves »"));
        var request = provider.Requests[0];
        Assert.Contains("La partie commence à Moulinet.", request.Messages[^1].Content);
        Assert.Contains("Le marché est ouvert.", request.Messages[^1].Content);
        Assert.Contains("« Les caves » (le donjon, niveau 1 ; niveau conseillé 1 : Résumé de Les caves.)", request.Messages[^1].Content);
        Assert.Contains("Entre deux aventures, à Moulinet", request.Messages[^1].Content);
        var schema = request.JsonSchema!.Schema.GetRawText();
        Assert.Contains("(rester en ville)", schema);
        Assert.Contains("Les caves", schema);
        Assert.Single(session.Log.OfType<TownStarted>());

        // The engine offers the same choices to the player, the dungeon of the hero's level first.
        var options = engine.ProgressOptions;
        Assert.Equal("town:deep-1", options[0].Id);
        Assert.Equal("Donjon, niveau 1 : Les caves", options[0].Label.French);
        Assert.StartsWith("La Guilde : ", options[1].Label.French);
        Assert.Contains("Niveau conseillé : 1.", options[1].Hint!.French);
    }

    [Fact]
    public async Task TheBoard_IsSuggestedInTown_ThenTakingItsFirstChoice()
    {
        var session = NewGame();
        var board = TownPrompts.LookAtBoard.French;
        var provider = new ScriptedProvider([
            JsonSerializer.Serialize(new { narration = "Moulinet s'éveille.", actions = Array.Empty<object>(), scene = "(rester en ville)", suggestions = new[] { "flâner au marché" } }),
            JsonSerializer.Serialize(new { narration = "Deux contrats sont affichés.", actions = Array.Empty<object>(), scene = "(rester en ville)", suggestions = new[] { "boire un verre" } }),
            "Résumé de la ville.",
            "Résumé du chapitre en ville.",
            GmIn("La cave", "La cave est sombre."),
        ]);
        var engine = new GameEngine(session, Rules, provider);

        var opening = await engine.StartAsync();
        Assert.Equal([board, "flâner au marché"], opening.Suggestions);
        Assert.DoesNotContain("Le joueur a consulté le tableau", provider.Requests[0].Messages[^1].Content);

        // Once looked at, it is no longer suggested: accepting the first choice is (the floor of the hero's level here).
        var looked = await engine.PlayAsync(board);
        Assert.Equal(["descendre au niveau 1 du donjon : « Les caves »", "boire un verre"], looked.Suggestions);

        // Never during an adventure.
        var delve = await engine.ForceProgressAsync("town:deep-1");
        Assert.False(engine.InTown);
        Assert.DoesNotContain(board, delve.Suggestions ?? []);
    }

    [Fact]
    public async Task TheGmTakingAQuest_StartsItInANewChapter()
    {
        var session = NewGame();
        var quest = session.Setting!.FindAdventure(session.Board[0])!;
        var provider = new ScriptedProvider([
            GmIn("(rester en ville)", "Moulinet s'éveille."),
            GmIn(quest.Title.French, "Vous acceptez le contrat."),
            "Résumé de la ville.",
            "Résumé du chapitre en ville.",
            GmIn(quest.Scenes[0].Title.French, "Vous voici en route."),
        ]);
        var engine = new GameEngine(session, Rules, provider);
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je prends le contrat du tableau.");

        Assert.False(engine.InTown);
        Assert.Equal(quest.Id, session.Adventure!.AdventureId);
        Assert.Empty(session.Board);
        Assert.Contains(outcome.Outputs, o => o.Text.French == $"Nouvelle aventure : « {quest.Title.French} »");
        Assert.Contains($"le joueur a pris la quête « {quest.Title.French} »", provider.Requests[^1].Messages[^1].Content);
        Assert.Equal(2, session.Story.Chapters.Count);
        Assert.True(Assert.Single(engine.ProgressOptions).GivesUp);
    }

    /// <summary>
    /// The first scene is the talk with the giver, whom the hero is speaking to: it goes on at the same moment, instead of leaving
    /// town, sleeping until "morning" and meeting them again (Hitloaw's racket, 2026-12-27).
    /// </summary>
    [Theory]
    [InlineData("town", "guild", true)]
    [InlineData("town", "town", false)]
    [InlineData("pit", "guild", false)]
    public async Task AQuestThatBeginsHere_GoesOnFromTheConversation(string place, string giverAt, bool talking)
    {
        var talk = Adventure.Parse("""
            {
              "id": "racket", "title": { "fr": "La part", "en": "The share" }, "summary": { "fr": "Dix d'argent.", "en": "Ten silver." },
              "hook": { "fr": "Une bande rançonne la rue.", "en": "A band robs the street." }, "background": { "fr": "Fond.", "en": "Background." },
              "quest": { "title": { "fr": "La part", "en": "The share" }, "goal": { "fr": "Réussir.", "en": "Succeed." } },
              "npcs": [ { "id": "host", "name": { "fr": "Simonne", "en": "Simone" }, "description": { "fr": "Une marchande.", "en": "A trader." } } ],
              "scenes": [
                { "id": "complaint", "title": { "fr": "La plainte", "en": "The complaint" }, "goal": { "fr": "But.", "en": "Goal." }, "notes": { "fr": "Notes.", "en": "Notes." },
                  "place": "PLACE", "npcs": ["host"], "exits": [ { "scene": "end", "when": { "fr": "Il part.", "en": "They leave." } } ] },
                { "id": "end", "title": { "fr": "La fin", "en": "The end" }, "goal": { "fr": "But.", "en": "Goal." }, "notes": { "fr": "Notes.", "en": "Notes." } }
              ]
            }
            """.Replace("PLACE", place));
        var rules = new FakeRules { Adventures = [Deep1, talk, Deep2] };
        var setting = Setting();
        setting = new GameSetting { World = setting.World, Campaign = setting.Campaign! with { Adventures = ["deep-1", "racket", "deep-2"] }, Adventures = [Deep1, talk, Deep2] };
        var session = GameSession.Create("open", "Open", rules, rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))),
            Language.French, seed: 5, setting: setting);
        session.World.Npcs.Add(new Npc { Id = "simonne", Name = "Simonne", Description = "Une marchande.", LocationId = giverAt });
        var provider = new ScriptedProvider([
            GmIn("(rester en ville)", "Simonne vous parle de la bande."),
            GmIn("La part", "« Marché conclu », dit Simonne."),
            "Résumé de la ville.",
            "Résumé du chapitre en ville.",
            JsonSerializer.Serialize(new { start_time = "matin", scene = "La plainte", narration = "Elle baisse la voix.", actions = Array.Empty<object>() }),
        ]);
        var engine = new GameEngine(session, rules, provider);
        await engine.StartAsync();
        session.Story.Time = 9 * 60;

        await engine.PlayAsync("J'accepte.");

        var told = provider.Requests[^1].Messages[^1].Content;
        Assert.Equal("racket", session.Adventure!.AdventureId);
        bool here = place != "pit";
        Assert.Equal(here, !told.Contains("quitte la ville"));
        Assert.Equal(here, told.Contains("MJ : « Marché conclu », dit Simonne."));
        Assert.Equal(talking, told.Contains("suite immédiate de cette conversation : le personnage est toujours à « La Guilde », avec Simonne"));
        Assert.Equal(talking, !provider.Requests[^1].JsonSchema!.Schema.GetRawText().Contains("start_time"));
        // "Morning" at 9 am is the next day's: only a real departure may wait for it.
        Assert.Equal(here, session.Story.Time < GameTime.MinutesPerDay);
    }

    /// <summary>The "scene" field stayed in town, but the quest was taken: accepted in the engine's own words, or opened in the journal and asked about.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AQuestTakenWithoutTheSceneField_StartsAllTheSame(bool journal)
    {
        var session = NewGame();
        var quest = session.Setting!.FindAdventure(session.Board[0])!;
        object[] actions = journal ? [new { type = "update_quest", title = quest.Title.French, status = "en cours" }] : [];
        var engine = new GameEngine(session, Rules, new ScriptedProvider([
            GmIn("(rester en ville)", "Moulinet s'éveille."),
            GmIn("(rester en ville)", "Le contrat est à vous.", actions),
            .. journal ? new[] { GmIn(quest.Title.French, "Le contrat est à vous.") } : [],
            "Résumé de la ville.",
            "Résumé du chapitre en ville.",
            GmIn(quest.Scenes[0].Title.French, "Vous voici en route."),
        ]));
        await engine.StartAsync();

        await engine.PlayAsync(journal ? "D'accord, je m'en charge." : TownPrompts.Accept(quest, null, Language.French));

        Assert.Equal(quest.Id, session.Adventure?.AdventureId);
    }

    /// <summary>"I must think about it": a quest opened in the journal does not start by itself.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AQuestThePlayerHesitatesOver_DoesNotStart(bool corrected)
    {
        var session = NewGame();
        var quest = session.Setting!.FindAdventure(session.Board[0])!;
        var opened = GmIn("(rester en ville)", "On vous laisse réfléchir.", new { type = "update_quest", title = quest.Title.French, status = "en cours" });
        var engine = new GameEngine(session, Rules, new ScriptedProvider([
            GmIn("(rester en ville)", "Moulinet s'éveille."), opened, corrected ? GmIn("(rester en ville)", "On vous laisse réfléchir.") : opened]));
        await engine.StartAsync();

        await engine.PlayAsync("Je vais y réfléchir devant un verre.");

        Assert.True(engine.InTown);
        Assert.Contains(session.Log.OfType<GmAnswerRejected>(), r => r.Nets.Contains(GmAnswerRejected.QuestNotTaken));
        Assert.Equal(corrected, session.World.Quests.All(q => q.Title != quest.Title.French));
    }

    /// <summary>A world NPC the adventure brought along goes home when the hero is back in town; one who went along before it stays.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheWorldsPeopleOfAnAdventure_GoHomeWithItsEnd(bool before)
    {
        var miller = new SettingNpc { Id = "miller", Name = new("Odon", "Odo"), Description = new("Un meunier.", "A miller."), Location = "pit" };
        var deep = Deep1 with
        {
            Scenes = [Deep1.Scenes[0] with { Npcs = ["miller", "digger"] }],
            Npcs = [.. Deep1.Npcs, new AdventureNpc { Id = "digger", Name = new("Gaspard", "Jasper"), Description = new("Un mineur.", "A miner.") }],
        };
        var setting = Setting();
        setting = new() { World = setting.World! with { Npcs = [miller] }, Campaign = setting.Campaign, Adventures = [deep, Rat, Wolf, Bear, Deep2] };
        var session = GameSession.Create("open", "Open", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))),
            Language.French, seed: 5, setting: setting);
        var engine = new GameEngine(session, Rules, new ScriptedProvider([
            GmIn("(rester en ville)", "Moulinet s'éveille."),
            "Résumé de la ville.",
            "Résumé du chapitre en ville.",
            GmIn("La cave", "La cave est sombre."),
            GmIn("(fin de l'aventure)", "Les caves sont nettoyées."),
            Gm("La guilde vous paie."),
            "Résumé des caves.",
            "Résumé du chapitre des caves.",
            GmIn("(rester en ville)", "Retour au marché de Moulinet."),
        ]));
        await engine.StartAsync();
        var odo = session.World.Npcs.Single(n => n.SourceId == "miller");
        odo.Met = true;
        odo.Following = before;
        await engine.ForceProgressAsync("town:deep-1");
        odo.Following = true;
        var digger = new Npc { Id = "digger", Name = "Gaspard", Description = "", Following = true, LocationId = "pit" };
        session.World.Npcs.Add(digger);

        await engine.PlayAsync("Je nettoie les caves.");

        Assert.True(engine.InTown);
        Assert.Equal(before, odo.Following);
        // The adventure's own people come back with the hero, not left below.
        Assert.Equal((false, session.Setting!.Campaign!.OpenWorld!.Hub), (digger.Following, digger.LocationId));
        if (!before)
            Assert.Equal("pit", odo.LocationId);
    }

    [Fact]
    public async Task ACompletedAdventure_SendsTheHeroBackToTown_WithANewBoard()
    {
        var session = NewGame();
        var provider = new ScriptedProvider([
            GmIn("(rester en ville)", "Moulinet s'éveille."),
            "Résumé de la ville.",
            "Résumé du chapitre en ville.",
            GmIn("La cave", "La cave est sombre."),
            GmIn("(fin de l'aventure)", "Les caves sont nettoyées."),
            Gm("La guilde vous paie."),
            "Résumé des caves.",
            "Résumé du chapitre des caves.",
            GmIn("(rester en ville)", "Retour au marché de Moulinet."),
        ]);
        var engine = new GameEngine(session, Rules, provider);
        await engine.StartAsync();
        // The player takes the dungeon through the engine: no GM call for the choice itself.
        await engine.ForceProgressAsync("town:deep-1");
        Assert.Equal("deep-1", session.Adventure!.AdventureId);

        var outcome = await engine.PlayAsync("Je nettoie les caves.");

        Assert.True(engine.InTown);
        Assert.Null(engine.Adventure);
        Assert.Equal(["deep-1"], session.CompletedAdventures);
        Assert.Equal("town", session.World.CurrentLocationId);
        Assert.Equal(2, session.Log.OfType<TownStarted>().Count());
        Assert.Equal("deep-2", engine.TownChoices[^1].Adventure.Id); // above the hero's level: after the quests
        Assert.Contains(outcome.Outputs, o => o.Text.French.StartsWith("En ville — à faire ensuite : "));
        Assert.Contains("L'aventure précédente est terminée : le personnage est revenu à Moulinet", provider.Requests[^1].Messages[^1].Content);
        Assert.Equal("Retour au marché de Moulinet.", outcome.Outputs.Last(o => o.Kind == GameOutputKind.Narration).Text.French);
        Assert.False(engine.OpenWorldDone);
    }

    [Fact]
    public async Task AChoiceNoLongerOffered_IsRefused()
    {
        var engine = new GameEngine(NewGame(), Rules, new ScriptedProvider([GmIn("(rester en ville)", "Moulinet s'éveille.")]));
        await engine.StartAsync();
        await Assert.ThrowsAsync<LocalizedException>(() => engine.ForceProgressAsync("town:deep-2"));
    }
}
