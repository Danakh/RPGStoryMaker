using Rpg.AI;
using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>The adventures shipped with the SRD system, and the demo scenario of the first one.</summary>
public class AdventureContentTests
{
    private static readonly Srd521GameRules Rules = Srd521GameRules.Instance;

    [Fact]
    public void ShippedAdventures_AreValid()
    {
        Assert.Contains(Rules.Adventures, a => a.Id == "willowford-shrine");
        foreach (var adventure in Rules.Adventures)
            Assert.Empty(adventure.Validate(Rules, id => Rules.Worlds.FirstOrDefault(w => w.Id == id)));
    }

    [Fact]
    public void Campaigns_AreOfferedByLevel()
    {
        // A player's campaign of level 1 goes before the system's campaigns of higher levels.
        var store = new Rpg.Game.Storage.MemoryDocumentStore();
        var library = new Rpg.Game.Settings.SettingLibrary(Rules, store);
        var first = Rules.Campaigns.First(c => c.Level == 1);
        library.Save(first with { Id = "my-campaign", Language = Language.English, Title = new("Mine", "Mine"), Summary = new("Mine", "Mine") });

        var levels = new Rpg.Game.Settings.SettingLibrary(Rules, store).Campaigns.Select(c => c.Level).ToList();
        Assert.Equal(levels.Order(), levels);
        Assert.Equal(["willow-vale-chronicles", "highcairn-guild", "slate-reach-chronicles"], Rules.Campaigns.Take(3).Select(c => c.Id));
    }

    [Fact]
    public void AFightStartedByHand_AgainstAPlannedFightsCreature_IsThatPlannedFight()
    {
        var adventure = Rules.Adventures.First(a => a.Id == "willowford-shrine");
        var progress = Rpg.Game.Adventures.AdventureProgress.Start(adventure);
        progress.SceneId = "forest";
        var actions = Rules.Actions(Language.French);
        var byHand = new GmResponse("", [Rpg.Game.Rules.GmAction.Create("start_combat", new { monster = "loup", count = 1, distance = "au contact" })], Fight: "aucun");

        var adopted = AdventureActions.AdoptPlannedFight(byHand, adventure, progress, Rules, actions, Language.French);

        Assert.Equal("Combat contre le loup", adopted.Fight);
        Assert.Empty(adopted.Actions);
        var other = byHand with { Actions = [Rpg.Game.Rules.GmAction.Create("start_combat", new { monster = "Rat géant", count = 1, distance = "proche" })] };
        Assert.Same(other, AdventureActions.AdoptPlannedFight(other, adventure, progress, Rules, actions, Language.French));
    }

    [Fact]
    public void APlannedFightNamedAndStartedByHand_DropsTheDuplicates()
    {
        var adventure = Rules.Adventures.First(a => a.Id == "willowford-shrine");
        var progress = Rpg.Game.Adventures.AdventureProgress.Start(adventure);
        progress.SceneId = "forest";
        var actions = Rules.Actions(Language.French);
        var other = Rpg.Game.Rules.GmAction.Create("give_money", new { amount = 1, currency = "po", reason = "" });
        var both = new GmResponse("", [Rpg.Game.Rules.GmAction.Create("start_combat", new { monster = "loup", count = 1, distance = "au contact" }), other],
            Fight: "Combat contre le loup");

        var adopted = AdventureActions.AdoptPlannedFight(both, adventure, progress, Rules, actions, Language.French);

        Assert.Equal("Combat contre le loup", adopted.Fight);
        Assert.Equal([other], adopted.Actions);
    }

    [Fact]
    public void AfterTheLastPlannedFight_TheSceneExitsAreRecalled()
    {
        var adventure = Rules.Adventures.First(a => a.Id == "willowford-shrine");
        var progress = Rpg.Game.Adventures.AdventureProgress.Start(adventure);
        progress.SceneId = "forest";

        var hint = AdventureActions.ExitsAfterFights(adventure, progress, Language.French);

        Assert.Contains("Plus aucun combat prévu dans cette scène. Sorties : « Les ruines du sanctuaire » quand : Une fois le loup passé", hint);
        progress.SceneId = "return";
        Assert.Equal("", AdventureActions.ExitsAfterFights(adventure, progress, Language.French)); // final scene
    }

    [Fact]
    public void ShippedWorldsAndCampaigns_AreValid()
    {
        var world = Assert.Single(Rules.Worlds, w => w.Id == "sunreach-lands");
        var campaign = Assert.Single(Rules.Campaigns, c => c.Id == "willow-vale-chronicles");
        Assert.Empty(world.Validate(Rules));
        Assert.Empty(campaign.Validate(world, id => Rules.Adventures.FirstOrDefault(a => a.Id == id), Rules));
        Assert.Contains("willowford-shrine", campaign.Adventures);
    }

    /// <summary>The second campaign: levels 6 to 10, four adventures of rising level, a party of two, a magic item in each.</summary>
    [Fact]
    public void TheSlateReachCampaign_IsValid_RisesInLevel_AndPlacesMagicItems()
    {
        var world = Assert.Single(Rules.Worlds, w => w.Id == "sunreach-lands");
        var campaign = Assert.Single(Rules.Campaigns, c => c.Id == "slate-reach-chronicles");
        Assert.Empty(world.Validate(Rules));
        Assert.Empty(campaign.Validate(world, id => Rules.Adventures.FirstOrDefault(a => a.Id == id), Rules));
        Assert.Equal(6, campaign.Level);
        Assert.Equal(2, campaign.PartySize);
        var adventures = campaign.Adventures.Select(id => Rules.Adventures.Single(a => a.Id == id)).ToList();
        Assert.Equal([6, 7, 8, 9], adventures.Select(a => a.Level));
        Assert.All(adventures, a => Assert.Equal(2, a.PartySize));
        var magic = adventures.ToDictionary(a => a.Id, a => a.Scenes.SelectMany(s => s.Items)
            .Select(i => Consumables.FindInCatalog(Rules.Catalog, i.Name.English)).Where(i => i?.Rarity is not null).Select(i => i!.Id).ToList());
        Assert.Equal(["ring-of-protection"], magic["wreckers-of-black-point"]);
        Assert.Equal(["periapt-of-wound-closure"], magic["drowned-abbey"]);
        Assert.Equal(["gauntlets-of-ogre-power"], magic["giants-pass"]);
        Assert.Equal(["amulet-of-health"], magic["mount-cinder"]);
        // The monsters go up to the CR 6 of the final fights, the first adventure's start is the campaign's place.
        var monsters = adventures.SelectMany(a => a.Scenes).SelectMany(s => s.Encounters).SelectMany(e => e.Foes).Select(f => Rules.Catalog.Monsters[f.Creature]).ToList();
        Assert.Contains(monsters, m => m.Experience >= 2300);
        Assert.Contains(world.Locations, l => l.Id == campaign.Start);
    }

    /// <summary>The third campaign: levels 11 to 15, four adventures of rising level, a party of two, a magic item in each.</summary>
    [Fact]
    public void TheDrownedMarchesCampaign_IsValid_RisesInLevel_AndPlacesMagicItems()
    {
        var world = Assert.Single(Rules.Worlds, w => w.Id == "sunreach-lands");
        var campaign = Assert.Single(Rules.Campaigns, c => c.Id == "drowned-marches-chronicles");
        Assert.Empty(world.Validate(Rules));
        Assert.Empty(campaign.Validate(world, id => Rules.Adventures.FirstOrDefault(a => a.Id == id), Rules));
        Assert.Equal(11, campaign.Level);
        Assert.Equal(2, campaign.PartySize);
        var adventures = campaign.Adventures.Select(id => Rules.Adventures.Single(a => a.Id == id)).ToList();
        Assert.Equal([11, 12, 13, 14], adventures.Select(a => a.Level));
        Assert.All(adventures, a => Assert.Equal(2, a.PartySize));
        var magic = adventures.ToDictionary(a => a.Id, a => a.Scenes.SelectMany(s => s.Items)
            .Select(i => Consumables.FindInCatalog(Rules.Catalog, i.Name.English)).Where(i => i?.Rarity is not null).Select(i => i!.Id).ToList());
        Assert.Equal(["brooch-of-shielding"], magic["what-the-mire-keeps"]);
        Assert.Equal(["chain-mail-plus-2"], magic["shelf-toll"]);
        Assert.Equal(["ring-of-mind-shielding"], magic["brimstone-pit"]);
        Assert.Equal(["shield-plus-3"], magic["the-drowned-sovereign"]);
        // The monsters go up to the CR 10 of the final fights, the first adventure's start is the campaign's place.
        var monsters = adventures.SelectMany(a => a.Scenes).SelectMany(s => s.Encounters).SelectMany(e => e.Foes).Select(f => Rules.Catalog.Monsters[f.Creature]).ToList();
        Assert.Contains(monsters, m => m.Experience >= 5900);
        Assert.Contains(world.Locations, l => l.Id == campaign.Start);
    }

    /// <summary>The first campaign is balanced for the hero and one companion (alone, most classes lose from level 2).</summary>
    [Fact]
    public void TheFirstCampaign_AdvisesAPartyOfTwo()
    {
        var campaign = Rules.Campaigns.Single(c => c.Id == "willow-vale-chronicles");
        Assert.Equal(2, campaign.PartySize);
        Assert.All(campaign.Adventures, id => Assert.Equal(2, Rules.Adventures.Single(a => a.Id == id).PartySize));
    }

    /// <summary>
    /// An item placed by an adventure becomes a rules item through its name: both names must name the same catalog item
    /// (a typo would turn a magic item into a story item without effect).
    /// </summary>
    [Fact]
    public void AdventureItems_NamedLikeRulesItems_AreTheSameItemInBothLanguages()
    {
        foreach (var item in Rules.Adventures.SelectMany(a => a.Scenes).SelectMany(s => s.Items))
        {
            var french = Consumables.FindInCatalog(Rules.Catalog, item.Name.French);
            var english = Consumables.FindInCatalog(Rules.Catalog, item.Name.English);
            Assert.True(french?.Id == english?.Id, $"{item.Id}: {french?.Id ?? "story item"} / {english?.Id ?? "story item"}");
        }
    }

    /// <summary>From its second adventure on, the first campaign rewards the character with magic items the engine applies.</summary>
    [Fact]
    public void TheFirstCampaign_PlacesMagicItemsInItsAdventures()
    {
        var campaign = Rules.Campaigns.Single(c => c.Id == "willow-vale-chronicles");
        var magic = campaign.Adventures.ToDictionary(id => id, id => Rules.Adventures.Single(a => a.Id == id).Scenes
            .SelectMany(s => s.Items)
            .Select(i => Consumables.FindInCatalog(Rules.Catalog, i.Name.English))
            .Where(i => i?.Rarity is not null).Select(i => i!.Id).ToList());
        Assert.Equal(["goggles-of-night"], magic["mistmere-relics"]);
        Assert.Equal(["cloak-of-protection"], magic["marsh-drowned-rite"]);
        Assert.Equal(["boots-of-elvenkind"], magic["tour-du-guet-nord"]);
        Assert.Equal(["potion-of-resistance-necrotic", "stone-of-good-luck"], magic["harvest-requiem"]);
    }

    /// <summary>The campaign's adventures are written for its world: their scenes are set in the world's places.</summary>
    [Fact]
    public void CampaignAdventures_UseTheWorldsPlaces()
    {
        foreach (var campaign in Rules.Campaigns)
        {
            var world = Rules.Worlds.Single(w => w.Id == campaign.World);
            foreach (var adventure in campaign.AllAdventures().Select(id => Rules.Adventures.Single(a => a.Id == id)))
            {
                Assert.Equal(world.Id, adventure.World);
                // An open world's quests go to side places of their own; its first and last scenes are in the world (the guild, the dungeon).
                if (campaign.OpenWorld is null)
                    Assert.All(adventure.Scenes, s => Assert.Null(s.Location));
                else
                    Assert.All(adventure.Scenes.Where(s => s.IsFinal).Prepend(adventure.Scenes[0]), s => Assert.NotNull(s.Place));
                foreach (var language in new[] { Language.French, Language.English })
                {
                    // The adventure's NPCs are not duplicated in the world.
                    foreach (var npc in adventure.Npcs)
                        Assert.DoesNotContain(world.Npcs, n => WorldState.SameName(n.Name[language], npc.Name[language]));
                }
            }
        }
    }

    [Fact]
    public void ACampaignGame_StartsAtTheCampaignsPlace()
    {
        var library = new Rpg.Game.Settings.SettingLibrary(Rules, new Rpg.Game.Storage.MemoryDocumentStore());
        var (setting, adventure) = library.Setup(null, "willow-vale-chronicles", null);

        var session = GameSession.Create("g", "G", Rules, Rules.CreateCharacter(Pip()), Language.English, 1, adventure: adventure, setting: setting);

        Assert.Equal("Leaning Willow Inn", session.World.CurrentLocation!.Name);
        Assert.Equal("willowford-shrine", session.Adventure!.AdventureId);
        Assert.Contains(session.World.Quests, q => q.Title == "Find Toby");
        var prompt = GmPrompts.System(session, Rules, Rules.CreateCharacter(Pip()), [.. WorldActions.Definitions(Language.English), .. Rules.Actions(Language.English)],
            Rules.Adventures.Single(a => a.Id == "willowford-shrine"));
        Assert.Contains("## Setting: The Sunreach Lands", prompt);
        Assert.Contains("Located in: Willowford > Willow Vale > The Sunreach Lands", prompt);
        Assert.Contains("Pell the Peddler", prompt);
    }

    /// <summary>The campaign goes on with its second adventure once the first one is concluded.</summary>
    [Fact]
    public async Task TheCampaign_ChainsItsShippedAdventures()
    {
        var library = new Rpg.Game.Settings.SettingLibrary(Rules, new Rpg.Game.Storage.MemoryDocumentStore());
        var (setting, adventure) = library.Setup(null, "willow-vale-chronicles", null);
        var session = GameSession.Create("g", "G", Rules, Rules.CreateCharacter(Pip()), Language.French, 1, adventure: adventure, setting: setting);
        session.Adventure!.SceneId = "return";
        session.Adventure.Visited.Add("return");
        var provider = new ScriptedProvider([
            System.Text.Json.JsonSerializer.Serialize(new { narration = "Tobie retrouve sa mère.", actions = Array.Empty<object>(), scene = "(fin de l'aventure)" }),
            System.Text.Json.JsonSerializer.Serialize(new { narration = "Le hameau fête votre retour.", actions = Array.Empty<object>() }),
            // The final rewards left out are asked once (missedRewards); sent back unchanged, they are forgone.
            System.Text.Json.JsonSerializer.Serialize(new { narration = "Le hameau fête votre retour.", actions = Array.Empty<object>() }),
            "Résumé du retour.",
            "Résumé du chapitre.",
            System.Text.Json.JsonSerializer.Serialize(new { narration = "Quelques jours plus tard, à Brumelac, Sœur Ysolde vous attend.", actions = Array.Empty<object>(), scene = "Le temple des Moissons" }),
        ]);
        var engine = new GameEngine(session, Rules, provider);

        await engine.PlayAsync("Je ramène Tobie à sa mère.");

        Assert.Equal("mistmere-relics", engine.Session.Adventure!.AdventureId);
        Assert.Equal(["willowford-shrine"], engine.Session.CompletedAdventures);
        Assert.Contains(engine.Session.World.Quests, q => q.Title == "Les calices de Mélisse");
        Assert.Contains("la campagne continue avec l'aventure « Les reliques de Brumelac »", provider.Requests[^1].Messages[^1].Content);
        Assert.Equal((2, 5), engine.Session.Setting!.CampaignPosition("mistmere-relics"));
    }

    /// <summary>Every planned roll is a valid action of the system, in both languages of the game.</summary>
    [Fact]
    public void PlannedRolls_AreValidActions()
    {
        var character = Rules.CreateCharacter(Pip());
        foreach (var adventure in Rules.Adventures)
        {
            foreach (var scene in adventure.Scenes)
            {
                Assert.All(scene.Checks, check => Assert.NotNull(check.Roll));
                foreach (var language in new[] { Language.French, Language.English })
                {
                    var progress = new Rpg.Game.Adventures.AdventureProgress { AdventureId = adventure.Id, SceneId = scene.Id };
                    foreach (var check in scene.Checks)
                    {
                        var (roll, error) = AdventureActions.PlannedRoll(check.Action[language], adventure, progress, Rules.Actions(language), language);
                        Assert.Null(error);
                        Assert.Null(character.Validate(roll!));
                        Assert.Equal(check.Action[language], roll!.GetString("reason"));
                    }
                }
            }
        }
    }

    /// <summary>A lone character of the adventure's level must survive every planned fight: at most the High XP budget.</summary>
    [Fact]
    public void Encounters_FitTheBudgetOfALoneCharacter()
    {
        foreach (var adventure in Rules.Adventures)
        {
            foreach (var scene in adventure.Scenes)
            {
                foreach (var encounter in scene.Encounters)
                {
                    var monsters = encounter.Foes.SelectMany(f => Enumerable.Repeat(Rules.Catalog.Monsters[f.Creature], f.Count));
                    var difficulty = EncounterDifficulty.Evaluate([adventure.Level], monsters);
                    Assert.True(difficulty.Level <= EncounterDifficultyLevel.High, $"{adventure.Id}/{scene.Id}: {difficulty.Describe().English}");
                }
            }
        }
    }

    [Theory]
    [InlineData(Language.French, "1 × Loup (50 PX) : start_combat monster « Loup », count 1, distance « proche »")]
    [InlineData(Language.English, "1 × Wolf (50 XP): start_combat monster \"Wolf\", count 1, distance \"near\"")]
    public void EveryScene_RendersInTheGameLanguage(Language language, string wolf)
    {
        var adventure = Rules.Adventures.Single(a => a.Id == "willowford-shrine");
        var character = Rules.CreateCharacter(Pip());
        var session = GameSession.Create("g", "G", Rules, character, language, seed: 1, adventure: adventure);
        var engine = new GameEngine(session, Rules, new ScriptedProvider([]));

        foreach (var scene in adventure.Scenes)
        {
            session.Adventure!.SceneId = scene.Id;
            var prompt = AdventureActions.Prompt(adventure, session.Adventure, Rules, language, session.World);
            Assert.DoesNotContain(" | ", prompt); // a LocalizedText printed without choosing a language
            Assert.Contains(prompt.TrimEnd(), GmPrompts.System(session, Rules, character, [.. engine.Actions.Where(a => !a.PlannedOnly)], adventure));
            Assert.Contains(scene.Notes[language], prompt);
            if (scene.Id == "forest")
                Assert.Contains(wolf, prompt);
        }
        // The scene choices are titles in the game language.
        session.Adventure!.SceneId = "inn";
        Assert.Equal([adventure.Scenes[0].Title[language], adventure.Scenes[1].Title[language]], AdventureActions.SceneChoices(adventure, session.Adventure, language));
    }

    /// <summary>A stalled scene offers its planned fight not fought yet: the engine starts it without asking the GM.</summary>
    [Fact]
    public async Task AStalledScene_OffersItsPlannedFight_AndTheEngineStartsIt()
    {
        var adventure = Rules.Adventures.Single(a => a.Id == "willowford-shrine");
        var session = GameSession.Create("stalled", "Combat", Rules, Rules.CreateCharacter(Pip()), Language.French, seed: 5, adventure: adventure);
        var forest = adventure.FindScene("forest")!;
        session.Adventure!.SceneId = forest.Id;
        session.Log.Add(new AdventureSceneStarted(forest.Id, forest.Title));
        for (int i = 0; i < AdventureActions.ForcedProgressAfter(forest); i++)
            session.Log.Add(new PlayerActed("J'écoute la forêt."));
        var provider = new ScriptedProvider([]);
        var engine = new GameEngine(session, Rules, provider, options: new GameEngineOptions { NarrateEncounterHighlights = false });

        Assert.Equal("fight:0", engine.ProgressOptions[0].Id);
        Assert.Equal($"Combat : {forest.Encounters[0].Label.French}", engine.ProgressOptions[0].Label.French);
        Assert.Contains(engine.ProgressOptions, o => o.Id.StartsWith("exit:"));

        var outcome = await engine.ForceProgressAsync("fight:0");

        Assert.NotNull(engine.Encounter);
        Assert.Contains(outcome.Outputs, o => o.Text.French == "Combat : Loup (proche (9 m))");
        Assert.Empty(provider.Requests);
        Assert.Contains(AdventureProgress.FightKey("forest", 0), session.Adventure.Used);
        Assert.Empty(engine.ProgressOptions); // during the fight
    }

    /// <summary>The GM names a planned fight in the "fight" field: the engine starts it with the adventure's foes.</summary>
    [Fact]
    public async Task APlannedFightNamedByTheGm_IsStartedByTheEngine()
    {
        var adventure = Rules.Adventures.Single(a => a.Id == "willowford-shrine");
        var session = GameSession.Create("fight", "Combat", Rules, Rules.CreateCharacter(Pip()), Language.French, seed: 5, adventure: adventure);
        session.Adventure!.SceneId = "forest";
        var wolf = adventure.FindScene("forest")!.Encounters[0].Label.French;
        var provider = new ScriptedProvider([
            System.Text.Json.JsonSerializer.Serialize(new { check = "aucun", fight = wolf, narration = "Votre flèche touche le loup en plein cœur !", actions = Array.Empty<object>(), scene = "Le sentier des Ronces" }),
        ]);
        var engine = new GameEngine(session, Rules, provider, options: new GameEngineOptions { NarrateEncounterHighlights = false });

        var outcome = await engine.PlayAsync("Je tire une flèche sur le loup.");

        Assert.NotNull(engine.Encounter);
        Assert.Contains(outcome.Outputs, o => o.Text.French == "Combat : Loup (proche (9 m))");
        Assert.DoesNotContain(outcome.Outputs, o => o.Kind == GameOutputKind.Narration); // the outcome is the engine's
        var schema = provider.Requests[0].JsonSchema!.Schema.GetRawText();
        Assert.Contains("\"fight\"", schema);
        Assert.Contains("\"check\"", schema);
    }

    /// <summary>The GM starting by hand the scene's planned fight that already took place is asked once not to replay it.</summary>
    [Fact]
    public async Task APlannedFightAlreadyFought_IsNotStartedAgain()
    {
        var adventure = Rules.Adventures.Single(a => a.Id == "willowford-shrine");
        var session = GameSession.Create("again", "Encore", Rules, Rules.CreateCharacter(Pip()), Language.French, seed: 5, adventure: adventure);
        session.Adventure!.SceneId = "forest";
        session.Adventure.Used.Add(AdventureProgress.FightKey("forest", 0));
        string Answer(string narration, params object[] actions) => System.Text.Json.JsonSerializer.Serialize(
            new { scene = "Le sentier des Ronces", check = "aucun", fight = "aucun", narration, actions });
        var provider = new ScriptedProvider([
            Answer("Un loup surgit encore !", new { type = "start_combat", monster = "Loup", count = 1, distance = "proche", surprise = "aucune" }),
            Answer("Le sentier est calme ; la colline vous attend."),
        ]);
        var engine = new GameEngine(session, Rules, provider, options: new GameEngineOptions { NarrateEncounterHighlights = false });

        await engine.PlayAsync("Je reste sur le sentier.");

        Assert.Null(engine.Encounter);
        Assert.Contains("le combat prévu « Combat contre le loup » a déjà eu lieu dans cette scène", provider.Requests[^1].Messages[^1].Content);
        Assert.Equal([GmAnswerRejected.RepeatedFight], Assert.Single(engine.Session.Log.OfType<GmAnswerRejected>()).Nets);
    }

    /// <summary>
    /// The alarm bell scene plans no fight: the dead it announces are the siege's first wave. The GM fighting them by hand
    /// there (Qwen4: 2 ogre zombies and 6 zombies, a lone ranger killed) is asked once to move to the siege instead.
    /// </summary>
    [Fact]
    public async Task TheFoesOfAnExitScenesPlannedFight_FoughtBeforeGoingThere_AreSentToThatScene()
    {
        var adventure = Rules.Adventures.Single(a => a.Id == "harvest-requiem");
        var session = GameSession.Create("tocsin", "Tocsin", Rules, Rules.CreateCharacter(Pip()), Language.French, seed: 5, adventure: adventure);
        session.Adventure!.SceneId = "tocsin";
        var tocsin = adventure.FindScene("tocsin")!;
        var siege = adventure.FindScene("siege")!;
        var zombie = Rules.FoeAction(siege.Encounters[0].Foes.First(f => f.Creature == "zombie"), Language.French)!.GetText("monster");
        string Answer(string scene, string fight, params object[] actions) => System.Text.Json.JsonSerializer.Serialize(
            new { scene, check = "aucun", fight, rewards = Array.Empty<string>(), narration = "Les premiers morts sortent de la brume.", actions });
        var provider = new ScriptedProvider([
            Answer(tocsin.Title.French, "aucun", new { type = "start_combat", monster = zombie, count = 1, distance = "proche", surprise = "aucune" }),
            Answer(siege.Title.French, "aucun"),
            Answer(siege.Title.French, "aucun"), // the alarm bell's reward forgone
            Answer(siege.Title.French, siege.Encounters[0].Label.French), // the siege opens on its first wave
        ]);
        var engine = new GameEngine(session, Rules, provider, options: new GameEngineOptions { NarrateEncounterHighlights = false });

        await engine.PlayAsync("Je guette la route du nord.");

        Assert.Equal("siege", session.Adventure.SceneId);
        Assert.NotNull(engine.Encounter);
        Assert.Contains(AdventureProgress.FightKey("siege", 0), session.Adventure.Used);
        var first = engine.Session.Log.OfType<GmAnswerRejected>().First();
        Assert.Equal([GmAnswerRejected.FightAhead], first.Nets);
        Assert.Contains($"mets « scene » à « {siege.Title.French} »", provider.Requests[1].Messages[^1].Content);
    }

    /// <summary>
    /// A pickpocketing leaves the character next to the goblins: the scene's planned fight starts in melee, whether it
    /// breaks out right after the roll or once the player attacks; another planned check rolled in between starts over.
    /// </summary>
    [Theory]
    [InlineData("right after", "au contact")]
    [InlineData("later", "au contact")]
    [InlineData("another check", "proche (9 m)")]
    public async Task APlannedFight_StartsWhereThePlannedCheckLeftTheCharacter(string when, string distance)
    {
        var adventure = Rules.Adventures.Single(a => a.Id == "willowford-shrine");
        var session = GameSession.Create("steal", "Vol", Rules, Rules.CreateCharacter(Pip()), Language.French, seed: 5, adventure: adventure);
        session.Adventure!.SceneId = "ruins";
        var scene = adventure.FindScene("ruins")!;
        var steal = scene.Checks.Single(c => c.Distance is not null).Action.French;
        var other = scene.Checks.First(c => c.Distance is null && c.Roll is not null).Action.French;
        var fight = scene.Encounters[0].Label.French;
        string Answer(string check, string fightLabel) => System.Text.Json.JsonSerializer.Serialize(
            new { scene = scene.Title.French, check, fight = fightLabel, narration = "…", actions = Array.Empty<object>() });
        List<string> answers = [Answer(steal, "aucun")];
        if (when != "right after")
            answers.Add(Answer("aucun", "aucun")); // the result is narrated, no fight yet
        if (when == "another check")
            answers.AddRange([Answer(other, "aucun"), Answer("aucun", "aucun")]);
        answers.Add(Answer("aucun", fight));
        answers.Add(Answer("aucun", "aucun")); // in case the fight is over before the player acts
        var engine = new GameEngine(session, Rules, new ScriptedProvider(answers), options: new GameEngineOptions { NarrateEncounterHighlights = false });

        await engine.PlayAsync("Je tente de dérober le calice au cou de Grisk.");
        var outcome = await engine.RollAsync();
        if (when == "another check")
        {
            await engine.PlayAsync("Je tente autre chose.");
            await engine.RollAsync();
        }
        if (when != "right after")
            outcome = await engine.PlayAsync("Je recule vers l'escalier, puis j'attaque.");

        Assert.Contains($"Combat : Grisk, Combattant gobelin ({distance})", outcome.Outputs.Select(o => o.Text.French));
        Assert.Contains($"Combat : Sbire gobelin ({distance})", outcome.Outputs.Select(o => o.Text.French));
    }

    /// <summary>A GM answering every call: the planned fight first, then narration only.</summary>
    private sealed class FightGm(string scene, string fight) : ILlmProvider
    {
        private int _calls;

        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new LlmResponse(System.Text.Json.JsonSerializer.Serialize(
                new { scene, check = "aucun", fight = _calls++ == 0 ? fight : "aucun", narration = "…", actions = Array.Empty<object>() }), "stop", null));

        public IAsyncEnumerable<string> StreamAsync(LlmRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    /// <summary>
    /// Varek is the Guard of the Greywood fight (a foe that is an NPC): the fight shows his name, and killing him records his
    /// death in the world; once dead, he is left out of the adventure's fights. Played on the first seed where the Fighter wins.
    /// </summary>
    [Fact]
    public async Task APlannedFightAgainstAnNpc_RecordsTheNpcsDeath()
    {
        var library = new Rpg.Game.Settings.SettingLibrary(Rules, new Rpg.Game.Storage.MemoryDocumentStore());
        var (setting, adventure) = library.Setup(null, "willow-vale-chronicles", "mistmere-relics");
        var scene = adventure!.FindScene("greywood")!;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var session = GameSession.Create("varek", "Varek", Rules, Rules.CreateCharacter(Combat.FightTests.Thorin()), Language.French, seed, adventure: adventure, setting: setting);
            session.Adventure!.SceneId = scene.Id;
            session.Adventure.Visited.Add(scene.Id);
            var engine = new GameEngine(session, Rules, new FightGm(scene.Title.French, scene.Encounters[0].Label.French),
                options: new GameEngineOptions { NarrateEncounterHighlights = false });

            var outcome = await engine.PlayAsync("J'attaque Varek.");
            Assert.Contains(outcome.Outputs, o => o.Text.French == "Combat : Varek, Garde (proche (9 m))");
            Assert.Contains(((Srd521Encounter)engine.Encounter!).Fight.Enemies, e => e.Name.French == "Varek" && e.Npc == "Varek");
            Assert.Contains(engine.Encounter!.View.Participants, p => p.Name.French == "Varek : Garde");
            // The fight is saved with its NPC.
            var reloaded = new GameEngine(GameRepository.Deserialize(GameRepository.Serialize(session)), Rules, new FightGm(scene.Title.French, "aucun"));
            Assert.Contains(((Srd521Encounter)reloaded.Encounter!).Fight.Enemies, e => e.Npc == "Varek");

            for (int turn = 0; turn < 50 && engine.Encounter is not null; turn++)
                await engine.ActAsync("auto");
            Assert.Null(engine.Encounter);
            var report = session.Log.OfType<EncounterEnded>().Single().Report.French;
            Assert.Contains("Varek, Garde (", report);
            var varek = session.World.FindNpc("Varek");
            if (!report.Contains("victoire"))
            {
                Assert.NotEqual(NpcStatus.Dead, varek?.Status);
                continue;
            }
            Assert.Equal(NpcStatus.Dead, varek!.Status);
            Assert.True(varek.Met);
            Assert.DoesNotContain(AdventureActions.Foes(engine.Adventure!, engine.Adventure!.FindScene("greywood")!.Encounters[0], session.Adventure, session.World),
                f => f.Npc is not null);
            return;
        }
        Assert.Fail("No seed gave the Fighter the victory.");
    }

    /// <summary>The world's NPCs a scene refers to are described to the GM in that scene.</summary>
    [Fact]
    public void AScene_DescribesTheWorldsNpcsItRefersTo()
    {
        var library = new Rpg.Game.Settings.SettingLibrary(Rules, new Rpg.Game.Storage.MemoryDocumentStore());
        var (setting, adventure) = library.Setup(null, null, "mistmere-relics");
        var session = GameSession.Create("g", "G", Rules, Rules.CreateCharacter(Pip()), Language.English, 1, adventure: adventure, setting: setting);
        var engine = new GameEngine(session, Rules, new ScriptedProvider([]));

        var prompt = GmPrompts.System(session, Rules, engine.Character, [.. WorldActions.Definitions(Language.English), .. Rules.Actions(Language.English)], engine.Adventure);

        Assert.Equal("sunreach-lands", setting!.World!.Id);
        Assert.Contains("Place: The Harvest Temple — Melissa's last temple in the vale", prompt);
        Assert.Contains("- Sister Ysolde (NPC of the world) [friendly]", prompt);
    }

    /// <summary>The result of a planned check goes to the GM with the outcome the adventure planned for it.</summary>
    [Fact]
    public async Task APlannedCheckResult_ComesWithItsPlannedOutcome()
    {
        var adventure = Rules.Adventures.Single(a => a.Id == "willowford-shrine");
        var session = GameSession.Create("check", "Test", Rules, Rules.CreateCharacter(Pip()), Language.French, seed: 5, adventure: adventure);
        var check = adventure.FindScene("inn")!.Checks.Single(c => c.Check.French.StartsWith("Investigation"));
        var provider = new ScriptedProvider([
            System.Text.Json.JsonSerializer.Serialize(new { scene = "L'auberge du Saule Penché", check = check.Action.French, narration = "Vous examinez le sol.", actions = Array.Empty<object>() }),
            System.Text.Json.JsonSerializer.Serialize(new { scene = "L'auberge du Saule Penché", check = "aucun", narration = "Des traces.", actions = Array.Empty<object>() }),
        ]);
        var engine = new GameEngine(session, Rules, provider);
        await engine.PlayAsync("J'examine les abords du moulin.");

        var outcome = await engine.RollAsync();

        var success = outcome.Outputs.Single(o => o.Kind == GameOutputKind.Roll).Text.French.Contains("réussite");
        var expected = success ? check.Success!.French : check.Failure!.French;
        Assert.Contains($"Issue prévue par l'aventure : {expected}.", provider.Requests[^1].Messages[^1].Content);
    }

    [Theory]
    [InlineData(true, "adversaires surpris")]
    [InlineData(false, "aucune")]
    public void APlannedCheckThatSurprises_StartsThePlannedFightWithTheFoesSurprised(bool success, string surprise)
    {
        var adventure = Rules.Adventures.Single(a => a.Id == "mistmere-relics");
        var progress = AdventureProgress.Start(adventure);
        progress.SceneId = "greywood";
        var check = adventure.FindScene("greywood")!.Checks.Single(c => c.Surprise is not null);
        var outcome = AdventureActions.PlannedOutcome(adventure, progress, check.Action.French, success, Language.French)!;
        Assert.Equal(success, outcome.Contains("les adversaires seront surpris"));

        var fight = adventure.FindScene("greywood")!.Encounters[0].Label.French;
        var actions = AdventureActions.PlannedFight(fight, adventure, progress, Rules, Language.French).Actions!;
        Assert.All(actions, a => Assert.Equal(surprise, a.GetString("surprise")));

        // The next planned check starts over.
        AdventureActions.UseCheck(adventure, progress, AdventureProgress.CheckKey("greywood", 0));
        Assert.Null(progress.FightSurprise);
    }

    /// <summary>The waves of the siege come on their own: the medium reminder names them until they are fought.</summary>
    [Fact]
    public void FoesComing_NamesTheSiegeWaves_NotFoughtYet()
    {
        var adventure = Rules.Adventures.Single(a => a.Id == "harvest-requiem");
        var progress = AdventureProgress.Start(adventure);
        Assert.Equal("", AdventureActions.FoesComing(adventure, progress, Rules, Language.French));
        progress.SceneId = "siege";
        var text = AdventureActions.FoesComing(adventure, progress, Rules, Language.French);
        Assert.StartsWith("Combats prévus pas encore livrés : « ", text);
        Assert.Contains("mets ce combat dans « fight »", text);
        progress.Used.Add(AdventureProgress.FightKey("siege", 0));
        progress.Used.Add(AdventureProgress.FightKey("siege", 1));
        Assert.Equal("", AdventureActions.FoesComing(adventure, progress, Rules, Language.French));
    }

    /// <summary>The demo scenario of the first adventure, played end to end without a model.</summary>
    [Fact]
    public async Task DemoScenario_FollowsTheAdventureToItsEnd()
    {
        var script = ScenarioScript.Load(Path.Combine(RepositoryRoot(), "systems", "Srd521", "scenarios", "sanctuaire-fr.json"));
        var adventure = Rules.Adventures.Single(a => a.Id == script.Adventure);
        var session = GameSession.Create("sanctuaire", "Le sanctuaire", Rules, Rules.CreateCharacter(Pip()), Language.French, seed: 4, script.Premise, adventure);
        var provider = script.CreateProvider();
        var engine = new GameEngine(session, Rules, provider);

        await engine.StartAsync();
        foreach (var input in script.Player)
        {
            await engine.PlayAsync(input);
            while (engine.Session.PendingRolls.Count > 0)
                await engine.RollAsync();
        }

        Assert.Equal(0, provider.RemainingResponses);
        // Leaving the inn without the investigation's planned reward: asked once, the GM sends its answer back, it is forgone.
        Assert.Equal([GmAnswerRejected.MissedRewards], Assert.Single(session.Log.OfType<GmAnswerRejected>()).Nets);
        Assert.Equal("inn", Assert.Single(session.Log.OfType<RewardsForgone>()).Scene);
        Assert.Empty(session.Log.OfType<ActionRejected>());
        Assert.Equal(["forest", "ruins", "return"], session.Log.OfType<AdventureSceneStarted>().Select(s => s.SceneId));
        // Over, the game is free play from then on.
        Assert.Equal([adventure.Id], session.CompletedAdventures);
        Assert.Null(session.Adventure);
        Assert.Equal(3, session.Log.OfType<RollResolved>().Count(r => r.Success == true)); // seed 4: every roll succeeds, as narrated

        var pip = (Srd521PlayerCharacter)engine.Character;
        Assert.Equal(300, pip.Sheet.Experience); // planned rewards: wolf 50, trail 25, Toby freed 50 + 75 without a fight, Toby back 100
        Assert.Equal(Pip().Purse + Money.Gp(25), pip.Sheet.Purse);
        Assert.Contains(pip.Sheet.StoryItems, i => i.Name == "Calice d'argent");
        Assert.Equal(QuestStatus.Completed, Assert.Single(session.World.Quests).Status);
        Assert.Equal("Auberge du Saule Penché", session.World.CurrentLocation?.Name);

        // One story scene per adventure scene, then a new chapter.
        Assert.Equal(["L'auberge du Saule Penché", "Le sentier des Ronces", "Les ruines du sanctuaire", "Le sanctuaire du Gué-aux-Saules"],
            session.Story.Chapters[0].Scenes.Select(s => s.Title));
        Assert.Equal(2, session.Story.Chapters.Count);
    }

    /// <summary>Halfling Rogue (Criminal).</summary>
    private static CharacterSheet Pip()
    {
        var catalog = Rules.Catalog;
        var sheet = new CharacterSheet
        {
            Id = "pip",
            Name = "Pip",
            SpeciesId = "halfling",
            BackgroundId = "criminal",
            ClassId = "rogue",
            BaseAbilityScores = new AbilityScores(Strength: 8, Dexterity: 15, Constitution: 14, Intelligence: 12, Wisdom: 13, Charisma: 10),
            AbilityIncreases = new Dictionary<Ability, int> { [Ability.Dexterity] = 2, [Ability.Constitution] = 1 },
            Choices = new Dictionary<string, IReadOnlyList<string>>
            {
                ["creation.languages"] = ["halfling", "elvish"],
                ["class.rogue.skills"] = ["Acrobatics", "Perception", "Investigation", "Deception"],
                ["class.rogue.expertise"] = ["Stealth", "Perception"],
                ["class.rogue.language"] = ["draconic"],
                ["class.rogue.weaponMastery"] = ["dagger", "shortbow"],
            },
        };
        return CharacterCreation.WithFullHitPoints(CharacterCreation.ApplyStartingEquipment(sheet, catalog, "A", "A"), catalog);
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Rpg.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}

/// <summary>The death of the player character ends the game.</summary>
public class CharacterDeathTests
{
    private sealed class DeathGm : ILlmProvider
    {
        private int _calls;

        public List<LlmRequest> Requests { get; } = [];

        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            var content = _calls++ == 0
                ? """{ "narration": "Des gobelins surgissent.", "actions": [ { "type": "start_combat", "monster": "Combattant gobelin", "count": 2, "distance": "au contact" } ] }"""
                : """{ "narration": "Ainsi finit le voyage.", "actions": [] }""";
            return Task.FromResult(new LlmResponse(content, "stop", null));
        }

        public IAsyncEnumerable<string> StreamAsync(LlmRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    [Fact]
    public async Task ADeadCharacter_EndsTheGame()
    {
        var rules = Srd521GameRules.Instance;
        // The first seed (deterministic) where a 1-HP Fighter dies against two goblins (an improvised fight stays within the High budget).
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var sheet = Combat.FightTests.Thorin() with { CurrentHitPoints = 1 };
            var session = GameSession.Create("death", "Mort", rules, rules.CreateCharacter(sheet), Language.French, seed);
            var gm = new DeathGm();
            var engine = new GameEngine(session, rules, gm, options: new GameEngineOptions { NarrateEncounterHighlights = false });
            var outputs = new List<GameOutput>((await engine.PlayAsync("J'avance.")).Outputs);
            for (int i = 0; i < 30 && engine.Encounter is not null; i++)
                outputs.AddRange((await engine.ActAsync("end")).Outputs);
            if (!engine.IsOver)
                continue;

            Assert.True(((Srd521PlayerCharacter)rules.LoadCharacter(session.Character)).Sheet.Dead);
            Assert.Contains("a succombé : la partie est terminée", gm.Requests[^1].Messages[^2].Content + gm.Requests[^1].Messages[^1].Content);
            Assert.Equal(GmResponse.NarrationSchema.Name, gm.Requests[^1].JsonSchema?.Name);
            Assert.Equal("Partie terminée : Thorin a succombé.", outputs[^1].Text.French);
            Assert.Single(session.Log.OfType<CharacterDied>());
            var ex = await Assert.ThrowsAsync<LocalizedException>(() => engine.PlayAsync("Je me relève."));
            Assert.Equal("Partie terminée : Thorin a succombé.", ex.Text.French);
            Assert.True(new GameEngine(GameRepository.Deserialize(GameRepository.Serialize(session)), rules, gm).IsOver);
            return;
        }
        Assert.Fail("No seed killed the character.");
    }

    [Fact]
    public async Task AStableCharacter_WakesUpWithOneHitPoint_AfterADefeat()
    {
        var rules = Srd521GameRules.Instance;
        // The first seed (deterministic) where a 1-HP Fighter falls against two goblins and becomes Stable.
        for (ulong seed = 1; seed <= 80; seed++)
        {
            var sheet = Combat.FightTests.Thorin() with { CurrentHitPoints = 1 };
            var session = GameSession.Create("defeat", "Défaite", rules, rules.CreateCharacter(sheet), Language.French, seed);
            var gm = new DeathGm();
            var engine = new GameEngine(session, rules, gm, options: new GameEngineOptions { NarrateEncounterHighlights = false });
            await engine.PlayAsync("J'avance.");
            for (int i = 0; i < 30 && engine.Encounter is not null; i++)
                await engine.ActAsync("end");
            if (engine.IsOver || engine.Encounter is not null)
                continue;
            var after = ((Srd521PlayerCharacter)rules.LoadCharacter(session.Character)).Sheet;
            if (after.CurrentHitPoints > 1)
                continue; // won the fight

            Assert.Equal(1, after.CurrentHitPoints);
            Assert.DoesNotContain(Rpg.Systems.Srd521.Conditions.Condition.Unconscious, after.ActiveConditions);
            Assert.Contains("reprend connaissance 1d4 heures plus tard avec 1 PV", gm.Requests[^1].Messages[^1].Content);
            await engine.PlayAsync("Je me relève.");
            return;
        }
        Assert.Fail("No seed left the character Stable.");
    }
}

public class FightExperienceTests
{
    [Fact]
    public async Task TheGm_CannotAwardTheXpOfAFightTwice()
    {
        var rules = Srd521GameRules.Instance;
        var session = GameSession.Create("xp", "PX", rules, rules.CreateCharacter(Combat.FightTests.Thorin()), Language.French, 3);
        var provider = new ScriptedProvider([
            """{ "narration": "Deux gobelins surgissent.", "actions": [ { "type": "start_combat", "monster": "Combattant gobelin", "count": 2, "distance": "au contact" } ] }""",
            """{ "narration": "Victoire !", "actions": [ { "type": "award_xp", "amount": 100, "reason": "combat" } ] }""",
            """{ "narration": "Victoire !", "actions": [] }""",
            """{ "narration": "Bien joué.", "actions": [ { "type": "award_xp", "amount": 100, "reason": "quête" } ] }""",
        ]);
        var engine = new GameEngine(session, rules, provider, options: new GameEngineOptions { NarrateEncounterHighlights = false });
        await engine.PlayAsync("J'avance.");
        for (int i = 0; i < 30 && engine.Encounter is not null; i++)
            await engine.ActAsync("auto");

        var thorin = (Srd521PlayerCharacter)engine.Character;
        Assert.Equal(100, thorin.Sheet.Experience);
        Assert.Contains("Les 100 PX de ce combat ont déjà été attribués", provider.Requests[^1].Messages[^1].Content);

        // Later, an award of the same amount is legitimate.
        await engine.PlayAsync("Je ramène la tête du chef au village.");
        Assert.Equal(200, thorin.Sheet.Experience);
    }
}

public class RestDecisionTests
{
    [Fact]
    public async Task TheRestField_AppliesALongRest()
    {
        var rules = Srd521GameRules.Instance;
        var sheet = Combat.FightTests.Thorin() with { CurrentHitPoints = 2 };
        var session = GameSession.Create("rest", "Repos", rules, rules.CreateCharacter(sheet), Language.French, 1);
        var provider = new ScriptedProvider([
            """{ "rest": "aucun", "narration": "Une auberge.", "actions": [] }""",
            """{ "rest": "nuit de sommeil (repos long)", "narration": "Vous dormez jusqu'à l'aube.", "actions": [] }""",
        ]);
        var engine = new GameEngine(session, rules, provider);
        await engine.StartAsync();
        Assert.Contains("\"rest\"", provider.Requests[0].JsonSchema!.Schema.GetProperty("required").GetRawText());

        await engine.PlayAsync("Je prends une chambre, je dîne et je dors, puis je repars au matin.");

        var after = ((Srd521PlayerCharacter)rules.LoadCharacter(session.Character)).Sheet;
        Assert.Equal(13, after.CurrentHitPoints);
    }
}

/// <summary>Fights the GM starts by hand: against an NPC who is here, and again after a lost fight.</summary>
public class ImprovisedFightTests
{
    private static readonly Srd521GameRules Rules = Srd521GameRules.Instance;

    /// <summary>Answers in order, the last one repeated.</summary>
    private sealed class QueueGm(params string[] answers) : ILlmProvider
    {
        private int _calls;

        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new LlmResponse(answers[Math.Min(_calls++, answers.Length - 1)], "stop", null));

        public IAsyncEnumerable<string> StreamAsync(LlmRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    /// <summary>
    /// Once the Greywood fight is used, the GM starts a fight against "Garde" by hand: one of them is Varek (the Guard of the
    /// scene's fight, hostile), the other one stays a nameless guard.
    /// </summary>
    [Fact]
    public async Task AFightAgainstTheCreatureOfAHostileNpcHere_NamesTheNpc()
    {
        var library = new Rpg.Game.Settings.SettingLibrary(Rules, new Rpg.Game.Storage.MemoryDocumentStore());
        var (setting, adventure) = library.Setup(null, "willow-vale-chronicles", "mistmere-relics");
        var scene = adventure!.FindScene("greywood")!;
        var session = GameSession.Create("varek", "Varek", Rules, Rules.CreateCharacter(Combat.FightTests.Thorin()), Language.French, 3, adventure: adventure, setting: setting);
        session.Adventure!.SceneId = scene.Id;
        session.Adventure.Visited.Add(scene.Id);
        session.Adventure.Used.Add(Rpg.Game.Adventures.AdventureProgress.FightKey(scene.Id, 0));
        var gm = new QueueGm(System.Text.Json.JsonSerializer.Serialize(new
        {
            scene = scene.Title.French, check = "aucun", fight = "aucun", narration = "…",
            actions = new object[] { new { type = "start_combat", monster = "Garde", count = 2, distance = "proche", surprise = "aucune" } },
        }));
        var engine = new GameEngine(session, Rules, gm, options: new GameEngineOptions { NarrateEncounterHighlights = false });

        var outcome = await engine.PlayAsync("J'attaque les pilleurs.");

        Assert.Contains(outcome.Outputs, o => o.Text.French == "Combat : Varek, Garde (proche (9 m))");
        var enemies = ((Srd521Encounter)engine.Encounter!).Fight.Enemies;
        Assert.Equal(2, enemies.Count);
        Assert.Single(enemies, e => e.Npc == "Varek");
    }

    [Fact]
    public void NameFoe_OnlyNamesAnUnnamedFightAgainstThatCreature()
    {
        var fight = Rpg.Game.Rules.GmAction.Create("start_combat", new { monster = "Garde", count = 1, distance = "proche", surprise = "aucune" });

        var named = Assert.Single(Rules.NameFoe(fight, "guard", "Varek")!);
        Assert.Equal("Varek", named.GetText("name"));
        Assert.Equal("Garde", named.GetText("monster"));
        Assert.Null(Rules.NameFoe(fight, "bandit", "Varek"));
        Assert.Null(Rules.NameFoe(named, "guard", "Hugo"));
        Assert.Null(Rules.NameFoe(Rpg.Game.Rules.GmAction.Create("award_xp", new { amount = 10, reason = "x" }), "guard", "Varek"));
    }

    /// <summary>
    /// A 1-HP Fighter loses against two goblins and wakes up; the GM starts a fight against a goblin again in the same scene:
    /// the survivors of the first fight come back with their wounds instead of a fresh goblin.
    /// </summary>
    [Fact]
    public async Task AFightStartedAgainAfterADefeat_ResumesAgainstTheSurvivors()
    {
        for (ulong seed = 1; seed <= 80; seed++)
        {
            var sheet = Combat.FightTests.Thorin() with { CurrentHitPoints = 1 };
            var session = GameSession.Create("rematch", "Revanche", Rules, Rules.CreateCharacter(sheet), Language.French, seed);
            var gm = new QueueGm(
                """{ "narration": "Des gobelins surgissent.", "actions": [ { "type": "start_combat", "monster": "Combattant gobelin", "count": 2, "distance": "au contact" } ] }""",
                """{ "narration": "Vous vous réveillez, les gobelins ricanent.", "actions": [] }""",
                """{ "narration": "Un gobelin vous attaque.", "actions": [ { "type": "start_combat", "monster": "Combattant gobelin", "count": 1, "distance": "proche" } ] }""");
            var engine = new GameEngine(session, Rules, gm, options: new GameEngineOptions { NarrateEncounterHighlights = false });
            await engine.PlayAsync("J'avance.");
            for (int i = 0; i < 30 && engine.Encounter is not null; i++)
                await engine.ActAsync("end");
            if (engine.IsOver || engine.Encounter is not null || session.LostEncounter is null)
                continue; // won, or died
            var survivors = System.Text.Json.JsonSerializer.Deserialize<List<EnemyGroup>>(session.LostEncounter.Survivors, CharacterSheetJson.Options)!;
            // The save keeps them.
            Assert.NotNull(GameRepository.Deserialize(GameRepository.Serialize(session)).LostEncounter);

            var outcome = await engine.PlayAsync("Je ramasse mon arme et je me relève.");

            // The fight may already be over (a 1-HP character): its first lines show who came back.
            var expected = "Le combat reprend contre les survivants : "
                + string.Join(", ", survivors.Select(g => $"Combattant gobelin ({g.HitPoints}/10 PV)")) + ".";
            Assert.Contains(outcome.Outputs, o => o.Text.French == expected);
            Assert.DoesNotContain(outcome.Outputs, o => o.Text.French.Contains("Combattant gobelin 3"));
            Assert.Null(session.LostEncounter);
            return;
        }
        Assert.Fail("No seed left the character Stable after a defeat.");
    }
}

/// <summary>The third campaign: levels 16 to 20, five adventures of rising level, a party of two, a magic item in each.</summary>
public class RivenVeilCampaignContentTests
{
    private static readonly Srd521GameRules Rules = Srd521GameRules.Instance;

    [Fact]
    public void TheRivenVeilCampaign_IsValid_RisesInLevel_AndPlacesMagicItems()
    {
        var world = Assert.Single(Rules.Worlds, w => w.Id == "sunreach-lands");
        var campaign = Assert.Single(Rules.Campaigns, c => c.Id == "riven-veil-chronicles");
        Assert.Empty(world.Validate(Rules));
        Assert.Empty(campaign.Validate(world, id => Rules.Adventures.FirstOrDefault(a => a.Id == id), Rules));
        Assert.Equal(16, campaign.Level);
        Assert.Equal(2, campaign.PartySize);
        var adventures = campaign.Adventures.Select(id => Rules.Adventures.Single(a => a.Id == id)).ToList();
        Assert.Equal([16, 17, 18, 19, 20], adventures.Select(a => a.Level));
        Assert.All(adventures, a => Assert.Equal(2, a.PartySize));
        var magic = adventures.ToDictionary(a => a.Id, a => a.Scenes.SelectMany(s => s.Items)
            .Select(i => Consumables.FindInCatalog(Rules.Catalog, i.Name.English)).Where(i => i?.Rarity is not null).Select(i => i!.Id).ToList());
        Assert.Equal(["headband-of-intellect"], magic["glass-spire"]);
        Assert.Equal(["ring-of-mind-shielding", "potion-of-resistance-necrotic"], magic["blackmire-vault"]);
        Assert.Equal(["cloak-of-elvenkind"], magic["veiled-wood"]);
        Assert.Equal(["chain-mail-plus-3", "potion-of-resistance-lightning"], magic["stormwall-bastion"]);
        Assert.Equal(["ring-of-protection", "longsword-plus-3"], magic["hollow-throne"]);
        // The monsters go up to the marilith's CR 16, the hardest single foe simulation keeps as a planned encounter: the
        // balor (CR 19, exactly the lone level 20 character's High budget of 22,000 XP) fits that budget but killed the
        // Wizard in most FightSimulation runs (one creature, too much burst damage per hit), so Nhalkarath's own stat
        // block is never a planned foe — his demon horde (glabrezu, hezrou, vrock) stands in for him instead. Every
        // ancient dragon, the lich, the solar, the kraken, the pit fiend and the tarasque (CR 20 to 30) are heavier than
        // the budget alone, so none of them is a planned encounter of this campaign either.
        var monsters = adventures.SelectMany(a => a.Scenes).SelectMany(s => s.Encounters).SelectMany(e => e.Foes).Select(f => Rules.Catalog.Monsters[f.Creature]).ToList();
        Assert.Contains(monsters, m => m.Id == "marilith");
        Assert.DoesNotContain(monsters, m => m.Id == "balor");
        Assert.All(monsters, m => Assert.True(m.Experience <= 22000, $"{m.Id}: {m.Experience} XP"));
        Assert.Contains(world.Locations, l => l.Id == campaign.Start);
    }
    /// <summary>The open world of Highcairn: one floor of the Undercairn and four or five quests for each level from 1 to 5.</summary>
    [Fact]
    public void TheHighcairnOpenWorld_HasAFloorAndQuestsForEachLevel()
    {
        var campaign = Rules.Campaigns.Single(c => c.Id == "highcairn-guild");
        var open = campaign.OpenWorld!;
        // The campaign itself holds the floors only, which follow one another: the quests are independent.
        Assert.Equal(open.Floors, campaign.Adventures);
        var adventures = campaign.AllAdventures().Select(id => Rules.Adventures.Single(a => a.Id == id)).ToList();
        Assert.Equal([1, 2, 3, 4, 5], open.Floors.Select(id => adventures.Single(a => a.Id == id).Level));
        foreach (var level in Enumerable.Range(1, 5))
            Assert.InRange(open.BoardQuests(campaign).Count(id => adventures.Single(a => a.Id == id).Level == level), 4, 5);
        Assert.All(adventures, a => Assert.Equal(2, a.PartySize));
        // A new game starts in town, the board drawn for a level 1 hero.
        var library = new Rpg.Game.Settings.SettingLibrary(Rules, new Rpg.Game.Storage.MemoryDocumentStore());
        var (setting, start) = library.Setup(null, "highcairn-guild", null);
        var session = GameSession.Create("g", "G", Rules, Rules.CreateCharacter(Rpg.Systems.Srd521.Characters.Pregenerated.OfClass("rogue")!), Language.English, 1, adventure: start, setting: setting);
        Assert.Null(session.Adventure);
        Assert.Equal("The Adventurers' Guild", session.World.CurrentLocation!.Name);
        // The generic quest joins the written ones once the engine opens the game (TheHighcairnBoard_MayHoldGenericQuests).
        Assert.Equal((4, 1), (open.Board, open.Generic!.Posted));
        Assert.Equal(open.Board - open.Generic.Posted, session.Board.Count);
        Assert.All(session.Board, id => Assert.Equal(1, setting!.FindAdventure(id)!.Level));
    }

    /// <summary>The SRD's generic quests on Highcairn's board: written for its people and places, taken like any other.</summary>
    [Fact]
    public async Task TheHighcairnBoard_MayHoldGenericQuests()
    {
        var library = new Rpg.Game.Settings.SettingLibrary(Rules, new Rpg.Game.Storage.MemoryDocumentStore());
        var (written, _) = library.Setup(null, "highcairn-guild", null);
        var campaign = written!.Campaign! with { OpenWorld = written.Campaign!.OpenWorld! with { Generic = new() { Posted = 2 } } };
        Assert.Empty(campaign.Validate(written.World, id => Rules.Adventures.FirstOrDefault(a => a.Id == id), Rules));
        var session = GameSession.Create("g", "G", Rules, Rules.CreateCharacter(Rpg.Systems.Srd521.Characters.Pregenerated.OfClass("rogue")!), Language.English, 1,
            setting: new Rpg.Game.Settings.GameSetting { World = written.World, Campaign = campaign, Adventures = written.Adventures });
        string Stay(string narration) => System.Text.Json.JsonSerializer.Serialize(new { narration, actions = Array.Empty<object>(), scene = "(stay in town)" });
        var engine = new GameEngine(session, Rules, new Rpg.AI.ScriptedProvider([Stay("The guild hums."), "Summary.", "Summary.",
            .. Enumerable.Range(0, 6).Select(i => Stay($"The road, {i}."))]), options: new GameEngineOptions { RewriteQuests = false });
        await engine.StartAsync();

        var generic = session.Board.Where(id => id.StartsWith("quest-")).ToList();
        Assert.Equal((campaign.OpenWorld!.Board, 2), (session.Board.Count, generic.Count));
        await engine.ForceProgressAsync("town:" + generic[0]);
        Assert.Equal(generic[0], session.Adventure!.AdventureId);
        Assert.Equal([generic[0]], session.Quests.Taken);
    }

    /// <summary>
    /// The guild's board follows the party's strength: at level 3 a hero alone is offered the easier quests of the levels below,
    /// a party of two the quests of its level, a full party of four the next level's.
    /// </summary>
    [Fact]
    public void TheHighcairnBoard_FollowsThePartysStrength()
    {
        var library = new Rpg.Game.Settings.SettingLibrary(Rules, new Rpg.Game.Storage.MemoryDocumentStore());
        var (setting, _) = library.Setup(null, "highcairn-guild", null);
        var open = setting!.Campaign!.OpenWorld!;
        Rpg.Game.Rules.IPlayerCharacter At3(string classId) => Rules.CreateCharacter(Builds.AtLevel(Pregenerated.OfClass(classId)!, 3, Rules.Catalog));
        List<int> Board(params string[] classes)
        {
            var party = new Rpg.Game.Rules.Party(At3(classes[0]), classes.Skip(1).Select((c, i) => new Rpg.Game.Rules.PartyMember($"m{i}", At3(c))));
            var rules = Rules.Party(party);
            return [.. open.DrawBoard(setting, 3, [], Rpg.Game.Settings.OpenWorldDefinition.BoardRandom(1, 0), rules.ChallengeOf).Select(a => a.Level)];
        }

        Assert.All(Board("rogue"), level => Assert.True(level < 3));
        Assert.All(Board("rogue", "fighter"), level => Assert.Equal(3, level));
        Assert.All(Board("rogue", "fighter", "cleric", "wizard"), level => Assert.Equal(4, level));
    }
}
