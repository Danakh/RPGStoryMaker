using Rpg.AI;
using Rpg.Game.Images;
using Rpg.Game.Settings;
using Rpg.Game.Storage;

namespace Rpg.Game.Tests;

public class PortraitsTests
{
    private sealed class FakeImages : IImageProvider
    {
        public List<ImageRequest> Requests { get; } = [];

        public Task<GeneratedImage> GenerateAsync(ImageRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(new GeneratedImage([1, 2, 3], "image/png"));
        }

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    private sealed class NoAuthor : ILlmProvider
    {
        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default) =>
            throw new LlmException("aucun", "none", failure: LlmFailure.NotFound);

        public IAsyncEnumerable<string> StreamAsync(LlmRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    [Theory]
    [InlineData("<think>Let me see.</think>\n\"old dwarf, grey braided beard\"", "old dwarf, grey braided beard")]
    [InlineData("Prompt: ```\nyoung elf,\n  green cloak\n```", "young elf, green cloak")]
    [InlineData("an elf <think>unfinished", "an elf")]
    public void TheAuthorsAnswer_IsReadAsOneLine(string answer, string prompt) => Assert.Equal(prompt, Portraits.Read(answer));

    [Fact]
    public void ALongPrompt_IsCutAtAComma()
    {
        var prompt = Portraits.Read(string.Join(", ", Enumerable.Repeat("weathered face with deep lines", 40)));
        Assert.True(prompt.Length <= Portraits.MaxPromptLength);
        Assert.EndsWith("lines", prompt);
    }

    [Fact]
    public async Task TheAuthor_WritesThePrompt_TheStyleFollows()
    {
        var author = new ScriptedProvider(["dwarf warrior, braided red beard, chainmail"]);
        var images = new FakeImages();
        var portrait = await Portraits.DrawAsync(new PortraitSubject("Thorin", "Nain, Guerrier niveau 3", "barbe rousse", "Willow Vale. A quiet valley."),
            author, images, style: null, 512, 640);

        Assert.Equal("dwarf warrior, braided red beard, chainmail", portrait.Prompt);
        var request = Assert.Single(images.Requests);
        Assert.Equal($"dwarf warrior, braided red beard, chainmail, {Portraits.DefaultStyle}", request.Prompt);
        Assert.Equal(Portraits.NegativePrompt, request.NegativePrompt);
        var asked = author.Requests.Single().Messages.Last().Content;
        Assert.Contains("Nain, Guerrier niveau 3", asked);
        Assert.Contains("barbe rousse", asked);
        Assert.Contains("Willow Vale", asked);
    }

    [Fact]
    public async Task WithoutAuthor_WhoTheyAreIsThePrompt()
    {
        var images = new FakeImages();
        var portrait = await Portraits.DrawAsync(new PortraitSubject("Mira", "Human Cleric", "short black hair"), new NoAuthor(), images, "ink sketch");
        Assert.Equal("short black hair, Human Cleric", portrait.Prompt);
        Assert.Equal("short black hair, Human Cleric, ink sketch", images.Requests.Single().Prompt);
    }

    [Fact]
    public void TheStore_KeepsAGamesPortraitsTogether()
    {
        var store = new PortraitStore(new MemoryDocumentStore("test"));
        var image = new GeneratedImage([1, 2], "image/png");
        store.Write(PortraitStore.Character("thorin"), image, "a dwarf");
        store.Copy(PortraitStore.Character("thorin"), PortraitStore.GameHero("g1"));
        store.Write(PortraitStore.GameNpc("g1", "npc-1"), image, null);
        store.Write(PortraitStore.GameNpc("g10", "npc-2"), image, null);

        Assert.Equal("a dwarf", store.Read(PortraitStore.GameHero("g1"))!.Prompt);
        Assert.Equal(["npc-1"], store.GameNpcs("g1"));
        store.DeleteGame("g1");
        Assert.Null(store.Read(PortraitStore.GameHero("g1")));
        Assert.Empty(store.GameNpcs("g1"));
        Assert.Equal(["npc-2"], store.GameNpcs("g10"));
        Assert.NotNull(store.Read(PortraitStore.Character("thorin")));
    }

    /// <summary>One graphics card: the author model writes every prompt before the first picture, to be unloaded once.</summary>
    [Fact]
    public async Task SeveralPortraits_HaveAllTheirPromptsWrittenFirst()
    {
        var author = new ScriptedProvider(["an eel fisher", "a ferryman"]);
        var images = new FakeImages();
        var drawn = new List<string>();
        await foreach (var portrait in Portraits.DrawAllAsync([new("Ada", "Eel fisher"), new("Bo", "Ferryman")], author, images, "ink sketch"))
        {
            Assert.Equal(2, author.Requests.Count);
            drawn.Add(portrait.Prompt);
            Assert.Equal(drawn.Count, images.Requests.Count);
        }
        Assert.Equal(["an eel fisher", "a ferryman"], drawn);
        Assert.Equal(["an eel fisher, ink sketch", "a ferryman, ink sketch"], images.Requests.Select(r => r.Prompt));
    }

    [Theory]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A }, true)]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, true)]
    [InlineData(new byte[] { 0x3C, 0x73, 0x76, 0x67 }, false)]
    [InlineData(new byte[0], false)]
    public void OnlyAPicture_IsTakenForOne(byte[] bytes, bool picture) => Assert.Equal(picture, ImageProviders.IsPicture(bytes));

    [Fact]
    public void ThePortraitsOfAContent_GoWithItAlone()
    {
        var store = new PortraitStore(new MemoryDocumentStore("test"));
        var image = new GeneratedImage([1, 2], "image/png");
        store.Write(PortraitStore.Written(new(ContentKind.World, "fen", "ada")), image, null);
        store.Write(PortraitStore.Written(new(ContentKind.World, "fen-2", "ada")), image, null);
        store.Write(PortraitStore.Written(new(ContentKind.Adventure, "fen", "ada")), image, null);
        store.DeleteContent(ContentKind.World, "fen");
        Assert.Equal(["content.adventure.fen.npc.ada", "content.world.fen-2.npc.ada"], store.Ids().Order(StringComparer.Ordinal));
    }
}
