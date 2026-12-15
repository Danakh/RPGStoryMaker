using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Storage;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>
/// Game options with values (session zero: tone, pace, lines, veils, lethality, difficulty), the X card and another telling of
/// the last narration, iron mode.
/// </summary>
public class GameOptionValueTests
{
    private static readonly FakeRules Rules = new();

    private static GameSession NewSession(GameOptions? options = null) =>
        GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: 7,
            options: options ?? new GameOptions());

    private static string Gm(string narration, params object[] actions) => JsonSerializer.Serialize(new { narration, actions });

    [Fact]
    public void Options_TakeValues_AndReadBackTheirEntries()
    {
        var options = GameOptions.With(["tone=dark", "pace = dialogue", "lines=araignées, torture", "difficulty=harder", "lethality=left-for-dead", "iron-mode", "x-card=off"]);

        Assert.Equal(GameTone.Dark, options.Tone);
        Assert.Equal(GamePace.Dialogue, options.Pace);
        Assert.Equal("araignées, torture", options.Lines);
        Assert.Equal(GameDifficulty.Harder, options.Difficulty);
        Assert.Equal(GameLethality.LeftForDead, options.Lethality);
        Assert.True(options.IronMode);
        Assert.False(options.XCard);
        Assert.Equal(["tone=dark", "pace=dialogue", "lines=araignées, torture", "lethality=left-for-dead", "difficulty=harder", "iron-mode"], options.Enabled);
        Assert.Equal(options.Enabled, GameOptions.With(options.Enabled).Enabled);
        Assert.Empty(new GameOptions().Enabled);
        Assert.All(GameOptions.Definitions, d => Assert.False(d.IsOn(new GameOptions())));
    }

    [Fact]
    public void AWrongValue_OrAMissingAttestation_IsRefused()
    {
        Assert.Throws<LocalizedException>(() => GameOptions.With(["tone=grim"]));
        Assert.Throws<LocalizedException>(() => GameOptions.With(["oracle=maybe"]));
        Assert.Throws<LocalizedException>(() => GameOptions.With(["lines=" + new string('x', GameOptionDefinition.MaxText + 1)]));
        Assert.Throws<LocalizedException>(() => GameOptions.With(["adult"]));
        Assert.True(GameOptions.With(["adult"], attested: true).Adult);
    }

    [Fact]
    public async Task ASessionZeroSetting_IsInThePrompt_AndAChangeInPlayIsToldToTheGm()
    {
        var provider = new ScriptedProvider([Gm("Une taverne."), Gm("La serveuse sourit."), Gm("Elle rit.")]);
        var engine = new GameEngine(NewSession(GameOptions.With(["tone=light", "lines=araignées"])), Rules, provider);

        await engine.StartAsync();
        await engine.PlayAsync("Je commande une bière.");
        var note = engine.SetOption("tone", "sombre");
        await engine.PlayAsync("Je paie.");

        Assert.Contains("## Session zéro", provider.Requests[0].Messages[0].Content);
        Assert.Contains("Ton : léger", provider.Requests[0].Messages[0].Content);
        Assert.Contains("Lignes (le joueur ne veut jamais les voir) : araignées", provider.Requests[0].Messages[0].Content);
        Assert.Equal("Option « Ton » : sombre.", note.French);
        Assert.Equal(GameTone.Dark, engine.Session.Options.Tone);
        Assert.Equal("dark", engine.Session.Log.OfType<OptionChanged>().Single().Value);
        Assert.Contains("Ton = sombre", provider.Requests[2].Messages[^1].Content);
        Assert.Contains("Ton : sombre", provider.Requests[2].Messages[0].Content);
    }

    [Fact]
    public async Task WithoutOptions_ThePromptHasNoSessionZero()
    {
        var provider = new ScriptedProvider([Gm("Une taverne.")]);
        await new GameEngine(NewSession(), Rules, provider).StartAsync();

        Assert.DoesNotContain("Session zéro", provider.Requests[0].Messages[0].Content);
    }

    [Fact]
    public void ATextOption_IsEmptiedAndAOneWayOption_StaysOn()
    {
        var engine = new GameEngine(NewSession(), Rules, new ScriptedProvider([]));

        engine.SetOption("veils", "mort d'un proche");
        Assert.Equal("Option « Voiles (hors champ) » : aucune.", engine.SetOption("veils", "").French);
        Assert.Equal("", engine.Session.Options.Veils);
        engine.SetOption("iron-mode", true);
        Assert.Throws<LocalizedException>(() => engine.SetOption("iron-mode", false));
        Assert.True(engine.Session.Options.IronMode);
        Assert.Throws<LocalizedException>(() => engine.SetOption("adult", true));
        Assert.Equal("Option « Contenu adulte » activée. " + GameEngine.AdultModelMissing.French, engine.SetOption("adult", true, attested: true).French);
    }

    [Fact]
    public async Task TheXCard_RewritesTheLastNarration_AndItsSubjectIsToldEverAfter()
    {
        var provider = new ScriptedProvider([Gm("Une crypte."), Gm("Une araignée géante surgit, gluante.", new { type = "record_fact", fact = "Une créature rôde." }),
            Gm("Une ombre bouge au fond de la crypte."), Gm("Le silence retombe.")]);
        var engine = new GameEngine(NewSession(GameOptions.With([GameOptions.XCardId])), Rules, provider);
        await engine.StartAsync();
        await engine.PlayAsync("J'avance.");
        Assert.True(engine.CanStrikeNarration);

        var outcome = await engine.RewriteNarrationAsync(xCard: true);
        await engine.PlayAsync("J'écoute.");

        Assert.Equal("Une ombre bouge au fond de la crypte.", Assert.Single(outcome.Outputs, o => o.Kind == GameOutputKind.Narration).Text.French);
        Assert.Contains("carte X", provider.Requests[2].Messages[^1].Content);
        Assert.Contains("Une araignée géante surgit", provider.Requests[2].Messages[^1].Content);
        // Afterwards the GM sees the new telling, never the struck one but in the session zero line.
        var later = provider.Requests[3].Messages;
        Assert.DoesNotContain(later.Skip(1), m => m.Content.Contains("araignée"));
        Assert.Contains("Passages écartés par le joueur avec la carte X", later[0].Content);
        Assert.Contains("Une ombre bouge", string.Join("\n", later.Select(m => m.Content)));
        Assert.Equal(["Une araignée géante surgit, gluante."], engine.Session.Story.XCards);
        var seen = GameHistory.Replay(engine.Session).Where(o => o.Kind == GameOutputKind.Narration).Select(o => o.Text.French).ToList();
        Assert.Equal(["Une crypte.", "Une ombre bouge au fond de la crypte.", "Le silence retombe."], seen);
        Assert.True(Assert.Single(engine.Session.Log.OfType<NarrationReplaced>()).XCard);
    }

    [Fact]
    public async Task TheXCard_IsRefusedWhileItsOptionIsOff()
    {
        var engine = new GameEngine(NewSession(), Rules, new ScriptedProvider([Gm("Une crypte.")]));
        await engine.StartAsync();

        Assert.False(engine.CanStrikeNarration);
        await Assert.ThrowsAsync<LocalizedException>(() => engine.RewriteNarrationAsync(xCard: true));
    }

    [Fact]
    public async Task AnotherTelling_KeepsTheFacts_AndIsRefusedInIronMode()
    {
        var provider = new ScriptedProvider([Gm("Une crypte."), Gm("Une porte grince.", new { type = "record_fact", fact = "La porte est ouverte." }),
            Gm("La porte s'ouvre en gémissant.")]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();
        await engine.PlayAsync("Je pousse la porte.");
        Assert.True(engine.CanRewriteNarration);

        await engine.RewriteNarrationAsync(xCard: false);

        // The GM saw its own telling, to say the same thing differently; the action stays applied once.
        Assert.Contains("Une porte grince.", string.Join("\n", provider.Requests[2].Messages.Select(m => m.Content)));
        Assert.Single(engine.Session.World.Facts, f => f.Text == "La porte est ouverte.");
        Assert.Equal("La porte s'ouvre en gémissant.", GameHistory.Replay(engine.Session).Last(o => o.Kind == GameOutputKind.Narration).Text.French);
        Assert.Empty(engine.Session.Story.XCards);

        engine.SetOption("iron-mode", true);
        Assert.False(engine.CanRewriteNarration);
        await Assert.ThrowsAsync<LocalizedException>(() => engine.RewriteNarrationAsync(xCard: false));
    }

    [Fact]
    public void IronMode_LeavesNothingToUndo()
    {
        var games = new GameRepository(new MemoryDocumentStore());
        var session = NewSession(GameOptions.With([GameOptions.IronModeId]));
        games.Save(session);
        var before = GameRepository.Checkpoint(session);
        session.Log.Add(new PlayerActed("Un"));
        games.Save(session, before);

        Assert.False(games.CanUndo(session));
        Assert.Throws<LocalizedException>(() => games.Undo(session.Id));
    }
}
