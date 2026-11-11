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
}
