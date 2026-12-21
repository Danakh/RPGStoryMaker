using Rpg.Game.Rules;
using Rpg.RuleSystem.Contract;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>What the engine expects of every rule system, run on Hitloaw.</summary>
public sealed class ContractTests : RuleSystemContract
{
    protected override IGameRules Rules => HitloawGameRules.Instance;

    protected override IPlayerCharacter Hero(bool hurt) => new HitloawCharacter(Pregenerated.All[0] with { MissingHitPoints = hurt ? 20 : 0 });

    protected override GmAction RestAction(bool night) =>
        GmAction.Create(HitloawGameRules.Rest, new { kind = HitloawGameRules.RestName(night ? RestKind.Night : RestKind.Pause).English });
}
