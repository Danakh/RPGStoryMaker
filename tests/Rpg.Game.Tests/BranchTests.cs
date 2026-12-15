using System.Text.Json;
using Rpg.Game.Storage;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>Named save points and branches (option branches).</summary>
public class BranchTests
{
    private static readonly FakeRules Rules = new();

    private static GameSession NewSession(GameOptions options) =>
        GameSession.Create("partie", "Partie", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: 7,
            options: options);

    [Fact]
    public void ABranch_GoesOnFromAPoint_AndTheOriginalStays()
    {
        var games = new GameRepository(new MemoryDocumentStore());
        var session = NewSession(GameOptions.With([GameOptions.BranchesId]));
        session.Turn = 3;
        session.Log.Add(new PlayerActed("Avant le pont."));
        games.Save(session);
        var point = games.MakeSavePoint(session, "  Avant le pont ");
        session.Turn = 5;
        session.Log.Add(new PlayerActed("Je saute."));
        games.Save(session);

        var branch = games.Branch(session, "Partie (branche)", point.Number);
        var now = games.Branch(session, "Partie (maintenant)");

        Assert.Equal("Avant le pont", Assert.Single(games.SavePoints(session.Id)).Name);
        Assert.Equal(3, games.SavePoints(session.Id)[0].Turn);
        Assert.Equal("partiebranche", branch.Id);
        Assert.Equal(("partie", 3), (branch.ParentGame, branch.ParentTurn));
        Assert.Single(games.Find(branch.Id).Log.OfType<PlayerActed>());
        Assert.Equal(5, now.ParentTurn);
        Assert.Equal(2, games.Find("partie").Log.OfType<PlayerActed>().Count());
        Assert.Empty(games.SavePoints(branch.Id));
    }

    [Fact]
    public void SavePoints_AreBounded_DeletedOneByOne_AndWithTheGame()
    {
        var games = new GameRepository(new MemoryDocumentStore());
        var session = NewSession(GameOptions.With([GameOptions.BranchesId]));
        games.Save(session);
        for (int i = 1; i <= GameRepository.MaxSavePoints + 2; i++)
            games.MakeSavePoint(session, $"P{i}");

        Assert.Equal(GameRepository.MaxSavePoints, games.SavePoints(session.Id).Count);
        Assert.Equal("P3", games.SavePoints(session.Id)[0].Name);
        Assert.True(games.DeleteSavePoint(session.Id, 3));
        Assert.False(games.DeleteSavePoint(session.Id, 3));
        games.Delete(session);
        Assert.Empty(games.SavePoints(session.Id));
    }

    [Fact]
    public void WithoutTheOption_OrInIronMode_ThereIsNoPoint()
    {
        var games = new GameRepository(new MemoryDocumentStore());
        var off = NewSession(new GameOptions());
        var iron = NewSession(GameOptions.With([GameOptions.BranchesId, GameOptions.IronModeId]));
        games.Save(off);

        Assert.Throws<LocalizedException>(() => games.MakeSavePoint(off, "P"));
        Assert.Throws<LocalizedException>(() => games.Branch(off, "B"));
        Assert.Throws<LocalizedException>(() => games.MakeSavePoint(iron, "P"));
        Assert.Throws<LocalizedException>(() => games.Branch(NewSession(GameOptions.With([GameOptions.BranchesId])), "B", point: 4));
    }
}
