using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Cli.Abstractions;

/// <summary>
/// Asks the questions of a character creation (<see cref="ICharacterCreator"/>) in the console, line by line, so that it can be
/// scripted by piping input. The creator replays the answers at each step and says which one it refuses: the same steps as
/// the web wizard, for every rule system.
/// </summary>
public sealed class ConsoleCreationWizard(TextReader input, TextWriter output, Language language)
{
    private string T(string french, string english) => language.Pick(french, english);

    /// <summary>Asks until the creation is complete; returns the answers, to pass to <see cref="ICharacterCreator.Create"/>.</summary>
    /// <param name="next">The creator's <see cref="ICharacterCreator.Next"/>.</param>
    public List<IReadOnlyList<string>> Run(Func<IReadOnlyList<IReadOnlyList<string>>, CreationStep> next)
    {
        var answers = new List<IReadOnlyList<string>>();
        string? section = null;
        while (true)
        {
            var step = next(answers);
            if (step.AnswerIndex < answers.Count)
                answers.RemoveRange(step.AnswerIndex, answers.Count - step.AnswerIndex);
            if (step.Error is { } error)
                output.WriteLine($"  ✗ {error[language]}");
            if (step.Question is not { } question)
                return answers;

            if (question.Section[language] != section)
            {
                section = question.Section[language];
                output.WriteLine();
                output.WriteLine($"── {section} ──");
            }
            if (question.Help is { } help)
                output.WriteLine(help[language]);
            answers.Add(Ask(question));
        }
    }

    private IReadOnlyList<string> Ask(CreationQuestion question)
    {
        var prompt = question.Prompt[language];
        switch (question.Kind)
        {
            case CreationInputKind.Text:
                if (question.Suggestions.Count == 0)
                    return [Read(prompt, text => text.Length > 0 ? text : null)];
                output.WriteLine();
                output.WriteLine(T("Suggestions (entrez un numéro, ou votre propre texte) :", "Suggestions (enter a number, or your own text):"));
                for (int i = 0; i < question.Suggestions.Count; i++)
                    output.WriteLine($"  {i + 1}. {question.Suggestions[i][language]}");
                return [Read(prompt, text => int.TryParse(text, out int number) && number >= 1 && number <= question.Suggestions.Count
                    ? question.Suggestions[number - 1][language]
                    : text.Length > 0 ? text : null)];

            case CreationInputKind.Choice:
                return [Menu(prompt, question.Options, question.Default).Id];

            case CreationInputKind.MultiChoice:
                PrintOptions(prompt, question.Options);
                var usual = question.Suggested?.Select(id => question.Options.ToList().FindIndex(o => o.Id == id) + 1).ToList();
                return Read(T($"Entrez {question.Count} numéros séparés par des espaces", $"Enter {question.Count} numbers separated by spaces") + Usual(usual), text =>
                {
                    if (text.Length == 0 && question.Suggested is { } suggested)
                        return suggested.ToList();
                    var indexes = text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Select(p => int.TryParse(p, out var i) ? i : -1).ToList();
                    if (indexes.Count != question.Count || indexes.Distinct().Count() != indexes.Count || indexes.Any(i => i < 1 || i > question.Options.Count))
                        return Invalid<List<string>>(T($"{question.Count} numéros distincts entre 1 et {question.Options.Count} attendus",
                                                       $"{question.Count} distinct numbers between 1 and {question.Options.Count} expected"));
                    return indexes.Select(i => question.Options[i - 1].Id).ToList();
                });

            case CreationInputKind.Assign:
                // Each value in turn goes to a slot not used yet; the last one takes the last slot.
                PrintTooltips(question.Options);
                var free = question.Options.ToList();
                var slots = new List<string>();
                for (int i = 0; i < question.Values.Count; i++)
                {
                    var slot = free.Count == 1 ? free[0] : Menu($"{prompt} — {question.Values[i]}", free, question.Suggested?.ElementAtOrDefault(i), tooltips: false);
                    slots.Add(slot.Id);
                    free.Remove(slot);
                }
                return slots;

            case CreationInputKind.Numbers when question.Budget is { } budget:
                // Too many to be typed in order: only what is bought, by its id.
                foreach (var option in question.Options)
                    output.WriteLine($"  {option.Id} (0-{option.Costs!.Count - 1}) : {option.Label[language]}");
                var held = question.Suggested is null ? "" : string.Join(", ", question.Options.Zip(question.Suggested).Where(p => p.Second != "0").Select(p => $"{p.First.Id} {p.Second}"));
                return Read($"{prompt} ({budget} points ; « id {T("nombre", "number")}, id… »)" + (held.Length == 0 ? "" : $" [{held}]"), text =>
                {
                    var bought = question.Options.ToDictionary(o => o.Id, _ => "0");
                    foreach (var part in (text.Length == 0 ? held : text).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var words = part.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (words.Length > 2 || !bought.ContainsKey(words[0]) || words.Length == 2 && !int.TryParse(words[1], out _))
                            return Invalid<List<string>>(T($"« {part} » : un id de la liste puis un nombre", $"\"{part}\": an id of the list, then a number"));
                        bought[words[0]] = words.Length == 2 ? words[1] : "1";
                    }
                    return question.Options.Select(o => bought[o.Id]).ToList();
                });

            case CreationInputKind.Numbers:
                PrintTooltips(question.Options);
                var order = string.Join(" ", question.Options.Select(o => o.Label[language]));
                return Read($"{prompt} ({order})" + Usual(question.Suggested), text =>
                {
                    if (text.Length == 0 && question.Suggested is { } suggested)
                        return suggested.ToList();
                    var parts = text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
                    return parts.Length == question.Options.Count && parts.All(p => int.TryParse(p, out _))
                        ? parts.ToList()
                        : Invalid<List<string>>(T($"{question.Options.Count} nombres entiers attendus, de {question.Minimum} à {question.Maximum}",
                                                  $"{question.Options.Count} whole numbers expected, from {question.Minimum} to {question.Maximum}"));
                });

            default:
                throw new InvalidOperationException($"Unknown creation input kind {question.Kind}.");
        }
    }

    /// <summary>The answer an empty line gives, after the prompt.</summary>
    private static string Usual<TValue>(IReadOnlyList<TValue>? answer) => answer is null ? "" : $" [{string.Join(" ", answer)}]";

    /// <param name="usual">Id of the option an empty line takes; null: none.</param>
    private CreationOption Menu(string title, IReadOnlyList<CreationOption> options, string? usual = null, bool tooltips = true)
    {
        PrintOptions(title, options, tooltips);
        int byDefault = options.ToList().FindIndex(o => o.Id == usual);
        return Read(T("Votre choix", "Your choice") + (byDefault < 0 ? "" : $" [{byDefault + 1}]"), text =>
            text.Length == 0 && byDefault >= 0 ? options[byDefault]
            : int.TryParse(text, out int index) && index >= 1 && index <= options.Count
                ? options[index - 1]
                : Invalid<CreationOption>(T($"entrez un numéro entre 1 et {options.Count}", $"enter a number between 1 and {options.Count}")));
    }

    /// <summary>What each option is for, once before a question that names them several times.</summary>
    private void PrintTooltips(IReadOnlyList<CreationOption> options)
    {
        output.WriteLine();
        foreach (var option in options)
            if ((option.Tooltip ?? option.Description) is { } help)
                output.WriteLine($"  {option.Label[language]} — {help[language]}");
    }

    private void PrintOptions(string title, IReadOnlyList<CreationOption> options, bool tooltips = true)
    {
        output.WriteLine();
        output.WriteLine($"{title}{T(" :", ":")}");
        for (int i = 0; i < options.Count; i++)
        {
            var details = (options[i].Description ?? (tooltips ? options[i].Tooltip : null))?[language];
            output.WriteLine($"  {i + 1}. {options[i].Label[language]}{(string.IsNullOrEmpty(details) ? "" : $" — {details}")}");
        }
    }

    /// <summary>Asks until <paramref name="parse"/> returns a value. Throws if the input ends (scripted runs).</summary>
    private TValue Read<TValue>(string prompt, Func<string, TValue?> parse)
    {
        while (true)
        {
            output.Write($"{prompt} > ");
            var line = input.ReadLine() ?? throw new LocalizedException(
                "Entrée terminée avant la fin de la création.", "Input ended before character creation was complete.");
            if (input != Console.In)
                output.WriteLine(line);
            try
            {
                if (parse(line.Trim()) is { } value)
                    return value;
            }
            catch (InvalidAnswerException ex)
            {
                output.WriteLine($"  ✗ {ex.Message}");
            }
        }
    }

    private static TValue Invalid<TValue>(string message) => throw new InvalidAnswerException(message);

    private sealed class InvalidAnswerException(string message) : Exception(message);
}
