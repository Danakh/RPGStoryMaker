using Rpg.Rules.Abilities;
using Rpg.Rules.Characters;
using Rpg.Rules.Definitions;
using Rpg.Rules.Dice;
using Rpg.Rules.Text;

namespace Rpg.Cli;

/// <summary>
/// Interactive character creation. Generic over content: after the fixed steps (name, species, background, class,
/// scores), it asks every pending choice reported by <see cref="CharacterEvaluator"/> until the sheet is complete.
/// Reads answers line by line, so it can be scripted by piping input.
/// </summary>
public sealed class CharacterWizard(RulesCatalog catalog, TextReader input, TextWriter output, IRandomSource random)
{
    public CharacterSheet Run(string id)
    {
        var name = Ask("Nom du personnage", s => s.Length > 0 ? s : null);
        var species = Menu("Espèce", catalog.Species.Values.ToList(), s => s.Name, s => s.Description);
        var background = Menu("Historique", catalog.Backgrounds.Values.ToList(), b => b.Name,
            b => $"{b.Description} Caractéristiques : {string.Join(", ", b.Abilities.Select(RulesText.Abbreviation))}.");
        var @class = Menu("Classe", catalog.Classes.Values.ToList(), c => c.Name,
            c => $"{c.Description} Dé de vie d{c.HitDie}, caractéristique principale : {string.Join(" ou ", c.PrimaryAbilities.Select(RulesText.Name))}.");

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

        var classOption = Menu($"Équipement de départ ({@class.Name})", @class.Equipment.ToList(), o => $"Option {o.Id}", DescribeEquipment);
        var backgroundOption = Menu($"Équipement de départ ({background.Name})", background.Equipment.ToList(), o => $"Option {o.Id}", DescribeEquipment);
        sheet = CharacterCreation.ApplyStartingEquipment(sheet, catalog, classOption.Id, backgroundOption.Id);
        return CharacterCreation.WithFullHitPoints(sheet, catalog);
    }

    private AbilityScores AskAbilityScores(ClassDefinition @class)
    {
        output.WriteLine();
        output.WriteLine($"Conseil : placez votre meilleur score en {string.Join(" ou ", @class.PrimaryAbilities.Select(RulesText.Name))}.");
        var method = Menu("Méthode de génération des caractéristiques",
            ["standard", "pointbuy", "roll"],
            m => m switch
            {
                "standard" => "Tableau standard (15, 14, 13, 12, 10, 8)",
                "pointbuy" => $"Achat de points ({AbilityScoreGeneration.PointBuyBudget} points, scores de 8 à 15)",
                _ => "Tirage (4d6, on garde les 3 meilleurs, six fois)",
            });

        switch (method)
        {
            case "pointbuy":
                return Ask($"Scores dans l'ordre {string.Join(" ", AbilityScores.All.Select(RulesText.Abbreviation))} (ex. 15 14 13 12 10 8)", text =>
                {
                    var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length != 6 || !parts.All(p => int.TryParse(p, out _)))
                        return null;
                    var values = parts.Select(int.Parse).ToArray();
                    var scores = new AbilityScores(values[0], values[1], values[2], values[3], values[4], values[5]);
                    if (AbilityScoreGeneration.PointBuyCost(scores) is not { } cost)
                        return Invalid<AbilityScores>("chaque score doit être compris entre 8 et 15");
                    return cost <= AbilityScoreGeneration.PointBuyBudget
                        ? scores
                        : Invalid<AbilityScores>($"{cost} points dépensés pour un budget de {AbilityScoreGeneration.PointBuyBudget}");
                });

            case "roll":
                var rolls = AbilityScoreGeneration.Roll(random);
                foreach (var roll in rolls)
                    output.WriteLine($"  {roll.Describe()}");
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
            var ability = remaining.Count == 1 ? remaining[0] : Menu($"Caractéristique recevant {value}", remaining, RulesText.Name);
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
                throw new InvalidOperationException(string.Join(" ", evaluation.Errors));
            if (evaluation.PendingChoices.Count == 0)
            {
                if (evaluation.Errors.Count > 0)
                    throw new InvalidOperationException("Personnage invalide : " + string.Join(" ", evaluation.Errors));
                return sheet;
            }

            var choice = evaluation.PendingChoices[0];
            output.WriteLine();
            output.WriteLine($"── {choice.Source} ──");
            var updated = choice.Kind switch
            {
                PendingChoiceKind.Size => sheet with { Size = Enum.Parse<Size>(Menu(choice.Prompt, choice.Options.ToList(), o => o.Name).Id) },
                PendingChoiceKind.AbilityIncreases => sheet with { AbilityIncreases = AskIncreases(sheet, choice) },
                _ => sheet.WithChoice(choice.ChoiceId, MultiSelect(choice)),
            };

            // A selection can be valid on its own but conflict with another one (e.g. a skill obtained twice):
            // report new errors and ask again.
            var newErrors = CharacterEvaluator.Evaluate(updated, catalog).Errors.Except(evaluation.Errors).ToList();
            if (newErrors.Count > 0)
            {
                foreach (var error in newErrors)
                    output.WriteLine($"  ✗ {error}");
                continue;
            }
            sheet = updated;
        }
    }

    private Dictionary<Ability, int> AskIncreases(CharacterSheet sheet, PendingChoice choice)
    {
        var abilities = choice.Options.Select(o => Enum.Parse<Ability>(o.Id)).ToList();
        output.WriteLine($"Scores actuels : {string.Join(", ", abilities.Select(a => $"{RulesText.Abbreviation(a)} {sheet.BaseAbilityScores[a]}"))}");
        var pattern = Menu(choice.Prompt, ["2-1", "1-1-1"], p => p == "2-1" ? "+2 à l'une, +1 à une autre" : "+1 à chacune des trois");
        if (pattern == "1-1-1")
            return abilities.ToDictionary(a => a, _ => 1);

        var plusTwo = Menu("Caractéristique recevant +2", abilities, RulesText.Name);
        var plusOne = Menu("Caractéristique recevant +1", abilities.Where(a => a != plusTwo).ToList(), RulesText.Name);
        return new Dictionary<Ability, int> { [plusTwo] = 2, [plusOne] = 1 };
    }

    private List<string> MultiSelect(PendingChoice choice)
    {
        if (choice.Options.Count == 0)
            throw new InvalidOperationException($"Aucune option disponible pour : {choice.Prompt}.");
        if (choice.Count == 1)
            return [Menu(choice.Prompt, choice.Options.ToList(), o => o.Name, o => o.Description).Id];

        PrintOptions(choice.Prompt, choice.Options, o => o.Name, o => o.Description);
        return Ask($"Entrez {choice.Count} numéros séparés par des espaces", text =>
        {
            var parts = text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
            var indexes = parts.Select(p => int.TryParse(p, out var i) ? i : -1).ToList();
            if (indexes.Count != choice.Count || indexes.Distinct().Count() != indexes.Count || indexes.Any(i => i < 1 || i > choice.Options.Count))
                return Invalid<List<string>>($"{choice.Count} numéros distincts entre 1 et {choice.Options.Count} attendus");
            return indexes.Select(i => choice.Options[i - 1].Id).ToList();
        });
    }

    private string DescribeEquipment(EquipmentOption option)
    {
        var items = option.Items.Select(i =>
        {
            var name = i.ItemId.StartsWith(CharacterCreation.ChoiceItemPrefix, StringComparison.Ordinal)
                ? "l'objet choisi"
                : catalog.Items[i.ItemId].Name;
            return i.Quantity > 1 ? $"{name} ×{i.Quantity}" : name;
        });
        return string.Join(", ", items.Append(option.GoldAmount.ToString()));
    }

    private T Menu<T>(string title, IReadOnlyList<T> options, Func<T, string> label, Func<T, string?>? description = null)
    {
        PrintOptions(title, options, label, description);
        return Ask("Votre choix", text =>
            int.TryParse(text, out int index) && index >= 1 && index <= options.Count
                ? options[index - 1]
                : Invalid<T>($"entrez un numéro entre 1 et {options.Count}"));
    }

    private void PrintOptions<T>(string title, IReadOnlyList<T> options, Func<T, string> label, Func<T, string?>? description)
    {
        output.WriteLine();
        output.WriteLine($"{title} :");
        for (int i = 0; i < options.Count; i++)
        {
            var details = description?.Invoke(options[i]);
            output.WriteLine($"  {i + 1}. {label(options[i])}{(string.IsNullOrEmpty(details) ? "" : $" — {details}")}");
        }
    }

    /// <summary>Asks until <paramref name="parse"/> returns a value. Throws if the input ends (scripted runs).</summary>
    private T Ask<T>(string prompt, Func<string, T?> parse)
    {
        while (true)
        {
            output.Write($"{prompt} > ");
            var line = input.ReadLine() ?? throw new InvalidOperationException("Entrée terminée avant la fin de la création.");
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

    private static T Invalid<T>(string message) => throw new InvalidAnswerException(message);

    private sealed class InvalidAnswerException(string message) : Exception(message);
}
