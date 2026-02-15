using LLama;
using LLama.Common;

namespace StoryMaker.Agents;

/// <summary>
/// Represents a loaded LLM model with its weights.
/// </summary>
public class LLMModel
{
    public LLamaWeights Weights { get; }
    private ModelParams _params;

    public LLMModel(string modelPath)
    {
        _params = new ModelParams(modelPath)
        {
            ContextSize = 1024, // The longest length of chat as memory.
            GpuLayerCount = 0 // Offload all layers to GPU
        };
        Weights = LLamaWeights.LoadFromFile(_params);
    }

    public LLamaContext CreateContext()
    {
        return Weights.CreateContext(_params);
    }
}