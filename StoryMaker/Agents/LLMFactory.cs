using LLama;
using LLama.Common;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;

namespace StoryMaker.Agents;

public static class LLMFactory
{
    private static readonly Dictionary<string, LLMModel> _models = new Dictionary<string, LLMModel>();

    private static LLMModel CreateDarkChampionModel()
    {
        const string key = "DarkChampion";
        if (!_models.TryGetValue(key, out var model))
        {
            var modelFile = Path.Combine(GetModelsDirectory(), "Llama Dark Champion\\L3.2-8X3B-MOE-Dark-Champion-Inst-18.4B-uncen-ablit_D_AU-Q4_k_s.gguf");
            model = new LLMModel(modelFile);
            _models[key] = model;
        }
        return model;
    }

    public static LLMLlamaWrapper CreateDarkChampion()
    {
        var model = CreateDarkChampionModel();
        return new LLMLlamaWrapper(model);
    }
    private static LLMModel CreateGemmaModel()
    {
        const string key = "Gemma";
        if (!_models.TryGetValue(key, out var model))
        {
            var modelFile = Path.Combine(GetModelsDirectory(), "Gemma\\gemma-3-4b-it-Q4_K_M.gguf");
            model = new LLMModel(modelFile);
            _models[key] = model;
        }
        return model;
    }

    public static LLMLlamaWrapper CreateGemma()
    {
        var model = CreateGemmaModel();
        return new LLMLlamaWrapper(model);
    }

    public static void ConfigureAsAssistant(LLMLlamaWrapper LLMWapper)
    {
        // Add chat histories as prompt to tell AI how to act.
        var chatHistory = new ChatHistory();
        chatHistory.AddMessage(AuthorRole.System, "Transcript of a dialog, where the User interacts with an Assistant named Bob. Bob is helpful, kind, honest, good at writing, and never fails to answer the User's requests immediately and with precision.");
        chatHistory.AddMessage(AuthorRole.User, "Hello, Bob.");
        chatHistory.AddMessage(AuthorRole.Assistant, "Hello. How may I help you today?");

        LLMWapper.StartSession(chatHistory);
    }

    public static void ConfigureAsNarrator(LLMLlamaWrapper LLMWapper)
    {
        // Add chat histories as prompt to tell AI how to act.
        var chatHistory = new ChatHistory();
        chatHistory.AddMessage(AuthorRole.System, "C'est une partie de jeux de rôles, et tu es le maître du jeux");

        LLMWapper.StartSession(chatHistory);
    }

    public static void ConfigureAsPlayer(LLMLlamaWrapper LLMWapper, string name, string className)
    {
        // Add chat histories as prompt to tell AI how to act.
        var chatHistory = new ChatHistory();
        chatHistory.AddMessage(AuthorRole.System, @"C'est une partie de jeux de rôles, et tu es un des joueurs. Tu t'appelles {Name} et tu es de la classe {className}");

        LLMWapper.StartSession(chatHistory);
    }

    /// <summary>
    /// Returns the path to the `models` directory located next to the solution file.
    /// Walks upwards from the application's base directory to find a directory containing a `.sln` file.
    /// If none is found, falls back to the current working directory's `models` folder.
    /// </summary>
    public static string GetModelsDirectory()
    {       
        return "C:\\DEV\\RPGStoryMaker\\models\\";
    }
}
