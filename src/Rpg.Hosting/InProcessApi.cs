using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Core.Systems;
using Rpg.Localization;

namespace Rpg.Hosting;

/// <summary>
/// The Soroto API answered in the same process, without a server: the web interface's <c>HttpClient</c> goes through this
/// handler, which calls a <see cref="GameHost"/> as the server's endpoints do (same routes, same DTOs, same errors). Used by
/// the browser demo; what needs an account, a bridge or the administration answers as a server without them would.
/// </summary>
/// <param name="session">What <c>/api/auth/session</c> answers (the demo is always "signed in").</param>
/// <param name="models">The page's models: <c>/api/models</c> and <c>/api/page/*</c>.</param>
public sealed class InProcessApi(GameHost host, RuleSystemRegistry systems, SessionDto session, PageModels models) : HttpMessageHandler
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Longest player input, as on the server.</summary>
    public const int MaxInputLength = 4000;

    private delegate Task<object?> Handler(Match route, Request request);

    /// <summary>A request: its body, query and language.</summary>
    private sealed record Request(string? Body, IReadOnlyDictionary<string, string> Query, Language Language, CancellationToken Cancellation)
    {
        public T Read<T>() => (Body is { Length: > 0 } ? JsonSerializer.Deserialize<T>(Body, Json) : default)
            ?? throw new LocalizedException("Requête vide.", "Empty request.");

        public bool Flag(string name) => Query.TryGetValue(name, out var value) && bool.TryParse(value, out var flag) && flag;
    }

    /// <summary>A file to download (export).</summary>
    private sealed record FileResult(string FileName, string Json);

    /// <summary>Raw JSON (a schema).</summary>
    private sealed record RawJson(string Json);

    /// <summary>No content (204).</summary>
    private sealed record NoContent;

    /// <summary>Lines sent as they come (a story being written): <c>Write</c> is given where to send each line and when to stop.</summary>
    private sealed record Streamed(string ContentType, Func<Func<string, Task>, CancellationToken, Task> Write);

    private readonly List<(HttpMethod Method, string Path, Regex Pattern, Handler Handle)> _routes = [];

    /// <summary>
    /// The routes answered here, such as "GET systems/{system}/games/{id}": what the server's endpoints answer too, but for what
    /// only one of the two has (checked by ApiRoutesTests).
    /// </summary>
    public IReadOnlyList<string> Routes => [.. MappedRoutes().Select(r => $"{r.Method} {r.Path}")];

    private void Map(HttpMethod method, string path, Handler handle) =>
        _routes.Add((method, path, new Regex("^" + Regex.Replace(path, @"\{(\w+)\}", "(?<$1>[^/]+)") + "$", RegexOptions.CultureInvariant), handle));

    private void Get(string pattern, Func<Match, Request, object?> handle) => Map(HttpMethod.Get, pattern, (m, r) => Task.FromResult(handle(m, r)));

    private void Post(string pattern, Func<Match, Request, object?> handle) => Map(HttpMethod.Post, pattern, (m, r) => Task.FromResult(handle(m, r)));

    private void PostAsync(string pattern, Func<Match, Request, Task<object?>> handle) => Map(HttpMethod.Post, pattern, (m, r) => handle(m, r));

    private IReadOnlyList<(HttpMethod Method, string Path, Regex Pattern, Handler Handle)> MappedRoutes()
    {
        lock (_routes)
        {
            if (_routes.Count == 0)
                MapRoutes();
        }
        return _routes;
    }

    private void MapRoutes()
    {
        Get("health", (_, _) => new { status = "ok", version = SorotoVersion.Current });
        Get("systems", (_, r) => ApiViews.Systems(systems, host.AllRules, r.Language));
        Get("auth/session", (_, _) => session);
        Get("models", (_, r) => models.View(r.Language));
        Post("models/choice", (_, r) => models.Choose(r.Read<ModelChoiceRequest>(), r.Language));
        PostAsync("models/check", async (_, r) =>
        {
            await models.CheckAsync(r.Cancellation);
            return models.View(r.Language);
        });
        Get("page/models", (_, r) => models.Settings(r.Language));
        PostAsync("page/models", async (_, r) => await models.SaveModelAsync(r.Read<PageModelRequest>(), r.Language, r.Cancellation));
        PostAsync("page/models/scan", async (_, r) => await models.ScanAsync(r.Read<PageModelScanRequest>(), r.Language, r.Cancellation));
        Map(HttpMethod.Delete, "page/models/{id}", (m, r) => Task.FromResult<object?>(models.DeleteModel(Uri.UnescapeDataString(m.Groups["id"].Value), r.Language)));
        PostAsync("page/bridge", async (_, r) => await models.ConnectBridgeAsync(r.Read<PageBridgeRequest>(), r.Language, r.Cancellation));
        Map(HttpMethod.Delete, "page/bridge", (_, r) => Task.FromResult<object?>(models.DisconnectBridge(r.Language)));
        // The image model (portraits): the same routes as local Soroto's (Rpg.Server LocalImages).
        Get("images/model", (_, r) => models.Images.Setup(r.Language));
        PostAsync("images/model", async (_, r) => await models.Images.SaveAsync(r.Read<ImageModelRequest>(), r.Language, r.Cancellation));
        Map(HttpMethod.Delete, "images/model", (_, r) => Task.FromResult<object?>(models.Images.Delete(r.Language)));
        PostAsync("images/model/check", async (_, r) =>
        {
            await models.Images.CheckAsync(r.Cancellation);
            return models.Images.Setup(r.Language);
        });
        PostAsync("images/scan", async (_, r) => await models.Images.ScanAsync(r.Read<ImageModelScanRequest>(), r.Language, r.Cancellation));

        const string S = "systems/{system}/";
        static string Sys(Match m) => Uri.UnescapeDataString(m.Groups["system"].Value);
        static string Id(Match m, string name = "id") => Uri.UnescapeDataString(m.Groups[name].Value);

        Get(S + "characters", (m, r) => host.Characters(Sys(m), r.Language));
        Post(S + "characters/creation", (m, r) => host.CreationStep(Sys(m), r.Read<CreationRequest>().Answers, r.Language));
        Post(S + "characters", (m, r) => r.Read<CreationRequest>() is var creation ? host.CreateCharacter(Sys(m), creation.Answers, r.Language, creation.Portrait) : null);
        PostAsync(S + "characters/creation/portrait", async (m, r) => await host.DrawCreationPortraitAsync(Sys(m), r.Read<CreationPortraitRequest>(), r.Language, r.Cancellation));
        Get(S + "characters/{id}", (m, r) => host.Character(Sys(m), Id(m), r.Language));
        Post(S + "characters/{id}/choices", (m, r) => host.RecreateCharacter(Sys(m), Id(m), r.Read<CreationRequest>().Answers, r.Language));
        Post(S + "characters/{id}/name", (m, r) => host.RenameCharacter(Sys(m), Id(m), r.Read<CharacterNameRequest>().Name, r.Language));
        Map(HttpMethod.Delete, S + "characters/{id}", (m, _) =>
        {
            host.DeleteCharacter(Sys(m), Id(m));
            return Task.FromResult<object?>(new NoContent());
        });
        Get(S + "characters/{id}/portrait", (m, _) => (object?)host.CharacterPortrait(Sys(m), Id(m)) ?? new NoContent());
        PostAsync(S + "characters/{id}/portrait", async (m, r) => await host.DrawCharacterPortraitAsync(Sys(m), Id(m), r.Read<PortraitRequest>(), r.Language, r.Cancellation));
        Get(S + "adventures", (m, r) => host.Adventures(Sys(m), r.Language));
        Get(S + "worlds", (m, r) => host.Worlds(Sys(m), r.Language));
        Get(S + "campaigns", (m, r) => host.Campaigns(Sys(m), r.Language));
        Get(S + "worlds/{id}", (m, r) => host.World(Sys(m), Id(m), r.Language, r.Flag("spoilers")));
        Get(S + "campaigns/{id}", (m, r) => host.Campaign(Sys(m), Id(m), r.Language, r.Flag("spoilers")));
        Get(S + "adventures/{id}", (m, r) => host.Adventure(Sys(m), Id(m), r.Language, r.Flag("spoilers")));
        Get(S + "glossary", (m, r) => host.Glossary(Sys(m), r.Language));
        Get(S + "glossary/{category}/{id}", (m, r) => host.GlossaryArticle(Sys(m), Id(m, "category"), Id(m), r.Language));
        Get(S + "content", (m, r) => host.PlayerContent(Sys(m), r.Language));
        PostAsync(S + "content/generate", async (m, r) => await host.GenerateContentAsync(Sys(m), r.Read<AuthoringPromptRequest>(), r.Language, r.Cancellation));
        Post(S + "content/prompt", (m, r) => host.AuthoringPrompt(Sys(m), r.Read<AuthoringPromptRequest>(), r.Language));
        Post(S + "content/import", (m, r) => host.ImportContent(Sys(m), r.Read<ContentImportRequest>(), r.Language, save: false));
        Post(S + "content", (m, r) => host.ImportContent(Sys(m), r.Read<ContentImportRequest>(), r.Language, save: true));
        Post(S + "content/campaigns/{id}/adventures", (m, r) => host.AddToCampaign(Sys(m), Id(m), r.Read<CampaignAdventureRequest>(), r.Language));
        Get(S + "content/export", (m, _) => File(host.ExportContent(Sys(m), null, null, false)));
        Get(S + "content/export/{kind}/{id}", (m, r) => File(host.ExportContent(Sys(m), Id(m, "kind"), Id(m), r.Flag("world"))));
        Post(S + "content/package/import", (m, r) => host.ImportPackage(Sys(m), r.Read<ContentPackageRequest>(), r.Language, save: false));
        Post(S + "content/package", (m, r) => host.ImportPackage(Sys(m), r.Read<ContentPackageRequest>(), r.Language, save: true));
        Get(S + "campaign-drafts", (m, r) => host.CampaignDrafts(Sys(m), r.Language));
        Post(S + "campaign-drafts", (m, r) => host.NewCampaignDraft(Sys(m), r.Read<NewCampaignDraftRequest>(), r.Language));
        Get(S + "campaign-drafts/schema/{step}", (m, _) => new RawJson(host.CampaignStepSchema(Sys(m), Id(m, "step"))));
        Get(S + "campaign-drafts/{id}", (m, r) => host.CampaignDraft(Sys(m), Id(m), r.Query.GetValueOrDefault("reveal"), r.Language));
        Map(HttpMethod.Delete, S + "campaign-drafts/{id}", (m, _) =>
        {
            host.DeleteCampaignDraft(Sys(m), Id(m));
            return Task.FromResult<object?>(new NoContent());
        });
        PostAsync(S + "campaign-drafts/{id}/ideas", async (m, r) => await host.CampaignStepIdeasAsync(Sys(m), Id(m), r.Read<DraftStepRequest>(), r.Language, r.Cancellation));
        PostAsync(S + "campaign-drafts/{id}/steps", async (m, r) => await host.WriteCampaignStepAsync(Sys(m), Id(m), r.Read<DraftStepRequest>(), r.Language, r.Cancellation));
        Post(S + "campaign-drafts/{id}/finish", (m, r) => host.FinishCampaignDraft(Sys(m), Id(m), r.Language));
        Get(S + "content/references", (m, r) => host.ContentReferences(Sys(m), r.Query.GetValueOrDefault("world"), r.Language));
        Get(S + "content/schema/{kind}", (m, _) => new RawJson(host.ContentSchema(Sys(m), Id(m, "kind"))));
        Get(S + "content/{kind}/{id}/portraits", (m, r) => host.ContentPortraits(Sys(m), Id(m, "kind"), Id(m), r.Language));
        Post(S + "content/{kind}/{id}/portraits/stream", (m, r) =>
        {
            var (system, kind, id) = (Sys(m), Id(m, "kind"), Id(m));
            var people = host.PeopleToDraw(system, kind, id, r.Language);
            return Lines(r, stop => host.StreamContentPortraitsAsync(system, kind, id, people, stop), error => new ContentPortraitLineDto(Error: error));
        });
        Get(S + "content/{kind}/{id}/portraits/{npc}", (m, _) => (object?)host.ContentPortrait(Sys(m), Id(m, "kind"), Id(m), Id(m, "npc")) ?? new NoContent());
        PostAsync(S + "content/{kind}/{id}/portraits/{npc}", async (m, r) => await host.DrawContentPortraitAsync(Sys(m), Id(m, "kind"), Id(m), Id(m, "npc"), r.Read<PortraitRequest>(), r.Language, r.Cancellation));
        Post(S + "content/{kind}/{id}/portraits/{npc}/picture", (m, r) => host.SetContentPortrait(Sys(m), Id(m, "kind"), Id(m), Id(m, "npc"), r.Read<PortraitDto>(), r.Language));
        Map(HttpMethod.Delete, S + "content/{kind}/{id}/portraits/{npc}", (m, _) =>
        {
            host.DeleteContentPortrait(Sys(m), Id(m, "kind"), Id(m), Id(m, "npc"));
            return Task.FromResult<object?>(new NoContent());
        });
        Get(S + "content/{kind}/{id}", (m, _) => host.ContentFile(Sys(m), Id(m, "kind"), Id(m)));
        Map(HttpMethod.Delete, S + "content/{kind}/{id}", (m, _) =>
        {
            host.DeleteContent(Sys(m), Id(m, "kind"), Id(m));
            return Task.FromResult<object?>(new NoContent());
        });
        Get(S + "games", (m, _) => host.List(Sys(m)));
        Post(S + "games", (m, r) => host.Create(Sys(m), r.Read<NewGameRequest>(), r.Language));
        Post(S + "games/import", (m, r) => host.ImportGame(Sys(m), r.Read<GameImportRequest>().Json ?? ""));
        Get(S + "games/{id}/export", (m, _) => File(host.ExportGameFile(Sys(m), Id(m))));
        Map(HttpMethod.Get, S + "games/{id}", async (m, r) => await host.GetAsync(Sys(m), Id(m), r.Language));
        Map(HttpMethod.Get, S + "games/{id}/glossary", async (m, r) => await host.CampaignGlossaryAsync(Sys(m), Id(m), r.Language));
        Map(HttpMethod.Get, S + "games/{id}/story-cast", async (m, _) => await host.StoryCastAsync(Sys(m), Id(m)));
        Get(S + "games/{id}/fighters", (m, r) => host.Practice(Sys(m), fights => fights.Fighters(Id(m), r.Language)));
        Get(S + "practice-fight/setup", (m, r) => host.Practice(Sys(m), fights => fights.Setup(r.Language)));
        Get(S + "practice-fight", (m, r) => (object?)host.Practice(Sys(m), fights => fights.Current(r.Language)) ?? new NoContent());
        Post(S + "practice-fight", (m, r) => host.Practice(Sys(m), fights => fights.Start(r.Read<PracticeFightRequest>(), r.Language)));
        Post(S + "practice-fight/command", (m, r) => host.Practice(Sys(m), fights => fights.Act(Text(r, r.Read<PlayerInputRequest>().Text), r.Language)));
        PostAsync("stories", async (_, r) => await host.WriteStoryAsync(r.Read<StoryRequest>(), r.Language, r.Cancellation));
        Streamed Lines<T>(Request r, Func<CancellationToken, IAsyncEnumerable<T>> events, Func<string, T> failed) where T : class =>
            new(StoryStreaming.ContentType, (writeLine, stop) => StoryStreaming.WriteAsync(events(stop), failed, writeLine,
                r.Language, model => LlmErrors.Explain(model, viaBridge: false, inGame: false), host.Space.ReportError));
        Streamed Story(Request r, Func<CancellationToken, IAsyncEnumerable<StoryEventDto>> events) => Lines(r, events, error => new StoryEventDto(Error: error));
        Post("stories/stream", (_, r) =>
        {
            var commission = GameHost.StoryCommission(r.Read<StoryRequest>(), r.Language);
            return Story(r, stop => host.StreamStoryAsync(commission, stop));
        });
        Post("stories/illustrations/stream", (_, r) =>
        {
            var story = host.StoryToIllustrate(r.Read<StoryIllustrationRequest>(), r.Language);
            return Story(r, stop => host.StreamIllustrationsAsync(story, stop));
        });
        Map(HttpMethod.Get, S + "games/{id}/journal", async (m, r) => await host.JournalAsync(Sys(m), Id(m), r.Language));
        PostAsync(S + "games/{id}/notes", async (m, r) => await host.WriteNoteAsync(Sys(m), Id(m), r.Read<PlayerNoteRequest>(), r.Language));
        Map(HttpMethod.Get, S + "games/{id}/map", async (m, r) => await host.MapAsync(Sys(m), Id(m), r.Language));
        Map(HttpMethod.Get, S + "games/{id}/portraits", async (m, _) => await host.GamePortraitsAsync(Sys(m), Id(m)));
        Map(HttpMethod.Get, S + "games/{id}/portrait", async (m, r) => (object?)await host.GamePortraitAsync(Sys(m), Id(m), r.Query.GetValueOrDefault("npc")) ?? new NoContent());
        PostAsync(S + "games/{id}/portrait", async (m, r) => await host.DrawGamePortraitAsync(Sys(m), Id(m), r.Read<PortraitRequest>(), r.Cancellation));
        Map(HttpMethod.Get, S + "games/{id}/merchants", async (m, r) => await host.MerchantsAsync(Sys(m), Id(m)));
        Map(HttpMethod.Get, S + "games/{id}/story", async (m, r) => File(await host.StoryFileAsync(Sys(m), Id(m), !r.Flag("brief"),
            r.Query.TryGetValue("format", out var format) && string.Equals(format, "html", StringComparison.OrdinalIgnoreCase))));
        Get(S + "games/{id}/points", (m, _) => host.SavePoints(Sys(m), Id(m)));
        PostAsync(S + "games/{id}/points", async (m, r) => await host.MakeSavePointAsync(Sys(m), Id(m), r.Read<SavePointRequest>()));
        Map(HttpMethod.Delete, S + "games/{id}/points/{number}", (m, _) => Task.FromResult<object?>(host.DeleteSavePoint(Sys(m), Id(m), int.TryParse(Id(m, "number"), out var number) ? number : 0)));
        PostAsync(S + "games/{id}/branch", async (m, r) => await host.BranchAsync(Sys(m), Id(m), r.Read<BranchRequest>()));
        Map(HttpMethod.Get, S + "games/{id}/memory", async (m, r) => await host.MemoryAsync(Sys(m), Id(m)));
        PostAsync(S + "games/{id}/memory", async (m, r) => await host.CorrectMemoryAsync(Sys(m), Id(m), r.Read<MemoryCorrectionRequest>()));
        Map(HttpMethod.Delete, S + "games/{id}", (m, _) =>
        {
            host.Delete(Sys(m), Id(m));
            return Task.FromResult<object?>(new NoContent());
        });
        PostAsync(S + "games/{id}/start", async (m, r) => await host.StartAsync(Sys(m), Id(m), r.Language, r.Cancellation));
        PostAsync(S + "games/{id}/input", async (m, r) => await host.InputAsync(Sys(m), Id(m), Text(r, r.Read<PlayerInputRequest>().Text), r.Language, r.Cancellation));
        PostAsync(S + "games/{id}/choices", async (m, r) => await host.ChoiceStepAsync(Sys(m), Id(m), r.Read<CreationRequest>().Answers, r.Language));
        PostAsync(S + "games/{id}/choices/apply", async (m, r) => await host.ChooseAsync(Sys(m), Id(m), r.Read<CreationRequest>().Answers, r.Language));
        PostAsync(S + "games/{id}/command", async (m, r) => await host.CommandAsync(Sys(m), Id(m), Text(r, r.Read<PlayerInputRequest>().Text), r.Language));
        Get(S + "companion-tactics", (m, r) => host.CompanionTactics(Sys(m), r.Language));
        Get(S + "game-options", (m, r) => host.NewGameOptions(Sys(m), r.Language));
        PostAsync(S + "games/{id}/options", async (m, r) => await host.SetOptionAsync(Sys(m), Id(m), r.Read<GameOptionRequest>(), r.Language));
        PostAsync(S + "games/{id}/companions/{companion}/tactics", async (m, r) =>
            await host.SetCompanionTacticsAsync(Sys(m), Id(m), Id(m, "companion"), r.Read<CompanionTacticsRequest>().Tactics, r.Language));
        PostAsync(S + "games/{id}/progress", async (m, r) => await host.ProgressAsync(Sys(m), Id(m), r.Read<ProgressRequest>().Option ?? "", r.Language, r.Cancellation));
        PostAsync(S + "games/{id}/goal", async (m, r) => await host.GoalAsync(Sys(m), Id(m), Text(r, r.Read<PlayerInputRequest>().Text), r.Language, r.Cancellation));
        PostAsync(S + "games/{id}/travel", async (m, r) => await host.TravelAsync(Sys(m), Id(m), r.Read<TravelRequest>().Journey ?? "", r.Language, r.Cancellation));
        PostAsync(S + "games/{id}/rewrite", async (m, r) => await host.RewriteAsync(Sys(m), Id(m), r.Read<RewriteRequest>().XCard, r.Language, r.Cancellation));
        PostAsync(S + "games/{id}/undo", async (m, r) => await host.UndoAsync(Sys(m), Id(m), r.Language));
        PostAsync(S + "games/{id}/roll", async (m, r) => await host.RollAsync(Sys(m), Id(m), r.Language, r.Cancellation));
    }

    /// <summary>The player's text, checked as the server does.</summary>
    private static string Text(Request request, string? text) => CheckInput(text);

    /// <summary>The player's text, checked as the server does: not empty, not too long.</summary>
    public static string CheckInput(string? text) =>
        string.IsNullOrWhiteSpace(text) ? throw new LocalizedException("Texte vide.", "Empty text.")
        : text.Length > MaxInputLength ? throw new LocalizedException(
            $"Texte trop long ({MaxInputLength} caractères au plus).", $"Text too long ({MaxInputLength} characters at most).")
        : text;

    private static FileResult File((string FileName, string Json) file) => new(file.FileName, file.Json);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri!;
        var path = uri.AbsolutePath;
        int api = path.IndexOf("/api/", StringComparison.Ordinal);
        var language = LanguageOf(request, uri);
        if (api < 0)
            return Respond(HttpStatusCode.NotFound, new ErrorResponse(language.Pick($"Route inconnue : {path}", $"Unknown route: {path}")));
        var route = path[(api + "/api/".Length)..].TrimEnd('/');
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        var call = new Request(body, Query(uri), language, cancellationToken);
        foreach (var (method, _, pattern, handle) in MappedRoutes())
        {
            if (method != request.Method || pattern.Match(route) is not { Success: true } match)
                continue;
            try
            {
                return await handle(match, call) switch
                {
                    NoContent => new HttpResponseMessage(HttpStatusCode.NoContent) { Content = new ByteArrayContent([]) },
                    RawJson raw => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(raw.Json, Encoding.UTF8, "application/json") },
                    FileResult file => FileResponse(file),
                    Streamed streamed => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamedContent(streamed) },
                    var result => Respond(HttpStatusCode.OK, result),
                };
            }
            catch (LocalizedException ex)
            {
                return ex is LlmException model
                    ? Respond(HttpStatusCode.BadGateway, new ErrorResponse(LlmErrors.Explain(model, viaBridge: false, inGame: route.Contains("/games/", StringComparison.Ordinal))[language]))
                    : Respond(HttpStatusCode.BadRequest, new ErrorResponse(ex.Text[language]));
            }
            catch (JsonException)
            {
                return Respond(HttpStatusCode.BadRequest, new ErrorResponse(language.Pick("Requête illisible.", "Unreadable request.")));
            }
        }
        return Respond(HttpStatusCode.NotFound, new ErrorResponse(language.Pick($"Route d’API inconnue : {path}", $"Unknown API route: {path}")));
    }

    private static HttpResponseMessage Respond(HttpStatusCode status, object? value) =>
        new(status) { Content = JsonContent.Create(value, value?.GetType() ?? typeof(object), options: Json) };

    /// <summary>
    /// A body read while it is written: the writer runs on its own and hands each line over through a channel; the reader
    /// closing the stream (the player stops) cancels the writer.
    /// </summary>
    private sealed class StreamedContent : HttpContent
    {
        private readonly Channel<byte[]> _lines = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        private readonly CancellationTokenSource _stop = new();

        public StreamedContent(Streamed streamed)
        {
            Headers.ContentType = new(streamed.ContentType) { CharSet = "utf-8" };
            _ = Task.Run(async () =>
            {
                try
                {
                    await streamed.Write(async line => await _lines.Writer.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"), _stop.Token), _stop.Token);
                }
                catch (OperationCanceledException)
                {
                }
                finally
                {
                    _lines.Writer.TryComplete();
                }
            });
        }

        protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult<Stream>(new LineStream(_lines.Reader, _stop));

        protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context)
        {
            await foreach (var line in _lines.Reader.ReadAllAsync())
                await stream.WriteAsync(line);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_stop.IsCancellationRequested)
                _stop.Cancel();
            base.Dispose(disposing);
        }
    }

    /// <summary>Reads the lines of a <see cref="StreamedContent"/> as they come.</summary>
    private sealed class LineStream(ChannelReader<byte[]> lines, CancellationTokenSource stop) : Stream
    {
        private byte[] _current = [];
        private int _offset;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            while (_offset >= _current.Length)
            {
                if (!await lines.WaitToReadAsync(cancellationToken))
                    return 0;
                if (lines.TryRead(out var next))
                    (_current, _offset) = (next, 0);
            }
            var count = Math.Min(buffer.Length, _current.Length - _offset);
            _current.AsMemory(_offset, count).CopyTo(buffer);
            _offset += count;
            return count;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("Read asynchronously.");

        protected override void Dispose(bool disposing)
        {
            if (disposing && !stop.IsCancellationRequested)
                stop.Cancel();
            base.Dispose(disposing);
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static HttpResponseMessage FileResponse(FileResult file)
    {
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(file.Json));
        content.Headers.ContentType = new(Path.GetExtension(file.FileName) switch { ".md" => "text/markdown", ".html" => "text/html", _ => "application/json" }) { CharSet = "utf-8" };
        content.Headers.ContentDisposition = new("attachment") { FileName = file.FileName };
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private static Dictionary<string, string> Query(Uri uri) =>
        uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split('=', 2))
            .GroupBy(p => Uri.UnescapeDataString(p[0]))
            .ToDictionary(g => g.Key, g => g.First() is { Length: 2 } p ? Uri.UnescapeDataString(p[1].Replace('+', ' ')) : "");

    /// <summary>"lang" query parameter, else the first supported Accept-Language, else English (as the server).</summary>
    private static Language LanguageOf(HttpRequestMessage request, Uri uri)
    {
        if (Query(uri).TryGetValue("lang", out var lang) && Languages.TryParse(lang, out var fromQuery))
            return fromQuery;
        foreach (var accepted in request.Headers.AcceptLanguage.OrderByDescending(h => h.Quality ?? 1))
        {
            if (Languages.TryParse(accepted.Value, out var language))
                return language;
        }
        return Languages.Default;
    }
}
