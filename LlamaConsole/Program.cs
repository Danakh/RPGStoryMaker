using LLama.Common;
using LLama;
using StoryMaker.Games;
using StoryMaker.Players;
using StoryMaker.Agents;
using System.Collections.Generic;
using System;
using System.Threading.Tasks;

string modelPath = @"C:/DEV/RPGStoryMaker/models/Llama Dark Champion/L3.2-8X3B-MOE-Dark-Champion-Inst-18.4B-uncen-ablit_D_AU-Q4_k_s.gguf"; // change it to your own model path.

// Create LLM wrappers
var narratorLlm = new LLMLlamaWrapper(modelPath);
narratorLlm.StartSession(new ChatHistory());

var danLlm = new LLMLlamaWrapper(modelPath);
danLlm.StartSession(new ChatHistory());

var roxyLlm = new LLMLlamaWrapper(modelPath);
roxyLlm.StartSession(new ChatHistory());

// Create World
var world = new World
{
    Name = "Fantasy Realm",
    Description = "A medieval fantasy world filled with magic, dragons, elves, and ancient ruins."
};

// Create Players
var dan = new AgentPlayer("Dan", "a human archer", "A skilled archer from a village, seeking adventure.", danLlm);
var roxy = new AgentPlayer("Roxy", "a female fox warrior", "A fierce warrior fox-kin, protector of the forest.", roxyLlm);

var players = new List<Player> { dan, roxy };

// Create Narrator
var narrator = new Narrator(world, players, narratorLlm);

// Create Coordinator
var coordinator = new Coordinator(world, narrator);

// Run endless story
while (true)
{
    string description = await coordinator.DescribeNext();
    Console.WriteLine(description);
    await Task.Delay(1000); // Optional delay to not flood
}

