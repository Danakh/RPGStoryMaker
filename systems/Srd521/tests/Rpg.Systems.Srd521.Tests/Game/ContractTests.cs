using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.RuleSystem.Contract;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>What the engine expects of every rule system, run on the SRD.</summary>
public sealed class ContractTests : RuleSystemContract
{
    protected override IGameRules Rules => Srd521GameRules.Instance;

    protected override IPlayerCharacter Hero(bool hurt)
    {
        var mira = SpellActionTests.Mira();
        return Srd521GameRules.Instance.CreateCharacter(hurt ? mira with { CurrentHitPoints = 1 } : mira);
    }

    protected override LocalizedText CommonItem => new("Rations", "Rations");

    protected override GmAction RestAction(bool night) => GmAction.Create(Srd521GameRules.Rest, new { kind = night ? "long" : "court" });
}
