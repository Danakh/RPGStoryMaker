using System.Text.Json;
using Rpg.Game.Rules;
using Rpg.Game.Storage;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw.Game;

/// <summary>The player's characters (one JSON document each), then the pregenerated ones.</summary>
public sealed class CharacterStore(IDocumentStore store) : ICharacterStore
{
    public IReadOnlyList<CharacterSummary> List() =>
        [.. All().Select(s => new CharacterSummary(s.Id, s.Name, new HitloawCharacter(s).Summary, Pregenerated.IsPregenerated(s.Id)))];

    private IEnumerable<CharacterSheet> All() => store.List(Collections.Characters).Select(d => Read(d.Id)).OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Concat(Pregenerated.All);

    private CharacterSheet Read(string id) => JsonSerializer.Deserialize<CharacterSheet>(store.Read(Collections.Characters, id) ?? "null", CharacterSheet.JsonOptions)
        ?? throw new InvalidDataException($"Empty character document: {id}.");

    /// <summary>By id or name (case and accents ignored), the player's first.</summary>
    public CharacterSheet Find(string idOrName)
    {
        var key = TextKeys.Normalize(idOrName);
        return All().FirstOrDefault(s => s.Id == idOrName || TextKeys.Normalize(s.Name) == key)
            ?? throw new LocalizedException($"Personnage introuvable : « {idOrName} ».", $"Character not found: \"{idOrName}\".");
    }

    public IPlayerCharacter Load(string idOrName) => new HitloawCharacter(Find(idOrName));

    public ICharacterCreator Creator => new HitloawCharacterCreator(this);

    public IReadOnlyList<string> SuggestedCompanions(string heroId) => [Pregenerated.CompanionFor(Find(heroId)).Id];

    public void Save(CharacterSheet sheet)
    {
        if (Pregenerated.IsPregenerated(sheet.Id))
            throw new LocalizedException($"{sheet.Name} est un personnage prétiré : il ne se modifie pas.", $"{sheet.Name} is a pregenerated character: it cannot be changed.");
        store.Write(Collections.Characters, sheet.Id, JsonSerializer.Serialize(sheet, CharacterSheet.JsonOptions));
    }

    /// <summary>Slug of the name, suffixed when taken.</summary>
    public string NewId(string name)
    {
        var slug = TextKeys.Normalize(name) is { Length: > 0 } key && key.All(char.IsAsciiLetterOrDigit) ? key : "character";
        var id = slug;
        for (int i = 2; store.Exists(Collections.Characters, id); i++)
            id = $"{slug}-{i}";
        return id;
    }
}

/// <summary>Creation of a native hero (RULES.md, 3) as questions, the answers replayed at each call.</summary>
public sealed class HitloawCharacterCreator(CharacterStore store) : ICharacterCreator
{
    private static LocalizedText T(string fr, string en) => new(fr, en);

    public CreationStep Next(IReadOnlyList<IReadOnlyList<string>> answers) => Replay(answers, out _);

    public CharacterSummary Create(IReadOnlyList<IReadOnlyList<string>> answers)
    {
        var step = Replay(answers, out var sheet);
        if (sheet is null)
            throw new LocalizedException(step.Error ?? T("La création n'est pas terminée.", "The creation is not finished."));
        sheet = sheet with { Id = store.NewId(sheet.Name) };
        store.Save(sheet);
        return new CharacterSummary(sheet.Id, sheet.Name, new HitloawCharacter(sheet).Summary);
    }

    private static CreationStep Replay(IReadOnlyList<IReadOnlyList<string>> answers, out CharacterSheet? sheet)
    {
        sheet = null;
        int index = 0;
        CreationStep? stop = null;
        // Reads the next answer; when it is missing or wrong, the creation stops at this question.
        IReadOnlyList<string>? Ask(CreationQuestion question, Func<IReadOnlyList<string>, LocalizedText?>? check = null)
        {
            if (index >= answers.Count)
            {
                stop = new CreationStep(index, question, null, null);
                return null;
            }
            var answer = answers[index];
            var error = question.Kind switch
            {
                CreationInputKind.Choice when answer.Count != 1 || question.Options.All(o => o.Id != answer[0]) => T("Choisissez une des propositions.", "Choose one of the options."),
                CreationInputKind.Text when answer.Count != 1 || string.IsNullOrWhiteSpace(answer[0]) || answer[0].Length > 300 => T("Un texte est attendu (300 caractères au plus).", "A text is expected (300 characters at most)."),
                CreationInputKind.Numbers when answer.Count != question.Options.Count || answer.Any(a => !int.TryParse(a, out int n) || n < question.Minimum || n > question.Maximum)
                    => T($"{question.Options.Count} nombres de {question.Minimum} à {question.Maximum}.", $"{question.Options.Count} numbers from {question.Minimum} to {question.Maximum}."),
                _ => check?.Invoke(answer),
            };
            if (error is not null)
            {
                stop = new CreationStep(index, question, error, null);
                return null;
            }
            index++;
            return answer;
        }

        var catalog = Catalog.Instance;
        var stats = Enum.GetValues<Stat>();
        var statOptions = stats.Select(s => new CreationOption(s.ToString().ToLowerInvariant(), Terms.Name(s))).ToList();

        if (Ask(new(T("Identité", "Identity"), T("Nom du personnage", "Character name"), CreationInputKind.Text),
                a => a[0].Trim().Length > 40 ? T("40 caractères au plus.", "40 characters at most.") : null) is not { } name)
            return stop!;

        if (Ask(new(T("Espèce", "Species"), T("Quelle est son espèce ?", "What is their species?"), CreationInputKind.Choice)
            {
                Options = [.. catalog.Species.Select(s => new CreationOption(s.Id, s.Name, LocalizedText.Create(l => (s.FreePoint ? l.Pick("+1 à un attribut au choix", "+1 to one attribute of your choice")
                    : string.Join(", ", s.Attributes.Select(a => $"{(a.Value > 0 ? "+" : "−")}{Math.Abs(a.Value)} {Terms.Short(a.Key)[l]}"))) + ". " + s.Trait[l])))],
            }) is not { } speciesAnswer)
            return stop!;
        var species = catalog.FindSpecies(speciesAnswer[0]);

        Stat? free = null;
        if (species.FreePoint)
        {
            if (Ask(new(T("Espèce", "Species"), T("À quel attribut va le +1 des Humains ?", "Which attribute gets the Humans' +1?"), CreationInputKind.Choice) { Options = statOptions }) is not { } freeAnswer)
                return stop!;
            free = Enum.Parse<Stat>(freeAnswer[0], ignoreCase: true);
        }

        if (Ask(new(T("Attributs", "Attributes"), T("Répartissez 3 points, 2 au plus dans un attribut", "Spread 3 points, at most 2 in one attribute"), CreationInputKind.Numbers)
            {
                Options = [.. stats.Select((s, i) => statOptions[i] with { Description = StatRole(s) })],
                Minimum = 0,
                Maximum = CharacterBuilder.MaximumPerAttribute,
                Help = LocalizedText.Create(l => l.Pick("Avant ces points : ", "Before these points: ") + string.Join(", ", CharacterBuilder.Attributes(species, new Dictionary<Stat, int>(), free).Select(a => $"{Terms.Short(a.Key)[l]} {a.Value}"))),
            }, a => a.Sum(int.Parse) == CharacterBuilder.Points ? null : T("Le total doit faire 3.", "The total must be 3.")) is not { } points)
            return stop!;
        var added = stats.Select((s, i) => (s, int.Parse(points[i]))).ToDictionary(p => p.s, p => p.Item2);

        if (Ask(new(T("Départ", "Start"), T("Que faisait-il jusqu'ici ?", "What did they do until now?"), CreationInputKind.Choice)
            {
                Options =
                [
                    new(CharacterBuilder.Villager, T("Villageois, niveau 5", "Villager, level 5"), T("Un métier, 10 d'argent, un toit et des gens qui le connaissent au village", "A trade, 10 silver, a roof and people who know them in the village")),
                    new(CharacterBuilder.Explorer, T("Explorateur, niveau 5", "Explorer, level 5"), T("Apprenti porteur ou guide : Formation de groupe, Coffre d'objets, Marche du labyrinthe, à l'aise dans les labyrinthes ; 5 d'argent", "A porter or guide's apprentice: Form Party, Item Box, Labyrinth Walk, at ease in labyrinths; 5 silver")),
                ],
            }) is not { } start)
            return stop!;

        if (Ask(new(T("Origine", "Origin"), T("Le métier de sa famille", "Their family's trade"), CreationInputKind.Choice)
            {
                Options = [.. catalog.Fields.Where(f => f.Trade).Select(f => new CreationOption(f.Id, f.Name))],
                Help = T("Un domaine d'aptitude tant qu'il reste Villageois.", "A field of aptitude as long as they stay a Villager."),
            }) is not { } trade)
            return stop!;

        if (Ask(new(T("Origine", "Origin"), T("Son village, sa famille et la personne qui compte pour lui", "Their village, their family and the person who matters to them"), CreationInputKind.Text)) is not { } origin)
            return stop!;

        sheet = CharacterBuilder.Native("new", name[0].Trim(), species, CharacterBuilder.Attributes(species, added, free), start[0], trade[0], origin[0].Trim());
        return new CreationStep(index, null, null, new HitloawCharacter(sheet).View());
    }

    private static LocalizedText StatRole(Stat stat) => stat switch
    {
        Stat.Str => T("dégâts des armes", "weapon damage"),
        Stat.Vit => T("PV, endurance", "HP, endurance"),
        Stat.Agi => T("Esquive, initiative, discrétion", "Evasion, initiative, stealth"),
        Stat.Dex => T("Précision, gestes précis", "Accuracy, precise work"),
        Stat.Int => T("magie, savoir, remarquer", "magic, knowledge, noticing"),
        _ => T("PM, soins, volonté, relations", "MP, healing, willpower, dealing with people"),
    };
}
