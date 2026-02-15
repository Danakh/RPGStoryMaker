using LLama;
using LLama.Abstractions;
using LLama.Common;
using LLama.Sampling;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using static System.Collections.Specialized.BitVector32;

namespace StoryMaker.Agents;

/// <summary>
/// Wrapper service for interacting with LLamaSharp models.
/// This class attempts to discover a usable model type in the LLamaSharp assembly and
/// expose a simple async GenerateAsync method. It intentionally uses reflection to allow
/// working across LLamaSharp versions; you can replace this with a typed implementation
/// when you settle on a single package version.
/// </summary>
public class LLMLlamaWrapper
{
    private LLamaWeights _model;
    private LLamaContext _context;
    private ChatSession? _session;
    private InferenceParams? _inferenceParams;
    // Expose init diagnostics expected by other components/tests
    public string? InitError { get; private set; }
    public object? AssemblyDiagnostics { get; private set; }

    public LLMLlamaWrapper(LLMModel model)
    {
        _model = model.Weights;
        _context = model.CreateContext();
    }

    public void StartSession(ChatHistory chat)
    {
        var executor = new InteractiveExecutor(_context);

        _session = new(executor, chat);

        _inferenceParams = new InferenceParams()
        {
            MaxTokens = 256, // No more than 256 tokens should appear in answer. Remove it if antiprompt is enough for control.
            AntiPrompts = new List<string> { "User:" } // Stop generation once antiprompts appear.
        };
    }

    public async Task<string> GenerateAnswer(string prompt, int maxTokens = 256)
    {
        if (!IsInitialized)
            throw new InvalidOperationException("LLM not initialized: " + (InitError ?? "unknown"));
        string result = "";
        await foreach ( // Generate the response streamingly.
            var text
            in _session!.ChatAsync(
                new ChatHistory.Message(AuthorRole.User, prompt),
                _inferenceParams))
        {
            result += text;
        }
        return result;
    }

    public void ResetContext()
    {
        throw new NotImplementedException();
    }

    public bool IsInitialized => _session != null;
}
