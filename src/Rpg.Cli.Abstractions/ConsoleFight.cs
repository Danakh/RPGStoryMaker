using Rpg.Localization;

namespace Rpg.Cli.Abstractions;

/// <summary>
/// A fight of a system's <c>combat</c> command as the console plays it: commands read line by line, or every turn automatic.
/// The system says what happens, this class talks to the player.
/// </summary>
public sealed class ConsoleFight
{
    public required Func<bool> IsOver { get; init; }

    /// <summary>The lines of the fight's log not printed yet.</summary>
    public required Func<IEnumerable<LocalizedText>> NewLines { get; init; }

    /// <summary>Plays the next turn without the player.</summary>
    public required Action PlayAutomatically { get; init; }

    /// <summary>Executes a command; false when it only asks for help. Throws <see cref="LocalizedException"/> on a wrong one.</summary>
    public required Func<string, bool> Execute { get; init; }

    public required Func<LocalizedText> Status { get; init; }
    public required Func<LocalizedText> Help { get; init; }

    /// <summary>Plays the fight to its end; false when the input ended before it.</summary>
    public bool Run(bool auto, TextReader input, TextWriter output, Language language)
    {
        void Flush()
        {
            foreach (var line in NewLines())
                output.WriteLine(line[language]);
        }
        Flush();
        bool showStatus = true;
        while (!IsOver())
        {
            if (auto)
            {
                PlayAutomatically();
                Flush();
                continue;
            }
            if (showStatus)
            {
                output.WriteLine();
                output.WriteLine(Status()[language]);
                output.WriteLine(language.Pick("(aide : liste des commandes)", "(help: list of commands)"));
            }
            output.Write("> ");
            if (input.ReadLine() is not { } line)
            {
                output.WriteLine();
                output.WriteLine(language.Pick("Entrée terminée : combat abandonné.", "End of input: fight abandoned."));
                return false;
            }
            try
            {
                showStatus = Execute(line);
                if (!showStatus)
                    output.WriteLine(Help()[language]);
            }
            catch (LocalizedException ex)
            {
                output.WriteLine(ex.Text[language]);
                showStatus = false;
            }
            Flush();
        }
        return true;
    }
}
