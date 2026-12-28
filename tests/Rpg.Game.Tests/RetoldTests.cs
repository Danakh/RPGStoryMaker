using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>
/// What the GM told or did already, told or done again: the defects counted on 2026-12-28 in 16 bench games of Qwen4 35B A3B (an
/// arrival told twice, a first meeting replayed, a whole narration copied, a deed done again after a roll).
/// </summary>
public class RetoldTests
{
    private const string Json = """
        {
          "id": "mill-adventure",
          "title": { "fr": "Le moulin", "en": "The Mill" },
          "summary": { "fr": "Un moulin.", "en": "A mill." },
          "hook": { "fr": "Le meunier appelle.", "en": "The miller calls." },
          "background": { "fr": "Un rat.", "en": "A rat." },
          "npcs": [ { "id": "jack", "name": { "fr": "Jacques", "en": "Jack" }, "description": { "fr": "Le meunier.", "en": "The miller." } } ],
          "scenes": [
            { "id": "village", "title": { "fr": "Le village", "en": "The Village" }, "goal": { "fr": "Écouter Jacques.", "en": "Hear Jack." },
              "notes": { "fr": "Jacques a peur.", "en": "Jack is afraid." }, "npcs": ["jack"],
              "checks": [ { "action": { "fr": "Lire les traces", "en": "Reading the tracks" }, "check": { "fr": "Survie, DD 30", "en": "Survival, DC 30" },
                            "roll": { "type": "roll", "dc": 30, "reason": "Lire les traces" }, "success": { "fr": "les traces mènent au puits", "en": "the tracks lead to the well" },
                            "failure": { "fr": "la pluie a tout effacé", "en": "the rain washed it all away" } } ],
              "exits": [ { "scene": "cave", "when": { "fr": "Le personnage part pour la grotte.", "en": "The character leaves for the cave." } } ] },
            { "id": "cave", "title": { "fr": "La grotte", "en": "The Cave" }, "goal": { "fr": "Trouver le rat.", "en": "Find the rat." },
              "notes": { "fr": "Un rat.", "en": "A rat." },
              "exits": [ { "scene": "village", "when": { "fr": "Le personnage revient au village.", "en": "The character goes back to the village." } },
                         { "scene": "end", "when": { "fr": "Le rat est mort.", "en": "The rat is dead." } } ] },
            { "id": "end", "title": { "fr": "La fin", "en": "The End" }, "goal": { "fr": "Conclure.", "en": "Conclude." }, "notes": { "fr": "Rien.", "en": "Nothing." } }
          ]
        }
        """;

    private const string Village = "Le village", Cave = "La grotte";
    private const string Told = "Vous quittez le moulin par le sentier détrempé, et la pluie vous accompagne jusqu'au pied de la falaise où s'ouvre une fente noire, large comme deux hommes, d'où sort un souffle froid.";

    private static readonly Adventure Sample = Adventure.Parse(Json);
    private static readonly FakeRules Rules = new() { Adventures = [Sample], WithXp = true };

    private static readonly object Jack = new { type = "create_npc", name = "Jacques", description = "Le meunier.", attitude = "amical" };

    private static string Gm(string scene, string narration, string check = "aucun", params object[] actions) => JsonSerializer.Serialize(new { scene, check, narration, actions });

    private static async Task<(GameEngine Engine, ScriptedProvider Provider)> AtTheMill(params string[] answers)
    {
        var session = GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))),
            Language.French, seed: 7, adventure: Sample);
        var provider = new ScriptedProvider([Gm(Village, "Le moulin grince. Jacques vous attend.", "aucun", Jack), .. answers]);
        var engine = new GameEngine(session, Rules, provider);
        await engine.StartAsync();
        return (engine, provider);
    }

    private static IEnumerable<string> Nets(GameEngine engine) => engine.Session.Log.OfType<GmAnswerRejected>().SelectMany(r => r.Nets);

    [Fact]
    public void Sample_IsValid() => Assert.Empty(Sample.Validate(Rules));

    /// <summary>The new scene's transcript is empty: the GM is given what the player has just read, not to tell it again otherwise.</summary>
    [Fact]
    public async Task ANewScene_GoesOnFromTheNarrationThatLeftTheLastOne()
    {
        var (engine, provider) = await AtTheMill(Gm(Cave, Told), "Résumé.", Gm(Cave, "Un rat vous regarde."));
        await engine.PlayAsync("Je pars pour la grotte.");

        var start = provider.Requests[^1].Messages[^1].Content;
        Assert.Contains("Nouvelle scène de l'aventure : « La grotte »", start);
        Assert.Contains("Dernier message du joueur : « Je pars pour la grotte. »", start);
        Assert.Contains($"Ta dernière narration, que le joueur vient de lire : « {Told} »", start);
        Assert.Equal("cave", engine.Session.Adventure!.SceneId);
    }

    [Fact]
    public async Task ASceneComeBackTo_IsNoFirstVisit()
    {
        var (engine, provider) = await AtTheMill(Gm(Cave, Told), "Résumé.", Gm(Cave, "Un rat vous regarde."), Gm(Village, "Vous rebroussez chemin."), "Résumé.", Gm(Village, "Jacques accourt."));
        await engine.PlayAsync("Je pars pour la grotte.");
        await engine.PlayAsync("Je reviens au village.");

        var start = provider.Requests[^1].Messages[^1].Content;
        Assert.Contains("Le personnage revient dans une scène déjà jouée : « Le village »", start);
        Assert.Contains("ils reconnaissent le personnage et savent ce qu'ils se sont dit : Jacques.", start);
        Assert.DoesNotContain("create_npc pour les PNJ présents", start);
    }

    [Fact]
    public async Task ACopiedNarration_IsSentBack_WithThePlayersMessage()
    {
        var (engine, provider) = await AtTheMill(Gm(Village, Told), Gm(Village, Told), Gm(Village, "Jacques secoue la tête."));
        await engine.PlayAsync("Je regarde la falaise.");
        await engine.PlayAsync("Je parle à Jacques.");

        Assert.Equal([GmAnswerRejected.CopiedNarration], Nets(engine));
        Assert.Contains("Le joueur dit maintenant : « Je parle à Jacques. »", provider.Requests[^1].Messages[^1].Content);
        Assert.Equal("Jacques secoue la tête.", engine.Session.Log.OfType<GmNarrated>().Last().Narration);
    }

    [Theory]
    [InlineData(Told, true)]
    [InlineData("La pluie vous accompagne jusqu'au retour, et vous quittez la falaise par le même sentier détrempé ; derrière vous, le souffle froid se tait enfin et la fente noire disparaît dans la brume du soir.", false)]
    [InlineData("Vous quittez le moulin.", false)]     // too short to tell
    public void OnlyAPassageTakenAgain_IsACopy(string narration, bool copies) => Assert.Equal(copies, Likeness.Copies(narration, Told));

    /// <summary>A failed check's success stays out of the prompt: it was given a few turns later all the same.</summary>
    [Fact]
    public async Task AFailedPlannedCheck_NoLongerTellsTheGmItsSuccess()
    {
        var (engine, provider) = await AtTheMill(Gm(Village, "", "Lire les traces"), Gm(Village, "La boue ne dit rien."), Gm(Village, "Jacques hausse les épaules."));
        await engine.PlayAsync("Je lis les traces.");
        Assert.Contains("les traces mènent au puits", provider.Requests[1].Messages[0].Content);
        await engine.RollAsync();
        await engine.PlayAsync("Je parle à Jacques.");

        var prompt = provider.Requests[^1].Messages[0].Content;
        Assert.DoesNotContain("les traces mènent au puits", prompt);
        Assert.Contains("Lire les traces → déjà raté : la pluie a tout effacé.", prompt);
    }

    [Fact]
    public async Task ADeedDoneBeforeTheRoll_IsNotDoneAgainAfterIt()
    {
        var focus = new { type = "focus" };
        var roll = new { type = "roll", dc = 1 };
        var (engine, provider) = await AtTheMill(Gm(Village, "", "aucun", focus, roll), Gm(Village, "Vous trouvez vos mots.", "aucun", focus));
        await engine.PlayAsync("Je me concentre, puis je parle à Jacques.");
        await engine.RollAsync();

        Assert.Contains("Déjà appliqué pour ce message du joueur, à ne refaire ni défaire :", provider.Requests[^1].Messages[^1].Content);
        Assert.Single(engine.Session.Log.OfType<ActionApplied>(), e => e.Type == "focus");
    }

    [Theory]
    [InlineData("Soins", "Vieille Wenna", true)]
    [InlineData("Soins", "Wenna", true)]
    [InlineData("Soins", "Thorin", false)]
    [InlineData("Lumière", "Vieille Wenna", false)]
    public void TheSameDeed_IsTheSameThingOnTheSameTarget(string spell, string target, bool same) =>
        Assert.Equal(same, Likeness.SameDeed(GmAction.Create("cast_spell", new { spell, target }), GmAction.Create("cast_spell", new { spell = "Soins", target = "Vieille Wenna", by = "Mira" })));

    /// <summary>The corrected answer is looked at too, by the nets that have not asked yet.</summary>
    [Fact]
    public async Task ACorrectionThatBringsAnotherFault_IsSentBackToo()
    {
        var focus = new { type = "focus" };
        var (engine, _) = await AtTheMill(Gm(Village, "Vous regardez 村 autour de vous."), Gm(Village, "🎲 Perception contre DD 10 : réussite. Vous regardez autour de vous.", "aucun", focus),
            Gm(Village, "Vous regardez autour de vous."));
        await engine.PlayAsync("Je regarde autour de moi.");

        Assert.Equal([GmAnswerRejected.ForeignScript, GmAnswerRejected.InventedRoll], Nets(engine));
    }

    [Fact]
    public async Task ARefusedAction_AsksForTheNarrationToo()
    {
        var (engine, provider) = await AtTheMill(Gm(Village, "Vous prenez la clé.", "aucun", new { type = "pick_up_item", item = "Clé", quantity = 1 }), Gm(Village, "Pas de clé ici."));
        await engine.PlayAsync("Je prends la clé.");

        Assert.Contains("change aussi la narration", provider.Requests[^1].Messages[^1].Content);
        Assert.Equal("Pas de clé ici.", engine.Session.Log.OfType<GmNarrated>().Last().Narration);
    }

    [Fact]
    public void AnotherAmount_IsAnotherDeed()
    {
        var paid = GmAction.Create("take_money", new { amount = 5, currency = "gp" });

        Assert.True(Likeness.SameDeed(paid, paid));
        Assert.False(Likeness.SameDeed(GmAction.Create("take_money", new { amount = 3, currency = "gp" }), paid));
    }

    /// <summary>The last try still holds what the engine refuses: the player does not read that it happened.</summary>
    [Fact]
    public async Task WhatTheEngineRefuses_IsTakenOutOfTheNarration()
    {
        var wrong = Gm(Village, "Vous ramassez la clé et l'empochez.", "aucun", new { type = "pick_up_item", item = "Clé", quantity = 1 });
        var (engine, provider) = await AtTheMill(wrong, wrong, wrong, """{ "narration": "Aucune clé ici : votre main ne trouve que la poussière." }""");
        await engine.PlayAsync("Je prends la clé.");

        Assert.Contains("Le moteur refuse et n'applique pas :", provider.Requests[^1].Messages[^1].Content);
        Assert.Equal("Aucune clé ici : votre main ne trouve que la poussière.", engine.Session.Log.OfType<GmNarrated>().Last().Narration);
    }
}
