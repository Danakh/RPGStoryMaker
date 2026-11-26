using Rpg.Systems.Srd521.Characters;
using Rpg.Cli.Abstractions;
using Rpg.Localization;
using Rpg.Systems.Srd521.Combat;

namespace Rpg.Systems.Srd521.Cli.Commands;

/// <summary>
/// rpg combat &lt;name&gt; --monsters "2 goblin-warrior, wolf:far" [--companions "Mira,Pip:fighter"] [--distance near] [--light darkness|sunlight] [--underwater] [--lair] [--auto] [--save] [--seed N]:
/// a fight against SRD monsters, played turn by turn on the console (or automatically with --auto).
/// The saved character is unchanged unless --save is given (hit points, conditions, uses, XP on a victory).
/// </summary>
public static class CombatCommands
{
    public static int Run(CliContext context) => Run(context, Console.In, Console.Out);

    public static int Run(CliContext context, TextReader input, TextWriter output)
    {
        var (cli, language) = (context.Args, context.Language);
        var catalog = Srd521System.Instance.Catalog;
        var repository = new CharacterRepository(context.Store);
        var sheet = repository.Find(cli.Positional.ElementAtOrDefault(1)
            ?? throw new LocalizedException("Nom du personnage manquant.", "Missing character name."));
        var monsters = cli.Get("monsters")
            ?? throw new LocalizedException("Adversaires manquants : --monsters \"2 goblin-warrior, wolf:far\".", "Missing enemies: --monsters \"2 goblin-warrior, wolf:far\".");
        var range = CombatRange.Near;
        if (cli.Get("distance") is { } distance && !CombatRanges.TryParse(distance, out range))
            throw new LocalizedException("--distance : contact, proche ou loin.", "--distance: melee, near or far.");

        var groups = Encounters.Parse(catalog, monsters, range);
        // --companions "Mira,Pip:fighter": the player's characters fighting at their side, with their tactics.
        var companions = (cli.Get("companions") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(entry => entry.Split(':', 2, StringSplitOptions.TrimEntries))
            .Select(parts => repository.Find(parts[0]) is var companion
                ? new FightCompanion(companion.Id, companion, parts.Length > 1 ? CompanionTactics.Parse(parts[1]) : CompanionTactics.Default)
                : null!)
            .ToList();
        var difficulty = EncounterDifficulty.Evaluate([sheet.Level, .. companions.Select(c => c.Sheet.Level)], groups.SelectMany(g => Enumerable.Repeat(catalog.Monsters[g.MonsterId], g.Count)));
        output.WriteLine(difficulty.Describe()[language]);

        var light = Rpg.Game.World.LightLevel.Bright;
        bool sunlight = cli.Get("light") is "soleil" or "sunlight";
        if (cli.Get("light") is { } lightText && !sunlight)
            light = Rpg.Game.World.LightLevels.Parse(lightText)
                ?? throw new LocalizedException("--light : vive, soleil, faible ou ténèbres.", "--light: bright, sunlight, dim or darkness.");

        bool underwater = cli.HasFlag("underwater") || cli.HasFlag("sous-leau");
        bool lair = cli.HasFlag("lair") || cli.HasFlag("antre");
        var fight = Fight.Start(catalog, sheet, groups, CliOptions.Random(cli), light: light, companions: companions, sunlight: sunlight, underwater: underwater, lair: lair);
        int printed = 0;
        void Flush()
        {
            for (; printed < fight.Log.Count; printed++)
                output.WriteLine(fight.Log[printed].Text[language]);
        }
        Flush();

        bool auto = cli.HasFlag("auto");
        bool showStatus = true;
        while (!fight.IsOver)
        {
            if (auto)
            {
                CombatTactics.PlayPlayerTurn(fight);
                Flush();
                continue;
            }

            if (showStatus)
            {
                output.WriteLine();
                output.WriteLine(FightCommands.Status(fight)[language]);
                output.WriteLine(language.Pick("(aide : liste des commandes)", "(help: list of commands)"));
            }
            output.Write("> ");
            var line = input.ReadLine();
            if (line is null)
            {
                output.WriteLine();
                output.WriteLine(language.Pick("Entrée terminée : combat abandonné.", "End of input: fight abandoned."));
                return 1;
            }
            try
            {
                showStatus = FightCommands.Execute(fight, line);
                if (!showStatus)
                    output.WriteLine(FightCommands.Help[language]);
            }
            catch (LocalizedException ex)
            {
                output.WriteLine(ex.Text[language]);
                showStatus = false;
            }
            Flush();
        }

        var result = fight.ResultingSheet;
        output.WriteLine(language.Pick(
            $"{result.Name} : {result.CurrentHitPoints}/{fight.Player.MaxHitPoints} PV.",
            $"{result.Name}: {result.CurrentHitPoints}/{fight.Player.MaxHitPoints} HP."));
        foreach (var companion in fight.Companions)
            output.WriteLine(language.Pick($"{companion.Name[language]} : {companion.HitPoints}/{companion.MaxHitPoints} PV.",
                $"{companion.Name[language]}: {companion.HitPoints}/{companion.MaxHitPoints} HP."));
        if (cli.HasFlag("save"))
        {
            if (fight.Outcome == CombatOutcome.Victory)
                result = result with { Experience = result.Experience + fight.ExperienceEarned };
            repository.Save(result);
            foreach (var companion in fight.Companions)
                repository.Save(fight.ResultingSheetOf(companion));
            output.WriteLine(language.Pick("Personnage mis à jour.", "Character updated."));
        }
        return 0;
    }
}
