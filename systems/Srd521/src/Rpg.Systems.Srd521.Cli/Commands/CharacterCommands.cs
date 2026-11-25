using Rpg.Cli.Abstractions;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Cli.Commands;

public static class CharacterCommands
{
    public static int Create(CliContext context)
    {
        var (cli, language) = (context.Args, context.Language);
        var catalog = Srd521System.Instance.Catalog;
        var repository = new CharacterRepository(context.Store);
        var wizard = new CharacterWizard(catalog, Console.In, Console.Out, CliOptions.Random(cli), language);

        // The id is derived from the name, which the wizard asks first: use a placeholder and fix it afterwards.
        var sheet = wizard.Run("_");
        sheet = sheet with { Id = repository.NewId(sheet.Name) };
        repository.Save(sheet);

        Console.WriteLine();
        Console.WriteLine(new SheetFormatter(language).Format(Evaluate(sheet, catalog), catalog));
        Console.WriteLine();
        Console.WriteLine(language.Pick("Personnage enregistré : ", "Character saved: ") + Path.Combine(repository.Location, sheet.Id + ".json"));
        return 0;
    }

    public static int List(CliContext context)
    {
        var (cli, language) = (context.Args, context.Language);
        var catalog = Srd521System.Instance.Catalog;
        var characters = new CharacterRepository(context.Store).All();
        if (characters.Count == 0)
        {
            Console.WriteLine(language.Pick("Aucun personnage. Créez-en un avec « rpg character create ».", "No character. Create one with \"rpg character create\"."));
            return 0;
        }
        foreach (var sheet in characters)
        {
            var species = catalog.Species.GetValueOrDefault(sheet.SpeciesId)?.Name[language] ?? sheet.SpeciesId;
            var @class = catalog.Classes.GetValueOrDefault(sheet.ClassId)?.Name[language] ?? sheet.ClassId;
            Console.WriteLine($"{sheet.Id,-20} {sheet.Name,-20} {species} {@class} {language.Pick("niv.", "lvl")} {sheet.Level}  {language.Pick("PV", "HP")} {sheet.CurrentHitPoints}"
                + (Pregenerated.IsPregenerated(sheet.Id) ? language.Pick("  (prétiré)", "  (pregenerated)") : ""));
        }
        return 0;
    }

    public static int Show(CliContext context)
    {
        var (cli, language) = (context.Args, context.Language);
        var catalog = Srd521System.Instance.Catalog;
        var sheet = new CharacterRepository(context.Store).Find(Required(cli, 2, MissingCharacter));
        Console.WriteLine(new SheetFormatter(language).Format(Evaluate(sheet, catalog), catalog));
        return 0;
    }

    public static int Delete(CliContext context)
    {
        var (cli, language) = (context.Args, context.Language);
        var repository = new CharacterRepository(context.Store);
        var sheet = repository.Find(Required(cli, 2, MissingCharacter));
        repository.Delete(sheet);
        Console.WriteLine(language.Pick($"Personnage supprimé : {sheet.Name}.", $"Character deleted: {sheet.Name}."));
        return 0;
    }

    /// <summary>
    /// rpg character raise &lt;name&gt; --level &lt;n&gt; [--name &lt;new name&gt;]: a copy of a character (a pregenerated one, say) raised to level n with
    /// the recommended choices (<see cref="Builds.AtLevel"/>) and full Hit Points, saved as a character of the player (to start a game
    /// at the level of a campaign such as the one for levels 6 to 10).
    /// </summary>
    public static int Raise(CliContext context)
    {
        var (cli, language) = (context.Args, context.Language);
        var catalog = Srd521System.Instance.Catalog;
        var repository = new CharacterRepository(context.Store);
        var sheet = repository.Find(Required(cli, 2, MissingCharacter));
        int level = cli.GetInt("level", 0);
        if (level < 1)
            throw new LocalizedException("Niveau manquant : rpg character raise <nom> --level <n>.", "Missing level: rpg character raise <name> --level <n>.");
        var raised = CharacterCreation.WithFullHitPoints(Builds.AtLevel(sheet, level, catalog), catalog);
        var name = cli.Get("name") ?? $"{sheet.Name}{raised.Level}";
        raised = raised with { Name = name, Id = repository.NewId(name) };
        repository.Save(raised);
        Console.WriteLine(language.Pick($"Personnage enregistré : {raised.Name} (niveau {raised.Level}) — {Path.Combine(repository.Location, raised.Id + ".json")}",
            $"Character saved: {raised.Name} (level {raised.Level}) — {Path.Combine(repository.Location, raised.Id + ".json")}"));
        return 0;
    }

    /// <summary>rpg character condition &lt;name&gt; add|remove &lt;condition&gt; | exhaustion &lt;level&gt; | clear</summary>
    public static int Condition(CliContext context)
    {
        var (cli, language) = (context.Args, context.Language);
        var repository = new CharacterRepository(context.Store);
        var sheet = repository.Find(Required(cli, 2, MissingCharacter));
        var action = Required(cli, 3, new("Action manquante : add, remove, exhaustion ou clear.", "Missing action: add, remove, exhaustion or clear.")).ToLowerInvariant();
        var state = sheet.Conditions;
        var missingCondition = new LocalizedText("État manquant.", "Missing condition.");

        state = action switch
        {
            "add" => state.With(ParseCondition(Required(cli, 4, missingCondition))),
            "remove" => state.Without(ParseCondition(Required(cli, 4, missingCondition))),
            "exhaustion" => state.WithExhaustion(int.TryParse(Required(cli, 4, new("Niveau d’Épuisement manquant.", "Missing Exhaustion level.")), out var level)
                ? level
                : throw new LocalizedException("Le niveau d’Épuisement doit être un entier de 0 à 6.", "The Exhaustion level must be an integer from 0 to 6.")),
            "clear" => ConditionState.None,
            _ => throw new LocalizedException($"Action inconnue : {action}.", $"Unknown action: {action}."),
        };

        sheet = sheet.WithConditions(state);
        repository.Save(sheet);
        var names = sheet.ActiveConditions.Select(c => RulesText.Name(c)[language]).ToList();
        if (sheet.ExhaustionLevel > 0)
            names.Add($"{RulesText.Exhaustion[language]} {sheet.ExhaustionLevel}");
        Console.WriteLine($"{sheet.Name}{language.Pick(" : ", ": ")}{(names.Count == 0 ? language.Pick("aucun état", "no condition") : string.Join(", ", names))}.");
        return 0;
    }

    /// <summary>rpg rest &lt;name&gt; short|long [--dice N] [--seed N]: applies a rest to the stored character.</summary>
    public static int Rest(CliContext context)
    {
        var (cli, language) = (context.Args, context.Language);
        var repository = new CharacterRepository(context.Store);
        var sheet = repository.Find(Required(cli, 1, MissingCharacter));
        var kindText = RulesText.Normalize(Required(cli, 2, new("Type de repos manquant : court ou long.", "Missing rest kind: short or long.")));
        var kind = kindText switch
        {
            "court" or "short" => RestKind.Short,
            "long" => RestKind.Long,
            _ => throw new LocalizedException($"Type de repos inconnu : « {kindText} » (court ou long).", $"Unknown rest kind: \"{kindText}\" (short or long)."),
        };
        int? dice = cli.Get("dice") is { } text
            ? int.TryParse(text, out var n) && n >= 0 ? n : throw new LocalizedException("--dice doit être un entier positif ou nul.", "--dice must be a non-negative integer.")
            : null;

        var stats = Evaluate(sheet, Srd521System.Instance.Catalog);
        var result = kind == RestKind.Short
            ? Rests.ShortRest(stats, CliOptions.Random(cli), dice)
            : Rests.LongRest(stats);
        repository.Save(result.Sheet);
        Console.WriteLine($"{sheet.Name} — {kind.Name()[language]}");
        Console.WriteLine(result.Text[language]);
        return 0;
    }

    /// <summary>rpg check &lt;name&gt; &lt;skill or ability&gt; [--dc N] [--adv|--dis] [--sight] [--hearing] [--seed N]</summary>
    public static int Check(CliContext context)
    {
        var (cli, language) = (context.Args, context.Language);
        var catalog = Srd521System.Instance.Catalog;
        var sheet = new CharacterRepository(context.Store).Find(Required(cli, 1, MissingCharacter));
        var what = Required(cli, 2, new("Compétence ou caractéristique manquante.", "Missing skill or ability."));

        D20TestSpec spec;
        string label;
        if (RulesText.TryParseSkill(what, out var skill))
        {
            spec = D20TestSpec.Check(skill);
            label = language.Pick(
                $"Test {RulesText.OfAbility(spec.Ability)} ({RulesText.Name(skill)[language]})",
                $"{RulesText.Name(spec.Ability)[language]} ({RulesText.Name(skill)[language]}) check");
        }
        else if (RulesText.TryParseAbility(what, out var ability))
        {
            spec = D20TestSpec.Check(ability);
            label = language.Pick($"Test {RulesText.OfAbility(ability)}", $"{RulesText.Name(ability)[language]} check");
        }
        else
        {
            throw new LocalizedException($"Compétence ou caractéristique inconnue : « {what} ».", $"Unknown skill or ability: \"{what}\".");
        }

        spec = spec with
        {
            Dc = cli.Get("dc") is { } dc ? ParseDc(dc) : null,
            Situational = CliOptions.RollMode(cli),
            RequiresSight = cli.HasFlag("sight"),
            RequiresHearing = cli.HasFlag("hearing"),
        };
        return Resolve(sheet, catalog, spec, $"{sheet.Name} — {label}", cli, language);
    }

    /// <summary>rpg save &lt;name&gt; &lt;ability&gt; [--dc N] [--against &lt;condition&gt;] [--adv|--dis] [--seed N]</summary>
    public static int Save(CliContext context)
    {
        var (cli, language) = (context.Args, context.Language);
        var catalog = Srd521System.Instance.Catalog;
        var sheet = new CharacterRepository(context.Store).Find(Required(cli, 1, MissingCharacter));
        var what = Required(cli, 2, new("Caractéristique manquante.", "Missing ability."));
        if (!RulesText.TryParseAbility(what, out var ability))
            throw new LocalizedException($"Caractéristique inconnue : « {what} ».", $"Unknown ability: \"{what}\".");

        var spec = D20TestSpec.Save(ability) with
        {
            Dc = cli.Get("dc") is { } dc ? ParseDc(dc) : null,
            Against = cli.Get("against") is { } against ? ParseCondition(against) : null,
            Situational = CliOptions.RollMode(cli),
        };
        var label = language.Pick($"Jet de sauvegarde {RulesText.OfAbility(ability)}", $"{RulesText.Name(ability)[language]} saving throw");
        return Resolve(sheet, catalog, spec, $"{sheet.Name} — {label}", cli, language);
    }

    private static readonly LocalizedText MissingCharacter = new("Nom du personnage manquant.", "Missing character name.");

    private static int Resolve(CharacterSheet sheet, RulesCatalog catalog, D20TestSpec spec, string label, CliArgs cli, Language language)
    {
        var stats = Evaluate(sheet, catalog);
        var result = D20TestResolver.Resolve(stats.BuildTest(spec), CliOptions.Random(cli));
        Console.WriteLine(new SheetFormatter(language).Format(result, label));
        return 0;
    }

    private static CharacterStats Evaluate(CharacterSheet sheet, RulesCatalog catalog)
    {
        var evaluation = CharacterEvaluator.Evaluate(sheet, catalog);
        if (evaluation.Stats is null || evaluation.Errors.Count > 0)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"Fiche de {sheet.Name} invalide : {string.Join(" ", evaluation.Errors.Select(e => e[l]))}",
                $"Invalid character sheet for {sheet.Name}: {string.Join(" ", evaluation.Errors.Select(e => e[l]))}")));
        return evaluation.Stats;
    }

    private static Condition ParseCondition(string text) =>
        RulesText.TryParseCondition(text, out var condition)
            ? condition
            : throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"État inconnu : « {text} ». États : {string.Join(", ", Enum.GetValues<Condition>().Select(c => RulesText.Name(c)[l]))}.",
                $"Unknown condition: \"{text}\". Conditions: {string.Join(", ", Enum.GetValues<Condition>().Select(c => RulesText.Name(c)[l]))}.")));

    private static int ParseDc(string text) =>
        int.TryParse(text, out var dc) && dc is >= 1 and <= 40
            ? dc
            : throw new LocalizedException("--dc doit être un entier entre 1 et 40.", "--dc must be an integer between 1 and 40.");

    private static string Required(CliArgs cli, int index, LocalizedText error) =>
        cli.Positional.ElementAtOrDefault(index) ?? throw new LocalizedException(error);
}
