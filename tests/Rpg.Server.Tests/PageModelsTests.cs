using System.Net;
using Rpg.Contracts;
using Rpg.Hosting;
using Rpg.Localization;

namespace Rpg.Server.Tests;

public class PageModelsTests
{
    private sealed class NoServer : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private readonly PageModels _models = new(http: new HttpClient(new NoServer()));

    private async Task<PageModelDto> SaveAsync(string? id, string name, string model) =>
        (await _models.SaveModelAsync(new PageModelRequest(id, name, "lmstudio", "", model), Language.English)).Models.Single();

    [Fact]
    public async Task AnAutomaticNameFollowsTheModelWhenItIsEdited()
    {
        var added = await SaveAsync(null, "", "old-model");
        Assert.Contains("old-model", added.Name);

        // The form sends back the name it shows.
        var edited = await SaveAsync(added.Id, added.Name, "new-model");

        Assert.Equal(added.Name.Replace("old-model", "new-model"), edited.Name);
    }

    [Fact]
    public async Task ANameTypedByThePlayerIsKept()
    {
        var added = await SaveAsync(null, "My GM", "old-model");

        Assert.Equal("My GM", (await SaveAsync(added.Id, added.Name, "new-model")).Name);
    }

    [Fact]
    public async Task TheOtherRolesFollowTheGameMastersModel()
    {
        await SaveAsync(null, "", "first");
        await _models.SaveModelAsync(new PageModelRequest(null, "", "lmstudio", "", "second"), Language.English);

        foreach (var option in _models.View(Language.English).Options)
        {
            var view = _models.Choose(new ModelChoiceRequest("gm", option.Id), Language.English);
            Assert.All(view.Effective.Values, id => Assert.Equal(option.Id, id));
        }
    }
}
