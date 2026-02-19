using LLama.Common;
using StoryMaker.Agents;
using System;
using System.Threading.Tasks;
using StoryMaker.RawData;

namespace StoryMaker.Players;

public class AgentPlayer : Player
{
    private LLMAgent Agent;

    public AgentPlayer(CharacterData characterData, LLMModel llmModel)
    {
        Name = characterData.Name;
        Description = characterData.Description;
        Background = characterData.Background;
        Agent = new LLMAgent(llmModel);

        var chatHistory = new ChatHistory();
        chatHistory.AddMessage(AuthorRole.System, @"C'est une partie de jeux de rôles, et tu es un des joueurs. Ton personnage s'appelle {name}");
        chatHistory.AddMessage(AuthorRole.System, @"La description de ton personnage est {description}");

        Agent.StartSession(chatHistory);
    }

    public override async Task<string> RequestAction(string description)
    {
        return await Agent.GenerateAnswer(description);
    }
}