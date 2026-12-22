namespace Rpg.AI.Tests;

public class ModelSetTests
{
    [Fact]
    public void ARoleWithoutItsOwnModel_UsesTheGameMasters()
    {
        var gm = new ScriptedProvider([]);
        var summarizer = new ScriptedProvider([]);

        var alone = new ModelSet(gm);
        var two = new ModelSet(gm, summarizer);

        Assert.All(Enum.GetValues<ModelRole>(), role => Assert.Same(gm, alone.For(role)));
        Assert.Same(gm, two.For(ModelRole.GameMaster));
        Assert.Same(summarizer, two.For(ModelRole.Summarizer));
        Assert.Same(gm, two.For(ModelRole.Author));
    }

    /// <summary>A game whose calls are recorded plays with the same models: a role forgotten here would silently answer with the game master's.</summary>
    [Fact]
    public async Task ARecordedSet_KeepsTheModelOfEveryRole_AndNamesItsCalls()
    {
        var roles = Enum.GetValues<ModelRole>();
        var models = roles.ToDictionary(r => r, r => new ScriptedProvider([r.Name()]));
        var calls = new List<LlmCallRecord>();
        var recorded = new RecordedModelSet(new ModelSet(models[ModelRole.GameMaster], models[ModelRole.Summarizer], models[ModelRole.Author],
            models[ModelRole.Judge], models[ModelRole.KeyMoments]), calls.Add);

        foreach (var role in roles)
            Assert.Equal(role.Name(), (await recorded.For(role).CompleteAsync(new LlmRequest([LlmMessage.User("?")]))).Content);

        Assert.Equal(roles.Select(r => r.Name()), calls.Select(c => c.Source));
        Assert.All(roles, r => Assert.Same(recorded.For(r), recorded.For(r)));
    }

    /// <summary>Roles sharing the game master's model still share one provider (the engine compares them), recorded as the game master's.</summary>
    [Fact]
    public async Task ARecordedSet_SharesTheProvidersTheRolesShared()
    {
        var gm = new ScriptedProvider(["a", "b"]);
        var author = new ScriptedProvider(["c"]);
        var calls = new List<LlmCallRecord>();
        var recorded = new RecordedModelSet(new ModelSet(gm, author: author), calls.Add);

        Assert.Same(recorded.For(ModelRole.GameMaster), recorded.For(ModelRole.KeyMoments));
        Assert.NotSame(recorded.For(ModelRole.GameMaster), recorded.For(ModelRole.Author));
        await recorded.For(ModelRole.Summarizer).CompleteAsync(new LlmRequest([LlmMessage.User("?")]));
        await recorded.For(ModelRole.Author).CompleteAsync(new LlmRequest([LlmMessage.User("?")]));

        Assert.Equal(["gm", "author"], calls.Select(c => c.Source));
    }

    /// <summary>The names are saved with the players' choices: never renamed. Each role has its own.</summary>
    [Fact]
    public void RoleNames_AreStable_AndEachRoleHasOne()
    {
        Assert.Equal(["gm", "summarizer", "author", "key-moments"], ModelRoles.Chosen);
        Assert.Equal(Enum.GetValues<ModelRole>().Length, Enum.GetValues<ModelRole>().Select(r => r.Name()).Distinct().Count());
        var chosen = new Dictionary<string, string> { ["gm"] = "large", ["author"] = "own" };
        Assert.Equal("own", ModelRole.Author.In(chosen));
        Assert.Equal("large", ModelRole.Judge.In(chosen));
    }
}
