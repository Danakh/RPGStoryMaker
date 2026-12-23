using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>
/// The events written in the content (<see cref="SettingEvent"/>, option <see cref="GameOptions.StoryEvents"/>): someone met during a
/// quest, a favor asked in town, an adventure together, a companion.
/// </summary>
public class StoryEventTests
{
    private const string WorldJson = """
        {
          "id": "vale", "title": { "fr": "Le Val", "en": "The Vale" }, "summary": { "fr": "Une vallée.", "en": "A valley." },
          "description": { "fr": "Un val paisible.", "en": "A quiet vale." },
          "locations": [ { "id": "town", "kind": "settlement", "name": { "fr": "Moulinet", "en": "Millton" }, "description": { "fr": "Un bourg.", "en": "A town." } } ]
        }
        """;

    private const string CampaignJson = """
        {
          "id": "vale-guild", "world": "vale", "title": { "fr": "La guilde du Val", "en": "The Vale Guild" }, "summary": { "fr": "Un monde ouvert.", "en": "An open world." },
          "start": "town", "options": ["story-events"], "adventures": ["rat", "wolf", "oath"], "openWorld": { "hub": "town", "board": 2 },
          "npcs": [ { "id": "mira", "name": { "fr": "Mira", "en": "Mira" }, "description": { "fr": "Une écuyère.", "en": "A squire." }, "attitude": "friendly",
                      "recruit": { "class": { "fr": "Guerrier", "en": "Fighter" }, "options": { "mood": { "fr": "grave", "en": "grave" } } } } ],
          "events": [ { "id": "stranger", "purpose": "companion", "title": { "fr": "L'inconnue", "en": "The Stranger" }, "steps": [
            { "id": "found", "moments": ["quest"], "npcs": ["mira"], "text": { "fr": "Mira gît, blessée.", "en": "Mira lies wounded." }, "outcomes": [
              { "label": { "fr": "secourue", "en": "helped" }, "input": { "fr": "secourir Mira", "en": "help Mira" }, "next": "asks" },
              { "label": { "fr": "laissée", "en": "left" } } ] },
            { "id": "asks", "moments": ["town"], "npcs": ["mira"], "text": { "fr": "Mira demande de l'aide.", "en": "Mira asks for help." }, "outcomes": [
              { "label": { "fr": "promise", "en": "promised" }, "input": { "fr": "aider Mira", "en": "aid Mira" }, "quest": "oath", "follows": "mira", "next": "joins" },
              { "label": { "fr": "refusée", "en": "refused" } } ] },
            { "id": "joins", "moments": ["town"], "npcs": ["mira"], "text": { "fr": "Mira propose de rester.", "en": "Mira offers to stay." }, "outcomes": [
              { "label": { "fr": "compagne", "en": "companion" }, "input": { "fr": "accepter Mira", "en": "accept Mira" }, "joins": "mira" },
              { "label": { "fr": "séparés", "en": "apart" } } ] } ] } ]
        }
        """;

    /// <summary>An adventure of two scenes: the way there, where an event may happen, and the end.</summary>
    private static Adventure Quest(string id, string scene, params string[] more) => Adventure.Parse($$"""
        {
          "id": "{{id}}", "level": 1, "title": { "fr": "{{id}}", "en": "{{id}}" }, "summary": { "fr": "Résumé.", "en": "Summary." },
          "hook": { "fr": "Accroche.", "en": "Hook." }, "background": { "fr": "Fond.", "en": "Background." },
          "quest": { "title": { "fr": "Quête {{id}}", "en": "Quest {{id}}" }, "goal": { "fr": "Réussir.", "en": "Succeed." } },
          "scenes": [ {{string.Join(", ", more.Prepend(scene).Select((s, i) => $$"""
            { "id": "s{{i}}", "title": { "fr": "{{s}}", "en": "{{s}}" }, "goal": { "fr": "But.", "en": "Goal." }, "notes": { "fr": "Notes.", "en": "Notes." }
              {{(i < more.Length ? $$""", "exits": [ { "scene": "s{{i + 1}}", "when": { "fr": "Ensuite.", "en": "Next." } } ]""" : "")}} }
            """))}} ]
        }
        """);

    private static readonly FakeRules Rules = new() { WithRecruits = true, Adventures = [Quest("rat", "Moulin", "Cave", "Fond"), Quest("wolf", "Bois", "Combe", "Tanière"), Quest("oath", "Chapelle")] };

    private static GameSetting Setting() => new()
    {
        World = JsonSerializer.Deserialize<WorldDefinition>(WorldJson, Adventure.JsonOptions),
        Campaign = JsonSerializer.Deserialize<CampaignDefinition>(CampaignJson, Adventure.JsonOptions),
        Adventures = [.. Rules.Adventures],
    };

    private static GameSession NewGame(bool events = true)
    {
        var session = GameSession.Create("events", "Events", Rules, new FakeCharacter(new FakeCharacter.State("Ana", 0)), Language.French, seed: 5, setting: Setting());
        session.Options.StoryEvents = events;
        // The next moment brings an event for sure: the chances grow with the moments that brought none.
        session.Events.Misses = 20;
        return session;
    }

    private static string Gm(string scene, string narration, params object[] actions) => JsonSerializer.Serialize(new { narration, actions, scene });

    private const string Stay = "(rester en ville)", Over = "(fin de l'aventure)";

    /// <summary>In town, then on the quest of the rat, to its second scene, where the event begins.</summary>
    private static async Task<(GameEngine Engine, ScriptedProvider Provider)> Meeting(params string[] then)
    {
        var provider = new ScriptedProvider([Gm(Stay, "Moulinet s'éveille."), "Résumé.", "Résumé du chapitre.", Gm("Moulin", "Le moulin."),
            Gm("Cave", "Vous descendez."), "Résumé.", Gm("Cave", "Une femme gît là."), .. then]);
        var engine = new GameEngine(NewGame(), Rules, provider);
        await engine.StartAsync();
        await engine.ForceProgressAsync("town:rat");
        await engine.PlayAsync("Je descends.");
        return (engine, provider);
    }

    [Fact]
    public void TheEvents_AreValidated()
    {
        var setting = Setting();
        IReadOnlyList<string> Errors(CampaignDefinition campaign) => campaign.Validate(setting.World, id => Rules.Adventures.FirstOrDefault(a => a.Id == id), Rules);
        Assert.Empty(Errors(setting.Campaign!));

        var written = setting.Campaign!.Events[0];
        var broken = written with { Steps = [written.Steps[0] with { Npcs = ["nobody"], Outcomes = [new(new("a", "a"), Next: "nowhere"), new(new("b", "b"), Quest: "lost")] }, .. written.Steps.Skip(1)] };
        var errors = Errors(setting.Campaign with { Events = [broken] });
        Assert.Contains(errors, e => e.Contains("unknown NPC \"nobody\""));
        Assert.Contains(errors, e => e.Contains("unknown step \"nowhere\""));
        Assert.Contains(errors, e => e.Contains("the quest \"lost\" is not one of the campaign's adventures"));
        Assert.Contains(errors, e => e.Contains("no outcome leads to the step \"asks\""));

        var npc = setting.Campaign.Npcs[0];
        var odd = npc with { Recruit = npc.Recruit! with { Options = new Dictionary<string, LocalizedText> { ["shoes"] = new("rouges", "red") } } };
        Assert.Contains(Errors(setting.Campaign with { Npcs = [odd] }), e => e.Contains("unknown recruit option \"shoes\""));
    }

    [Fact]
    public async Task WithoutTheOption_NothingHappens_AndTheGmKnowsNothing()
    {
        var provider = new ScriptedProvider([Gm(Stay, "Moulinet s'éveille."), "Résumé.", "Résumé du chapitre.", Gm("Moulin", "Le moulin."), Gm("Cave", "Vous descendez."), "Résumé.", Gm("Cave", "La cave.")]);
        var engine = new GameEngine(NewGame(events: false), Rules, provider);
        await engine.StartAsync();
        await engine.ForceProgressAsync("town:rat");
        await engine.PlayAsync("Je descends.");

        Assert.Empty(engine.Session.Events.Begun);
        Assert.Equal(0, engine.Session.Events.Draws);
        Assert.DoesNotContain(provider.Requests, r => r.JsonSchema?.Schema.GetRawText().Contains(EngineActions.EventOutcome) == true);
    }

    [Fact]
    public async Task AMeeting_BecomesAQuest_ThenACompanion()
    {
        var (engine, provider) = await Meeting(
            Gm("Cave", "Vous la soignez.", new { type = "event_outcome", outcome = "secourue" }),
            Gm("Fond", "Vous avancez."), "Résumé.", Gm("Fond", "Le fond."), Gm(Over, "Fini."), Gm("Fond", "Vous rentrez."), "Résumé.", "Résumé.", Gm(Stay, "Mira vous attend."),
            Gm(Stay, "Elle sourit."), Gm(Stay, "Elle prépare son sac."));
        var session = engine.Session;

        // Not in the world before the event, brought in where the hero is; the GM knows the outcomes, the player their input.
        Assert.Equal("found", session.Events.Begun.Single().Step);
        Assert.True(session.World.Npcs.Single(n => n.SourceId == "mira").Met);
        Assert.Contains("Mira gît, blessée.", string.Concat(provider.Requests[^1].Messages.Select(m => m.Content)));
        Assert.Contains("secourue", provider.Requests[^1].JsonSchema!.Schema.GetRawText());
        Assert.Equal("secourir Mira", session.Suggestions[0]);

        await engine.PlayAsync("Je la soigne.");
        Assert.False(session.Events.Begun.Single().Open);
        Assert.Equal("asks", session.Events.Begun.Single().Step);
        await engine.PlayAsync("Je continue.");
        await engine.PlayAsync("Je termine.");

        // Back in town, the next step comes for sure. The player takes its suggestion: the outcome is applied though the GM forgets it.
        Assert.True(engine.InTown);
        Assert.True(session.Events.Begun.Single().Open);
        Assert.Equal("aider Mira", session.Suggestions[0]);
        await engine.PlayAsync("aider Mira");
        Assert.Equal("oath", engine.TownChoices[0].Adventure.Id);
        Assert.True(engine.TownChoices[0].Asked);
        Assert.DoesNotContain("oath", session.Board);
    }

    [Fact]
    public async Task TheQuest_IsPlayedWithWhoAskedForIt_WhoThenJoins()
    {
        var session = NewGame();
        session.CompletedAdventures.Add("rat");
        session.Events.Begun.Add(new() { Event = "stranger", Step = "joins", Quest = "oath", Escort = "mira" });
        var met = Rpg.Game.World.WorldState.NpcOf(Setting().Campaign!.Npcs[0], Language.French);
        met.Met = true;
        session.World.Npcs.Add(met);
        var provider = new ScriptedProvider([Gm(Stay, "Moulinet s'éveille."), "Résumé.", "Résumé.", Gm("Chapelle", "La chapelle."),
            Gm(Over, "Fini."), Gm("Chapelle", "Vous rentrez."), "Résumé.", "Résumé.", Gm(Stay, "Mira hésite."),
            Gm(Stay, "Elle vous tend la main.", new { type = "event_outcome", outcome = "compagne" }), Gm(Stay, "En route.")]);
        var engine = new GameEngine(session, Rules, provider);
        await engine.StartAsync();
        await engine.ForceProgressAsync("town:oath");
        Assert.True(met.Following);

        await engine.PlayAsync("Je pose l'épée.");
        Assert.True(session.Events.Begun.Single().Open);
        await engine.PlayAsync("Bienvenue.");

        Assert.Single(session.Companions);
        Assert.Equal("Mira", engine.Party.Members[1].Name);
        // What the content fixes of the sheet reaches the system.
        Assert.Equal(["grave"], ((FakeCharacter)engine.Party.Members[1].Character).Current.Items);
        Assert.True(session.Events.Begun.Single().Ended);

        // Saved and read back.
        Assert.True(GameRepository.Deserialize(GameRepository.Serialize(session)).Events.Begun.Single().Ended);
    }

    [Fact]
    public async Task WhoJoinsThroughAnEvent_IsNotRecruitedByHand()
    {
        var (engine, provider) = await Meeting(Gm("Cave", "Viens avec moi !", new { type = "recruit_companion", name = "Mira", @class = "Guerrier", mood = "gaie" }), Gm("Cave", "Elle ne peut pas marcher."));
        await engine.PlayAsync("Viens avec moi.");
        Assert.Empty(engine.Session.Companions);
        Assert.Contains("event_outcome", string.Concat(provider.Requests[^1].Messages.Select(m => m.Content)));
    }

    [Theory]
    [InlineData(30, false)]
    [InlineData(1, true)]
    public async Task WhatThePlayerTries_WaitsForASuccess(int dc, bool settled)
    {
        var (engine, _) = await Meeting(Gm("Cave", "Vous essayez.", new { type = "roll", dc }), Gm("Cave", "Le résultat."), Gm("Cave", "Vous réessayez.", new { type = "roll", dc = 1 }), Gm("Cave", "Enfin."));
        await engine.PlayAsync("secourir Mira");
        if (engine.Session.PendingRolls.Count > 0)
            await engine.RollAsync();
        Assert.Equal(!settled, engine.Session.Events.Begun.Single().Open);
        if (settled)
            return;
        // Offered again; another way that works settles it too.
        Assert.Equal("secourir Mira", engine.Session.Suggestions[0]);
        await engine.PlayAsync("Je la soulève autrement.");
        if (engine.Session.PendingRolls.Count > 0)
            await engine.RollAsync();
        Assert.False(engine.Session.Events.Begun.Single().Open);
        Assert.Equal("asks", engine.Session.Events.Begun.Single().Step);
    }

    [Fact]
    public async Task AMeetingLeftBehind_IsOver()
    {
        var (engine, _) = await Meeting([.. Enumerable.Range(0, 12).Select(i => Gm("Cave", $"Le temps passe, {i}."))]);
        for (int i = 0; i < Rpg.Game.Engine.StoryEventFamily.StepLimit; i++)
            await engine.PlayAsync($"J'attends {i}.");
        Assert.True(engine.Session.Events.Begun.Single().Ended);
        Assert.Null(engine.Session.Log.OfType<StoryEventClosed>().Single().Outcome);
    }

    [Fact]
    public void TheEventsOfACompanion_AreForAHeroAlone()
    {
        var session = NewGame();
        var engine = new GameEngine(session, Rules, new ScriptedProvider([]));
        engine.AddCompanion("bo", new FakeCharacter(new FakeCharacter.State("Bo", 0)), "bold");
        var outputs = new TurnOutputs(null);
        engine.Events.Reach(EventMoment.Quest, outputs);
        Assert.Empty(session.Events.Begun);
        Assert.Equal(0, session.Events.Draws);
    }

    [Fact]
    public void ABeginnerAlone_MeetsSomeoneWithinFiveMoments_AVeteranLessOften()
    {
        int Moments(int completed, ulong seed)
        {
            var session = GameSession.Create("e", "E", Rules, new FakeCharacter(new FakeCharacter.State("Ana", 0)), Language.English, seed, setting: Setting());
            session.Options.StoryEvents = true;
            session.CompletedAdventures.AddRange(Enumerable.Range(0, completed).Select(i => $"done-{i}"));
            var engine = new GameEngine(session, Rules, new ScriptedProvider([]));
            int moments = 0;
            while (session.Events.Begun.Count == 0)
            {
                engine.Events.Reach(EventMoment.Quest, new TurnOutputs(null));
                moments++;
            }
            return moments;
        }
        var beginner = Enumerable.Range(1, 200).Select(s => Moments(0, (ulong)s)).ToList();
        var veteran = Enumerable.Range(1, 200).Select(s => Moments(6, (ulong)s)).ToList();
        Assert.InRange(beginner.Max(), 2, 5);
        Assert.InRange(beginner.Average(), 1.7, 2.6);
        Assert.True(veteran.Average() > beginner.Average() + 1);
    }
}
