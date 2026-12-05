using System.Runtime.CompilerServices;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Core.Systems;
using Rpg.Game;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Storage;

namespace Rpg.Hosting;

/// <summary>
/// The back end of Soroto in the browser (GitHub Pages), without server: the Soroto API answered in the page
/// (<see cref="InProcessApi"/>) by a <see cref="GameHost"/> whose models are the page's own (<see cref="PageModels"/>: an
/// OpenAI-compatible server the page calls, the Soroto bridge of the visitor's computer, else the
/// <see cref="WalkthroughGameMaster"/> that walks any written adventure through with the narrations an adventure writes for it),
/// the visitor's documents in memory (<see cref="MemoryDocumentStore"/>, one per rule system, that the page copies to the
/// browser's storage). Built the same way by the page and by its tests.
/// </summary>
public sealed class DemoBackend
{
    /// <summary>The game master without model, as the Tools page lists it.</summary>
    public const string ModelId = WalkthroughGameMaster.Name;

    private readonly Dictionary<string, MemoryDocumentStore> _stores = [];
    private readonly Func<string, MemoryDocumentStore> _newStore;

    /// <param name="models">Builds the page's models from the walkthrough game master and the author without model (null: only the walkthrough).</param>
    public DemoBackend(IEnumerable<IGameRules> rules, RuleSystemRegistry systems, Func<string, MemoryDocumentStore>? newStore = null,
        Func<ILlmProvider, ILlmProvider, PageModels>? models = null)
    {
        _newStore = newStore ?? (_ => new MemoryDocumentStore("demo"));
        var walkthrough = new WalkthroughGameMaster();
        var noAuthor = new NoAuthor();
        Models = models?.Invoke(walkthrough, noAuthor) ?? new PageModels(walkthrough, noAuthor);
        Host = new GameHost(rules, Models, new Space(this),
            new GameEngineOptions { NarrateEncounterHighlights = false })
        {
            EngineCreated = engine => walkthrough.Engine = engine,
        };
        Api = new InProcessApi(Host, systems, new SessionDto(true), Models);
    }

    /// <summary>The page's models.</summary>
    public PageModels Models { get; }

    public GameHost Host { get; }

    /// <summary>The handler to give the web interface's <c>HttpClient</c>.</summary>
    public InProcessApi Api { get; }

    /// <summary>The documents of a rule system (created on first use).</summary>
    public MemoryDocumentStore Store(string systemId) => _stores.TryGetValue(systemId, out var store) ? store : _stores[systemId] = _newStore(systemId);

    private sealed class Space(DemoBackend owner) : IPlayerSpace
    {
        public string Id => "demo";

        public IDocumentStore Store(string systemId) => owner.Store(systemId);

        /// <summary>IndexedDB holds far more than the 5 MB of localStorage: a short game with its undo points weighs about 1 MB.</summary>
        public HostQuotas Quotas { get; } = new(Games: 20, Characters: 50, Contents: 50);

        public bool RecordModelCalls => false;

        public void ReportError(Exception error)
        {
        }
    }

    /// <summary>Without a model, no content is written: the Create page's generation says so.</summary>
    private sealed class NoAuthor : ILlmProvider
    {
        private static LlmException Refused() => new(
            "Aucun modèle d’IA n’écrit le contenu : ajoutez-en un dans les Outils, ou copiez la consigne dans un chatbot puis importez sa réponse.",
            "No AI model writes the content: add one in the Tools, or copy the prompt into a chatbot, then import its answer.",
            failure: LlmFailure.NotFound);

        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default) => throw Refused();

        public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            throw Refused();
#pragma warning disable CS0162 // An iterator needs a yield.
            yield break;
#pragma warning restore CS0162
        }

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }
}
