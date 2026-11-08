using Rpg.AI;
using Rpg.Game.GameMaster;
using Rpg.Localization;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>The game master's schema is constrained by Codex (OpenAI strict structured outputs), not just written in the prompt.</summary>
public class CodexSchemaTests
{
    [Theory]
    [InlineData(Language.French)]
    [InlineData(Language.English)]
    public void GameMasterSchema_IsStrict(Language language)
    {
        var rules = Srd521GameRules.Instance;
        var schema = GmResponse.Schema(rules.Actions(language), scenes: ["Scène 1", "Scène 2"], checks: ["aucun", "Fouiller"], fights: ["aucun", "Loups"],
            decisions: rules.Decisions(language), suggestions: true, rolls: GmResponse.RollChoices(language));

        Assert.NotNull(CodexProvider.StrictSchema(schema.Schema));
        Assert.NotNull(CodexProvider.StrictSchema(GmResponse.NarrationSchema.Schema));
    }
}
