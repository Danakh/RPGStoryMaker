using Rpg.Cli.Abstractions;
using Rpg.Game.Adventures;
using Rpg.Game.Settings;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Cli.Commands;

/// <summary>
/// rpg simulate &lt;adventure|all&gt; [--classes fighter,wizard|all] [--characters Thorin,Pip] [--level N] [--seeds N] [--seed first]
/// [--companions auto|Mira,Pip:fighter] [--allies] [--scene-light] [--map [theme]] [--log]: the planned fights of an adventure played automatically many times by each class
/// (its pregenerated character raised to the adventure's level, <see cref="Builds"/>) — win rate and Hit Points left. No model.
/// </summary>
public static class SimulateCommands
{
    public const int DefaultRuns = 200;

    public static int Run(CliContext context) => Run(context, Console.Out);

    public static int Run(CliContext context, TextWriter output)
    {
        var (cli, language) = (context.Args, context.Language);
        var catalog = Srd521System.Instance.Catalog;
        var repository = new CharacterRepository(context.Store);
        var library = new SettingLibrary(Srd521GameRules.Instance, context.Store);
        var target = cli.Positional.ElementAtOrDefault(1)
            ?? throw new LocalizedException("Aventure manquante : rpg simulate <aventure|all>.", "Missing adventure: rpg simulate <adventure|all>.");
        IReadOnlyList<Adventure> adventures = target.Equals("all", StringComparison.OrdinalIgnoreCase) ? library.Adventures : [library.FindAdventure(target)];
        int runs = Math.Clamp(cli.GetInt("seeds", DefaultRuns), 1, 100_000);
        ulong first = cli.GetULong("seed") ?? 1;
        int? level = cli.Get("level") is null ? null : Math.Clamp(cli.GetInt("level", 1), 1, Advancement.ExperienceThresholds.Count);

        // Who fights: the player's characters named by --characters, else the pregenerated character of each class.
        var heroes = new List<CharacterSheet>();
        if (cli.Get("characters") is { } names)
            heroes.AddRange(Split(names).Select(repository.Find));
        else
        {
            var classes = cli.Get("classes") is { } list && !list.Equals("all", StringComparison.OrdinalIgnoreCase) ? Split(list) : [.. catalog.Classes.Keys];
            foreach (var id in classes)
            {
                var @class = catalog.Classes.Values.FirstOrDefault(c => c.Id.Equals(id, StringComparison.OrdinalIgnoreCase)
                        || Text.RulesText.Normalize(c.Name.French) == Text.RulesText.Normalize(id) || Text.RulesText.Normalize(c.Name.English) == Text.RulesText.Normalize(id))
                    ?? throw new LocalizedException($"Classe inconnue : « {id} ».", $"Unknown class: \"{id}\".");
                heroes.Add(Pregenerated.OfClass(@class.Id)
                    ?? throw new LocalizedException($"Aucun personnage prétiré pour la classe {@class.Name.French}.", $"No pregenerated character for the {@class.Name.English} class."));
            }
        }
        var companionsOption = cli.Get("companions");
        bool allies = cli.HasFlag("allies"), sceneLight = cli.HasFlag("scene-light");
        // --map [theme]: on the maps of the content, else drawn at random, of each kind in turn; with a theme, all drawn, of this kind.
        IReadOnlyList<string>? maps = null;
        if (cli.Get("map") is { } theme)
            maps = Rpg.Tactics.MapThemes.All.Contains(theme) ? [theme]
                : throw new LocalizedException($"--map : {string.Join(", ", Rpg.Tactics.MapThemes.All)}.", $"--map: {string.Join(", ", Rpg.Tactics.MapThemes.All)}.");
        else if (cli.HasFlag("map"))
            maps = [];

        foreach (var written in adventures)
        {
            var adventure = written.World is { } world ? written.Bind(new(library.FindWorld(world), null)) : written;
            int at = level ?? Math.Clamp(adventure.Level, 1, Advancement.ExperienceThresholds.Count);
            output.WriteLine(language.Pick(
                $"## {adventure.Title[language]} ({adventure.Id}) — niveau {at}, {runs} combats par case",
                $"## {adventure.Title[language]} ({adventure.Id}) — level {at}, {runs} fights per cell"));
            var results = new List<(CharacterSheet Hero, IReadOnlyList<SimulatedFight> Fights)>();
            foreach (var hero in heroes)
            {
                var raised = Builds.AtLevel(hero, at, catalog);
                var companions = Companions(companionsOption, raised, repository, at);
                // --log: the fights of the first seed, line by line, instead of the table.
                if (cli.HasFlag("log"))
                {
                    foreach (var (scene, encounter) in adventure.Scenes.SelectMany(s => s.Encounters.Select(e => (s, e))))
                    {
                        output.WriteLine($"### {raised.Name} — {scene.Id} : {encounter.Label[language]}");
                        foreach (var line in FightSimulation.Log(catalog, raised, companions, adventure, scene, encounter, first, allies, sceneLight, maps))
                            output.WriteLine(line[language]);
                        output.WriteLine();
                    }
                    continue;
                }
                results.Add((raised, FightSimulation.Run(catalog, raised, companions, adventure, runs, first, allies, sceneLight, maps)));
            }
            if (results.Count == 0 || results[0].Fights.Count == 0)
            {
                output.WriteLine(language.Pick("(aucun combat prévu)", "(no planned fight)"));
                output.WriteLine();
                continue;
            }

            // One line per fight, one column per character: "win % (HP % left after a victory)", † = share of deaths.
            // A class whose content stops below the asked level is simulated at its own cap.
            string Header(CharacterSheet hero) => $"{hero.Name} ({catalog.Classes[hero.ClassId].Name[language]}{(hero.Level < at ? language.Pick($", niveau {hero.Level}", $", level {hero.Level}") : "")})";
            output.WriteLine("| " + language.Pick("Combat", "Fight") + " | " + language.Pick("Difficulté", "Difficulty") + " | "
                + string.Join(" | ", results.Select(r => Header(r.Hero))) + " |");
            output.WriteLine("|---|---|" + string.Concat(results.Select(_ => "---|")));
            for (int i = 0; i < results[0].Fights.Count; i++)
            {
                var fight = results[0].Fights[i];
                output.WriteLine($"| {fight.SceneId} : {fight.Label[language]} | {EncounterDifficulty.Name(fight.Difficulty.Level)[language]} ({fight.Difficulty.TotalExperience} {language.Pick("PX", "XP")}) | "
                    + string.Join(" | ", results.Select(r => Cell(r.Fights[i]))) + " |");
            }
            output.WriteLine(language.Pick(
                "Case : victoires % (PV restants après une victoire) † morts %. Chaque combat part de ressources pleines.",
                "Cell: wins % (HP left after a victory) † deaths %. Each fight starts from full resources."));
            foreach (var fight in results[0].Fights.Where(f => f.Allies.Length > 0))
                output.WriteLine(language.Pick($"Aux côtés du groupe ({fight.SceneId} : {fight.Label[language]}) : {fight.Allies}.",
                    $"At the party's side ({fight.SceneId}: {fight.Label[language]}): {fight.Allies}."));
            output.WriteLine();
        }
        return 0;

        static string Cell(SimulatedFight f) =>
            $"{f.WinRate * 100:0} % ({f.HitPointsLeft * 100:0} %)" + (f.Deaths > 0 ? $" †{f.DeathRate * 100:0} %" : "");

        static List<string> Split(string text) => [.. text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    }

    /// <summary>--companions "auto" (the suggested pregenerated companion) or "Mira,Pip:fighter", raised to the hero's level.</summary>
    private static IReadOnlyList<FightCompanion> Companions(string? option, CharacterSheet hero, CharacterRepository repository, int level)
    {
        var catalog = Srd521System.Instance.Catalog;
        if (string.IsNullOrWhiteSpace(option))
            return [];
        if (option.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            var companion = Pregenerated.CompanionFor(hero);
            return [new FightCompanion(companion.Id, Builds.AtLevel(companion, level, catalog), CompanionTactics.Default)];
        }
        return [.. option.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(entry => entry.Split(':', 2, StringSplitOptions.TrimEntries))
            .Select(parts => (Sheet: repository.Find(parts[0]), Tactics: parts.Length > 1 ? CompanionTactics.Parse(parts[1]) : CompanionTactics.Default))
            .Select(c => new FightCompanion(c.Sheet.Id, Builds.AtLevel(c.Sheet, level, catalog), c.Tactics))];
    }
}
