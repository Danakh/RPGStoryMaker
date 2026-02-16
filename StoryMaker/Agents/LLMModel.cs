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
            ContextSize = 4096,
            GpuLayerCount = 0
        };
        Weights = LLamaWeights.LoadFromFile(_params);
    }

    public LLamaContext CreateContext()
    {
        return Weights.CreateContext(_params);
    }
}