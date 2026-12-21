using Rpg.Game.Rules;
using Rpg.Game.Storage;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;
using Replay = Rpg.Game.Rules.CreationReplay<Rpg.Systems.Hitloaw.Characters.CharacterSheet>;

namespace Rpg.Systems.Hitloaw.Game;

/// <summary>The player's Hitloaw characters, then the pregenerated ones.</summary>
public sealed class CharacterRepository(IDocumentStore store) : SheetRepository<CharacterSheet>(store, CharacterSheet.JsonOptions)
{
    protected override string IdOf(CharacterSheet sheet) => sheet.Id;
    protected override string NameOf(CharacterSheet sheet) => sheet.Name;
    protected override IReadOnlyList<CharacterSheet> Shipped => Pregenerated.All;
}

/// <summary>The characters as the applications see them.</summary>
public sealed class CharacterStore(IDocumentStore store) : ICharacterStore
{
    public CharacterRepository Repository { get; } = new(store);

    public IReadOnlyList<CharacterSummary> List() =>
        [.. Repository.All().Select(s => new CharacterSummary(s.Id, s.Name, new HitloawCharacter(s).Summary, Repository.IsPregenerated(s.Id)))];

    public IPlayerCharacter Load(string idOrName) => new HitloawCharacter(Repository.Find(idOrName));

    public ICharacterCreator Creator => new HitloawCharacterCreator(Repository);

    public IReadOnlyList<string> SuggestedCompanions(string heroId) => [Pregenerated.CompanionFor(Repository.Find(heroId)).Id];
}

/// <summary>Creation of a native hero (RULES.md, 3) as questions, the answers replayed at each call.</summary>
public sealed class HitloawCharacterCreator(CharacterRepository repository) : ICharacterCreator
{
    private static LocalizedText T(string fr, string en) => new(fr, en);

    public CreationStep Next(IReadOnlyList<IReadOnlyList<string>> answers) =>
        Replay.Next(answers, Build, sheet => sheet is null ? null : new HitloawCharacter(sheet).View());

    public CharacterSummary Create(IReadOnlyList<IReadOnlyList<string>> answers)
    {
        var sheet = Replay.Complete(answers, Build, T("La création n'est pas terminée.", "The creation is not finished."));
        sheet = sheet with { Id = repository.NewId(sheet.Name) };
        repository.Save(sheet);
        return new CharacterSummary(sheet.Id, sheet.Name, new HitloawCharacter(sheet).Summary);
    }

    private static CharacterSheet Build(Replay replay)
    {
        var catalog = Catalog.Instance;
        var stats = Enum.GetValues<Stat>();
        var statOptions = stats.Select(s => new CreationOption(s.ToString().ToLowerInvariant(), Terms.Name(s))).ToList();

        var name = replay.Answer(new(T("Identité", "Identity"), T("Nom du personnage", "Character name"), CreationInputKind.Text),
                a => a[0].Trim().Length > 40 ? T("40 caractères au plus.", "40 characters at most.") : null);

        var speciesAnswer = replay.Answer(new(T("Espèce", "Species"), T("Quelle est son espèce ?", "What is their species?"), CreationInputKind.Choice)
            {
                Options = [.. catalog.Species.Select(s => new CreationOption(s.Id, s.Name, LocalizedText.Create(l => (s.FreePoint ? l.Pick("+1 à un attribut au choix", "+1 to one attribute of your choice")
                    : string.Join(", ", s.Attributes.Select(a => $"{(a.Value > 0 ? "+" : "−")}{Math.Abs(a.Value)} {Terms.Short(a.Key)[l]}"))) + ". " + s.Trait[l])))],
            });
        var species = catalog.FindSpecies(speciesAnswer[0]);

        Stat? free = null;
        if (species.FreePoint)
        {
            var freeAnswer = replay.Answer(new(T("Espèce", "Species"), T("À quel attribut va le +1 des Humains ?", "Which attribute gets the Humans' +1?"), CreationInputKind.Choice) { Options = statOptions });
            free = Enum.Parse<Stat>(freeAnswer[0], ignoreCase: true);
        }

        var points = replay.Answer(new(T("Attributs", "Attributes"), T("Répartissez 3 points, 2 au plus dans un attribut", "Spread 3 points, at most 2 in one attribute"), CreationInputKind.Numbers)
            {
                Options = [.. stats.Select((s, i) => statOptions[i] with { Description = StatRole(s) })],
                Minimum = 0,
                Maximum = CharacterBuilder.MaximumPerAttribute,
                Total = CharacterBuilder.Points,
                Help = LocalizedText.Create(l => l.Pick("Avant ces points : ", "Before these points: ") + string.Join(", ", CharacterBuilder.Attributes(species, new Dictionary<Stat, int>(), free).Select(a => $"{Terms.Short(a.Key)[l]} {a.Value}"))),
            });
        var added = stats.Select((s, i) => (s, int.Parse(points[i]))).ToDictionary(p => p.s, p => p.Item2);

        var start = replay.Answer(new(T("Départ", "Start"), T("Que faisait-il jusqu'ici ?", "What did they do until now?"), CreationInputKind.Choice)
            {
                Options =
                [
                    new(CharacterBuilder.Villager, T("Villageois, niveau 5", "Villager, level 5"), T("Un métier, 10 d'argent, un toit et des gens qui le connaissent au village", "A trade, 10 silver, a roof and people who know them in the village")),
                    new(CharacterBuilder.Explorer, T("Explorateur, niveau 5", "Explorer, level 5"), T("Apprenti porteur ou guide : Formation de groupe, Coffre d'objets, Marche du labyrinthe, à l'aise dans les labyrinthes ; 5 d'argent", "A porter or guide's apprentice: Form Party, Item Box, Labyrinth Walk, at ease in labyrinths; 5 silver")),
                ],
            });

        var trade = replay.Answer(new(T("Origine", "Origin"), T("Le métier de sa famille", "Their family's trade"), CreationInputKind.Choice)
            {
                Options = [.. catalog.Fields.Where(f => f.Trade).Select(f => new CreationOption(f.Id, f.Name))],
                Help = T("Un domaine d'aptitude tant qu'il reste Villageois.", "A field of aptitude as long as they stay a Villager."),
            });

        var origin = replay.Answer(new(T("Origine", "Origin"), T("Son village, sa famille et la personne qui compte pour lui", "Their village, their family and the person who matters to them"), CreationInputKind.Text));

        return CharacterBuilder.Native("new", name[0].Trim(), species, CharacterBuilder.Attributes(species, added, free), start[0], trade[0], origin[0].Trim());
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
