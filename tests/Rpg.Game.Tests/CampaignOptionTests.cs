using System.Text.Json;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>Options asked for by a campaign or an adventure, and what the hero's origin tells the GM.</summary>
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
        var session = Create(["x-card", "tone=dark"], GameOptions.With(["tone=light"]));

        Assert.True(session.Options.XCard);
        Assert.Equal(GameTone.Light, session.Options.Tone);
    }

    [Fact]
    public void TheHerosOrigin_ChangesWhatTheGmIsTold()
    {
        string Told(HeroOrigin origin) => SessionZero.Section(Create([]), Language.English, "Ana", origin: origin) + "\n" + SessionZero.IsekaiOpening(Language.English, "Ana", origin);

        Assert.Contains("have a family", Told(new(HeroOriginKind.Reincarnated)));
        Assert.Contains("without telling any arrival", Told(new(HeroOriginKind.Reincarnated)));
        Assert.Contains("\"a clearing\"", Told(new(HeroOriginKind.Transported, "a clearing")));
        Assert.Contains("\"a queen\"", Told(new(HeroOriginKind.Summoned, "a queen")));
        Assert.Contains("Nothing modern exists here", Told(new(HeroOriginKind.Summoned, "a queen")));
        // A native, or a hero who was never asked: the prompt stays as it was.
        Assert.Empty(SessionZero.Section(Create([]), Language.English, "Ana", origin: new(HeroOriginKind.Native)));
        Assert.Empty(SessionZero.Section(Create([]), Language.English, "Ana"));
    }

    [Fact]
    public void ContentCannotAsk_ForUnknownOptions_AdultContent_OrIronMode()
    {
        // Where the hero comes from belongs to the character.
        Assert.NotNull(GameOptions.ContentError("isekai"));
        Assert.Null(GameOptions.ContentError("pace=dialogue"));
        Assert.NotNull(GameOptions.ContentError("no-such-option"));
        Assert.NotNull(GameOptions.ContentError("tone=grim"));
        Assert.NotNull(GameOptions.ContentError("adult"));
        Assert.Contains("player's alone", GameOptions.ContentError("iron-mode"));

        var campaign = new CampaignDefinition { Id = "c", Title = new("C", "C"), Summary = new("C.", "C."), World = "w", Options = ["adult"] };
        Assert.Contains(campaign.Validate(World, _ => null), e => e.Contains("adult"));
        Assert.False(Create(["adult", "iron-mode"]).Options.Adult);
    }
}
