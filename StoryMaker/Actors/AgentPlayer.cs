using StoryMaker.Agents;
using System;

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
}