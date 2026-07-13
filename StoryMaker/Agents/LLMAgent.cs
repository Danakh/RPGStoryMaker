using LLama;
using LLama.Common;
using System.Text;

namespace StoryMaker.Agents;

public class LLMAgent
{
    private readonly LLamaContext _context;
    private ChatSession? _session;
    private InferenceParams? _inferenceParams;

    public bool IsInitialized => _session != null;

    public LLMAgent(LLMModel model)
    {
        _context = model.CreateContext();
    }

    public void StartSession(ChatHistory chatHistory)
    {
        var executor = new InteractiveExecutor(_context);
        _session = new ChatSession(executor, chatHistory);
        _inferenceParams = new InferenceParams
        {
            MaxTokens = 512,
            AntiPrompts = new List<string> { "User:" }
        };
    }

    public async Task<string> GenerateAnswer(string prompt, int maxTokens = 512)
    {
        if (!IsInitialized)
            throw new InvalidOperationException("Session not started. Call StartSession first.");

        _inferenceParams!.MaxTokens = maxTokens;
        var result = new StringBuilder();
        await foreach (var text in _session!.ChatAsync(
            new ChatHistory.Message(AuthorRole.User, prompt),
            _inferenceParams))
        {
            result.Append(text);
        }
        return result.ToString();
    }
}
