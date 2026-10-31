using Rpg.Core.Systems;
using Rpg.Localization;

namespace Rpg.Core.Tests.Systems;

public class RuleSystemRegistryTests
{
    private sealed class FakeSystem(string id) : IRuleSystem
    {
        public string Id => id;
        public LocalizedText Name { get; } = LocalizedText.Invariant(id);
        public LocalizedText Description { get; } = LocalizedText.Empty;
        public LocalizedText Attribution { get; } = LocalizedText.Empty;
        public IReadOnlyList<ReferenceDocument> Documents { get; } = [];
        public void Initialize() { }
    }

    [Fact]
    public void Default_IsTheFirstRegisteredSystem()
    {
        var first = new FakeSystem("a");
        var registry = new RuleSystemRegistry().Register(first).Register(new FakeSystem("b"));

        Assert.Same(first, registry.Default);
        Assert.Same(first, registry.Get(null));
        Assert.Equal("b", registry.Get("B").Id);
    }

    [Fact]
    public void Register_RejectsDuplicateIds()
    {
        var registry = new RuleSystemRegistry().Register(new FakeSystem("a"));

        Assert.Throws<InvalidOperationException>(() => registry.Register(new FakeSystem("a")));
    }

    [Fact]
    public void Get_UnknownId_ThrowsLocalizedErrorListingSystems()
    {
        var registry = new RuleSystemRegistry().Register(new FakeSystem("srd-5.2.1"));

        var ex = Assert.Throws<LocalizedException>(() => registry.Get("pf2"));

        Assert.Contains("srd-5.2.1", ex.Text.French);
        Assert.Contains("pf2", ex.Text.English);
    }

    [Fact]
    public void Default_WithoutSystems_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => new RuleSystemRegistry().Default);
    }
}
