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
/// The back end of the browser demo, without server nor model: the Soroto API answered in the page (<see cref="InProcessApi"/>)
/// by a <see cref="GameHost"/> whose game master is the <see cref="WalkthroughGameMaster"/> (it walks any written adventure
/// through, with the narrations an adventure writes for it), the visitor's documents in memory (<see cref="MemoryDocumentStore"/>,
/// one per rule system, that the page copies to the browser's storage). Built the same way by the demo and by its tests.
/// </summary>
public sealed class DemoBackend
{
    /// <summary>The single "model" of the demo, as the Tools page lists it.</summary>
    public const string ModelId = WalkthroughGameMaster.Name;

    private readonly Dictionary<string, MemoryDocumentStore> _stores = [];
    private readonly Func<string, MemoryDocumentStore> _newStore;

    public DemoBackend(IEnumerable<IGameRules> rules, RuleSystemRegistry systems, Func<string, MemoryDocumentStore>? newStore = null)
    {
        _newStore = newStore ?? (_ => new MemoryDocumentStore("demo"));
        var walkthrough = new WalkthroughGameMaster();
        var models = new ModelSet(walkthrough, author: new NoAuthor());
        Host = new GameHost(rules, models, new Space(this),
            new GameEngineOptions { NarrateEncounterHighlights = false })
        {
            EngineCreated = engine => walkthrough.Engine = engine,
        };
        var options = new ModelOptionDto(ModelId, "DÃ©mo : MJ sans modÃ¨le / Demo: GM without a model", WalkthroughGameMaster.Name, WalkthroughGameMaster.Name, true, null);
        Api = new InProcessApi(Host, systems, new SessionDto(true),
            new ModelsDto(false, null, [options], new Dictionary<string, string?> { ["gm"] = null, ["summarizer"] = null, ["author"] = null },
                new Dictionary<string, string?> { ["gm"] = ModelId, ["summarizer"] = ModelId, ["author"] = null }));
    }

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

    /// <summary>The demo writes no content: the Create page's generation says so.</summary>
    private sealed class NoAuthor : ILlmProvider
    {
        private static LlmException Refused() => new(
            "La dÃ©mo nâ€™a pas de modÃ¨le dâ€™IA pour Ã©crire du contenu. Copiez la consigne dans un chatbot, puis importez sa rÃ©ponse ; ou installez Soroto pour la gÃ©nÃ©ration.",
            "The demo has no AI model to write content. Copy the prompt into a chatbot, then import its answer; or install Soroto for generation.",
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
