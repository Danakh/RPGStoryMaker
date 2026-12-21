using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>The Item Box and the bag, and auctions.</summary>
public class ItemBoxTests
{
    private static readonly Catalog Content = Catalog.Instance;

    private static HitloawCharacter As(string job, int level = 10) =>
        new(CharacterBuilder.Recruit(job, Content.FindSpecies(Content.Job(job).Unlock.Species ?? "human"), Content.Job(job), level));

    /// <summary>Only what they wear.</summary>
    private static HitloawCharacter Bare(string job, int level)
    {
        var character = As(job, level);
        character.Sheet = character.Sheet with { Items = character.Sheet.Equipped.Values.GroupBy(i => i).ToDictionary(g => g.Key, g => g.Count()) };
        return character;
    }

    [Fact]
    public void TheItemBox_FollowsTheExplorersLevel_OrTheJobsSize_ElseABag()
    {
        Assert.Equal((7, 7), As("explorer", 7).Stats.ItemBox);
        Assert.Equal((30, 30), As("cook", 3).Stats.ItemBox);
        Assert.Equal((10, 10), As("blacksmith", 40).Stats.ItemBox);
        Assert.Equal((CharacterStats.BagBoxes, CharacterStats.BagPerBox), As("warrior", 40).Stats.ItemBox);
    }

    [Fact]
    public void Room_CountsBoxes_NotWhatIsWorn()
    {
        var explorer = Bare("explorer", 3);
        // Worn: a spear and a jacket, outside the box.
        Assert.Equal(0, explorer.Stats.BoxesUsed);
        explorer.Receive("firewood", 4);
        Assert.Equal(2, explorer.Stats.BoxesUsed);
        Assert.Equal(5, explorer.Stats.Room("firewood"));
        Assert.Equal(3, explorer.Stats.Room("salt"));
    }

    [Fact]
    public void Loot_GoesToWhoeverHasRoom_AndTheRestIsLeftBehind()
    {
        var (first, second) = (Bare("explorer", 2), Bare("explorer", 2));
        // Two boxes of two each.
        var left = Spoils.Stow([first, second], [(Content.Item("firewood"), 5), (Content.Item("salt"), 3)]);
        Assert.Equal(4, first.Sheet.Count("firewood"));
        Assert.Equal(1, second.Sheet.Count("firewood"));
        Assert.Equal(2, second.Sheet.Count("salt"));
        Assert.Equal([(Content.Item("salt"), 1)], left);
    }

    [Fact]
    public void AnAuction_TakesTheBrokersFee_AndDrawsThePrice()
    {
        var hero = As("explorer", 10);
        hero.Sheet = hero.Sheet with { Money = 1_000 };
        var sale = GmAction.Create(HitloawGameRules.AuctionItem, new { item = "card-horned-rabbit" });
        Assert.IsType<GmActionRejected>(hero.Apply(sale));
        hero.Receive("card-horned-rabbit", 1);
        long value = Content.Item("card-horned-rabbit").Price;
        Assert.IsType<GmRollRequired>(hero.Apply(sale));
        var result = hero.Roll(sale, new ScriptedRandomSource(5));
        Assert.Equal(1_000 - HitloawCharacter.BrokerFee + value, hero.Sheet.Money);
        Assert.Contains("100% of the value", result.Detail[Language.English]);
        Assert.Contains(Deeds.Sale, hero.Sheet.Deeds);
        // Nothing a broker could value.
        hero.Receive("altar-orb", 1);
        Assert.IsType<GmActionRejected>(hero.Apply(GmAction.Create(HitloawGameRules.AuctionItem, new { item = "altar-orb" })));
    }
}
