using System.Text;
using Rpg.Cli.Abstractions;
using Rpg.Cli.Commands;
using Rpg.Core.Systems;
using Rpg.Localization;
using Rpg.Systems.Lih99;
using Rpg.Systems.Lih99.Cli;
using Rpg.Systems.Srd521;
using Rpg.Systems.Srd521.Cli;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

// Rule systems available in this build. Adding a system = referencing its projects and registering it here.
var systems = new RuleSystemRegistry().Register(Srd521System.Instance).Register(Lih99System.Instance);
ICliModule[] modules = [new Srd521CliModule(), new Lih99CliModule()];

const string GenericUsageFr = """
      rpg systems                              Liste les systèmes de règles disponibles
      rpg roll <expression> [--adv | --dis] [--seed N] [--count N]
          Lance des dés. Ex. : rpg roll 1d20+5 --adv ; rpg roll 4d6kh3 --count 6

      rpg llm presets
      rpg llm ping [options LLM]
      rpg llm chat "<message>" [--system-prompt "<prompt>"] [--stream] [options LLM]

      rpg play new <personnage> [--title <titre>] [--premise "<point de départ>"] [--campaign <id> | --world <id>] [--adventure <id>] [--seed N] [--options oracle,tone=dark,…] [--lines "…"] [--veils "…"] [options LLM]
          Nouvelle partie avec le MJ (le personnage est copié dans la partie) ; --campaign : campagne (monde + aventures) ;
          --world : partie libre dans un monde ; --adventure : aventure écrite suivie par le MJ
      rpg play adventures | worlds | campaigns  Aventures, mondes et campagnes (du système et les vôtres)
      rpg play quests [<gabarit>] --world <id> --place <localité> [--levels 3,3] [--seed N] [--json]   Quêtes génériques telles que le moteur les remplit
          --quest <gabarit> --place <localité> [--to <localité>] avec play new ou play auto : commencer par une quête générique
      rpg play continue <partie> [options LLM]   Reprend une partie
      rpg play list | delete <partie>
      rpg play story <partie> [--out f.md|f.html] [--html] [--brief]   La partie en récit (Markdown, ou page HTML)
      rpg play auto <personnage> | --characters A,B,C [--campaign <id> | --adventure <id>] [--seed N] [--max-inputs N] [--max-failures N] [--force-progress N] [--vary] [--report <chemin>] [options LLM]
      rpg play auto continue <partie>
          Joueur automatique : suit les restes puis les propositions du MJ, confirme les jets, joue les combats en automatique,
          fait les choix de niveau ; rapport Markdown + JSON (appels au modèle, rejets, actions refusées, progression, transcription)
          dans <sauvegardes>/<système>/games/reports ; --characters : une partie par personnage (même graine) + tableau récapitulatif ;
          --force-progress N : passé N entrées dans une scène, le moteur fait avancer l'histoire (combat prévu, conclusion, sortie ; défaut 30, 0 = jamais)
          --vary : propositions et choix tirés de la graine (sinon les premiers)
          Sans modèle : --llm mock --script <scénario.json> (réponses du MJ et actions du joueur préenregistrées)
          ou --llm walkthrough (MJ sans modèle qui déroule l'aventure écrite : tests prévus, combats, récompenses, sorties ; « auto* » dans un script = combat jusqu'au bout)
          --no-highlights : en combat, le MJ ne raconte que l’issue (pas les coups décisifs ; moins d’appels au modèle)
          --no-suggestions : le MJ ne propose pas d’actions (réponses plus courtes) ; sinon « 1 », « 2 »… envoie une proposition
          --quality low|medium : ce que le moteur demande au MJ ; medium = rappels plus longs, filet des tests prévus sautés, moment de chaque nouvelle scène (défaut : low pour un serveur compatible OpenAI comme LM Studio, medium sinon)
          --context <tokens> : contexte du modèle du MJ ; le prompt y est tenu en coupant d'abord le moins utile (défaut : celui que LM Studio indique, sinon inconnu)
          --no-world-tools : avec Claude Code, pas d’outils de consultation du monde (rpg mcp world <partie>)
          --summary-model <id> [--summary-url <url>] : modèle (plus léger) pour les résumés de scène ; par défaut celui du MJ
          --key-model <id> [--key-url <url>] : modèle (plus fort) pour les moments clés (début de scène, combat raconté, fin d'aventure) ; par défaut celui du MJ
          --no-generate-scenes : hors du cadre de l'aventure, pas de scène de détour écrite par le modèle (par défaut, il en écrit une, bornée : combats et récompenses modestes)
          --no-read-intents : rien ne vérifie que le MJ fait tout ce que tente le joueur (par défaut, son modèle le classe : un petit appel de plus par message)
          --no-introduction : au début, pas de fiches écrites par le modèle pour la famille du personnage ou qui l'a invoqué (par défaut, il les écrit : un appel de plus)
          --no-quest-rewrite : en partie libre, une quête acceptée garde les textes du moteur (par défaut, le modèle auteur les accorde à la partie : un appel de plus par quête)
          --no-quest-writing : en partie libre, seules les quêtes prêtes sont proposées (par défaut, quand aucune ne convient, le modèle auteur en écrit une : un résumé, puis le tout une fois acceptée)
          --no-map-writing : en combat tactique, le moteur tire les terrains (par défaut, le modèle auteur dessine celui du lieu : un appel de plus par lieu)

      rpg author prompt world|campaign|adventure [--request "<souhaits>"] [--world <id>] [--campaign <id>] [--revise <id>] [--no-example] [--out <fichier>]
          --revise <id> : modifier un contenu existant (« ajoute 5 villages à cette région ») ; l'import liste ce qui a changé
          Consigne complète à coller dans un chatbot (ChatGPT, Claude.ai, Le Chat…) pour qu'il écrive un monde, une campagne ou une aventure
      rpg author import <fichier | -> [--kind world|campaign|adventure] [--check]
          Lit la réponse du chatbot (texte autour accepté), la vérifie et l'enregistre dans vos contenus ; sinon affiche le message de correction à lui renvoyer
      rpg author generate world|campaign|adventure [--request "<souhaits>"] [--world <id>] [--revise <id>] [--corrections N] [--no-schema] [--check] [--out <fichier>] [options LLM]
          Fait écrire le contenu par le modèle configuré (ex. --preset claude-code --model opus) : erreurs renvoyées au modèle (2 corrections par défaut), puis enregistrement
      rpg author portraits world|campaign|adventure <id> [--npc <id>] [--force] [--file <image>] [options image] [options LLM]
          Les portraits des personnages d'un contenu à vous : ceux qui manquent, ou un seul (--npc), dessinés par un serveur d'images ou pris dans un fichier
          Options image : --image-preset sd-cpp|sd-webui|openai-images|openai, --image-url, --image-model, --image-key, --image-steps, --image-width, --image-height, --image-style
          « rpg author generate … --portraits » les dessine aussitôt le contenu écrit
      rpg author steps --world <id> [--request "<souhaits>"] [--draft <id>] [--corrections N] [--no-schema] [options LLM]
          Une campagne ouverte écrite étape par étape par le modèle, sans rien vous révéler ; --draft : reprendre un brouillon
      rpg author list                            Vos mondes, campagnes et aventures (et les fichiers refusés)
      rpg mcp [config]
          Serveur MCP de création (stdio) pour un chatbot à outils (Claude Desktop, Claude Code…) ; config : la configuration à lui donner
      rpg mcp world <partie>
          Serveur MCP en lecture seule sur le monde d’une partie (lancé par rpg play avec Claude Code)

      rpg bench list | run <cas|all> [--judge-preset <id>] [--judge-model <id>] [--cases <dossier>] [--out <dossier>] [options LLM]
          Banc d'évaluation du MJ : parties de référence (systems/*/bench/*.json, mêmes entrées et même graine) rejouées sur le modèle,
          mesures du moteur (rejets, filets, actions refusées, scènes, récompenses perdues) et notes d'un modèle juge (--judge-*)
          dans <sauvegardes>/<système>/bench/<empreinte du prompt>/<modèle>/ ; sans modèle : --llm walkthrough
      rpg bench judge --judge-preset <id> [--judge-model <id>] [--fingerprint F] [--model M] [--all]   Note les parties déjà jouées
      rpg bench compare [--fingerprint F] [--model M] [--report <fichier>]   Tableau comparatif par modèle et version du prompt
    """;

const string GenericUsageEn = """
      rpg systems                              List available rule systems
      rpg roll <expression> [--adv | --dis] [--seed N] [--count N]
          Roll dice. E.g.: rpg roll 1d20+5 --adv; rpg roll 4d6kh3 --count 6

      rpg llm presets
      rpg llm ping [LLM options]
      rpg llm chat "<message>" [--system-prompt "<prompt>"] [--stream] [LLM options]

      rpg play new <character> [--title <title>] [--premise "<starting point>"] [--campaign <id> | --world <id>] [--adventure <id>] [--seed N] [--options oracle,tone=dark,…] [--lines "…"] [--veils "…"] [LLM options]
          New game with the GM (the character is copied into the game); --campaign: campaign (world + adventures);
          --world: free play in a world; --adventure: written adventure the GM follows
      rpg play adventures | worlds | campaigns  Adventures, worlds and campaigns (the system's and yours)
      rpg play quests [<frame>] --world <id> --place <settlement> [--levels 3,3] [--seed N] [--json]   Generic quests as the engine fills them
          --quest <frame> --place <settlement> [--to <settlement>] with play new or play auto: start with a generic quest
      rpg play continue <game> [LLM options]     Resume a game
      rpg play list | delete <game>
      rpg play story <game> [--out f.md|f.html] [--html] [--brief]     The game as a story (Markdown, or an HTML page)
      rpg play auto <character> | --characters A,B,C [--campaign <id> | --adventure <id>] [--seed N] [--max-inputs N] [--max-failures N] [--force-progress N] [--vary] [--report <path>] [LLM options]
      rpg play auto continue <game>
          Automatic player: follows what the GM left for later then its suggestions, confirms rolls, plays fights automatically,
          makes level choices; Markdown + JSON report (model calls, rejections, refused actions, progress, transcript)
          in <saves>/<system>/games/reports; --characters: one game per character (same seed) + summary table;
          --force-progress N: past N inputs in a scene, the engine moves the story on (planned fight, conclusion, exit; default 30, 0 = never)
          --vary: suggestions and choices drawn from the seed (otherwise the first ones)
          Without a model: --llm mock --script <scenario.json> (recorded GM answers and player inputs)
          or --llm walkthrough (a game master without a model walking the written adventure through: planned checks, fights, rewards, exits; "auto*" in a script = the fight to its end)
          --no-highlights: in fights, the GM only narrates the outcome (no decisive blows; fewer model calls)
          --no-suggestions: the GM suggests no actions (shorter answers); otherwise "1", "2"… sends a proposal
          --quality low|medium: what the engine asks of the GM; medium = longer reminders, skipped planned checks net, moment of each new scene (default: low for an OpenAI-compatible server such as LM Studio, medium otherwise)
          --context <tokens>: the GM model's context; the prompt is kept within it, least useful parts cut first (default: what LM Studio says, else unknown)
          --no-world-tools: with Claude Code, no world lookup tools (rpg mcp world <game>)
          --summary-model <id> [--summary-url <url>]: (lighter) model for scene summaries; the GM's by default
          --key-model <id> [--key-url <url>]: (stronger) model for key moments (start of a scene, a fight told, the end of an adventure); the GM's by default
          --no-generate-scenes: out of the adventure's frame, no detour scene written by the model (by default it writes one, bounded: modest fights and rewards)
          --no-read-intents: nothing checks that the GM does all the player attempts (by default its model sorts it: one short call more per input)
          --no-introduction: at the start, no records written by the model for the character's family or summoner (by default it writes them: one more call)
          --no-quest-rewrite: in a free game, an accepted quest keeps the engine's texts (by default the author model fits them to the game: one more call per quest)
          --no-quest-writing: in a free game, only the ready quests are offered (by default, when none suits, the author model writes one: a brief, then the whole once accepted)
          --no-map-writing: in tactical combat, the engine makes the battlefields (by default the author model draws the place's: one more call per place)

      rpg author prompt world|campaign|adventure [--request "<wishes>"] [--world <id>] [--campaign <id>] [--revise <id>] [--no-example] [--out <file>]
          --revise <id>: change an existing content ("add 5 villages to this region"); the import lists what changed
          Complete instructions to paste into a chatbot (ChatGPT, Claude.ai, Le Chat…) so that it writes a world, a campaign or an adventure
      rpg author import <file | -> [--kind world|campaign|adventure] [--check]
          Reads the chatbot's answer (surrounding text accepted), checks it and saves it into your content; otherwise prints the correction to send back
      rpg author generate world|campaign|adventure [--request "<wishes>"] [--world <id>] [--revise <id>] [--corrections N] [--no-schema] [--check] [--out <file>] [LLM options]
          Has the configured model write the content (e.g. --preset claude-code --model opus): errors sent back to the model (2 corrections by default), then saved
      rpg author portraits world|campaign|adventure <id> [--npc <id>] [--force] [--file <picture>] [image options] [LLM options]
          The portraits of the characters of a content of yours: the missing ones, or a single one (--npc), drawn by an image server or taken from a file
          Image options: --image-preset sd-cpp|sd-webui|openai-images|openai, --image-url, --image-model, --image-key, --image-steps, --image-width, --image-height, --image-style
          "rpg author generate … --portraits" draws them as soon as the content is written
      rpg author steps --world <id> [--request "<wishes>"] [--draft <id>] [--corrections N] [--no-schema] [LLM options]
          An open campaign written step by step by the model, giving nothing away; --draft: go on with a draft
      rpg author list                            Your worlds, campaigns and adventures (and rejected files)
      rpg mcp [config]
          Content creation MCP server (stdio) for a chatbot with tools (Claude Desktop, Claude Code…); config: the configuration to give it
      rpg mcp world <game>
          Read-only MCP server over a game's world (started by rpg play with Claude Code)

      rpg bench list | run <case|all> [--judge-preset <id>] [--judge-model <id>] [--cases <folder>] [--out <folder>] [LLM options]
          GM evaluation bench: reference games (systems/*/bench/*.json, same inputs and seed) replayed on the model, the engine's
          measures (rejections, nets, refused actions, scenes, rewards lost) and a judge model's grades (--judge-*)
          in <saves>/<system>/bench/<prompt fingerprint>/<model>/; without a model: --llm walkthrough
      rpg bench judge --judge-preset <id> [--judge-model <id>] [--fingerprint F] [--model M] [--all]   Grades games already played
      rpg bench compare [--fingerprint F] [--model M] [--report <file>]   Comparison table by model and prompt version
    """;

const string OptionsFr = """
    Options LLM :
      --preset <id>      ollama (défaut), lmstudio, llamacpp, openrouter, openai, claude-code, codex (Codex CLI, connexion ChatGPT), anthropic (API Anthropic : clé --key, RPG_LLM_API_KEY ou ANTHROPIC_API_KEY ; modèle par défaut claude-opus-5-5)
      --url <url>        URL de base de l’API compatible OpenAI (remplace le preset)
      --model <id>       Modèle (ou variable RPG_LLM_MODEL) ; par défaut le premier du serveur
      --key <clé>        Clé d’API (ou variable RPG_LLM_API_KEY)
      --timeout <s>      Délai max en secondes (défaut 300)

    Options générales :
      --lang fr|en       Langue (ou variable RPG_LANG ; défaut en). Les termes de jeu peuvent être saisis dans les deux langues.
      --system <id>      Système de règles (ou variable RPG_SYSTEM ; défaut : le premier listé par « rpg systems »)
      --saves <dossier>  Dossier des sauvegardes (ou variable RPG_SAVES_DIR ; défaut ./saves), un sous-dossier par système
    """;

const string OptionsEn = """
    LLM options:
      --preset <id>      ollama (default), lmstudio, llamacpp, openrouter, openai, claude-code, codex (Codex CLI, ChatGPT login), anthropic (Anthropic API: key --key, RPG_LLM_API_KEY or ANTHROPIC_API_KEY; default model claude-opus-5-5)
      --url <url>        Base URL of the OpenAI-compatible API (overrides the preset)
      --model <id>       Model (or RPG_LLM_MODEL); defaults to the server's first model
      --key <key>        API key (or RPG_LLM_API_KEY)
      --timeout <s>      Timeout in seconds (default 300)

    General options:
      --lang fr|en       Language (or RPG_LANG; default en). Game terms can be typed in either language.
      --system <id>      Rule system (or RPG_SYSTEM; default: the first one listed by "rpg systems")
      --saves <dir>      Saves directory (or RPG_SAVES_DIR; default ./saves), one subdirectory per system
    """;

var flags = new HashSet<string>(CliOptions.Flags, StringComparer.OrdinalIgnoreCase);
foreach (var module in modules)
    flags.UnionWith(module.Flags);

var language = Languages.Default;

try
{
    var cli = new CliArgs(args, flags);
    language = CliOptions.Language(cli);
    var system = systems.Get(CliOptions.System(cli));
    var systemModule = modules.FirstOrDefault(m => m.SystemId == system.Id);
    var usage = Usage(language, system, systemModule);

    if (cli.HasFlag("help") || cli.Positional.Count == 0)
    {
        Console.WriteLine(usage);
        return 0;
    }

    switch (cli.Positional[0].ToLowerInvariant(), cli.Positional.ElementAtOrDefault(1)?.ToLowerInvariant())
    {
        case ("systems", _):
            return ListSystems(language);
        case ("roll", _):
            return DiceCommands.Roll(cli, language);
        case ("llm", "presets"):
            return LlmCommands.ListPresets(language);
        case ("llm", "ping"):
            return await LlmCommands.PingAsync(cli, language);
        case ("llm", "chat"):
            return await LlmCommands.ChatAsync(cli, language);
    }

    if (systemModule is not null)
    {
        system.Initialize();
        var context = new CliContext(cli, language, system, CliOptions.SavesDirectory(cli));
        if (cli.Positional[0].Equals("play", StringComparison.OrdinalIgnoreCase))
            return await PlayCommands.RunAsync(context, systemModule);
        if (cli.Positional[0].Equals("author", StringComparison.OrdinalIgnoreCase))
            return await AuthorCommands.RunAsync(context, systemModule);
        if (cli.Positional[0].Equals("mcp", StringComparison.OrdinalIgnoreCase))
            return await McpCommands.RunAsync(context, systemModule);
        if (cli.Positional[0].Equals("bench", StringComparison.OrdinalIgnoreCase))
            return await BenchCommands.RunAsync(context, systemModule);
        if (await systemModule.RunAsync(context) is { } exitCode)
            return exitCode;
    }

    return Fail(language.Pick("Commande inconnue : ", "Unknown command: ") + string.Join(' ', cli.Positional) + "\n\n" + usage);
}
catch (LocalizedException ex)
{
    return Fail(ex.Text[language]);
}

string Usage(Language lang, IRuleSystem system, ICliModule? module)
{
    var sb = new StringBuilder(lang.Pick("Usage :\n", "Usage:\n"));
    sb.AppendLine(lang.Pick(GenericUsageFr, GenericUsageEn)).AppendLine();
    sb.AppendLine(lang.Pick($"  Commandes du système {system.Name[lang]} :", $"  {system.Name[lang]} commands:"));
    sb.AppendLine(module?.Usage(lang) ?? lang.Pick("      (aucune)", "      (none)"));
    sb.Append(lang.Pick(OptionsFr, OptionsEn));
    return sb.ToString();
}

int ListSystems(Language lang)
{
    foreach (var system in systems.All)
    {
        var isDefault = system == systems.Default ? lang.Pick(" (défaut)", " (default)") : "";
        Console.WriteLine($"{system.Id}{isDefault} — {system.Name[lang]}");
        Console.WriteLine($"  {system.Description[lang]}");
        foreach (var document in system.Documents)
            Console.WriteLine($"  [{document.Language.Code()}] {document.Title[lang]} : {document.Path}");
        if (system.ContentWarning[lang].Length > 0)
            Console.WriteLine($"  /!\\ {system.ContentWarning[lang].ReplaceLineEndings(" ")}");
        if (system.Attribution[lang].Length > 0)
            Console.WriteLine($"  {system.Attribution[lang]}");
    }
    return 0;
}

int Fail(string message)
{
    Console.Error.WriteLine(language.Pick("Erreur : ", "Error: ") + message);
    return 1;
}
