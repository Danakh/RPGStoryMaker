using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Cli;

/// <summary>
/// Interactive character creation. Generic over content: after the fixed steps (name, species, background, class,
/// scores), it asks every pending choice reported by <see cref="CharacterEvaluator"/> until the sheet is complete.
/// Reads answers line by line, so it can be scripted by piping input.
/// </summary>
public sealed class CharacterWizard(RulesCatalog catalog, TextReader input, TextWriter output, IRandomSource random, Language language)
{
    private string T(string french, string english) => language.Pick(french, english);

    private string S(LocalizedText? text) => text?[language] ?? "";

    public CharacterSheet Run(string id)
    {
        var name = Ask(T("Nom du personnage", "Character name"), s => s.Length > 0 ? s : null);
        var species = Menu(T("Espèce", "Species"), catalog.Species.Values.ToList(), s => S(s.Name),
            s => $"{string.Join("/", s.Sizes.Select(z => S(RulesText.Name(z))))}, {RulesText.Distance(s.Speed, language)} — {string.Join(", ", s.Traits.Select(t => S(t.Name)))}");
        var background = Menu(T("Historique", "Background"), catalog.Backgrounds.Values.ToList(), b => S(b.Name),
            b => $"{string.Join(", ", b.Abilities.Select(a => S(RulesText.Abbreviation(a))))} — {T("don", "feat")} {S(catalog.Feats[b.FeatId].Name)}");
        var @class = Menu(T("Classe", "Class"), catalog.Classes.Values.ToList(), c => S(c.Name),
            c => T($"d{c.HitDie}, caractéristique principale : ", $"d{c.HitDie}, primary ability: ") + string.Join(T(" ou ", " or "), c.PrimaryAbilities.Select(a => S(RulesText.Name(a)))));

        var sheet = new CharacterSheet
        {
            Id = id,
            Name = name,
            SpeciesId = species.Id,
            BackgroundId = background.Id,
            ClassId = @class.Id,
            BaseAbilityScores = AskAbilityScores(@class),
        };

        sheet = ResolveChoices(sheet);

        var classOption = Menu(T($"Équipement de départ ({S(@class.Name)})", $"Starting equipment ({S(@class.Name)})"), @class.Equipment.ToList(), o => $"Option {o.Id}", DescribeEquipment);
        var backgroundOption = Menu(T($"Équipement de départ ({S(background.Name)})", $"Starting equipment ({S(background.Name)})"), background.Equipment.ToList(), o => $"Option {o.Id}", DescribeEquipment);
        sheet = CharacterCreation.ApplyStartingEquipment(sheet, catalog, classOption.Id, backgroundOption.Id);
        return CharacterCreation.WithFullHitPoints(sheet, catalog);
    }

    private AbilityScores AskAbilityScores(ClassDefinition @class)
    {
        output.WriteLine();
        output.WriteLine(T("Conseil : placez votre meilleure valeur en ", "Tip: put your highest score in ")
            + string.Join(T(" ou ", " or "), @class.PrimaryAbilities.Select(a => S(RulesText.Name(a)))) + ".");
        var method = Menu(T("Méthode de génération des valeurs de caractéristique", "Ability score generation method"),
            ["standard", "pointbuy", "roll"],
            m => m switch
            {
                "standard" => T("Série standard (15, 14, 13, 12, 10, 8)", "Standard array (15, 14, 13, 12, 10, 8)"),
                "pointbuy" => T($"Achat de points ({AbilityScoreGeneration.PointBuyBudget} points, valeurs de 8 à 15)",
                                $"Point buy ({AbilityScoreGeneration.PointBuyBudget} points, scores from 8 to 15)"),
                _ => T("Tirage aléatoire (4d6, on garde les 3 meilleurs, six fois)", "Random generation (4d6, keep the 3 highest, six times)"),
            });

        switch (method)
        {
            case "pointbuy":
                var order = string.Join(" ", AbilityScores.All.Select(a => S(RulesText.Abbreviation(a))));
                return Ask(T($"Valeurs dans l’ordre {order} (ex. 15 14 13 12 10 8)", $"Scores in the order {order} (e.g. 15 14 13 12 10 8)"), text =>
                {
                    var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length != 6 || !parts.All(p => int.TryParse(p, out _)))
                        return null;
                    var values = parts.Select(int.Parse).ToArray();
                    var scores = new AbilityScores(values[0], values[1], values[2], values[3], values[4], values[5]);
                    if (AbilityScoreGeneration.PointBuyCost(scores) is not { } cost)
                        return Invalid<AbilityScores>(T("chaque valeur doit être comprise entre 8 et 15", "each score must be between 8 and 15"));
                    return cost <= AbilityScoreGeneration.PointBuyBudget
                        ? scores
                        : Invalid<AbilityScores>(T($"{cost} points dépensés pour un budget de {AbilityScoreGeneration.PointBuyBudget}",
                                                   $"{cost} points spent for a budget of {AbilityScoreGeneration.PointBuyBudget}"));
                });

            case "roll":
                var rolls = AbilityScoreGeneration.Roll(random);
                foreach (var roll in rolls)
                    output.WriteLine($"  {roll.Describe(language)}");
                return Assign(rolls.Select(r => r.Total).OrderDescending().ToList());

            default:
                return Assign(AbilityScoreGeneration.StandardArray);
        }
    }

    /// <summary>Assigns each value, from highest to lowest, to an ability not yet used.</summary>
    private AbilityScores Assign(IReadOnlyList<int> values)
    {
        var remaining = AbilityScores.All.ToList();
        var assigned = new Dictionary<Ability, int>();
        foreach (var value in values.OrderDescending())
        {
            var ability = remaining.Count == 1
                ? remaining[0]
                : Menu(T($"Caractéristique recevant {value}", $"Ability receiving {value}"), remaining, a => S(RulesText.Name(a)));
            assigned[ability] = value;
            remaining.Remove(ability);
        }
        return AbilityScores.FromDictionary(assigned);
    }

    private CharacterSheet ResolveChoices(CharacterSheet sheet)
    {
        while (true)
        {
            var evaluation = CharacterEvaluator.Evaluate(sheet, catalog);
            if (evaluation.Stats is null)
                throw new LocalizedException(new LocalizedText(
                    string.Join(" ", evaluation.Errors.Select(e => e.French)),
                    string.Join(" ", evaluation.Errors.Select(e => e.English))));
            if (evaluation.PendingChoices.Count == 0)
            {
                if (evaluation.Errors.Count > 0)
                    throw new LocalizedException(new LocalizedText(
                        "Personnage invalide : " + string.Join(" ", evaluation.Errors.Select(e => e.French)),
                        "Invalid character: " + string.Join(" ", evaluation.Errors.Select(e => e.English))));
                return sheet;
            }

            var choice = evaluation.PendingChoices[0];
            output.WriteLine();
            output.WriteLine($"── {S(choice.Source)} ──");
            var updated = choice.Kind switch
            {
                PendingChoiceKind.Size => sheet with { Size = Enum.Parse<Size>(Menu(S(choice.Prompt), choice.Options.ToList(), o => S(o.Name)).Id) },
                PendingChoiceKind.AbilityIncreases => sheet with { AbilityIncreases = AskIncreases(sheet, choice) },
                _ => sheet.WithChoice(choice.ChoiceId, MultiSelect(choice)),
            };

            // A selection can be valid on its own but conflict with another one (e.g. a skill obtained twice):
            // report new errors and ask again.
            var newErrors = CharacterEvaluator.Evaluate(updated, catalog).Errors.Except(evaluation.Errors).ToList();
            if (newErrors.Count > 0)
            {
                foreach (var error in newErrors)
                    output.WriteLine($"  ✗ {S(error)}");
                continue;
            }
            sheet = updated;
        }
    }

    private Dictionary<Ability, int> AskIncreases(CharacterSheet sheet, PendingChoice choice)
    {
        var abilities = choice.Options.Select(o => Enum.Parse<Ability>(o.Id)).ToList();
        output.WriteLine(T("Valeurs actuelles : ", "Current scores: ")
            + string.Join(", ", abilities.Select(a => $"{S(RulesText.Abbreviation(a))} {sheet.BaseAbilityScores[a]}")));
        var pattern = Menu(S(choice.Prompt), ["2-1", "1-1-1"],
            p => p == "2-1" ? T("+2 à l’une, +1 à une autre", "+2 to one, +1 to another") : T("+1 à chacune des trois", "+1 to all three"));
        if (pattern == "1-1-1")
            return abilities.ToDictionary(a => a, _ => 1);

        var plusTwo = Menu(T("Caractéristique recevant +2", "Ability receiving +2"), abilities, a => S(RulesText.Name(a)));
        var plusOne = Menu(T("Caractéristique recevant +1", "Ability receiving +1"), abilities.Where(a => a != plusTwo).ToList(), a => S(RulesText.Name(a)));
        return new Dictionary<Ability, int> { [plusTwo] = 2, [plusOne] = 1 };
    }

    private List<string> MultiSelect(PendingChoice choice)
    {
        if (choice.Options.Count == 0)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"Aucune option disponible pour : {choice.Prompt[l]}.", $"No option available for: {choice.Prompt[l]}.")));
        if (choice.Count == 1)
            return [Menu(S(choice.Prompt), choice.Options.ToList(), o => S(o.Name), o => S(o.Description)).Id];

        PrintOptions(S(choice.Prompt), choice.Options, o => S(o.Name), o => S(o.Description));
        return Ask(T($"Entrez {choice.Count} numéros séparés par des espaces", $"Enter {choice.Count} numbers separated by spaces"), text =>
        {
            var parts = text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
            var indexes = parts.Select(p => int.TryParse(p, out var i) ? i : -1).ToList();
            if (indexes.Count != choice.Count || indexes.Distinct().Count() != indexes.Count || indexes.Any(i => i < 1 || i > choice.Options.Count))
                return Invalid<List<string>>(T($"{choice.Count} numéros distincts entre 1 et {choice.Options.Count} attendus",
                                               $"{choice.Count} distinct numbers between 1 and {choice.Options.Count} expected"));
            return indexes.Select(i => choice.Options[i - 1].Id).ToList();
        });
    }

    private string DescribeEquipment(EquipmentOption option)
    {
        var items = option.Items.Select(i =>
        {
            var name = i.ItemId.StartsWith(CharacterCreation.ChoiceItemPrefix, StringComparison.Ordinal)
                ? T("l’objet choisi", "the chosen item")
                : S(catalog.Items[i.ItemId].Name);
            return i.Quantity > 1 ? $"{name} ×{i.Quantity}" : name;
        });
        return string.Join(", ", items.Append(option.GoldAmount.Format(language)));
    }

    private TItem Menu<TItem>(string title, IReadOnlyList<TItem> options, Func<TItem, string> label, Func<TItem, string?>? description = null)
    {
        PrintOptions(title, options, label, description);
        return Ask(T("Votre choix", "Your choice"), text =>
            int.TryParse(text, out int index) && index >= 1 && index <= options.Count
                ? options[index - 1]
                : Invalid<TItem>(T($"entrez un numéro entre 1 et {options.Count}", $"enter a number between 1 and {options.Count}")));
    }

    private void PrintOptions<TItem>(string title, IReadOnlyList<TItem> options, Func<TItem, string> label, Func<TItem, string?>? description)
    {
        output.WriteLine();
        output.WriteLine($"{title}{T(" :", ":")}");
        for (int i = 0; i < options.Count; i++)
        {
            var details = description?.Invoke(options[i]);
            output.WriteLine($"  {i + 1}. {label(options[i])}{(string.IsNullOrEmpty(details) ? "" : $" — {details}")}");
        }
    }

    /// <summary>Asks until <paramref name="parse"/> returns a value. Throws if the input ends (scripted runs).</summary>
    private TValue Ask<TValue>(string prompt, Func<string, TValue?> parse)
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
