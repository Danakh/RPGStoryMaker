using Rpg.Content;
using Rpg.Rules.Characters;
using Rpg.Rules.Checks;
using Rpg.Rules.Conditions;
using Rpg.Rules.Definitions;
using Rpg.Rules.Text;

namespace Rpg.Cli.Commands;

public static class CharacterCommands
{
    public static int Create(CliArgs cli)
    {
        var catalog = ContentLoader.LoadSrd();
        var repository = CharacterRepository.FromArgs(cli);
        var wizard = new CharacterWizard(catalog, Console.In, Console.Out, CliOptions.Random(cli));

        // The id is derived from the name, which the wizard asks first: use a placeholder and fix it afterwards.
        var sheet = wizard.Run("_");
        sheet = sheet with { Id = repository.NewId(sheet.Name) };
        repository.Save(sheet);

        Console.WriteLine();
        Console.WriteLine(SheetFormatter.Format(Evaluate(sheet, catalog), catalog));
        Console.WriteLine();
        Console.WriteLine($"Personnage enregistré : {Path.Combine(repository.Directory, sheet.Id + ".json")}");
        return 0;
    }

    public static int List(CliArgs cli)
    {
        var catalog = ContentLoader.LoadSrd();
        var characters = CharacterRepository.FromArgs(cli).List();
        if (characters.Count == 0)
        {
            Console.WriteLine("Aucun personnage. Créez-en un avec « rpg character create ».");
            return 0;
        }
        foreach (var sheet in characters)
        {
            var species = catalog.Species.GetValueOrDefault(sheet.SpeciesId)?.Name ?? sheet.SpeciesId;
            var @class = catalog.Classes.GetValueOrDefault(sheet.ClassId)?.Name ?? sheet.ClassId;
            Console.WriteLine($"{sheet.Id,-20} {sheet.Name,-20} {species} {@class} niv. {sheet.Level}  PV {sheet.CurrentHitPoints}");
        }
        return 0;
    }

    public static int Show(CliArgs cli)
    {
        var catalog = ContentLoader.LoadSrd();
        var sheet = CharacterRepository.FromArgs(cli).Find(Required(cli, 2, "Nom du personnage manquant."));
        Console.WriteLine(SheetFormatter.Format(Evaluate(sheet, catalog), catalog));
        return 0;
    }

    public static int Delete(CliArgs cli)
    {
        var repository = CharacterRepository.FromArgs(cli);
        var sheet = repository.Find(Required(cli, 2, "Nom du personnage manquant."));
        repository.Delete(sheet);
        Console.WriteLine($"Personnage supprimé : {sheet.Name}.");
        return 0;
    }

    /// <summary>rpg character condition &lt;nom&gt; add|remove &lt;état&gt; | exhaustion &lt;niveau&gt; | clear</summary>
    public static int Condition(CliArgs cli)
    {
        var repository = CharacterRepository.FromArgs(cli);
        var sheet = repository.Find(Required(cli, 2, "Nom du personnage manquant."));
        var action = Required(cli, 3, "Action manquante : add, remove, exhaustion ou clear.").ToLowerInvariant();
        var state = sheet.Conditions;

        state = action switch
        {
            "add" => state.With(ParseCondition(Required(cli, 4, "État manquant."))),
            "remove" => state.Without(ParseCondition(Required(cli, 4, "État manquant."))),
            "exhaustion" => state.WithExhaustion(int.TryParse(Required(cli, 4, "Niveau d'épuisement manquant."), out var level)
                ? level
                : throw new ArgumentException("Le niveau d'épuisement doit être un entier de 0 à 6.")),
            "clear" => ConditionState.None,
            _ => throw new ArgumentException($"Action inconnue : {action}."),
        };

        sheet = sheet.WithConditions(state);
        repository.Save(sheet);
        var names = sheet.ActiveConditions.Select(RulesText.Name).ToList();
        if (sheet.ExhaustionLevel > 0)
            names.Add($"{RulesText.Exhaustion} {sheet.ExhaustionLevel}");
        Console.WriteLine($"{sheet.Name} : {(names.Count == 0 ? "aucun état" : string.Join(", ", names))}.");
        return 0;
    }

    /// <summary>rpg check &lt;nom&gt; &lt;compétence ou caractéristique&gt; [--dc N] [--adv|--dis] [--sight] [--hearing] [--seed N]</summary>
    public static int Check(CliArgs cli)
    {
        var catalog = ContentLoader.LoadSrd();
        var sheet = CharacterRepository.FromArgs(cli).Find(Required(cli, 1, "Nom du personnage manquant."));
        var what = Required(cli, 2, "Compétence ou caractéristique manquante.");

        D20TestSpec spec;
        string label;
        if (RulesText.TryParseSkill(what, out var skill))
        {
            spec = D20TestSpec.Check(skill);
            label = $"{RulesText.Name(skill)} ({RulesText.Abbreviation(spec.Ability)})";
        }
        else if (RulesText.TryParseAbility(what, out var ability))
        {
            spec = D20TestSpec.Check(ability);
            label = $"Test de {RulesText.Name(ability)}";
        }
        else
        {
            throw new ArgumentException($"Compétence ou caractéristique inconnue : « {what} ».");
        }

        spec = spec with
        {
            Dc = cli.Get("dc") is { } dc ? ParseDc(dc) : null,
            Situational = CliOptions.RollMode(cli),
            RequiresSight = cli.HasFlag("sight"),
            RequiresHearing = cli.HasFlag("hearing"),
        };
        return Resolve(sheet, catalog, spec, $"{sheet.Name} — {label}", cli);
    }

    /// <summary>rpg save &lt;nom&gt; &lt;caractéristique&gt; [--dc N] [--against &lt;état&gt;] [--adv|--dis] [--seed N]</summary>
    public static int Save(CliArgs cli)
    {
        var catalog = ContentLoader.LoadSrd();
        var sheet = CharacterRepository.FromArgs(cli).Find(Required(cli, 1, "Nom du personnage manquant."));
        var what = Required(cli, 2, "Caractéristique manquante.");
        if (!RulesText.TryParseAbility(what, out var ability))
            throw new ArgumentException($"Caractéristique inconnue : « {what} ».");

        var spec = D20TestSpec.Save(ability) with
        {
            Dc = cli.Get("dc") is { } dc ? ParseDc(dc) : null,
            Against = cli.Get("against") is { } against ? ParseCondition(against) : null,
            Situational = CliOptions.RollMode(cli),
        };
        return Resolve(sheet, catalog, spec, $"{sheet.Name} — Sauvegarde de {RulesText.Name(ability)}", cli);
    }

    private static int Resolve(CharacterSheet sheet, RulesCatalog catalog, D20TestSpec spec, string label, CliArgs cli)
    {
        var stats = Evaluate(sheet, catalog);
        var result = D20TestResolver.Resolve(stats.BuildTest(spec), CliOptions.Random(cli));
        Console.WriteLine(SheetFormatter.Format(result, label));
        return 0;
    }

    private static CharacterStats Evaluate(CharacterSheet sheet, RulesCatalog catalog)
    {
        var evaluation = CharacterEvaluator.Evaluate(sheet, catalog);
        if (evaluation.Stats is null || evaluation.Errors.Count > 0)
            throw new InvalidOperationException($"Fiche de {sheet.Name} invalide : {string.Join(" ", evaluation.Errors)}");
        return evaluation.Stats;
    }

    private static Condition ParseCondition(string text) =>
        RulesText.TryParseCondition(text, out var condition)
            ? condition
            : throw new ArgumentException($"État inconnu : « {text} ». États : {string.Join(", ", Enum.GetValues<Condition>().Select(RulesText.Name))}.");

    private static int ParseDc(string text) =>
        int.TryParse(text, out var dc) && dc is >= 1 and <= 40 ? dc : throw new ArgumentException("--dc doit être un entier entre 1 et 40.");

    private static string Required(CliArgs cli, int index, string error) =>
        cli.Positional.ElementAtOrDefault(index) ?? throw new ArgumentException(error);
}
