using LLama.Common;
using LLama;
using StoryMaker.Games;
using StoryMaker.Players;
using StoryMaker.Agents;
using StoryMaker.Localization;
using System.Collections.Generic;
using System;
using System.Threading.Tasks;
using StoryMaker.RawData;

string modelPath = @"C:/DEV/RPGStoryMaker/models/Llama Dark Champion/L3.2-8X3B-MOE-Dark-Champion-Inst-18.4B-uncen-ablit_D_AU-Q4_k_s.gguf"; // change it to your own model path.

// Create LLM model
var model = new LLMModel(modelPath);

// Create localized strings
var localized = new FrenchLocalizedStrings();

// Create World
var world = new World
{
    Name = "Royaume Fantastique",
    Description = "Un monde fantastique médiéval rempli de magie, de dragons, d'elfes et de ruines anciennes."
};

// Create Players
var dan = new AgentPlayer(new CharacterData { Name = "Dan", Description = "un archer humain", Background = "Un archer habile d'un village, cherchant l'aventure." }, model);
var roxy = new AgentPlayer(new CharacterData { Name = "Roxy", Description = "une guerrière renarde femelle", Background = "Une guerrière féroce renarde, protectrice de la forêt." }, model);

var players = new List<Player> { dan, roxy };

var narrator = new Narrator(world, players, model, localized);

// Create Coordinator
var coordinator = new Coordinator(world, narrator, localized);

// Run endless story
while (true)
{
    string description = await coordinator.DescribeNext();
    Console.WriteLine(description);
    await Task.Delay(1000); // Optional delay to not flood
}

