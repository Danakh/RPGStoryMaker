using LLama.Common;
using StoryMaker.Agents;
using System;
using System.Threading.Tasks;

namespace StoryMaker.Players;

public class AgentPlayer : Player
{
    public LLMAgent LlmWrapper { get; set; }

    public AgentPlayer(string name, string description, string background, LLMModel llmModel)
    {
        Name = name;
        Description = description;
        Background = background;
        LlmWrapper = new LLMAgent(llmModel);

        var chatHistory = new ChatHistory();
        chatHistory.AddMessage(AuthorRole.System, @"C'est une partie de jeux de rôles, et tu es un des joueurs. Ton personnage s'appelle {name}");
        chatHistory.AddMessage(AuthorRole.System, @"La description de ton personnage est {description}");

        LlmWrapper.StartSession(chatHistory);
    }

    public override async Task<string> RequestAction(string description)
    {
        return await LlmWrapper.GenerateAnswer(description);
    }
}