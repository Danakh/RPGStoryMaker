using Rpg.Localization;

namespace Rpg.AI;

/// <summary>The state of a model's settings: usable, or the error and the steps to fix it, in order.</summary>
public sealed record LlmDiagnosis(bool Configured, bool Reachable, LocalizedText? Error, IReadOnlyList<LocalizedText> Steps, IReadOnlyList<string> Models)
{
    public bool Ok => Error is null;
}

/// <summary>
/// Checks a model's settings: a required setting missing (model, API key, command), then a connection test
/// (<see cref="ILlmProvider.ListModelsAsync"/>, at most <see cref="Timeout"/>). Each problem comes with the steps to fix it,
/// written for the server in use (LM Studio, Ollama, llama.cpp, online services, Anthropic, Claude Code). Used by the
/// desktop applications (Soroto bridge, Soroto Server), whose settings form has a "Test" button.
/// </summary>
public static class LlmDiagnostics
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private static readonly IReadOnlyList<string> NoModels = [];

    public static async Task<LlmDiagnosis> CheckAsync(LlmProviderOptions options, Func<HttpClient> httpClient, CancellationToken cancellationToken = default,
        Func<LlmProviderOptions, HttpClient, ILlmProvider>? factory = null)
    {
        var guide = new Guide(options);
        if (guide.MissingSetting() is { } missing)
            return missing.With(NoModels);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        try
        {
            var limited = options with { Timeout = options.Timeout < Timeout ? options.Timeout : Timeout };
            var provider = (factory ?? LlmProviderFactory.Create)(limited, httpClient());
            var models = await provider.ListModelsAsync(timeout.Token);
            if (options.Kind == LlmProviderKind.OpenAiCompatible && models.Count > 0 && !Offers(models, options.Model.Trim()))
                return guide.ModelNotOffered(models.Count).With(models);
            return new LlmDiagnosis(true, true, null, [], models);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return guide.Failed(LlmFailure.Timeout, LocalizedText.Create(l => l.Pick(
                $"pas de réponse de {options.BaseUrl} en {Timeout.TotalSeconds:0} s.",
                $"no answer from {options.BaseUrl} within {Timeout.TotalSeconds:0} s."))).With(NoModels);
        }
        catch (LlmException ex)
        {
            return guide.Failed(ex.Failure, ex.Text).With(NoModels);
        }
        catch (LocalizedException ex)
        {
            return guide.Failed(LlmFailure.Other, ex.Text).With(NoModels);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return guide.Failed(options.Kind is LlmProviderKind.ClaudeCode or LlmProviderKind.Codex ? LlmFailure.CannotRun : LlmFailure.Unreachable,
                LocalizedText.Create(l => l.Pick($"connexion impossible : {ex.Message}", $"connection failed: {ex.Message}"))).With(NoModels);
        }
    }

    /// <summary>Ollama lists "name:latest" for a model asked as "name".</summary>
    private static bool Offers(IReadOnlyList<string> models, string model) =>
        models.Any(m => string.Equals(m, model, StringComparison.OrdinalIgnoreCase)
            || string.Equals(m, model + ":latest", StringComparison.OrdinalIgnoreCase));

    /// <summary>The server behind the settings, to give steps that fit it.</summary>
    private enum Server { LmStudio, Ollama, LlamaCpp, OtherLocal, OpenRouter, OpenAi, OtherOnline, Anthropic, ClaudeCode, Codex }

    private sealed record Result(bool Configured, bool Reachable, LocalizedText? Error, IReadOnlyList<LocalizedText> Steps)
    {
        public LlmDiagnosis With(IReadOnlyList<string> models) => new(Configured, Reachable, Error, Steps, models);
    }

    /// <summary>Error messages and the steps to fix them, for one model's settings (the form has a "Test" button).</summary>
    private sealed class Guide(LlmProviderOptions options)
    {
        private readonly Server _server = ServerOf(options);
        private string Model => options.Model.Trim();
        private bool IsLocal => _server is Server.LmStudio or Server.Ollama or Server.LlamaCpp or Server.OtherLocal;

        private static LocalizedText S(string french, string english) => new(french, english);

        private static LocalizedText InTools(string french, string english) => new(
            $"Réglages du modèle : {french}", $"Model settings: {english}");

        private static LocalizedText ChooseModel => InTools(
            "cliquez « Tester », choisissez le modèle dans la liste puis cliquez « Enregistrer ».",
            "click \"Test\", pick the model in the list, then click \"Save\".");

        private static readonly LocalizedText Retry = S("Puis cliquez « Tester ».", "Then click \"Test\".");

        private string ModelOr(string fallback) => Model.Length > 0 ? Model : fallback;

        public Result? MissingSetting()
        {
            switch (options.Kind)
            {
                case LlmProviderKind.OpenAiCompatible when string.IsNullOrWhiteSpace(options.BaseUrl):
                    return NotConfigured(S("aucune URL de serveur n’est configurée.", "no server URL is configured."),
                        InTools("choisissez un « Serveur préconfiguré » (LM Studio, Ollama…) ou saisissez l’URL de votre serveur (elle se termine en général par /v1).",
                            "pick a \"Preset server\" (LM Studio, Ollama…) or type your server's URL (it usually ends with /v1)."),
                        ChooseModel);
                case LlmProviderKind.OpenAiCompatible when string.IsNullOrWhiteSpace(options.Model):
                    return NotConfigured(S("aucun modèle n’est choisi.", "no model is chosen."), [.. StartServer(), .. GetModel(), ChooseModel]);
                case LlmProviderKind.ClaudeCode when string.IsNullOrWhiteSpace(options.BaseUrl):
                    return NotConfigured(S("la commande de Claude Code n’est pas indiquée.", "the Claude Code command is not set."), InstallClaudeCode());
                case LlmProviderKind.Codex when string.IsNullOrWhiteSpace(options.BaseUrl):
                    return NotConfigured(S("la commande de Codex n’est pas indiquée.", "the Codex command is not set."), InstallCodex());
                case LlmProviderKind.Anthropic when string.IsNullOrWhiteSpace(options.ApiKey)
                        && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")):
                    return NotConfigured(S("aucune clé d’API Anthropic (ni variable ANTHROPIC_API_KEY).", "no Anthropic API key (nor ANTHROPIC_API_KEY variable)."),
                        ApiKeySteps(created: false));
                default:
                    return null;
            }
        }

        private Result NotConfigured(LocalizedText error, params LocalizedText[] steps) => new(false, false, error, [.. steps, Retry]);

        public Result ModelNotOffered(int count)
        {
            var error = LocalizedText.Create(l => l.Pick(
                $"le serveur ne propose pas le modèle « {Model} » ({count} modèle(s) disponible(s)).",
                $"the server does not offer the model \"{Model}\" ({count} model(s) available)."));
            LocalizedText[] steps = _server switch
            {
                Server.LmStudio =>
                [
                    S($"Dans LM Studio, onglet « Discover » (loupe) : téléchargez « {Model} » s’il n’est pas déjà téléchargé.",
                        $"In LM Studio, \"Discover\" tab (magnifier): download \"{Model}\" if it is not downloaded yet."),
                    S($"Chargez-le : sélecteur de modèle en haut de la fenêtre (Ctrl+L), ou dans un terminal : lms load {Model}",
                        $"Load it: model picker at the top of the window (Ctrl+L), or in a terminal: lms load {Model}"),
                    InTools("ou bien choisissez un des modèles disponibles : « Tester », choisissez-le dans la liste puis « Enregistrer ».",
                        "or pick one of the available models: \"Test\", pick it in the list, then \"Save\"."),
                ],
                Server.Ollama =>
                [
                    S($"Dans un terminal, téléchargez le modèle : ollama pull {Model}  (ollama list affiche ceux déjà installés).",
                        $"In a terminal, download the model: ollama pull {Model}  (ollama list shows the installed ones)."),
                    InTools("ou bien choisissez un des modèles installés : « Tester », choisissez-le dans la liste puis « Enregistrer ».",
                        "or pick one of the installed models: \"Test\", pick it in the list, then \"Save\"."),
                ],
                _ => [ChooseModel],
            };
            return new(true, false, error, [.. steps, Retry]);
        }

        public Result Failed(LlmFailure failure, LocalizedText error)
        {
            LocalizedText[] steps = (failure, _server) switch
            {
                (LlmFailure.CannotRun, Server.Codex) => InstallCodex(),
                (LlmFailure.CannotRun, _) => InstallClaudeCode(),
                (LlmFailure.Timeout, Server.Codex) =>
                [
                    S("Codex met trop de temps à répondre : dans un terminal, lancez « codex » une fois pour vérifier qu’il fonctionne et que vous êtes connecté (codex login).",
                        "Codex takes too long to answer: in a terminal, run \"codex\" once to check that it works and that you are logged in (codex login)."),
                    InTools("augmentez le « Délai maximal d’une réponse » (600 secondes ou plus).", "raise the \"Longest wait for an answer\" (600 seconds or more)."),
                ],
                (_, Server.Codex) =>
                [
                    S("Dans un terminal, lancez « codex login » et connectez-vous avec votre compte ChatGPT (« Sign in with ChatGPT »).",
                        "In a terminal, run \"codex login\" and sign in with your ChatGPT account (\"Sign in with ChatGPT\")."),
                    S("Vérifiez que vous n’avez pas atteint la limite d’usage de votre abonnement (/status dans Codex), et que Codex est à jour (npm install -g @openai/codex@latest).",
                        "Check that you have not reached your plan's usage limit (/status in Codex), and that Codex is up to date (npm install -g @openai/codex@latest)."),
                ],
                (LlmFailure.Timeout, Server.ClaudeCode) =>
                [
                    S("Claude Code met trop de temps à démarrer : dans un terminal, lancez « claude » une fois pour vérifier qu’il fonctionne et que vous êtes connecté (/login).",
                        "Claude Code takes too long to start: in a terminal, run \"claude\" once to check that it works and that you are logged in (/login)."),
                ],
                (_, Server.ClaudeCode) =>
                [
                    S("Dans un terminal, lancez « claude » et vérifiez que vous êtes connecté (sinon tapez /login).",
                        "In a terminal, run \"claude\" and check that you are logged in (otherwise type /login)."),
                    S("Vérifiez que vous n’avez pas atteint la limite d’usage de votre abonnement (/status dans Claude Code).",
                        "Check that you have not reached your plan's usage limit (/status in Claude Code)."),
                ],
                (LlmFailure.Unreachable, _) => [.. StartServer(), .. IsLocal ? LoadModel() : [], CheckUrl()],
                (LlmFailure.Timeout, _) when IsLocal =>
                [
                    S("Le serveur est démarré mais ne répond pas : attendez la fin du chargement du modèle, ou d’une génération en cours.",
                        "The server is running but does not answer: wait for the model to finish loading, or for a generation in progress to end."),
                    S("Si cela persiste, le modèle est peut-être trop gros pour votre mémoire (VRAM/RAM) : prenez une version plus petite ou plus quantifiée.",
                        "If it persists, the model may be too big for your memory (VRAM/RAM): take a smaller or more quantized version."),
                    .. Restart(),
                ],
                (LlmFailure.Timeout, _) =>
                [
                    S("Vérifiez votre connexion Internet (proxy, pare-feu).", "Check your Internet connection (proxy, firewall)."),
                    S("Le service est peut-être surchargé : patientez quelques minutes.", "The service may be overloaded: wait a few minutes."),
                ],
                (LlmFailure.Unauthorized, _) => ApiKeySteps(created: true),
                (LlmFailure.NotFound, _) when options.Kind == LlmProviderKind.ServerTestModel =>
                [
                    S("Sur la machine du serveur du jeu, chargez un modèle dans LM Studio : sélecteur de modèle en haut de la fenêtre (Ctrl+L), ou dans un terminal : lms load <modèle>",
                        "On the game server's machine, load a model in LM Studio: model picker at the top of the window (Ctrl+L), or in a terminal: lms load <model>"),
                    InTools("ou bien choisissez un autre « Serveur préconfiguré » puis « Enregistrer ».", "or pick another \"Preset server\", then \"Save\"."),
                ],
                (LlmFailure.NotFound, Server.Anthropic) =>
                [
                    InTools("videz le champ « Modèle » (modèle par défaut) ou cliquez « Tester » et choisissez un modèle de la liste, puis « Enregistrer ».",
                        "clear the \"Model\" field (default model) or click \"Test\" and pick a model in the list, then \"Save\"."),
                ],
                (LlmFailure.NotFound, _) => [CheckUrl(), ChooseModel],
                (LlmFailure.RateLimited, _) =>
                [
                    S("Limite d’usage atteinte : patientez quelques minutes.", "Usage limit reached: wait a few minutes."),
                    S("Vérifiez le crédit et les plafonds de votre compte chez le fournisseur.", "Check your account's credit and limits with the provider."),
                ],
                (LlmFailure.Unavailable, _) when IsLocal =>
                [
                    S("Le serveur a rencontré une erreur : consultez son journal (souvent un modèle qui n’a pas pu être chargé, faute de mémoire).",
                        "The server hit an error: look at its log (often a model that could not be loaded, for lack of memory)."),
                    .. Restart(), .. LoadModel(),
                ],
                (LlmFailure.Unavailable, _) =>
                [
                    S("Le service est en panne ou surchargé : patientez, ou consultez sa page d’état.", "The service is down or overloaded: wait, or check its status page."),
                ],
                _ =>
                [
                    S("Lisez le message d’erreur ci-dessus.", "Read the error message above."),
                    InTools("vérifiez l’URL, le modèle et la clé, puis cliquez « Tester ».",
                        "check the URL, the model and the key, then click \"Test\"."),
                ],
            };
            return new(true, false, error, [.. steps, Retry]);
        }

        /// <summary>Starting the server (local) or reaching the service (online).</summary>
        private LocalizedText[] StartServer() => _server switch
        {
            Server.LmStudio =>
            [
                S("Lancez LM Studio.", "Start LM Studio."),
                S($"Démarrez son serveur local : onglet « Developer » (Développeur), interrupteur « Status » sur « Running » — ou dans un terminal : lms server start. Il doit écouter sur le port de l’URL ({options.BaseUrl}).",
                    $"Start its local server: \"Developer\" tab, \"Status\" switch on \"Running\" — or in a terminal: lms server start. It must listen on the URL's port ({options.BaseUrl})."),
            ],
            Server.Ollama =>
            [
                S("Lancez l’application Ollama (ou, dans un terminal : ollama serve).", "Start the Ollama app (or, in a terminal: ollama serve)."),
            ],
            Server.LlamaCpp =>
            [
                S("Dans un terminal, lancez le serveur llama.cpp avec votre modèle : llama-server -m chemin\\du\\modele.gguf --port 8080",
                    "In a terminal, start the llama.cpp server with your model: llama-server -m path\\to\\model.gguf --port 8080"),
                S("Attendez le message « server is listening ».", "Wait for the \"server is listening\" message."),
            ],
            Server.OtherLocal =>
            [
                S($"Démarrez votre serveur LLM et vérifiez qu’il écoute sur {options.BaseUrl}.", $"Start your LLM server and check that it listens on {options.BaseUrl}."),
            ],
            _ =>
            [
                S("Vérifiez votre connexion Internet (proxy, pare-feu, VPN).", "Check your Internet connection (proxy, firewall, VPN)."),
            ],
        };

        /// <summary>Downloading a model when none is chosen yet.</summary>
        private LocalizedText[] GetModel() => _server switch
        {
            Server.LmStudio =>
            [
                S("Téléchargez un modèle si besoin : onglet « Discover » (loupe), par exemple qwen4-35b-a3b (16 Go de mémoire graphique) ou gemma-4-12b, puis chargez-le (Ctrl+L).",
                    "Download a model if needed: \"Discover\" tab (magnifier), for example qwen4-35b-a3b (16 GB of graphics memory) or gemma-4-12b, then load it (Ctrl+L)."),
            ],
            Server.Ollama =>
            [
                S("Téléchargez un modèle si besoin, dans un terminal : ollama pull gemma4:12b", "Download a model if needed, in a terminal: ollama pull gemma4:12b"),
            ],
            _ => [],
        };

        /// <summary>Loading the chosen model once the server runs.</summary>
        private LocalizedText[] LoadModel() => _server switch
        {
            Server.LmStudio =>
            [
                S($"Chargez le modèle « {ModelOr("choisi")} » : sélecteur de modèle en haut de la fenêtre (Ctrl+L), ou dans un terminal : lms load {ModelOr("<modèle>")}",
                    $"Load the model \"{ModelOr("chosen")}\": model picker at the top of the window (Ctrl+L), or in a terminal: lms load {ModelOr("<model>")}"),
            ],
            Server.Ollama =>
            [
                S($"Vérifiez que le modèle est installé (ollama list), sinon : ollama pull {ModelOr("<modèle>")}",
                    $"Check that the model is installed (ollama list), otherwise: ollama pull {ModelOr("<model>")}"),
            ],
            _ => [],
        };

        private LocalizedText[] Restart() => _server switch
        {
            Server.LmStudio => [S("Au besoin, arrêtez puis redémarrez le serveur de LM Studio (onglet « Developer »).", "If needed, stop and restart LM Studio's server (\"Developer\" tab).")],
            Server.Ollama => [S("Au besoin, quittez puis relancez Ollama.", "If needed, quit and restart Ollama.")],
            _ => [S("Au besoin, redémarrez le serveur LLM.", "If needed, restart the LLM server.")],
        };

        private LocalizedText CheckUrl() => LocalizedText.Create(l => l.Pick(
            $"Réglages du modèle : vérifiez l’URL ({options.BaseUrl}) — elle se termine en général par /v1 (LM Studio : http://127.0.0.1:1234/v1, Ollama : http://localhost:11434/v1) — puis « Enregistrer ».",
            $"Model settings: check the URL ({options.BaseUrl}) — it usually ends with /v1 (LM Studio: http://127.0.0.1:1234/v1, Ollama: http://localhost:11434/v1) — then \"Save\"."));

        private LocalizedText[] ApiKeySteps(bool created)
        {
            var site = _server switch
            {
                Server.Anthropic => "https://console.anthropic.com (Settings → API Keys)",
                Server.OpenRouter => "https://openrouter.ai/keys",
                Server.OpenAi => "https://platform.openai.com/api-keys",
                _ => null,
            };
            if (IsLocal)
                return
                [
                    S("Le serveur local demande une clé : désactivez son authentification, ou recopiez la clé qu’il attend.",
                        "The local server asks for a key: turn its authentication off, or copy the key it expects."),
                    InTools("collez-la dans « Clé d’API » puis cliquez « Enregistrer ».", "paste it in \"API key\" then click \"Save\"."),
                ];
            return
            [
                site is null
                    ? S(created ? "La clé d’API est refusée : vérifiez-la ou créez-en une nouvelle chez votre fournisseur." : "Créez une clé d’API chez votre fournisseur.",
                        created ? "The API key is rejected: check it or create a new one with your provider." : "Create an API key with your provider.")
                    : S(created ? $"La clé d’API est refusée : vérifiez-la ou créez-en une nouvelle sur {site}." : $"Créez une clé d’API sur {site}.",
                        created ? $"The API key is rejected: check it or create a new one on {site}." : $"Create an API key on {site}."),
                InTools("collez-la dans « Clé d’API » puis cliquez « Enregistrer ».", "paste it in \"API key\" then click \"Save\"."),
                .. _server == Server.Anthropic && !created
                    ? [S("(Ou bien définissez la variable d’environnement ANTHROPIC_API_KEY et redémarrez l’application.)",
                        "(Or set the ANTHROPIC_API_KEY environment variable and restart the application.)")]
                    : Array.Empty<LocalizedText>(),
            ];
        }

        private LocalizedText[] InstallClaudeCode() =>
        [
            S("Installez Claude Code si ce n’est pas fait (https://claude.com/claude-code, par exemple : npm install -g @anthropic-ai/claude-code).",
                "Install Claude Code if needed (https://claude.com/claude-code, for example: npm install -g @anthropic-ai/claude-code)."),
            S("Dans un terminal, lancez « claude » une fois et connectez-vous (/login).", "In a terminal, run \"claude\" once and log in (/login)."),
            InTools("choisissez « Claude Code » comme serveur préconfiguré, laissez la commande « claude » ou indiquez le chemin complet de claude.exe (donné par « where claude »), puis « Enregistrer ».",
                "pick \"Claude Code\" as preset server, keep the \"claude\" command or give the full path of claude.exe (from \"where claude\"), then \"Save\"."),
        ];

        private LocalizedText[] InstallCodex() =>
        [
            S("Installez Codex si ce n’est pas fait (Node.js requis) : npm install -g @openai/codex",
                "Install Codex if needed (Node.js required): npm install -g @openai/codex"),
            S("Dans un terminal, lancez « codex login » une fois et connectez-vous avec votre compte ChatGPT.",
                "In a terminal, run \"codex login\" once and sign in with your ChatGPT account."),
            InTools("choisissez « Codex (OpenAI) » comme serveur préconfiguré, laissez la commande « codex » ou indiquez le chemin complet de codex (donné par « where codex »), puis « Enregistrer ».",
                "pick \"Codex (OpenAI)\" as preset server, keep the \"codex\" command or give the full path of codex (from \"where codex\"), then \"Save\"."),
        ];

        private static Server ServerOf(LlmProviderOptions options)
        {
            if (options.Kind == LlmProviderKind.Codex)
                return Server.Codex;
            if (options.Kind == LlmProviderKind.ClaudeCode)
                return Server.ClaudeCode;
            if (options.Kind == LlmProviderKind.Anthropic)
                return Server.Anthropic;
            if (!Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var uri))
                return Server.OtherLocal;
            var local = uri.IsLoopback || uri.Host.StartsWith("192.168.", StringComparison.Ordinal) || uri.Host.StartsWith("10.", StringComparison.Ordinal);
            return uri.Port switch
            {
                1234 => Server.LmStudio,
                11434 => Server.Ollama,
                8080 when local => Server.LlamaCpp,
                _ when local => Server.OtherLocal,
                _ when uri.Host.EndsWith("openrouter.ai", StringComparison.OrdinalIgnoreCase) => Server.OpenRouter,
                _ when uri.Host.EndsWith("openai.com", StringComparison.OrdinalIgnoreCase) => Server.OpenAi,
                _ => Server.OtherOnline,
            };
        }
    }
}
