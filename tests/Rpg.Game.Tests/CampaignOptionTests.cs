using System.Text.Json;
using Rpg.Game.GameMaster;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>Options asked for by a campaign or an adventure (Isekai…).</summary>
public class CampaignOptionTests
{
    private static readonly FakeRules Rules = new();

    private static readonly WorldDefinition World = new()
    {
        Id = "w", Title = new("Monde", "World"), Summary = new("Un monde.", "A world."), Description = new("Un monde.", "A world."),
    };

    private static GameSession Create(IReadOnlyList<string> requested, GameOptions? chosen = null) =>
        GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: 7,
            setting: new GameSetting
            {
                World = World,
                Campaign = new CampaignDefinition { Id = "c", Title = new("Campagne", "Campaign"), Summary = new("Une campagne.", "A campaign."), World = "w", Options = requested },
            },
            options: chosen);

    [Fact]
    public void ACampaign_TurnsItsOptionsOn_ButThePlayersChoiceWins()
    {
        var session = Create(["isekai", "tone=dark"], GameOptions.With(["tone=light"]));

        Assert.True(session.Options.Isekai);
        Assert.Equal(GameTone.Light, session.Options.Tone);
        Assert.Contains("Nothing modern exists here", SessionZero.Section(session, Language.English, "Ana"));
        Assert.Contains("record_fact", SessionZero.Section(session, Language.French, "Ana"));
    }

    [Fact]
    public void ContentCannotAsk_ForUnknownOptions_AdultContent_OrIronMode()
    {
        Assert.Null(GameOptions.ContentError("isekai"));
        Assert.Null(GameOptions.ContentError("pace=dialogue"));
        Assert.NotNull(GameOptions.ContentError("no-such-option"));
        Assert.NotNull(GameOptions.ContentError("tone=grim"));
        Assert.Contains("player's alone", GameOptions.ContentError("adult"));
        Assert.Contains("player's alone", GameOptions.ContentError("iron-mode"));

        var campaign = new CampaignDefinition { Id = "c", Title = new("C", "C"), Summary = new("C.", "C."), World = "w", Options = ["adult"] };
        Assert.Contains(campaign.Validate(World, _ => null), e => e.Contains("adult"));
        Assert.False(Create(["adult", "iron-mode"]).Options.Adult);
    }
}
