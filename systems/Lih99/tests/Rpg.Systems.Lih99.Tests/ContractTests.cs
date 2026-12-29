using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.RuleSystem.Contract;
using Rpg.Systems.Lih99.Characters;
using Rpg.Systems.Lih99.Game;

namespace Rpg.Systems.Lih99.Tests;

/// <summary>What the engine expects of every rule system, run on LIH99.</summary>
public sealed class ContractTests : RuleSystemContract
{
    protected override IGameRules Rules => Lih99GameRules.Instance;

    /// <summary>Floor 8: four monsters at most.</summary>
    protected override string Creature => "walking-bramble-8";

    protected override IPlayerCharacter Hero(bool hurt) => new Lih99Character(Pregenerated.All[0] with { MissingHitPoints = hurt ? 20 : 0 });

    protected override LocalizedText CommonItem => new("Pilule de soin", "Healing pill");

    protected override GmAction RestAction(bool night) =>
        GmAction.Create(Lih99GameRules.Rest, new { kind = Lih99GameRules.RestName(night ? RestKind.Night : RestKind.Pause).English });

    [Fact]
    public void EverySpecies_HasItsPicture() => Assert.Equal(
        Rpg.Systems.Lih99.Definitions.Catalog.Instance.Monsters.Select(m => $"monsters/{m.Id}.webp").Order(StringComparer.Ordinal),
        Rules.Pictures.Files.Where(f => f.StartsWith("monsters/", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
}
