using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.Tests;

public sealed class CountedNameTests
{
    private static readonly string[] Items = ["Ration", "Rations", "Huile", "Oil", "Corde", "Flèches (20)", "Flèches"];

    private static bool Known(string name) => Items.Any(i => TextKeys.Same(i, name));

    [Theory]
    [InlineData("Ration (3 jours)", 1, "Ration", 3)]
    [InlineData("Rations (3 days)", 2, "Rations", 6)]
    [InlineData("Rations (3 jours)", 3, "Rations", 3)]
    [InlineData("rations x3", 1, "rations", 3)]
    [InlineData("Rations (×3)", 1, "Rations", 3)]
    [InlineData("3 jours de rations", 1, "rations", 3)]
    [InlineData("Rations pour 3 jours", 1, "Rations", 3)]
    [InlineData("2 rations", 1, "rations", 2)]
    [InlineData("2 doses d'huile", 1, "huile", 2)]
    [InlineData("2 flasks of oil", 1, "oil", 2)]
    [InlineData("Flèches (12)", 1, "Flèches", 12)]
    // Known as such, a measure, unknown without its count: unchanged.
    [InlineData("Flèches (20)", 1, "Flèches (20)", 1)]
    [InlineData("Corde (15 m)", 1, "Corde (15 m)", 1)]
    [InlineData("Lettre (3)", 1, "Lettre (3)", 1)]
    [InlineData("Rations (0)", 1, "Rations (0)", 1)]
    public void TheCountInAName_IsAQuantity(string name, int quantity, string item, int count) =>
        Assert.Equal((item, count), CountedName.Resolve(name, quantity, Known));

    [Theory]
    [InlineData("Rations (3 jours)", "Rations (3)", true)]
    [InlineData("Ration", "3 rations", true)]
    [InlineData("Huile", "huile", true)]
    [InlineData("Corde (15 m)", "Corde", false)]
    [InlineData("Lampe", "Huile", false)]
    public void SameItem_IgnoresTheCount(string a, string b, bool same) => Assert.Equal(same, CountedName.SameItem(a, b));
}
