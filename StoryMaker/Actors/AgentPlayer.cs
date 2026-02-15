using StoryMaker.Agents;
using System;
using System.Threading.Tasks;

namespace StoryMaker.Players;

public class AgentPlayer : Player
{
    public LLMWrapper LlmWrapper { get; set; }

    public AgentPlayer(string name, string description, string background, LLMWrapper llmWrapper)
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