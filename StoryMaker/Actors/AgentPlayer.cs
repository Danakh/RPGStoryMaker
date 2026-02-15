using StoryMaker.Agents;
using System;
using System.Threading.Tasks;

namespace StoryMaker.Players;

public class AgentPlayer : Player
{
    public LLMAgent LlmWrapper { get; set; }

    public AgentPlayer(string name, string description, string background, LLMAgent llmWrapper)
    {
        Name = name;
        Description = description;
        Background = background;
        LlmWrapper = llmWrapper;
    }

    public override async Task<string> RequestAction(string description)
    {
        return await LlmWrapper.GenerateAnswer(description);
    }
}