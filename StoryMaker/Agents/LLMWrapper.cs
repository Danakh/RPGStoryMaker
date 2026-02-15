using LLama.Common;
using System.Threading.Tasks;

namespace StoryMaker.Agents;

/// <summary>
/// Abstract wrapper for LLM implementations.
/// Implementations must provide a way to generate an answer and to reset conversation/context state.
/// </summary>
public abstract class LLMWrapper
{
    /// <summary>
    /// Generate an answer from the provided prompt.
    /// </summary>
    /// <param name="prompt">Input prompt.</param>
    /// <param name="maxTokens">Maximum number of tokens to generate.</param>
    /// <returns>Generated text.</returns>
    public abstract Task<string> GenerateAnswer(string prompt, int maxTokens = 256);

    /// <summary>
    /// Reset any conversation or internal context/state maintained by the wrapper.
    /// </summary>
    public abstract void ResetContext();

    /// <summary>
    /// Indicates whether the wrapper has completed any required initialization and is ready to generate answers.
    /// </summary>
    public abstract bool IsInitialized { get; }

    public abstract void StartSession(ChatHistory chat);
}
