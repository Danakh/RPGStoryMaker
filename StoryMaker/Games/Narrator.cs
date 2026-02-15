using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using StoryMaker.Agents;
using StoryMaker.Players;

namespace StoryMaker.Games;

public class Narrator
{
    public World World { get; set; }
    public List<Player> Players { get; set; }
    public LLMWrapper LlmWrapper { get; set; }

    public Narrator(World world, List<Player> players, LLMWrapper llmWrapper)
    {
        World = world;
        Players = players;
        LlmWrapper = llmWrapper;
    }

    public async Task<string> DescribeFirst()
    {
        string playersInfo = string.Join(", ", Players.Select(p => $"{p.Name}: {p.Description}"));
        string prompt = $"You are a narrator in a story. The world is: {World.Description}. The players are: {playersInfo}. Describe the initial situation.";
        return await LlmWrapper.GenerateAnswer(prompt);
    }

    public async Task<string> DescribeNext(string actions)
    {
        string prompt = $"Given the current situation in the world: {World.Description}, and the actions taken by players: {actions}, describe what happens next.";
        return await LlmWrapper.GenerateAnswer(prompt);
    }
}