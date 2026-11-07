using Rpg.Systems.Srd521.Characters;
using Rpg.Cli.Abstractions;
using Rpg.Localization;
using Rpg.Systems.Srd521.Combat;

namespace Rpg.Systems.Srd521.Cli.Commands;

/// <summary>
/// rpg combat &lt;name&gt; --monsters "2 goblin-warrior, wolf:far" [--distance near] [--light darkness] [--auto] [--save] [--seed N]:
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
        var repository = new CharacterRepository(context.SavesDirectory);
        var sheet = repository.Find(cli.Positional.ElementAtOrDefault(1)
            ?? throw new LocalizedException("Nom du personnage manquant.", "Missing character name."));
        var monsters = cli.Get("monsters")
            ?? throw new LocalizedException("Adversaires manquants : --monsters \"2 goblin-warrior, wolf:far\".", "Missing enemies: --monsters \"2 goblin-warrior, wolf:far\".");
        var range = CombatRange.Near;
        if (cli.Get("distance") is { } distance && !CombatRanges.TryParse(distance, out range))
            throw new LocalizedException("--distance : contact, proche ou loin.", "--distance: melee, near or far.");

        var groups = Encounters.Parse(catalog, monsters, range);
        var difficulty = EncounterDifficulty.Evaluate([sheet.Level], groups.SelectMany(g => Enumerable.Repeat(catalog.Monsters[g.MonsterId], g.Count)));
        output.WriteLine(difficulty.Describe()[language]);

        var light = Rpg.Game.World.LightLevel.Bright;
        if (cli.Get("light") is { } lightText)
            light = Rpg.Game.World.LightLevels.Parse(lightText)
                ?? throw new LocalizedException("--light : vive, faible ou ténèbres.", "--light: bright, dim or darkness.");

        var fight = Fight.Start(catalog, sheet, groups, CliOptions.Random(cli), light: light);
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
        if (cli.HasFlag("save"))
        {
            if (fight.Outcome == CombatOutcome.Victory)
                result = result with { Experience = result.Experience + fight.ExperienceEarned };
            repository.Save(result);
            output.WriteLine(language.Pick("Personnage mis à jour.", "Character updated."));
        }
        return 0;
    }
}
