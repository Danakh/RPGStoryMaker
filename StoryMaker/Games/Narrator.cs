using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using StoryMaker.Agents;
using StoryMaker.Players;
using StoryMaker.Localization;

namespace StoryMaker.Games;

public class Narrator
{
    public World World { get; set; }
    public List<Player> Players { get; set; }
    public LLMLlamaWrapper LlmWrapper { get; set; }
    public LocalizedStrings Localized { get; set; }

    public Narrator(World world, List<Player> players, LLMLlamaWrapper llmWrapper, LocalizedStrings localized)
    {
        World = world;
        Players = players;
        LlmWrapper = llmWrapper;
        Localized = localized;
    }

    public async Task<string> DescribeFirst()
    {
        string playersInfo = string.Join(", ", Players.Select(p => string.Format(Localized.PlayerInfoFormat, p.Name, p.Description)));
        string prompt = string.Format(Localized.NarratorInitialPrompt, World.Description, playersInfo);
        return await LlmWrapper.GenerateAnswer(prompt);
    }

    public async Task<string> DescribeNext(string actions)
    {
        string prompt = string.Format(Localized.NarratorNextPrompt, World.Description, actions);
        return await LlmWrapper.GenerateAnswer(prompt);
    }
}