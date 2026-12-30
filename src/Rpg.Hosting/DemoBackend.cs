using Rpg.AI;
using Rpg.Contracts;
using Rpg.Core.Systems;
using Rpg.Game;
using Rpg.Game.Rules;
using Rpg.Game.Storage;
using Rpg.Localization;

namespace Rpg.Hosting;

/// <summary>
/// The back end of Soroto in the browser (GitHub Pages), without server: the Soroto API answered in the page
/// (<see cref="InProcessApi"/>) by a <see cref="GameHost"/> whose models are the page's own (<see cref="PageModels"/>: an
/// OpenAI-compatible server the page calls, or the Soroto bridge of the visitor's computer: without one, nothing plays),
/// the visitor's documents in memory (<see cref="MemoryDocumentStore"/>, one per rule system, that the page copies to the
/// browser's storage). Built the same way by the page and by its tests.
/// </summary>
public sealed class DemoBackend
{
    private readonly Dictionary<string, MemoryDocumentStore> _stores = [];
    private readonly Dictionary<string, MemoryDocumentStore> _images = [];
    private readonly Func<string, MemoryDocumentStore> _newStore;
    private readonly Func<string, MemoryDocumentStore> _newImageStore;

    /// <param name="models">The page's models (null: none set up, kept nowhere).</param>
    /// <param name="newImageStore">The store of a rule system's portraits (null: in memory only).</param>
    public DemoBackend(IEnumerable<IGameRules> rules, RuleSystemRegistry systems, Func<string, MemoryDocumentStore>? newStore = null,
        PageModels? models = null, Func<string, MemoryDocumentStore>? newImageStore = null)
    {
        _newStore = newStore ?? (_ => new MemoryDocumentStore("demo"));
        _newImageStore = newImageStore ?? (_ => new MemoryDocumentStore("demo"));
        Models = models ?? new PageModels();
        Host = new GameHost(rules, Models, new Space(this), new GameEngineOptions { ReadIntents = true, WriteQuests = true }, images: Models);
        Api = new InProcessApi(Host, systems, new SessionDto(true), Models);
    }

    /// <summary>The page's models.</summary>
    public PageModels Models { get; }

    public GameHost Host { get; }

    /// <summary>The handler to give the web interface's <c>HttpClient</c>.</summary>
    public InProcessApi Api { get; }

    /// <summary>
    /// A game turn played in the page while streaming it to <paramref name="events"/> (the narration as the model writes it),
    /// instead of the whole turn through <see cref="Api"/>. Same checks and same errors as the API: a
    /// <see cref="LocalizedException"/> whose text is what the API's error would say (a model failure explained).
    /// </summary>
    public async Task<GameTurnResponse> PlayAsync(GameTurnKind kind, string systemId, string id, string? argument, Language language,
        IGameTurnEvents events, CancellationToken ct = default)
    {
        if (kind is GameTurnKind.Input or GameTurnKind.Goal)
            argument = InProcessApi.CheckInput(argument);
        try
        {
            return await Host.PlayAsync(kind, systemId, id, argument, language, ct, new TurnEventsObserver(events, language));
        }
        catch (LlmException ex)
        {
            throw new LocalizedException(LlmErrors.Explain(ex, viaBridge: false), ex);
        }
    }

    /// <summary>The documents of a rule system (created on first use).</summary>
    public MemoryDocumentStore Store(string systemId) => _stores.TryGetValue(systemId, out var store) ? store : _stores[systemId] = _newStore(systemId);

    /// <summary>The portraits of a rule system (created on first use).</summary>
    public MemoryDocumentStore Images(string systemId) => _images.TryGetValue(systemId, out var store) ? store : _images[systemId] = _newImageStore(systemId);

    private sealed class Space(DemoBackend owner) : IPlayerSpace
    {
        public string Id => "demo";

        public IDocumentStore Store(string systemId) => owner.Store(systemId);

        public IDocumentStore Images(string systemId) => owner.Images(systemId);

        /// <summary>IndexedDB holds hundreds of megabytes: a long campaign with its undo points weighs 2 to 3.</summary>
        public HostQuotas Quotas { get; } = new(Games: 20, Characters: 50, Contents: 50);

        public bool RecordModelCalls => false;

        public void ReportError(Exception error)
        {
        }
    }
}
