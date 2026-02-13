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

namespace StoryMaker;

/// <summary>
/// Wrapper service for interacting with LLamaSharp models.
/// This class attempts to discover a usable model type in the LLamaSharp assembly and
/// expose a simple async GenerateAsync method. It intentionally uses reflection to allow
/// working across LLamaSharp versions; you can replace this with a typed implementation
/// when you settle on a single package version.
/// </summary>
public class LLMLlamaWrapper : LLMWrapper
{
    private ChatSession _session;
    private LLamaWeights _model;
    private LLamaContext _context;
    private InferenceParams _inferenceParams;
    // Expose init diagnostics expected by other components/tests
    public string? InitError { get; private set; }
    public object? AssemblyDiagnostics { get; private set; }

    public LLMLlamaWrapper(string modelPath)
    {
        var parameters = new ModelParams(modelPath)
        {
            ContextSize = 1024, // The longest length of chat as memory.
            GpuLayerCount = 5 // How many layers to offload to GPU. Please adjust it according to your GPU memory.
        };
        _model = LLamaWeights.LoadFromFile(parameters);
        _context = _model.CreateContext(parameters);
        var executor = new InteractiveExecutor(_context);

        // Add chat histories as prompt to tell AI how to act.
        var chatHistory = new ChatHistory();
        chatHistory.AddMessage(AuthorRole.System, "Transcript of a dialog, where the User interacts with an Assistant named Bob. Bob is helpful, kind, honest, good at writing, and never fails to answer the User's requests immediately and with precision.");
        chatHistory.AddMessage(AuthorRole.User, "Hello, Bob.");
        chatHistory.AddMessage(AuthorRole.Assistant, "Hello. How may I help you today?");

        _session = new(executor, chatHistory);

        _inferenceParams = new InferenceParams()
        {
            MaxTokens = 256, // No more than 256 tokens should appear in answer. Remove it if antiprompt is enough for control.
            AntiPrompts = new List<string> { "User:" } // Stop generation once antiprompts appear.
        };
    }

    public override async Task<string> GenerateAnswer(string prompt, int maxTokens = 256)
    {
        if (!IsInitialized)
            throw new InvalidOperationException("LLM not initialized: " + (InitError ?? "unknown"));
        string result = "";
        await foreach ( // Generate the response streamingly.
            var text
            in _session.ChatAsync(
                new ChatHistory.Message(AuthorRole.User, prompt),
                _inferenceParams))
        {
            result += text;
        }
        return result;
    }

    public override void ResetContext()
    {
        throw new NotImplementedException();
    }

    public override bool IsInitialized => _session != null;
}
