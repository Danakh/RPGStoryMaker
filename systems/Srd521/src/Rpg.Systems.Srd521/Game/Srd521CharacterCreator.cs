using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;
using Replay = Rpg.Game.Rules.CreationReplay<Rpg.Systems.Srd521.Characters.CharacterSheet>;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// SRD 5.2.1 character creation as a sequence of questions (see <see cref="ICharacterCreator"/>): name, species, background,
/// class, ability scores, every pending choice reported by <see cref="CharacterEvaluator"/>, then starting equipment.
/// Used by the web wizard and the CLI one (<c>ConsoleCreationWizard</c>). The answers are replayed on each call; a random
/// generation carries its seed in the chosen option's id, so replaying it gives the same dice.
/// </summary>
/// <param name="repository">Where <see cref="Create"/> saves; null when only <see cref="Build(IReadOnlyList{IReadOnlyList{string}})"/> is used.</param>
/// <param name="seeds">Seeds offered for a random generation of the ability scores (default: random), e.g. from the CLI's --seed.</param>
public sealed class Srd521CharacterCreator(Srd521GameRules rules, CharacterRepository? repository, Func<long>? seeds = null) : ICharacterCreator
{
    private RulesCatalog Catalog => rules.Catalog;

    private static LocalizedText T(string fr, string en) => new(fr, en);

    public CreationStep Next(IReadOnlyList<IReadOnlyList<string>> answers) =>
        Replay.Next(answers, Build, sheet => sheet is null ? null : Preview(sheet));

    public CharacterSummary Create(IReadOnlyList<IReadOnlyList<string>> answers) => Saved(characters => characters.Create(Build(answers), answers));

    public CharacterSummary Replace(string id, IReadOnlyList<IReadOnlyList<string>> answers) => Saved(characters => characters.Replace(id, Build(answers), answers));

    private CharacterSummary Saved(Func<CharacterRepository, CharacterSheet> save)
    {
        if (repository is null)
            throw new InvalidOperationException("This creator has no character repository to save to.");
        var sheet = save(repository);
        return rules.Characters(repository.Store).List().Single(c => c.Id == sheet.Id);
    }

    /// <summary>The character of complete answers, not saved (its id is "new"). Throws <see cref="LocalizedException"/> otherwise.</summary>
    public CharacterSheet Build(IReadOnlyList<IReadOnlyList<string>> answers) =>
        Replay.Complete(answers, Build, T("La création n’est pas terminée.", "The creation is not finished."));

    /// <summary>
    /// The pending choices of an existing character (after gaining a level), replaying <paramref name="answers"/>: the next
    /// question, or none when every choice is made. Same questions as during the creation.
    /// </summary>
    internal CreationStep NextChoice(CharacterSheet sheet, IReadOnlyList<IReadOnlyList<string>> answers) =>
        Replay.Next(answers, replay => ResolveChoices(replay, sheet), done => Preview(done ?? sheet, fullHitPoints: false));

    /// <summary>The character with every pending choice made from <paramref name="answers"/>; throws <see cref="LocalizedException"/> otherwise.</summary>
    internal CharacterSheet ResolveChoices(CharacterSheet sheet, IReadOnlyList<IReadOnlyList<string>> answers) =>
        Replay.Complete(answers, replay => ResolveChoices(replay, sheet), T("Des choix restent à faire.", "Choices remain to be made."));

    /// <summary>The character with every pending choice made without a player (the first option the rules accept); null when none is found.</summary>
    internal CharacterSheet? ResolveChoices(CharacterSheet sheet) => Replay.Automatic(replay => ResolveChoices(replay, sheet));

    private CharacterView? Preview(CharacterSheet sheet, bool fullHitPoints = true)
    {
        try
        {
            return rules.CreateCharacter(fullHitPoints ? CharacterCreation.WithFullHitPoints(sheet, Catalog) : sheet).View();
        }
        catch (Exception ex) when (ex is LocalizedException or KeyNotFoundException or InvalidOperationException)
        {
            return null; // not complete enough to be shown yet
        }
    }

    private CharacterSheet Build(Replay replay)
    {
        var name = replay.Ask(new CreationQuestion(T("Identité", "Identity"), T("Nom du personnage", "Character name"), CreationInputKind.Text) { Suggestions = CreationSuggestions.Names },
            answer => answer.Count == 1 && answer[0].Trim().Length is > 0 and <= 60 ? answer[0].Trim() : null,
            T("Entrez un nom (60 caractères au plus).", "Enter a name (at most 60 characters)."));

        var species = Choose(replay, T("Espèce", "Species"), T("Choisissez une espèce", "Choose a species"), Catalog.Species.Values.ToList(), s => s.Id, s => s.Name,
            s => LocalizedText.Create(l => $"{string.Join("/", s.Sizes.Select(z => RulesText.Name(z)[l]))}, {RulesText.Distance(s.Speed, l)} — {string.Join(", ", s.Traits.Select(t => t.Name[l]))}"),
            tooltip: s => LocalizedText.Create(l => string.Join("\n", s.Traits.Select(t => $"{t.Name[l]}{l.Pick(" : ", ": ")}{t.Description[l]}"))));
        var background = Choose(replay, T("Historique", "Background"), T("Choisissez un historique", "Choose a background"), Catalog.Backgrounds.Values.ToList(), b => b.Id, b => b.Name,
            b => LocalizedText.Create(l => $"{string.Join(", ", b.Abilities.Select(a => RulesText.Abbreviation(a)[l]))} — {l.Pick("don", "feat")} {Catalog.Feats[b.FeatId].Name[l]}"),
            tooltip: b => LocalizedText.Create(l => l.Pick("Ce qu’il faisait avant l’aventure. Il augmente les caractéristiques indiquées, donne des maîtrises et un don.",
                "What they did before adventuring. It raises the abilities shown and gives proficiencies and a feat.")
                + $"\n{Catalog.Feats[b.FeatId].Name[l]}{l.Pick(" : ", ": ")}{Catalog.Feats[b.FeatId].Description[l]}"));
        var @class = Choose(replay, T("Classe", "Class"), T("Choisissez une classe", "Choose a class"), Catalog.Classes.Values.ToList(), c => c.Id, c => c.Name,
            c => LocalizedText.Create(l => l.Pick($"d{c.HitDie}, caractéristique principale : ", $"d{c.HitDie}, primary ability: ")
                + string.Join(l.Pick(" ou ", " or "), c.PrimaryAbilities.Select(a => RulesText.Name(a)[l]))),
            tooltip: c => CreationHelp.OfClass(c.Id));

        var sheet = new CharacterSheet
        {
            Id = "new",
            Name = name,
            SpeciesId = species.Id,
            BackgroundId = background.Id,
            ClassId = @class.Id,
            // The player's own characters may take a level in another class when they gain one.
            Multiclassing = true,
            BaseAbilityScores = AbilityScores(replay, @class),
        };

        sheet = ResolveChoices(replay, sheet);

        var classOption = Choose(replay, T("Équipement", "Equipment"), LocalizedText.Create(l => l.Pick($"Équipement de départ ({@class.Name[l]})", $"Starting equipment ({@class.Name[l]})")),
            @class.Equipment.ToList(), o => o.Id, o => LocalizedText.Invariant($"Option {o.Id}"), DescribeEquipment, sheet, usual: @class.Equipment[0].Id);
        var backgroundOption = Choose(replay, T("Équipement", "Equipment"), LocalizedText.Create(l => l.Pick($"Équipement de départ ({background.Name[l]})", $"Starting equipment ({background.Name[l]})")),
            background.Equipment.ToList(), o => o.Id, o => LocalizedText.Invariant($"Option {o.Id}"), DescribeEquipment, sheet, usual: background.Equipment[0].Id);
        sheet = CharacterCreation.ApplyStartingEquipment(sheet, Catalog, classOption.Id, backgroundOption.Id);
        sheet = CharacterCreation.WithFullHitPoints(sheet, Catalog);
        // Pronouns then origin last, so that answers replayed by position before them keep their place.
        Pronouns[] offered = [Pronouns.She, Pronouns.He, Pronouns.They];
        var pronouns = replay.Ask<Pronouns?>(
            new CreationQuestion(T("Identité", "Identity"), T("Pronoms du personnage (comment le MJ en parle)", "The character's pronouns (how the GM speaks of them)"), CreationInputKind.Choice)
            {
                Options = [.. offered.Select(p => new CreationOption(p.ToString().ToLowerInvariant(), PronounsText.Label(p)!))],
            },
            answer => answer.Count == 1 && offered.FirstOrDefault(p => p.ToString().Equals(answer[0], StringComparison.OrdinalIgnoreCase)) is var found && found != Pronouns.Unstated ? found : null,
            sheet: sheet)!.Value;
        sheet = sheet with { Pronouns = pronouns };
        // The background already tells the past of a native or reincarnated hero.
        sheet = sheet with { Origin = HeroOrigin.Ask(replay, HeroOriginKind.Reincarnated, sheet) };
        // Resourceful: a Human starts each day with Heroic Inspiration.
        return CharacterEvaluator.Evaluate(sheet, Catalog).Stats?.ResourcefulSource is not null ? sheet with { HeroicInspiration = true } : sheet;
    }

    private const string Standard = "standard", PointBuy = "pointbuy", RollPrefix = "roll:";

    private AbilityScores AbilityScores(Replay replay, ClassDefinition @class)
    {
        var section = T("Caractéristiques", "Abilities");
        var tipOfClass = LocalizedText.Create(l => l.Pick("Conseil : placez votre meilleure valeur en ", "Tip: put your highest score in ")
            + string.Join(l.Pick(" ou ", " or "), @class.PrimaryAbilities.Select(a => RulesText.Name(a)[l])) + ".");
        // A new seed each time the question is asked; once chosen, it is part of the answer.
        var rollId = RollPrefix + (seeds?.Invoke() ?? Random.Shared.NextInt64(1, long.MaxValue));
        var method = replay.Ask(new CreationQuestion(section, T("Méthode de génération des valeurs de caractéristique", "Ability score generation method"), CreationInputKind.Choice)
            {
                Options =
                [
                    new(Standard, T("Série standard (15, 14, 13, 12, 10, 8)", "Standard array (15, 14, 13, 12, 10, 8)"))
                        { Tooltip = T("Six valeurs équilibrées, à placer où vous voulez. Le plus simple.", "Six balanced scores to place where you like. The simplest.") },
                    new(PointBuy, LocalizedText.Create(l => l.Pick($"Achat de points ({AbilityScoreGeneration.PointBuyBudget} points, valeurs de 8 à 15)",
                        $"Point buy ({AbilityScoreGeneration.PointBuyBudget} points, scores from 8 to 15)")))
                        { Tooltip = T("Vous composez vos valeurs vous-même : plus une valeur est haute, plus elle coûte.", "You make up your own scores: the higher a score, the more it costs.") },
                    new(rollId, T("Tirage aléatoire (4d6, on garde les 3 meilleurs, six fois)", "Random generation (4d6, keep the 3 highest, six times)"))
                        { Tooltip = T("Le hasard décide : le personnage peut être plus fort, ou plus faible, que la moyenne.", "Chance decides: the character may be stronger, or weaker, than average.") },
                ],
                Default = Standard,
                Help = tipOfClass,
            },
            answer => answer.Count == 1 && (answer[0] is Standard or PointBuy || (answer[0].StartsWith(RollPrefix, StringComparison.Ordinal) && ulong.TryParse(answer[0][RollPrefix.Length..], out _)))
                ? answer[0] : null);

        var slots = Abilities.AbilityScores.All.Select(a => new CreationOption(a.ToString(), RulesText.Name(a)) { Tooltip = CreationHelp.Of(a) }).ToList();
        var tip = LocalizedText.Create(l => tipOfClass[l] + " " + CreationHelp.Modifier[l]);
        var advised = Pregenerated.OfClass(@class.Id)?.BaseAbilityScores;
        if (method == PointBuy)
        {
            LocalizedText? error = null;
            var question = new CreationQuestion(section, T("Achat de points : valeur de chaque caractéristique", "Point buy: score of each ability"), CreationInputKind.Numbers)
            {
                Options = slots,
                Minimum = 8,
                Maximum = 15,
                Suggested = advised is null ? null : [.. Abilities.AbilityScores.All.Select(a => advised[a].ToString())],
                Help = LocalizedText.Create(l => tip[l] + l.Pick(
                    $" Coût : 8 → 0, 9 → 1, 10 → 2, 11 → 3, 12 → 4, 13 → 5, 14 → 7, 15 → 9 ; budget {AbilityScoreGeneration.PointBuyBudget} points.",
                    $" Cost: 8 → 0, 9 → 1, 10 → 2, 11 → 3, 12 → 4, 13 → 5, 14 → 7, 15 → 9; budget {AbilityScoreGeneration.PointBuyBudget} points.")),
            };
            return replay.Ask(question, answer =>
            {
                if (answer.Count != 6 || !answer.All(a => int.TryParse(a, out _)))
                    return null;
                var values = answer.Select(int.Parse).ToArray();
                var scores = new AbilityScores(values[0], values[1], values[2], values[3], values[4], values[5]);
                if (AbilityScoreGeneration.PointBuyCost(scores) is not { } cost)
                    return null;
                if (cost > AbilityScoreGeneration.PointBuyBudget)
                {
                    error = LocalizedText.Create(l => l.Pick($"{cost} points dépensés pour un budget de {AbilityScoreGeneration.PointBuyBudget}.",
                        $"{cost} points spent for a budget of {AbilityScoreGeneration.PointBuyBudget}."));
                    return null;
                }
                return scores;
            }, T("Six valeurs entières de 8 à 15 attendues.", "Six whole scores from 8 to 15 expected."), () => error);
        }

        IReadOnlyList<int> values;
        LocalizedText help = tip;
        if (method.StartsWith(RollPrefix, StringComparison.Ordinal))
        {
            var rolls = AbilityScoreGeneration.Roll(new SeededRandomSource(ulong.Parse(method[RollPrefix.Length..])));
            values = rolls.Select(r => r.Total).OrderDescending().ToList();
            help = LocalizedText.Create(l => l.Pick("Tirages : ", "Rolls: ") + string.Join(" ; ", rolls.Select(r => r.Describe(l))) + "\n" + tip[l]);
        }
        else
        {
            values = AbilityScoreGeneration.StandardArray;
        }

        var assign = new CreationQuestion(section, T("Placez chaque valeur sur une caractéristique", "Place each score on an ability"), CreationInputKind.Assign)
        {
            Options = slots,
            Values = values.Select(v => v.ToString()).ToList(),
            // The highest value on the ability the class needs most, and so on.
            Suggested = advised is null ? null : [.. Abilities.AbilityScores.All.OrderByDescending(a => advised[a]).Select(a => a.ToString())],
            Help = help,
        };
        return replay.Ask(assign, answer =>
        {
            if (answer.Count != values.Count || answer.Distinct().Count() != answer.Count || !answer.All(a => Enum.TryParse<Ability>(a, out _)))
                return null;
            return Abilities.AbilityScores.FromDictionary(answer.Select((a, i) => (Ability: Enum.Parse<Ability>(a), Value: values[i])).ToDictionary(p => p.Ability, p => p.Value));
        }, T("Chaque valeur doit aller sur une caractéristique différente.", "Each score must go to a different ability."));
    }

    private CharacterSheet ResolveChoices(Replay replay, CharacterSheet sheet)
    {
        while (true)
        {
            var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);
            if (evaluation.Stats is null)
                throw new LocalizedException(LocalizedText.Create(l => string.Join(" ", evaluation.Errors.Select(e => e[l]))));
            if (evaluation.PendingChoices.Count == 0)
            {
                if (evaluation.Errors.Count > 0)
                    throw new LocalizedException(LocalizedText.Create(l => l.Pick("Personnage invalide : ", "Invalid character: ") + string.Join(" ", evaluation.Errors.Select(e => e[l]))));
                return sheet;
            }

            var choice = evaluation.PendingChoices[0];
            var options = choice.Options.Select(o => new CreationOption(o.Id, o.Name, o.Description) { Tooltip = Tooltip(choice.Kind, o.Id) }).ToList();
            var advised = Builds.Advised(sheet, choice);
            CharacterSheet updated;
            switch (choice.Kind)
            {
                case PendingChoiceKind.Size:
                    var size = replay.Ask(new CreationQuestion(choice.Source, choice.Prompt, CreationInputKind.Choice) { Options = options },
                        answer => answer.Count == 1 && options.Any(o => o.Id == answer[0]) ? answer[0] : null, sheet: sheet);
                    updated = sheet with { Size = Enum.Parse<Size>(size) };
                    break;

                case PendingChoiceKind.AbilityIncreases:
                    updated = sheet with { AbilityIncreases = Increases(replay, sheet, choice, options) };
                    break;

                case PendingChoiceKind.AbilityScoreIncrease:
                    updated = sheet.WithChoice(choice.ChoiceId, ScoreIncrease(replay, sheet, choice, options, advised));
                    break;

                default:
                    if (options.Count == 0)
                        throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Aucune option disponible pour : {choice.Prompt[l]}.", $"No option available for: {choice.Prompt[l]}.")));
                    var question = new CreationQuestion(choice.Source, choice.Prompt, choice.Count == 1 ? CreationInputKind.Choice : CreationInputKind.MultiChoice)
                    {
                        Options = options,
                        Count = choice.Count,
                        Default = choice.Count == 1 ? advised?[0] : null,
                        Suggested = choice.Count == 1 ? null : advised,
                    };
                    // A selection can be valid on its own but conflict with another one (e.g. a skill obtained twice).
                    LocalizedText? conflict = null;
                    var selection = replay.Ask(question, answer =>
                    {
                        if (answer.Count != choice.Count || answer.Distinct().Count() != answer.Count || !answer.All(a => options.Any(o => o.Id == a)))
                            return null;
                        var newErrors = CharacterEvaluator.Evaluate(sheet.WithChoice(choice.ChoiceId, answer.ToList()), Catalog).Errors.Except(evaluation.Errors).ToList();
                        if (newErrors.Count > 0)
                        {
                            conflict = LocalizedText.Create(l => string.Join(" ", newErrors.Select(e => e[l])));
                            return null;
                        }
                        return answer.ToList();
                    }, LocalizedText.Create(l => l.Pick($"Choisissez {choice.Count} option(s) différente(s).", $"Choose {choice.Count} different option(s).")), () => conflict, sheet);
                    updated = sheet.WithChoice(choice.ChoiceId, selection);
                    break;
            }
            sheet = updated;
        }
    }

    private static Dictionary<Ability, int> Increases(Replay replay, CharacterSheet sheet, PendingChoice choice, List<CreationOption> options)
    {
        var abilities = options.Select(o => Enum.Parse<Ability>(o.Id)).ToList();
        var current = LocalizedText.Create(l => l.Pick("Valeurs actuelles : ", "Current scores: ")
            + string.Join(", ", abilities.Select(a => $"{RulesText.Abbreviation(a)[l]} {sheet.BaseAbilityScores[a]}")));
        var needed = Pregenerated.OfClass(sheet.ClassId)?.BaseAbilityScores;
        string? Usual(IEnumerable<CreationOption> among) =>
            needed is null ? null : among.MaxBy(o => needed[Enum.Parse<Ability>(o.Id)])?.Id;
        var pattern = replay.Ask(new CreationQuestion(choice.Source, choice.Prompt, CreationInputKind.Choice)
            {
                Default = "2-1",
                Options = [new("2-1", T("+2 à l’une, +1 à une autre", "+2 to one, +1 to another")), new("1-1-1", T("+1 à chacune des trois", "+1 to all three"))],
                Help = current,
            },
            answer => answer.Count == 1 && answer[0] is "2-1" or "1-1-1" ? answer[0] : null, sheet: sheet);
        if (pattern == "1-1-1")
            return abilities.ToDictionary(a => a, _ => 1);

        var plusTwo = replay.Ask(new CreationQuestion(choice.Source, T("Caractéristique recevant +2", "Ability receiving +2"), CreationInputKind.Choice) { Options = options, Default = Usual(options), Help = current },
            answer => answer.Count == 1 && options.Any(o => o.Id == answer[0]) ? answer[0] : null, sheet: sheet);
        var plusOne = replay.Ask(new CreationQuestion(choice.Source, T("Caractéristique recevant +1", "Ability receiving +1"), CreationInputKind.Choice)
            {
                Options = options.Where(o => o.Id != plusTwo).ToList(),
                Default = Usual(options.Where(o => o.Id != plusTwo)),
                Help = current,
            },
            answer => answer.Count == 1 && answer[0] != plusTwo && options.Any(o => o.Id == answer[0]) ? answer[0] : null, sheet: sheet);
        return new Dictionary<Ability, int> { [Enum.Parse<Ability>(plusTwo)] = 2, [Enum.Parse<Ability>(plusOne)] = 1 };
    }

    /// <summary>
    /// An Ability Score Improvement (2 points: +2 to one ability or +1 to two) or a single +1 (Grappler): one ability id per
    /// point. The options' descriptions are the current scores; an ability at the maximum is not offered.
    /// </summary>
    private static List<string> ScoreIncrease(Replay replay, CharacterSheet sheet, PendingChoice choice, List<CreationOption> options, IReadOnlyList<string>? advised)
    {
        if (options.Count == 0)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Aucune option disponible pour : {choice.Prompt[l]}.", $"No option available for: {choice.Prompt[l]}.")));
        var current = LocalizedText.Create(l => l.Pick("Valeurs actuelles : ", "Current scores: ")
            + string.Join(", ", options.Select(o => $"{RulesText.Abbreviation(Enum.Parse<Ability>(o.Id))[l]} {o.Description?[l]}")) + l.Pick(" (20 au maximum).", " (20 at most)."));
        Func<IReadOnlyList<string>, string?> one(IReadOnlyList<CreationOption> among) =>
            answer => answer.Count == 1 && among.Any(o => o.Id == answer[0]) ? answer[0] : null;

        if (choice.Count == 1)
            return [replay.Ask(new CreationQuestion(choice.Source, choice.Prompt, CreationInputKind.Choice) { Options = options, Default = advised?[0], Help = current }, one(options), sheet: sheet)];

        // +2 only to an ability that stays at 20 or less.
        var plusTwoOptions = options.Where(o => int.TryParse(o.Description?.English, out int score) && score <= 18).ToList();
        var usualPattern = advised is [var first, var second] ? first == second ? "2" : "1-1" : null;
        var patterns = new List<CreationOption>();
        if (plusTwoOptions.Count > 0)
            patterns.Add(new("2", T("+2 à une caractéristique", "+2 to one ability score")));
        if (options.Count > 1)
            patterns.Add(new("1-1", T("+1 à deux caractéristiques", "+1 to two ability scores")));
        var pattern = replay.Ask(new CreationQuestion(choice.Source, choice.Prompt, CreationInputKind.Choice) { Options = patterns, Default = patterns.FirstOrDefault(p => p.Id == usualPattern)?.Id, Help = current }, one(patterns), sheet: sheet);
        if (pattern == "2")
        {
            var ability = replay.Ask(new CreationQuestion(choice.Source, T("Caractéristique recevant +2", "Ability receiving +2"), CreationInputKind.Choice) { Options = plusTwoOptions, Default = usualPattern == "2" ? plusTwoOptions.FirstOrDefault(o => o.Id == advised![0])?.Id : null, Help = current },
                one(plusTwoOptions), sheet: sheet);
            return [ability, ability];
        }
        var pair = replay.Ask(new CreationQuestion(choice.Source, T("Caractéristiques recevant +1", "Abilities receiving +1"), CreationInputKind.MultiChoice) { Options = options, Count = 2, Suggested = usualPattern == "1-1" ? advised : null, Help = current },
            answer => answer.Count == 2 && answer[0] != answer[1] && answer.All(a => options.Any(o => o.Id == a)) ? answer.ToList() : null,
            T("Choisissez deux caractéristiques différentes.", "Choose two different abilities."), sheet: sheet);
        return pair;
    }

    /// <summary>What an option of a pending choice is for, when its name does not say it and its description neither.</summary>
    private LocalizedText? Tooltip(PendingChoiceKind kind, string id) => kind switch
    {
        PendingChoiceKind.Skills or PendingChoiceKind.Expertise => CreationHelp.Of(Enum.Parse<Skill>(id)),
        PendingChoiceKind.AbilityIncreases or PendingChoiceKind.AbilityScoreIncrease or PendingChoiceKind.SpellcastingAbility => CreationHelp.Of(Enum.Parse<Ability>(id)),
        PendingChoiceKind.WeaponMastery when Catalog.Items[id] is WeaponDefinition { Mastery: { } mastery } => CreationHelp.Of(mastery),
        _ => null,
    };

    private static TItem Choose<TItem>(Replay replay, LocalizedText section, LocalizedText prompt, IReadOnlyList<TItem> items,
        Func<TItem, string> id, Func<TItem, LocalizedText> label, Func<TItem, LocalizedText> description, CharacterSheet? sheet = null,
        Func<TItem, LocalizedText?>? tooltip = null, string? usual = null)
    {
        var question = new CreationQuestion(section, prompt, CreationInputKind.Choice)
        {
            Options = items.Select(i => new CreationOption(id(i), label(i), description(i)) { Tooltip = tooltip?.Invoke(i) }).ToList(),
            Default = usual,
        };
        return replay.Ask(question, answer => answer.Count == 1 ? items.FirstOrDefault(i => id(i) == answer[0]) : default, sheet: sheet)!;
    }

    private LocalizedText DescribeEquipment(EquipmentOption option) => LocalizedText.Create(l =>
    {
        var items = option.Items.Select(i =>
        {
            var name = i.ItemId.StartsWith(CharacterCreation.ChoiceItemPrefix, StringComparison.Ordinal)
                ? l.Pick("l’objet choisi", "the chosen item")
                : Catalog.Items[i.ItemId].Name[l];
            return i.Quantity > 1 ? $"{name} ×{i.Quantity}" : name;
        });
        return string.Join(", ", items.Append(option.GoldAmount.Format(l)));
    });
}
