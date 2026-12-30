using Rpg.AI;
using Rpg.Cli.Abstractions;
using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Cli.Commands;

/// <summary>rpg play list | new | continue | delete: the game master loop in the console.</summary>
public static class PlayCommands
{
    public static async Task<int> RunAsync(CliContext context, ICliModule module)
    {
        var (cli, language) = (context.Args, context.Language);
        var rules = module.GameRules ?? throw new LocalizedException(LocalizedText.Create(l => l.Pick(
            $"Le système {context.System.Name[l]} ne peut pas encore être joué.",
            $"The {context.System.Name[l]} system cannot be played yet.")));
        var repository = new GameRepository(context.Store);

        switch (cli.Positional.ElementAtOrDefault(1)?.ToLowerInvariant())
        {
            case "list":
                return List(repository, language);

            case "adventures":
                return Adventures(Library(context, rules), language);

            case "worlds":
                return Worlds(Library(context, rules), language);

            case "campaigns":
                return Campaigns(Library(context, rules), language);

            case "quests":
                return QuestCommands.Show(cli, rules, Library(context, rules), language);

            case "new":
            {
                var name = cli.Positional.ElementAtOrDefault(2)
                    ?? throw new LocalizedException("Nom du personnage manquant : rpg play new <personnage>.", "Missing character name: rpg play new <character>.");
                var character = module.LoadCharacter(context, name);
                var script = cli.Get("script") is { } path ? ScenarioScript.Load(path) : null;
                var seed = cli.GetULong("seed") ?? (ulong)Random.Shared.NextInt64();
                var (setting, adventure) = Library(context, rules).Setup(cli.Get("world"), cli.Get("campaign"), cli.Get("adventure") ?? script?.Adventure);
                if (cli.Get("quest") is not null)
                    (setting, adventure) = QuestCommands.Fill(cli, rules, setting, [character, .. Companions(context, module, cli, name).Select(c => c.Character)], seed);
                var title = cli.Get("title") ?? character.Name;
                var companions = Companions(context, module, cli, name);
                if (PartySizeAdvice.Warning(setting?.Campaign?.PartySize ?? adventure?.PartySize ?? 1, 1 + companions.Count) is { } warning)
                    Console.WriteLine(warning[language] + (rules.StartsWithCompanions ? language.Pick(" (--companions <noms> ou --companions auto)", " (--companions <names> or --companions auto)") : ""));
                var session = GameSession.Create(repository.NewId(title), title, rules, character, language, seed, cli.Get("premise") ?? script?.Premise, adventure, setting,
                    companions, PlayCommands.NewGameOptions(cli));
                return await PlayAsync(session, rules, repository, cli, language, script);
            }

            case "continue":
            {
                var id = cli.Positional.ElementAtOrDefault(2)
                    ?? throw new LocalizedException("Partie manquante : rpg play continue <partie>.", "Missing game: rpg play continue <game>.");
                var script = cli.Get("script") is { } path ? ScenarioScript.Load(path) : null;
                return await PlayAsync(repository.Find(id), rules, repository, cli, language, script);
            }

            case "auto":
                return await AutoPlayCommands.RunAsync(context, module, rules, repository);

            case "story":
            {
                var id = cli.Positional.ElementAtOrDefault(2)
                    ?? throw new LocalizedException("Partie manquante : rpg play story <partie>.", "Missing game: rpg play story <game>.");
                var session = repository.Find(id);
                var story = PlayerKnowledge.Story(session, rules.LoadCharacter(session.Character).Name, details: !cli.HasFlag("brief"), rules.Attribution);
                var path = cli.Get("out") ?? $"{session.Id}.{(cli.HasFlag("html") ? "html" : "md")}";
                bool html = cli.HasFlag("html") || string.Equals(Path.GetExtension(path), ".html", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(Path.GetExtension(path), ".htm", StringComparison.OrdinalIgnoreCase);
                File.WriteAllText(path, html ? story.ToHtml() : story.ToMarkdown());
                Console.WriteLine(language.Pick($"Récit écrit : {Path.GetFullPath(path)}", $"Story written: {Path.GetFullPath(path)}"));
                return 0;
            }

            case "delete":
            {
                var id = cli.Positional.ElementAtOrDefault(2)
                    ?? throw new LocalizedException("Partie manquante : rpg play delete <partie>.", "Missing game: rpg play delete <game>.");
                var session = repository.Find(id);
                repository.Delete(session);
                Console.WriteLine(language.Pick($"Partie supprimée : {session.Title}.", $"Game deleted: {session.Title}."));
                return 0;
            }

            default:
                throw new LocalizedException("Sous-commande attendue : list, adventures, worlds, campaigns, quests, new, continue, auto, story ou delete.",
                    "Expected subcommand: list, adventures, worlds, campaigns, quests, new, continue, auto, story or delete.");
        }
    }

    /// <summary>The system's worlds, campaigns and adventures, then the player's own ("&lt;saves&gt;/&lt;system id&gt;/worlds"…).</summary>
    private static SettingLibrary Library(CliContext context, IGameRules rules) => new(rules, context.Store);

    /// <summary>
    /// <c>--companions "Mira,Pip:fighter"</c>: the player's characters going along with the character, each with its
    /// tactics after a colon (a preset id; none: the system's default). <c>--companions auto</c>: the companions the system
    /// suggests for this character (SRD: the pregenerated Cleric for a Fighter or Rogue, the Fighter for a spellcaster).
    /// Refused when the system's games start without companions.
    /// </summary>
    internal static IReadOnlyList<NewCompanion> Companions(CliContext context, ICliModule module, CliArgs cli, string heroName)
    {
        if (cli.Get("companions") is not { } list)
            return [];
        GameSession.CheckStartingCompanions(module.GameRules!, 1);
        return list.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase)
            ? module.GameRules!.Characters(context.Store).SuggestedCompanions(heroName).Select(id => new NewCompanion(module.LoadCharacter(context, id))).ToList()
        : list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(entry => entry.Split(':', 2, StringSplitOptions.TrimEntries))
            .Select(parts => new NewCompanion(module.LoadCharacter(context, parts[0]), parts.Length > 1 && parts[1].Length > 0 ? parts[1] : null))
            .ToList();
    }

    private static string LanguageTag(Language? language) => language is { } only ? $" [{only.Code()}]" : "";

    /// <summary>Invalid player files are skipped: say why.</summary>
    private static void ReportErrors(SettingLibrary library, Language l)
    {
        foreach (var error in library.Errors)
            Console.Error.WriteLine(l.Pick("Fichier ignoré : ", "File skipped: ") + error);
    }

    private static int Adventures(SettingLibrary library, Language l)
    {
        ReportErrors(library, l);
        if (library.Adventures.Count == 0)
        {
            Console.WriteLine(l.Pick("Aucune aventure écrite pour ce système.", "No written adventure for this system."));
            return 0;
        }
        foreach (var adventure in library.Adventures)
        {
            Console.WriteLine(l.Pick(
                $"{adventure.Id} — {adventure.Title[l]}{LanguageTag(adventure.Language)} (niveau {adventure.Level}, {adventure.Scenes.Count} scènes)",
                $"{adventure.Id} — {adventure.Title[l]}{LanguageTag(adventure.Language)} (level {adventure.Level}, {adventure.Scenes.Count} scenes)"));
            Console.WriteLine("    " + adventure.Summary[l]);
            if (PartySizeAdvice.Of(adventure.PartySize) is { } advice)
                Console.WriteLine("    " + advice[l]);
        }
        Console.WriteLine(l.Pick("Jouer : rpg play new <personnage> --adventure <id>", "Play: rpg play new <character> --adventure <id>"));
        return 0;
    }

    private static int Worlds(SettingLibrary library, Language l)
    {
        ReportErrors(library, l);
        if (library.Worlds.Count == 0)
            Console.WriteLine(l.Pick("Aucun monde pour ce système.", "No world for this system."));
        foreach (var world in library.Worlds)
        {
            Console.WriteLine(l.Pick(
                $"{world.Id} — {world.Title[l]}{LanguageTag(world.Language)} ({world.Locations.Count} lieux, {world.Npcs.Count} PNJ)",
                $"{world.Id} — {world.Title[l]}{LanguageTag(world.Language)} ({world.Locations.Count} places, {world.Npcs.Count} NPCs)"));
            Console.WriteLine("    " + world.Summary[l]);
        }
        Console.WriteLine(l.Pick(
            $"Jouer librement dans un monde : rpg play new <personnage> --world <id>. Vos mondes : {library.WorldsLocation}",
            $"Play freely in a world: rpg play new <character> --world <id>. Your worlds: {library.WorldsLocation}"));
        return 0;
    }

    private static int Campaigns(SettingLibrary library, Language l)
    {
        ReportErrors(library, l);
        if (library.Campaigns.Count == 0)
            Console.WriteLine(l.Pick("Aucune campagne pour ce système.", "No campaign for this system."));
        foreach (var campaign in library.Campaigns)
        {
            string Titles(IEnumerable<string> ids) => string.Join(", ", ids.Select(a => library.FindAdventure(a).Title[l]));
            var adventures = Titles(campaign.Adventures);
            var quests = Titles(campaign.OpenWorld?.Quests ?? []);
            Console.WriteLine(l.Pick(
                $"{campaign.Id} — {campaign.Title[l]}{LanguageTag(campaign.Language)} (monde : {library.FindWorld(campaign.World).Title[l]}, niveau {campaign.Level})",
                $"{campaign.Id} — {campaign.Title[l]}{LanguageTag(campaign.Language)} (world: {library.FindWorld(campaign.World).Title[l]}, level {campaign.Level})"));
            Console.WriteLine("    " + campaign.Summary[l]);
            if (PartySizeAdvice.Of(campaign.PartySize) is { } advice)
                Console.WriteLine("    " + advice[l]);
            if (adventures.Length > 0)
                Console.WriteLine("    " + l.Pick("Aventures : ", "Adventures: ") + adventures);
            if (quests.Length > 0)
                Console.WriteLine("    " + l.Pick("Quêtes : ", "Quests: ") + quests);
        }
        Console.WriteLine(l.Pick(
            $"Jouer : rpg play new <personnage> --campaign <id>. Vos campagnes : {library.CampaignsLocation}",
            $"Play: rpg play new <character> --campaign <id>. Your campaigns: {library.CampaignsLocation}"));
        return 0;
    }

    private static int List(GameRepository repository, Language l)
    {
        var games = repository.List();
        if (games.Count == 0)
        {
            Console.WriteLine(l.Pick("Aucune partie. Commencez-en une avec « rpg play new <personnage> ».", "No game. Start one with \"rpg play new <character>\"."));
            return 0;
        }
        foreach (var (id, game, _) in games)
            Console.WriteLine($"{id,-20} {game.Title,-24} [{game.Language.Code()}] {l.Pick("tour", "turn")} {game.Turn,-4} {l.Pick("scène", "scene")} {game.Scenes,-3} {game.Location ?? "—"}");
        return 0;
    }

    /// <summary>The models of a game and how to describe them.</summary>
    /// <param name="Kind">The GM's provider kind; null without a model (scripted, walkthrough).</param>
    /// <param name="KeyMoments">The model of the key moments (--key-model); null: the GM's.</param>
    internal sealed record GameModels(ILlmProvider Provider, ILlmProvider? Summarizer, string Label, IReadOnlyList<McpServerSpec> WorldTools,
        LlmProviderKind? Kind = null, ILlmProvider? KeyMoments = null);

    /// <summary>
    /// The GM's model from the LLM options (or the scripted one with --llm mock), the summary model, and the world tools offered
    /// to a GM that can call tools (Claude Code).
    /// </summary>
    internal static async Task<GameModels> CreateModelsAsync(GameSession session, IGameRules rules, CliArgs cli, Language l, ScenarioScript? script)
    {
        if (string.Equals(cli.Get("llm"), "mock", StringComparison.OrdinalIgnoreCase))
        {
            if (script is null)
                throw new LocalizedException("--llm mock nécessite --script <scénario.json>.", "--llm mock requires --script <scenario.json>.");
            return new GameModels(script.CreateProvider(), null, "mock", []);
        }
        // A game master without a model that walks the written adventure through (its engine is set once it exists).
        if (string.Equals(cli.Get("llm"), WalkthroughGameMaster.Name, StringComparison.OrdinalIgnoreCase))
            return new GameModels(new WalkthroughGameMaster(), null, WalkthroughGameMaster.Name, []);
        var (provider, options) = await LlmCommands.CreateChatProviderAsync(cli);
        var modelLabel = $"{options.Model} @ {options.BaseUrl}";
        var summarizer = LlmCommands.CreateSummaryProvider(cli, options);
        var keyMoments = LlmCommands.CreateKeyMomentsProvider(cli, options);
        IReadOnlyList<McpServerSpec> worldTools = [];
        // A GM that can call tools (Claude Code) gets the read-only lookups over this game's world.
        if (options.Kind == LlmProviderKind.ClaudeCode && !cli.HasFlag("no-world-tools"))
        {
            worldTools = [McpCommands.WorldServer(session.Id, rules.SystemId, cli)];
            modelLabel += l.Pick(", outils du monde", ", world tools");
        }
        if (summarizer is not null)
            modelLabel += l.Pick($", résumés : {cli.Get("summary-model")}", $", summaries: {cli.Get("summary-model")}");
        if (keyMoments is not null)
            modelLabel += l.Pick($", moments clés : {cli.Get("key-model")}", $", key moments: {cli.Get("key-model")}");
        return new GameModels(provider, summarizer, modelLabel, worldTools, options.Kind, keyMoments);
    }

    /// <summary>The engine options set by the command line (--no-highlights, --no-suggestions, --check-rewards, --no-read-intents, --no-generate-scenes, --no-introduction, --no-quest-rewrite, --no-quest-writing, --no-map-writing, --quality, --context).</summary>
    /// <param name="kind">The GM's provider kind, for the default quality (<see cref="GmQualities.Default"/>); null without a model: low.</param>
    internal static GameEngineOptions EngineOptions(CliArgs cli, ScenarioScript? script, IReadOnlyList<McpServerSpec> worldTools, LlmProviderKind? kind = null) => new()
    {
        Quality = Quality(cli, kind),
        NarrateEncounterHighlights = !cli.HasFlag("no-highlights"),
        SuggestActions = !cli.HasFlag("no-suggestions"),
        CheckSceneRewards = script is null && cli.HasFlag("check-rewards"),
        ReadIntents = script is null && kind is not null && !cli.HasFlag("no-read-intents"),
        GenerateScenes = !cli.HasFlag("no-generate-scenes"),
        // Scripted answers and the walkthrough (no provider kind) only play the game master.
        WriteIntroduction = script is null && kind is not null && !cli.HasFlag("no-introduction"),
        RewriteQuests = script is null && kind is not null && !cli.HasFlag("no-quest-rewrite"),
        WriteQuests = script is null && kind is not null && !cli.HasFlag("no-quest-writing"),
        WriteMaps = script is null && kind is not null && !cli.HasFlag("no-map-writing"),
        WorldTools = worldTools,
        ContextTokens = cli.GetInt("context", 0) is > 0 and var context ? context : null,
    };

    /// <summary>--quality low|medium, else the default for the GM's provider (low without a model).</summary>
    internal static GmQuality Quality(CliArgs cli, LlmProviderKind? kind)
    {
        if (cli.Get("quality") is { } value)
            return GmQualities.Parse(value) ?? throw new LocalizedException($"--quality : « {value} » inconnu (low, medium).", $"--quality: unknown \"{value}\" (low, medium).");
        return kind is { } k ? GmQualities.Default(k) : GmQuality.Low;
    }

    private static async Task<int> PlayAsync(GameSession session, IGameRules rules, GameRepository repository, CliArgs cli, Language l, ScenarioScript? script)
    {
        var (provider, summarizer, modelLabel, worldTools, kind, keyMoments) = await CreateModelsAsync(session, rules, cli, l, script);
        var models = new ModelSet(provider, summarizer, keyMoments: keyMoments);
        var engineOptions = EngineOptions(cli, script, worldTools, kind);
        var engine = new GameEngine(session, rules, models, engineOptions);
        if (provider is WalkthroughGameMaster walkthrough)
            walkthrough.Engine = engine;
        var playerInputs = script is null ? null : new Queue<string>(script.Player);

        Console.WriteLine($"══ {session.Title} ══");
        Console.WriteLine(l.Pick(
            $"{engine.Character.Name} — partie « {session.Id} », graine {session.Seed}, modèle {modelLabel}, qualité {GmQualities.Name(engineOptions.Quality)}",
            $"{engine.Character.Name} — game \"{session.Id}\", seed {session.Seed}, model {modelLabel}, quality {GmQualities.Name(engineOptions.Quality)}"));
        Console.WriteLine(l.Pick(
            "Commandes : /fiche, /monde, /glossaire, /annuler, /aide, /quitter ; /options : outils de jeu solo (oracle…) ; /memoire : la mémoire du MJ, à corriger ; /points, /point <nom>, /branche [n] <titre> : points de sauvegarde et branches (options). La partie est sauvegardée après chaque tour.",
            "Commands: /sheet, /world, /glossary, /undo, /help, /quit; /options: solo play tools (oracle…); /memory: the GM's memory, to correct; /points, /point <name>, /branch [n] <title>: save points and branches (options). The game is saved after every turn."));
        Console.WriteLine();

        if (!session.IsStarted)
        {
            // Saved before the first GM call: the world tools read the save.
            repository.Save(session);
            var unstarted = repository.Checkpoint(session);
            if (!await StepAsync(() => engine.StartAsync(), l))
                return 1;
            repository.Save(session, unstarted);
        }
        else
        {
            // Remind the player where the story stands: the recap of a long game, then the last narration.
            if (GameHistory.Recap(session)[l] is { Length: > 0 } recap)
                Console.WriteLine(l.Pick("── Précédemment ──", "── Previously ──") + "\n" + Wrap(recap) + "\n");
            var last = session.Log.OfType<GmNarrated>().LastOrDefault();
            if (last is not null)
                Console.WriteLine(Wrap(last.Narration) + "\n");
        }

        bool showStatus = true;
        bool fightToTheEnd = false;
        while (true)
        {
            if (engine.IsOver)
            {
                Console.WriteLine(l.Pick($"Partie terminée : {engine.Character.Name} a succombé.", $"Game over: {engine.Character.Name} is dead."));
                break;
            }
            if (showStatus && engine.Character.IsDead)
                Console.WriteLine(l.Pick(
                    $"  ✝ {engine.Character.Name} est mort, mais le groupe peut le ramener : /ressusciter <lanceur|prêtre> <sort> {engine.Character.Name.Split(' ')[0]} (voir la fiche).",
                    $"  ✝ {engine.Character.Name} is dead, but the party can bring them back: /resurrect <caster|priest> <spell> {engine.Character.Name.Split(' ')[0]} (see the sheet)."));
            if (engine.Encounter is { } encounter && showStatus)
            {
                Console.WriteLine(encounter.Status[l]);
                Console.WriteLine(l.Pick("(combat : commandes avec « aide »)", "(fight: commands with \"help\")"));
            }
            if (engine.AwaitsPlayer && showStatus && engine.Character.PendingChoices is { } pendingChoices)
                Console.WriteLine($"  {(pendingChoices.Optional ? "☆" : "★")} {pendingChoices.Title[l]}" + l.Pick(" — tapez « choix ».", " — type \"choices\"."));
            if (showStatus)
                PrintProgressOptions(engine, l);
            showStatus = true;

            if (session.PendingRolls.Count > 0)
            {
                foreach (var pending in session.PendingRolls)
                    Console.WriteLine(l.Pick("Jet demandé : ", "Roll requested: ") + pending.Description[l]);

                if (playerInputs is null && !session.Options.AutoRolls)
                {
                    Console.Write(l.Pick("[Entrée pour lancer, /quitter pour arrêter] ", "[Enter to roll, /quit to stop] "));
                    var answer = Console.ReadLine();
                    if (answer is null || IsQuit(answer))
                        break;
                }
                var beforeRoll = repository.Checkpoint(session);
                if (!await StepAsync(() => engine.RollAsync(), l))
                    return 1;
                repository.Save(session, beforeRoll);
                continue;
            }

            string? input;
            if (playerInputs is not null)
            {
                // "auto*" plays the fight automatically until it ends (skipped when no fight is going on).
                if (fightToTheEnd && engine.Encounter?.AutoCommand is { } auto)
                    input = auto;
                else
                {
                    fightToTheEnd = false;
                    if (!playerInputs.TryDequeue(out input))
                        break;
                    if (input == ScenarioScript.FightToTheEnd)
                    {
                        if (engine.Encounter?.AutoCommand is not { } first)
                            continue;
                        fightToTheEnd = true;
                        input = first;
                    }
                }
                Console.WriteLine($"> {input}");
            }
            else
            {
                Console.Write("> ");
                input = Console.ReadLine();
                if (input is null)
                    break;
            }

            input = input.Trim();
            if (input.Length == 0)
                continue;
            if (IsQuit(input))
                break;
            if (TextKeys.Normalize(input) is "annuler" or "undo")
            {
                // The last turn undone: the game as it was before it, reloaded.
                if (session.Options.IronMode)
                {
                    Console.WriteLine(l.Pick("Mode fer : pas de retour en arrière.", "Iron mode: no going back.") + Environment.NewLine);
                    showStatus = false;
                    continue;
                }
                if (repository.Undo(session.Id) is not var (restored, undoneInput))
                {
                    Console.WriteLine(l.Pick("Rien à annuler.", "Nothing to undo.") + Environment.NewLine);
                    showStatus = false;
                    continue;
                }
                session = restored;
                engine = new GameEngine(session, rules, models, engineOptions);
                if (provider is WalkthroughGameMaster undoneWalkthrough)
                    undoneWalkthrough.Engine = engine;
                Console.WriteLine(l.Pick("Dernier tour annulé.", "Last turn undone.") + (undoneInput is null ? ""
                    : l.Pick($" Vous aviez écrit : {undoneInput}", $" You had written: {undoneInput}")));
                if (session.Log.OfType<GmNarrated>().LastOrDefault() is { } previous)
                    Console.WriteLine(Wrap(previous.Narration));
                Console.WriteLine();
                if (engine.AwaitsPlayer)
                    Print(new TurnOutcome([], [], Remaining: session.Remaining, Suggestions: session.Suggestions), l);
                continue;
            }
            // The save before this turn, to undo it.
            var before = repository.Checkpoint(session);
            if (input.StartsWith('/') && TextKeys.Normalize(input) is "x" or "autre" or "another")
            {
                // "/x": the X card strikes the last narration; "/autre": another telling of it.
                bool xCard = TextKeys.Normalize(input) == "x";
                bool told;
                try
                {
                    told = await StepAsync(() => engine.RewriteNarrationAsync(xCard), l);
                }
                catch (LocalizedException ex)
                {
                    Console.WriteLine(ex.Text[l] + Environment.NewLine);
                    showStatus = false;
                    continue;
                }
                if (!told)
                {
                    if (playerInputs is not null)
                        return 1;
                    session = repository.Find(session.Id);
                    engine = new GameEngine(session, rules, models, engineOptions);
                    continue;
                }
                repository.Save(session, before);
                continue;
            }
            if (input.StartsWith('/') && input[1..].Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var verb, var number]
                && TextKeys.Normalize(verb) is "avancer" or "advance")
            {
                // "/avancer 2": the engine moves a stalled scene on with its second offer.
                var options = engine.ProgressOptions;
                if (!int.TryParse(number, out int pick) || pick < 1 || pick > options.Count)
                {
                    Console.WriteLine(options.Count == 0
                        ? l.Pick("Le moteur ne propose rien pour l'instant (seulement quand une scène s'éternise).", "The engine offers nothing for now (only when a scene drags on).")
                        : l.Pick($"Numéro entre 1 et {options.Count}.", $"Number between 1 and {options.Count}."));
                    Console.WriteLine();
                    showStatus = false;
                    continue;
                }
                if (!await StepAsync(() => engine.ForceProgressAsync(options[pick - 1].Id), l))
                {
                    if (playerInputs is not null)
                        return 1;
                    session = repository.Find(session.Id);
                    engine = new GameEngine(session, rules, models, engineOptions);
                    continue;
                }
                repository.Save(session, before);
                continue;
            }
            if (input.StartsWith('/') && input[1..].Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is [var go, .. var goal]
                && TextKeys.Normalize(go) is "voyager" or "voyage" or "travel")
            {
                // "/voyager": the journeys from here; "/voyager 3": sets out on the third.
                var journeys = engine.AwaitsPlayer ? engine.JourneyOffers : [];
                if (goal is not [var chosen] || !int.TryParse(chosen, out int pick) || pick < 1 || pick > journeys.Count)
                {
                    Console.WriteLine(journeys.Count == 0
                        ? l.Pick("Aucun voyage possible d'ici pour l'instant.", "No journey possible from here for now.")
                        : l.Pick("Voyages possibles (/voyager <n>) :", "Possible journeys (/travel <n>):"));
                    for (int i = 0; i < journeys.Count; i++)
                        Console.WriteLine($"{i + 1}. {session.World.LocationById(journeys[i].To)!.Name} — {journeys[i].Pace[l]}"
                            + (journeys[i].Duration[l] is { Length: > 0 } duration ? $", {duration}" : "")
                            + (journeys[i].Through.Count > 0 ? l.Pick(" par ", " via ") + string.Join(" → ", journeys[i].Through) : ""));
                    Console.WriteLine();
                    showStatus = false;
                    continue;
                }
                if (!await StepAsync(() => engine.TravelAsync(journeys[pick - 1].Id), l))
                {
                    if (playerInputs is not null)
                        return 1;
                    session = repository.Find(session.Id);
                    engine = new GameEngine(session, rules, models, engineOptions);
                    continue;
                }
                repository.Save(session, before);
                continue;
            }
            if (input.StartsWith('/') && input[1..].Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is [var aim, .. var wished]
                && TextKeys.Normalize(aim) is "but" or "goal")
            {
                // "/but retrouver mon frère": the character's own goal, or a correction of the one shown; "/but": where it stands.
                if (wished is not [var wish] || !engine.MaySetGoal)
                {
                    Console.WriteLine(engine.PersonalGoal is not null ? l.Pick("Corriger ce but : /but <ce qui change>", "Correct this goal: /goal <what changes>")
                        : engine.MaySetGoal ? l.Pick("Fixer un but à votre personnage : /but retrouver mon frère", "Set your character a goal: /goal find my brother")
                        : l.Pick("Un but personnel se fixe en partie libre, entre deux quêtes, avec un modèle.", "A personal goal is set in free play, between two quests, with a model."));
                    Console.WriteLine();
                    showStatus = engine.PersonalGoal is not null;
                    continue;
                }
                if (wish.Length > GameEngine.LongestGoal)
                {
                    Console.WriteLine(l.Pick($"But trop long ({GameEngine.LongestGoal} caractères au plus).", $"Goal too long ({GameEngine.LongestGoal} characters at most).") + Environment.NewLine);
                    showStatus = false;
                    continue;
                }
                if (!await StepAsync(() => engine.SetGoalAsync(wish), l))
                {
                    if (playerInputs is not null)
                        return 1;
                    session = repository.Find(session.Id);
                    engine = new GameEngine(session, rules, models, engineOptions);
                    continue;
                }
                repository.Save(session, before);
                continue;
            }
            // "2" sends the second proposal (what was left for later, then the GM's suggestions).
            if (engine.AwaitsPlayer && int.TryParse(input, out int choice) && Choices(session) is { } choices
                && choice >= 1 && choice <= choices.Count)
            {
                input = choices[choice - 1];
                Console.WriteLine($"> {input}");
            }
            if (TextKeys.Normalize(input) is "choix" or "choices")
            {
                // The character's pending choices (a new level): the same questions as the character creation.
                if (engine.Character.PendingChoices is not { } pending)
                    Console.WriteLine(l.Pick("Aucun choix à faire.", "No choice to make.") + Environment.NewLine);
                else
                {
                    TextReader reader = playerInputs is null ? Console.In : new QueueReader(playerInputs);
                    var answers = new ConsoleCreationWizard(reader, Console.Out, l).Run(pending.Next);
                    Console.WriteLine();
                    Print(engine.Choose(answers), l);
                    repository.Save(session, before);
                }
                showStatus = false;
                continue;
            }
            if (input.StartsWith('/') && engine.Encounter is null && !IsKnownCommand(input))
            {
                // "/équiper épée longue", "/unequip shield": a command on the character, without the GM.
                try
                {
                    Print(engine.CharacterCommand(input[1..]), l);
                    repository.Save(session, before);
                }
                catch (LocalizedException ex)
                {
                    Console.WriteLine(ex.Text[l]);
                    Command("/help", engine, l);
                }
                showStatus = false;
                continue;
            }
            if (input.StartsWith('/') && TextKeys.Normalize(input.TrimStart('/').Split(' ')[0]) is "point" or "points" or "branche" or "branch")
            {
                SavePoints(input.TrimStart('/').Split(' ', StringSplitOptions.RemoveEmptyEntries), session, repository, l);
                Console.WriteLine();
                showStatus = false;
                continue;
            }
            if (input.StartsWith('/'))
            {
                Command(input, engine, l);
                // A companion's tactics may have changed.
                repository.Save(session, before);
                showStatus = false;
                continue;
            }

            if (engine.Encounter is not null)
            {
                if (!await StepAsync(() => engine.ActAsync(input), l))
                {
                    if (playerInputs is not null)
                        return 1;
                    session = repository.Find(session.Id);
                    engine = new GameEngine(session, rules, models, engineOptions);
                    continue;
                }
                // Invalid commands and help change nothing: no need to show the status again.
                showStatus = session.Log.Count > before.Events;
                repository.Save(session, before);
                continue;
            }

            if (await FailureAsync(() => engine.PlayAsync(input), l) is { } failure)
            {
                if (playerInputs is not null)
                    return 1;
                // Model error (server down, timeout…): reload the last save and let the player try again.
                session = repository.Find(session.Id);
                engine = new GameEngine(session, rules, models, engineOptions);
                // An input the model declined is never offered again: sending it back would be declined again.
                if (failure.Failure == LlmFailure.Refused)
                {
                    engine.RecordRefusedInput(input);
                    repository.Save(session);
                }
                continue;
            }
            repository.Save(session, before);
        }

        repository.Save(session);
        Console.WriteLine(l.Pick($"Partie sauvegardée : {session.Id}. Reprendre : rpg play continue {session.Id}", $"Game saved: {session.Id}. Resume: rpg play continue {session.Id}"));
        return 0;
    }

    /// <summary>Runs an engine call and prints its outputs. Returns false if the model failed.</summary>
    private static async Task<bool> StepAsync(Func<Task<TurnOutcome>> step, Language l) =>
        await FailureAsync(step, l) is null;

    /// <summary>Runs an engine call and prints its outputs. Returns the model's failure, or null when the call went through.</summary>
    private static async Task<LlmException?> FailureAsync(Func<Task<TurnOutcome>> step, Language l)
    {
        bool interactive = !Console.IsOutputRedirected;
        if (interactive)
            Console.Write(l.Pick("(le MJ réfléchit…)", "(the GM is thinking…)"));
        TurnOutcome outcome;
        try
        {
            outcome = await step();
        }
        catch (LlmException ex)
        {
            Console.Error.WriteLine(l.Pick("Erreur du modèle : ", "Model error: ") + LlmErrors.Explain(ex)[l]);
            return ex;
        }
        finally
        {
            if (interactive)
                ClearLine();
        }

        static void ClearLine() => Console.Write("\r" + new string(' ', Math.Max(0, Console.WindowWidth - 1)) + "\r");

        Print(outcome, l);
        return null;
    }

    /// <summary>Prints a turn's outputs, the character's pending choices, then what the player may pick by number.</summary>
    internal static void Print(TurnOutcome outcome, Language l)
    {
        foreach (var output in outcome.Outputs)
        {
            switch (output.Kind)
            {
                case GameOutputKind.Narration:
                    Console.WriteLine(Wrap(output.Text[l]));
                    Console.WriteLine();
                    break;
                case GameOutputKind.Roll:
                    Console.WriteLine($"  » {output.Text[l]}");
                    break;
                case GameOutputKind.Note:
                    Console.WriteLine($"  • {output.Text[l]}");
                    break;
                case GameOutputKind.Warning:
                    Console.WriteLine($"  ! {output.Text[l]}");
                    break;
                case GameOutputKind.Encounter:
                    Console.WriteLine($"  │ {output.Text[l]}");
                    break;
            }
        }
        if (outcome.Outputs.Count > 0 && outcome.Outputs[^1].Kind != GameOutputKind.Narration)
            Console.WriteLine();
        if (outcome.Choices.Count > 0)
        {
            Console.WriteLine(l.Pick("Propositions (tapez le numéro) :", "Proposals (type the number):"));
            for (int i = 0; i < outcome.Choices.Count; i++)
                Console.WriteLine($"  {i + 1}. {outcome.Choices[i]}");
            Console.WriteLine();
        }
    }

    /// <summary>What the engine offers to move a stalled scene on (<see cref="GameEngine.ProgressOptions"/>), apart from the GM's proposals.</summary>
    private static void PrintProgressOptions(GameEngine engine, Language l)
    {
        if (engine.ProgressOptions is not { Count: > 0 } options)
            return;
        if (engine.PersonalGoal is { Goal: { } goal } brief)
        {
            Console.WriteLine(l.Pick($"🎯 Votre but à confirmer : {brief.Title}", $"🎯 Your goal to confirm: {brief.Title}"));
            if (goal.FirstStep)
                Console.WriteLine(l.Pick($"  Une première étape seulement vers : {goal.Wish}", $"  Only a first step towards: {goal.Wish}"));
            Console.WriteLine(Wrap(brief.Objective));
            Console.WriteLine(Wrap(l.Pick("Première piste : ", "First lead: ") + goal.Lead));
            if (goal.Assumes.Count > 0)
                Console.WriteLine(l.Pick("Ce que la quête suppose de votre personnage :", "What the quest assumes about your character:"));
            foreach (var assumed in goal.Assumes)
                Console.WriteLine(Wrap("- " + assumed));
            Console.WriteLine(Wrap(l.Pick("Ce qui se passe vraiment reste caché. Personne ne paie ce but ; il rapporte l'expérience d'une quête. Pour le corriger : /but <ce qui change>.",
                "What is really going on stays hidden. Nobody pays for this goal; it earns the experience of a quest. To correct it: /goal <what changes>.")));
        }
        Console.WriteLine(options.Any(o => o.Id.StartsWith("quest:", StringComparison.Ordinal))
            ? l.Pick("⚙ Moteur — quêtes à prendre ici ; « /avancer <n> » pour l'accepter (ou dites-le au MJ) :", "⚙ Engine — quests to take here; \"/advance <n>\" to accept one (or tell the GM):")
            : engine.InTown
            ? l.Pick("⚙ Moteur — en ville ; « /avancer <n> » pour partir (ou dites-le au MJ) :", "⚙ Engine — in town; \"/advance <n>\" to set off (or tell the GM):")
            : options.All(o => o.GivesUp)
            ? l.Pick("⚙ Moteur — à tout moment, avec « /avancer <n> » :", "⚙ Engine — at any time, with \"/advance <n>\":")
            : l.Pick("⚙ Moteur — la scène s'éternise ; « /avancer <n> » pour faire avancer l'histoire :",
                "⚙ Engine — the scene drags on; \"/advance <n>\" to move the story on:"));
        for (int i = 0; i < options.Count; i++)
            Console.WriteLine($"  /{l.Pick("avancer", "advance")} {i + 1} : {options[i].Label[l]}" + (options[i].Hint is { } hint ? $" ({hint[l]})" : ""));
        Console.WriteLine();
    }

    /// <summary>The scripted player inputs, read line by line (answers to the pending choices in a scripted run).</summary>
    private sealed class QueueReader(Queue<string> lines) : TextReader
    {
        public override string? ReadLine() => lines.TryDequeue(out var line) ? line : null;
    }

    /// <summary>What the player may pick by number: what the GM left for later, then its suggestions.</summary>
    private static List<string> Choices(GameSession session) => [.. session.Remaining, .. session.Suggestions];

    private static bool IsKnownCommand(string input) =>
        TextKeys.Normalize(input) is "fiche" or "sheet" or "monde" or "world" or "aide" or "help" or "groupe" or "party" or "annuler" or "undo"
        || TextKeys.Words(input).FirstOrDefault() is "tactique" or "tactics" or "options" or "option" or "memoire" or "memory" or "point" or "points" or "branche" or "branch"
            or "journal" or "note" or "notes" or "carte" or "map";

    private static void Command(string input, GameEngine engine, Language l)
    {
        var words = input.TrimStart('/').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > 0 && TextKeys.Normalize(words[0]) is "tactique" or "tactics")
        {
            Tactics(words[1..], engine, l);
            Console.WriteLine();
            return;
        }
        if (words.Length > 0 && TextKeys.Normalize(words[0]) is "memoire" or "memory")
        {
            Memory(words[1..], engine, l);
            Console.WriteLine();
            return;
        }
        if (words.Length > 0 && TextKeys.Normalize(words[0]) is "journal" or "note" or "notes" or "carte" or "map")
        {
            Journal(TextKeys.Normalize(words[0]), words[1..], engine.Session, l);
            Console.WriteLine();
            return;
        }
        if (words.Length > 0 && TextKeys.Normalize(words[0]) is "options" or "option")
        {
            Options(words[1..], engine, l);
            Console.WriteLine();
            return;
        }
        switch (TextKeys.Normalize(input))
        {
            case "groupe" or "party":
                foreach (var companion in engine.Companions)
                {
                    Console.WriteLine(companion.Character.Describe()[l]);
                    var tactics = engine.Rules.CompanionTactics.FirstOrDefault(t => t.Id == (companion.Tactics ?? engine.Rules.CompanionTactics.FirstOrDefault()?.Id));
                    Console.WriteLine(l.Pick("Tactique : ", "Tactics: ") + (tactics?.Name[l] ?? companion.Tactics ?? "—"));
                    Console.WriteLine();
                }
                if (engine.Companions.Count > 0 && engine.Rules.Trade is not null)
                    Console.WriteLine(l.Pick($"Boutiques et auberges sont payées par la bourse de {engine.Character.Name}.", $"Shops and inns are paid from {engine.Character.Name}'s purse."));
                Console.WriteLine(engine.PartyRules.Describe()[l]);
                break;
            case "fiche" or "sheet":
                Console.WriteLine(engine.Character.Describe()[l]);
                break;
            case "glossaire" or "glossary":
                Console.Write(DescribeGlossary(Rpg.Game.World.CampaignGlossary.Of(engine.Session.World), l));
                break;
            // "/world gm": all the GM knows, secrets included, to test a game.
            case "monde" or "world" when TextKeys.Words(input).Skip(1).FirstOrDefault() is "mj" or "gm":
                Console.Write(GmPrompts.DescribeWorld(engine.Session.World, l));
                break;
            case "monde" or "world":
                Console.Write(DescribeKnown(engine.Session, l));
                if (engine.Adventure is { } adventure && engine.Session.Adventure is { } progress)
                {
                    if (engine.Session.Setting?.CampaignPosition(adventure.Id) is { Count: > 1 } position)
                        Console.Write(l.Pick($"Campagne : aventure {position.Number} sur {position.Count}. ", $"Campaign: adventure {position.Number} of {position.Count}. "));
                    Console.WriteLine(Progress(adventure, progress)[l]);
                }
                break;
            default:
                Console.WriteLine(l.Pick(
                    "/fiche : fiche du personnage ; /groupe : fiches des compagnons et ce qui vaut pour le groupe ; /tactique <compagnon> <tactique> : comment un compagnon combat ; /monde : lieux, PNJ, quêtes et faits ; /glossaire : les lieux et PNJ que votre personnage connaît ; /journal : quêtes et récit ; /notes, /note <texte>, /note <n> [texte] : vos notes (le MJ ne les lit pas) ; /carte : les lieux connus et leurs chemins ; /voyager : les voyages possibles d'ici, /voyager <n> : partir ; /équiper <objet>, /déséquiper <objet> : armes en main, armure, bouclier, objets portés (hors combat ; en combat : dégainer <arme>) ; /utiliser <objet> : boire une potion, un antidote, enduire son arme de poison (en combat : boire <potion>, jeter <fiole> <adversaire>) ; choix : choix en attente du personnage (nouveau niveau) ; /annuler : annule le dernier tour (état, dés et mémoire comme avant, 10 tours au plus ; pas en mode fer) ; /autre : le MJ raconte de nouveau sa dernière narration ; /x (option x-card) : carte X, le MJ réécrit sa dernière narration sans ce qui vous a gêné ; /avancer <n> : quand une scène s'éternise, le moteur fait avancer l'histoire (combat prévu, sortie, conclusion) ; /but <texte> : fixer un but à votre personnage en partie libre (« /but retrouver mon frère »), ou corriger celui qui vous est montré ; /options, /option <id> <valeur> : outils de jeu solo, désactivés par défaut ; ? <question> (option oracle) : l'oracle répond à une question fermée par oui ou non aux dés, et le MJ raconte avec cette réponse (?+ probable, ?++ très probable, ?- improbable, ?-- très improbable, ?= incertain ; ? seul : le MJ estime avec l'option gm-likelihood) ; /quitter : sauvegarder et quitter. Tout autre texte est une action ou une réplique de votre personnage.",
                    "/sheet: character sheet; /party: the companions' sheets and what holds for the party; /tactics <companion> <tactics>: how a companion fights; /world: places, NPCs, quests and facts; /glossary: the places and NPCs your character knows of; /journal: quests and the story so far; /notes, /note <text>, /note <n> [text]: your notes (the GM does not read them); /map: the known places and their ways; /travel: the journeys possible from here, /travel <n>: set out; /equip <item>, /unequip <item>: weapons in hand, armor, shield, worn items (out of fights; in a fight: draw <weapon>); /use <item>: drink a potion, Antitoxin, coat your weapon with poison (in a fight: drink <potion>, throw <flask> <enemy>); choices: the character's pending choices (new level); /undo: undoes the last turn (state, dice and memory as before, 10 turns at most; not in iron mode); /another: the GM tells its last narration again; /x (x-card option): X card, the GM rewrites its last narration without what bothered you; /advance <n>: when a scene drags on, the engine moves the story on (planned fight, exit, conclusion); /goal <text>: set your character a goal in free play (\"/goal find my brother\"), or correct the one you are shown; /options, /option <id> <value>: solo play tools, off by default; ? <question> (oracle option): the oracle answers a closed question yes or no with the dice, and the GM narrates with that answer (?+ likely, ?++ very likely, ?- unlikely, ?-- very unlikely, ?= uncertain; a plain ?: judged by the GM with the gm-likelihood option); /quit: save and quit. Any other text is an action or a line of your character."));
                break;
        }
        Console.WriteLine();
    }

    /// <summary>
    /// "/journal": quests and the story so far; "/notes": the player's notes; "/note &lt;text&gt;" adds one, "/note &lt;n&gt; &lt;text&gt;"
    /// replaces note n, "/note &lt;n&gt;" removes it; "/carte": the known places and the ways between them.
    /// </summary>
    private static void Journal(string command, string[] rest, GameSession session, Language l)
    {
        try
        {
            switch (command)
            {
                case "note" when rest.Length > 0:
                    int? index = int.TryParse(rest[0], out var n) ? n - 1 : null;
                    var text = string.Join(' ', index is null ? rest : rest[1..]);
                    var notes = PlayerKnowledge.WriteNote(session, index, text);
                    Console.WriteLine(l.Pick($"{notes.Count} note(s).", $"{notes.Count} note(s)."));
                    break;
                case "note" or "notes":
                    var all = session.Story.Notes;
                    if (all.Count == 0)
                        Console.WriteLine(l.Pick("Aucune note. /note <texte> en ajoute une (le MJ ne les lit pas).", "No note. /note <text> adds one (the GM does not read them)."));
                    for (int i = 0; i < all.Count; i++)
                        Console.WriteLine($"{i + 1}. [{Rpg.Game.World.GameTime.Describe(all[i].Time)[l]}] {all[i].Text}");
                    break;
                case "carte" or "map":
                    var map = PlayerKnowledge.Map(session);
                    var names = map.Places.ToDictionary(p => p.Id, p => p.Name);
                    Console.WriteLine(l.Pick("Carte des lieux connus", "Map of the known places"));
                    foreach (var place in map.Places)
                    {
                        var ways = map.Ways.Where(w => w.From == place.Id || w.To == place.Id)
                            .Select(w => names[w.From == place.Id ? w.To : w.From] + (w.Travel is { } travel ? $" ({travel})" : "")).ToList();
                        var marks = (place.Here ? " *" : "") + (place.Visited ? "" : l.Pick(" (connu de nom)", " (heard of)"));
                        Console.WriteLine($"- {place.Name}{marks}" + (place.Within is { } within ? l.Pick($" — dans {names[within]}", $" — in {names[within]}") : "")
                            + (ways.Count > 0 ? " → " + string.Join(", ", ways) : ""));
                    }
                    break;
                default:
                    var journal = PlayerKnowledge.Journal(session);
                    Console.Write(DescribeSituation(journal.Situation, l));
                    Console.WriteLine(l.Pick("Quêtes :", "Quests:") + (journal.Quests.Count == 0 ? l.Pick(" aucune", " none") : ""));
                    foreach (var quest in journal.Quests)
                    {
                        Console.WriteLine($"- {quest.Title} ({WorldActions.Label(quest.Status)[l]})");
                        foreach (var task in quest.Tasks)
                            Console.WriteLine($"    {TaskLine(task, l)}");
                        foreach (var note in quest.Notes.Concat(quest.Facts))
                            Console.WriteLine($"    • {note}");
                    }
                    Console.WriteLine();
                    if (journal.Chronicle is { } chronicle)
                        Console.WriteLine(l.Pick($"Chapitres 1 à {journal.ChronicledChapters} : ", $"Chapters 1 to {journal.ChronicledChapters}: ") + chronicle);
                    foreach (var chapter in journal.Chapters.Where(c => c.Number > journal.ChronicledChapters))
                    {
                        Console.WriteLine(l.Pick($"Chapitre {chapter.Number}", $"Chapter {chapter.Number}") + (chapter.Title is { Length: > 0 } t ? $" — {t}" : "")
                            + (chapter.Summary is { } summary ? l.Pick(" : ", ": ") + summary : ""));
                        if (chapter.Summary is not null)
                            continue;
                        if (chapter.Digest is { } digest)
                            Console.WriteLine("  " + digest);
                        foreach (var scene in chapter.Scenes.Skip(chapter.Digest is null ? 0 : chapter.DigestedScenes).Where(s => s.Summary is not null))
                            Console.WriteLine($"  {l.Pick("Scène", "Scene")} {scene.Number}{(scene.Title is { Length: > 0 } st ? $" — {st}" : "")}{l.Pick(" : ", ": ")}{scene.Summary}");
                    }
                    break;
            }
        }
        catch (LocalizedException ex)
        {
            Console.WriteLine(ex.Text[l]);
        }
    }

    private static string TaskLine(JournalTask task, Language l) => $"{(task.State == TaskState.Open ? "[ ]" : task.State == TaskState.Done ? "[x]" : "[-]")} {task.Title} ({task.StateLabel[l]})";

    /// <summary>What the player knows of the world (<see cref="PlayerKnowledge"/>): when it is, the places and NPCs of the glossary, the quests.</summary>
    private static string DescribeKnown(GameSession session, Language l)
    {
        var journal = PlayerKnowledge.Journal(session);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(l.Pick("Date : ", "Time: ") + Rpg.Game.World.GameTime.Describe(journal.Time)[l]);
        sb.Append(DescribeGlossary(journal.Glossary, l));
        sb.AppendLine(l.Pick("Quêtes :", "Quests:") + (journal.Quests.Count == 0 ? l.Pick(" aucune", " none") : ""));
        foreach (var quest in journal.Quests)
        {
            sb.AppendLine($"- {quest.Title} ({WorldActions.Label(quest.Status)[l]})");
            foreach (var task in quest.Tasks)
                sb.AppendLine($"    {TaskLine(task, l)}");
            foreach (var line in quest.Notes.Concat(quest.Facts))
                sb.AppendLine($"    • {line}");
        }
        return sb.ToString();
    }

    /// <summary>Where the hero stands in the world: goals, deadlines, standings, reputations, rumors; empty when there is nothing to say.</summary>
    private static string DescribeSituation(PlayerSituation situation, Language l)
    {
        var sb = new System.Text.StringBuilder();
        void List(LocalizedText title, IEnumerable<string> lines)
        {
            var all = lines.ToList();
            if (all.Count == 0)
                return;
            sb.AppendLine(title[l]);
            foreach (var line in all)
                sb.AppendLine($"- {line}");
        }
        var colon = l.Pick(" : ", ": ");
        List(new("Buts de la campagne :", "Goals of the campaign:"), situation.Goals.Select(g => $"{g.Title} ({(g.Final ? l.Pick("but final, ", "final goal, ") : "")}{g.StatusLabel[l]}){colon}{g.Summary}"));
        List(new("À faire à temps :", "To be done in time:"), situation.Deadlines.Select(d => $"{d.Quest}{colon}{AdventureActions.Deadline(d.Due)[l]}"));
        List(new("Ce que l'on sait de vous :", "What you are known for:"), situation.Standings.Select(s => $"{s.Name}{colon}{s.Level} ({s.Value}/{s.Max})"));
        List(new("Réputation :", "Reputation:"), situation.Reputations.Select(r => $"{r.Faction}{colon}{Rpg.Game.World.Threat.ReputationLabel(r.Value)[l]}"));
        List(new("Rumeurs de menaces :", "Rumors of threats:"), situation.Rumors);
        return sb.ToString();
    }

    /// <summary>"/glossaire": the places and NPCs the character knows of, as the player may see them.</summary>
    private static string DescribeGlossary(Rpg.Game.World.CampaignGlossary glossary, Language l)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(l.Pick("Glossaire de campagne", "Campaign glossary"));
        sb.AppendLine(l.Pick("Lieux :", "Places:") + (glossary.Places.Count == 0 ? l.Pick(" aucun", " none") : ""));
        foreach (var place in glossary.Places)
        {
            var tags = new[]
            {
                place.Here ? l.Pick("ici", "here") : place.Visited ? null : l.Pick("connu de nom", "heard of"),
                place.Destroyed ? l.Pick("détruit", "destroyed") : null,
                place.Within is { } within ? l.Pick($"dans : {within}", $"in: {within}") : null,
            }.OfType<string>().ToList();
            sb.AppendLine($"- {place.Name}" + (tags.Count > 0 ? $" ({string.Join(", ", tags)})" : "") + $" : {place.Description}");
            if (place.Ways.Count > 0)
                sb.AppendLine(l.Pick("    Accès : ", "    Ways: ") + string.Join(", ", place.Ways.Select(w => w.Travel is null ? w.Place : $"{w.Place} ({w.Travel})")));
            foreach (var fact in place.Facts)
                sb.AppendLine($"    • {fact}");
        }
        sb.AppendLine(l.Pick("PNJ :", "NPCs:") + (glossary.Npcs.Count == 0 ? l.Pick(" aucun", " none") : ""));
        foreach (var npc in glossary.Npcs)
        {
            var tags = new[]
            {
                npc.Met ? null : l.Pick("connu de nom", "heard of"),
                npc.Status != Rpg.Game.World.NpcStatus.Alive ? WorldActions.Label(npc.Status)[l]
                    : npc.Companion ? l.Pick("compagnon", "companion")
                    : npc.WithCharacter ? l.Pick("vous accompagne", "goes along with you")
                    : npc.Attitude is { } attitude ? WorldActions.Label(attitude)[l] : null,
                npc.SeenAt is { } seen ? l.Pick($"vu à : {seen}", $"last seen: {seen}") : null,
            }.OfType<string>().ToList();
            sb.AppendLine($"- {npc.Name}" + (tags.Count > 0 ? $" ({string.Join(", ", tags)})" : "") + $" : {npc.Description}");
            foreach (var told in npc.Told)
                sb.AppendLine(l.Pick($"    « {told} »", $"    \"{told}\""));
            foreach (var fact in npc.Facts)
                sb.AppendLine($"    • {fact}");
        }
        return sb.ToString();
    }

    /// <summary>"/points", "/point &lt;name&gt;", "/branche [n] &lt;title&gt;" (option branches): save points and branches.</summary>
    private static void SavePoints(string[] words, GameSession session, GameRepository repository, Language l)
    {
        try
        {
            var command = TextKeys.Normalize(words[0]);
            var rest = words[1..];
            if (command is "point" && rest.Length > 0)
            {
                var point = repository.MakeSavePoint(session, string.Join(' ', rest));
                Console.WriteLine(l.Pick($"Point de sauvegarde {point.Number} : « {point.Name} ».", $"Save point {point.Number}: \"{point.Name}\"."));
            }
            else if (command is "branche" or "branch" && rest.Length > 0)
            {
                // "/branche 3 Le pont" goes on from point 3; "/branche Le pont" from now.
                int? number = rest.Length > 1 && int.TryParse(rest[0], out int n) ? n : null;
                var branch = repository.Branch(session, string.Join(' ', number is null ? rest : rest[1..]), number);
                Console.WriteLine(l.Pick($"Nouvelle partie « {branch.Title} » : rpg play continue {branch.Id}", $"New game \"{branch.Title}\": rpg play continue {branch.Id}"));
            }
            else
            {
                var points = repository.SavePoints(session.Id);
                if (points.Count == 0)
                    Console.WriteLine(l.Pick("Aucun point de sauvegarde.", "No save point."));
                foreach (var point in points)
                    Console.WriteLine($"{point.Number}. {point.Name} — " + l.Pick($"tour {point.Turn}", $"turn {point.Turn}") + (point.Location is { } place ? $", {place}" : ""));
                Console.WriteLine(l.Pick("/point <nom> : nouveau point ; /branche [n] <titre> : nouvelle partie depuis maintenant ou le point n.",
                    "/point <name>: new point; /branch [n] <title>: new game from now or from point n."));
            }
        }
        catch (LocalizedException ex)
        {
            Console.WriteLine(ex.Text[l]);
        }
    }

    /// <summary>
    /// "/memoire": what the GM remembers, numbered (option memory-editing); "/memoire &lt;n&gt; &lt;text&gt;" rewrites entry n, "/memoire &lt;n&gt; -"
    /// forgets a fact or a note.
    /// </summary>
    private static void Memory(string[] words, GameEngine engine, Language l)
    {
        try
        {
            var memory = engine.Memory();
            if (words.Length == 0)
            {
                if (memory.Count == 0)
                    Console.WriteLine(l.Pick("Le MJ ne retient encore rien de cette partie.", "The GM remembers nothing of this game yet."));
                for (int i = 0; i < memory.Count; i++)
                    Console.WriteLine($"{i + 1}. [{memory[i].Label}] {memory[i].Text}");
                Console.WriteLine(l.Pick("/memoire <n> <texte> corrige, /memoire <n> - oublie un fait ou une note.", "/memory <n> <text> corrects, /memory <n> - forgets a fact or a note."));
                return;
            }
            if (!int.TryParse(words[0], out int number) || number < 1 || number > memory.Count || words.Length < 2)
            {
                Console.WriteLine(l.Pick($"Usage : /memoire <1 à {memory.Count}> <texte | ->", $"Usage: /memory <1 to {memory.Count}> <text | ->"));
                return;
            }
            var text = string.Join(' ', words[1..]);
            var note = engine.CorrectMemory(memory[number - 1].Id, text == "-" ? null : text);
            Console.WriteLine(note == LocalizedText.Empty ? l.Pick("Rien n'a changé.", "Nothing changed.") : note[l]);
        }
        catch (LocalizedException ex)
        {
            Console.WriteLine(ex.Text[l]);
        }
    }

    /// <summary>
    /// "/options": the game's options and their values; "/option &lt;id&gt; &lt;value&gt;" sets one (on/off, a choice, a text: the rest
    /// of the line; "-" empties a text). "/option adult on --i-am-adult" attests the player's majority.
    /// </summary>
    private static void Options(string[] arguments, GameEngine engine, Language l)
    {
        if (arguments.Length >= 2)
        {
            bool attested = arguments.Contains("--i-am-adult");
            var value = string.Join(' ', arguments.Skip(1).Where(a => a != "--i-am-adult"));
            try
            {
                var note = engine.SetOption(arguments[0], value == "-" ? "" : value, attested);
                Console.WriteLine(note == LocalizedText.Empty ? l.Pick("Rien ne change.", "Nothing changes.") : note[l]);
            }
            catch (LocalizedException ex)
            {
                Console.WriteLine(ex.Text[l]);
            }
            return;
        }
        foreach (var group in GameOptions.For(engine.Rules).GroupBy(o => o.Group[l]))
        {
            Console.WriteLine(group.Key);
            foreach (var option in group)
            {
                var values = option.Kind == GameOptionKind.Text ? l.Pick("texte", "text") : string.Join("|", option.Choices.Select(c => c.Id));
                var current = option.IsOn(engine.Session.Options) ? option.ValueName(engine.Session.Options, l) : l.Pick("désactivée", "off");
                Console.WriteLine($"  {option.Id} ({values}) : {current} — {option.Name[l]}. {option.Description[l]}");
            }
        }
        Console.WriteLine(l.Pick("/option <id> <valeur> pour en changer une.", "/option <id> <value> to change one."));
    }

    /// <summary>The options of a new game from the command line: --options a,b=c, --lines "…", --veils "…", --i-am-adult.</summary>
    internal static GameOptions NewGameOptions(CliArgs cli) => GameOptions.With([
        .. (cli.Get("options") ?? "").Split(','),
        .. cli.Get("lines") is { } lines ? [$"{GameOptions.LinesId}={lines}"] : Array.Empty<string>(),
        .. cli.Get("veils") is { } veils ? [$"{GameOptions.VeilsId}={veils}"] : Array.Empty<string>()],
        cli.HasFlag("i-am-adult"));

    /// <summary>"/tactique Mira guérisseur": sets a companion's tactics (a preset id or name); without arguments, lists them.</summary>
    private static void Tactics(string[] arguments, GameEngine engine, Language l)
    {
        var presets = engine.Rules.CompanionTactics;
        if (engine.Companions.Count == 0 || presets.Count == 0)
        {
            Console.WriteLine(l.Pick("Pas de compagnon dans cette partie.", "No companion in this game."));
            return;
        }
        var companion = arguments.Length == 0 ? null : engine.Party.Find(arguments[0]) is { IsHero: false } found ? found : null;
        var wanted = string.Join(' ', arguments.Skip(1));
        var preset = presets.FirstOrDefault(t => TextKeys.Normalize(t.Id) == TextKeys.Normalize(wanted) || TextKeys.Normalize(t.Name[l]) == TextKeys.Normalize(wanted));
        if (companion is null || preset is null)
        {
            Console.WriteLine(l.Pick("Usage : /tactique <compagnon> <tactique>. Compagnons : ", "Usage: /tactics <companion> <tactics>. Companions: ")
                + string.Join(", ", engine.Companions.Select(c => c.Name)) + ".");
            foreach (var option in presets)
                Console.WriteLine($"  {option.Id} — {option.Name[l]} : {option.Description[l]}");
            return;
        }
        try
        {
            engine.SetCompanionTactics(companion.Id, preset.Id);
            Console.WriteLine(l.Pick($"{companion.Name} : tactique « {preset.Name[l]} » (à partir du prochain combat).", $"{companion.Name}: tactics \"{preset.Name[l]}\" (from the next fight)."));
        }
        catch (LocalizedException ex)
        {
            Console.WriteLine(ex.Text[l]);
        }
    }

    /// <summary>"Aventure : « Titre », scène 2 sur 5" (or completed). Upcoming scene titles are not shown: they are spoilers.</summary>
    private static LocalizedText Progress(Adventure adventure, AdventureProgress progress) => LocalizedText.Create(l => progress.Completed
        ? l.Pick($"Aventure : « {adventure.Title[l]} », terminée", $"Adventure: \"{adventure.Title[l]}\", completed")
        : l.Pick($"Aventure : « {adventure.Title[l]} », scène {progress.Visited.Count} sur {adventure.Scenes.Count}",
            $"Adventure: \"{adventure.Title[l]}\", scene {progress.Visited.Count} of {adventure.Scenes.Count}"));

    private static bool IsQuit(string input) => TextKeys.Normalize(input) is "quitter" or "quit" or "q" or "exit";

    /// <summary>Wraps long paragraphs to the console width for readability.</summary>
    internal static string Wrap(string text)
    {
        int width = Console.IsOutputRedirected ? 100 : Math.Clamp(Console.WindowWidth - 1, 40, 120);
        var lines = new List<string>();
        foreach (var paragraph in text.Replace("\r", "").Split('\n'))
        {
            var line = "";
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.Length > 0 && line.Length + 1 + word.Length > width)
                {
                    lines.Add(line);
                    line = word;
                }
                else
                {
                    line = line.Length == 0 ? word : line + " " + word;
                }
            }
            lines.Add(line);
        }
        return string.Join('\n', lines);
    }
}
