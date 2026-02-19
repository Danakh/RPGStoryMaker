using LLama.Common;
using StoryMaker.Agents;
using StoryMaker.Localization;
using StoryMaker.Players;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace StoryMaker.Games;

public class Narrator
{
    public World World { get; set; }
    public List<Player> Players { get; set; }
    public LLMAgent LlmWrapper { get; set; }
    public LocalizedStrings Localized { get; set; }

    public Narrator(World world, List<Player> players, LLMModel llmWrapper, LocalizedStrings localized)
    {
        World = world;
        Players = players;
        LlmWrapper = new LLMAgent(llmWrapper);
        Localized = localized;

        var chatHistory = new ChatHistory();
        chatHistory.AddMessage(AuthorRole.System, "C'est une partie de jeux de rôles, et tu es le maître du jeux");

        LlmWrapper.StartSession(chatHistory);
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