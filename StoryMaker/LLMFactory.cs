using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace StoryMaker;

public static class LLMFactory
{
    public static LLMLlamaWrapper CreateDarkChampion()
    {
        var modelFile = Path.Combine(GetModelsDirectory(), "Llama Dark Champion\\L3.2-8X3B-MOE-Dark-Champion-Inst-18.4B-uncen-ablit_D_AU-Q4_k_s.gguf");
        return new LLMLlamaWrapper(modelFile);
    }

    public static LLMLlamaWrapper CreateGemma()
    {
        var modelFile = Path.Combine(GetModelsDirectory(), "Gemma\\gemma-3-4b-it-Q4_K_M.gguf");
        return new LLMLlamaWrapper(modelFile);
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
