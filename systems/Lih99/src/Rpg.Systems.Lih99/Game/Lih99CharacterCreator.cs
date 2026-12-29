using Rpg.Game.Rules;
using Rpg.Game.Storage;
using Rpg.Localization;
using Rpg.Systems.Lih99.Characters;
using Rpg.Systems.Lih99.Definitions;
using Replay = Rpg.Game.Rules.CreationReplay<Rpg.Systems.Lih99.Characters.CharacterSheet>;

namespace Rpg.Systems.Lih99.Game;

/// <summary>The player's LIH99 characters, then the pregenerated ones.</summary>
public sealed class CharacterRepository(IDocumentStore store) : SheetRepository<CharacterSheet>(store, CharacterSheet.JsonOptions)
{
    protected override string IdOf(CharacterSheet sheet) => sheet.Id;
    protected override string NameOf(CharacterSheet sheet) => sheet.Name;
    protected override CharacterSheet WithIdentity(CharacterSheet sheet, string id, string name) => sheet with { Id = id, Name = name };
    protected override IReadOnlyList<CharacterSheet> Shipped => Pregenerated.All;
}

/// <summary>The characters as the applications see them.</summary>
public sealed class CharacterStore(IDocumentStore store) : ICharacterStore
{
    public CharacterRepository Repository { get; } = new(store);

    public IReadOnlyList<CharacterSummary> List() =>
        [.. Repository.All().Select(s => new CharacterSummary(s.Id, s.Name, new Lih99Character(s).Summary, Repository.IsPregenerated(s.Id)))];

    public IPlayerCharacter Load(string idOrName) => new Lih99Character(Repository.Find(idOrName));

    public ICharacterCreator Creator => new Lih99CharacterCreator(Repository);

    public IReadOnlyList<IReadOnlyList<string>>? Answers(string id) => Repository.Answers(id);

    public void Rename(string id, string name) => Repository.Rename(id, name);

    public void Delete(string id) => Repository.Delete(id);

    public Rpg.AI.GeneratedImage? ShippedPortrait(string id) => Pregenerated.Portrait(id);

    /// <summary>None: a game starts without companions (<see cref="Lih99GameRules.StartsWithCompanions"/>).</summary>
    public IReadOnlyList<string> SuggestedCompanions(string heroId) => [];
}

/// <summary>Creation of a hero, native (RULES.md, 3) or from our world (12), as questions, the answers replayed at each call.</summary>
public sealed class Lih99CharacterCreator(CharacterRepository repository) : ICharacterCreator
{
    private static LocalizedText T(string fr, string en) => new(fr, en);

    public CreationStep Next(IReadOnlyList<IReadOnlyList<string>> answers) =>
        Replay.Next(answers, Build, sheet => sheet is null ? null : new Lih99Character(sheet).View());

    public CharacterSummary Create(IReadOnlyList<IReadOnlyList<string>> answers) => Summary(repository.Create(Complete(answers), answers));

    public CharacterSummary Replace(string id, IReadOnlyList<IReadOnlyList<string>> answers) => Summary(repository.Replace(id, Complete(answers), answers));

    private static CharacterSheet Complete(IReadOnlyList<IReadOnlyList<string>> answers) =>
        Replay.Complete(answers, Build, T("La création n'est pas terminée.", "The creation is not finished."));

    private static CharacterSummary Summary(CharacterSheet sheet) => new(sheet.Id, sheet.Name, new Lih99Character(sheet).Summary);

    private static CharacterSheet Build(Replay replay)
    {
        var catalog = Catalog.Instance;
        var stats = Enum.GetValues<Stat>();
        var statOptions = stats.Select(s => new CreationOption(s.ToString().ToLowerInvariant(), Terms.Name(s))).ToList();

        var name = replay.Answer(new(T("Identité", "Identity"), T("Nom du personnage", "Character name"), CreationInputKind.Text) { Suggestions = CreationSuggestions.Names },
                a => a[0].Trim().Length > 40 ? T("40 caractères au plus.", "40 characters at most.") : null);

        var origin = HeroOrigin.Ask(replay, HeroOriginKind.Transported);
        // Whoever comes as they were in our world is human, and has no family here.
        bool bornHere = origin.Kind is HeroOriginKind.Native or HeroOriginKind.Reincarnated;

        var species = catalog.FindSpecies(!bornHere ? "human" : replay.Answer(new(T("Espèce", "Species"), T("Quelle est son espèce ?", "What is their species?"), CreationInputKind.Choice)
            {
                Options = [.. catalog.Species.Select(s => new CreationOption(s.Id, s.Name, LocalizedText.Create(l => string.Join(", ", s.Attributes.Select(a => $"{(a.Value > 0 ? "+" : "−")}{Math.Abs(a.Value)} {Terms.Short(a.Key)[l]}")) + ". " + s.Trait[l])))],
            })[0]);

        var points = replay.Answer(new(T("Attributs", "Attributes"), T("Répartissez 3 points, 2 au plus dans un attribut", "Spread 3 points, at most 2 in one attribute"), CreationInputKind.Numbers)
            {
                Options = [.. stats.Select((s, i) => statOptions[i] with { Description = StatRole(s), Tooltip = SheetHelp.Of(s) })],
                Minimum = 0,
                Maximum = CharacterBuilder.MaximumPerAttribute,
                Total = CharacterBuilder.Points,
                // Good at nothing in particular, in danger nowhere: any job can follow.
                Suggested = [.. stats.Select(s => s is Stat.Str or Stat.Vit or Stat.Agi ? "1" : "0")],
                Help = LocalizedText.Create(l => l.Pick("Avant ces points : ", "Before these points: ") + string.Join(", ", CharacterBuilder.Attributes(species, new Dictionary<Stat, int>()).Select(a => $"{Terms.Short(a.Key)[l]} {a.Value}"))),
            });
        var added = stats.Select((s, i) => (s, int.Parse(points[i]))).ToDictionary(p => p.s, p => p.Item2);

        var attributes = CharacterBuilder.Attributes(species, added);
        if (!bornHere)
            return CharacterBuilder.Arrival("new", name[0].Trim(), attributes) with { OriginKind = origin.Kind, Origin = origin.Detail };

        var start = replay.Answer(new(T("Départ", "Start"), T("Que faisait-il jusqu'ici ?", "What did they do until now?"), CreationInputKind.Choice)
            {
                Options =
                [
                    new(CharacterBuilder.Villager, T("Villageois, niveau 5", "Villager, level 5"), T("Un métier, 10 d'argent, un toit et des gens qui le connaissent au village", "A trade, 10 silver, a roof and people who know them in the village")),
                    new(CharacterBuilder.Explorer, T("Explorateur, niveau 5", "Explorer, level 5"), T("Apprenti porteur ou guide : Formation de groupe, Coffre d'objets, Marche du labyrinthe, à l'aise dans les labyrinthes ; 5 d'argent", "A porter or guide's apprentice: Form Party, Item Box, Labyrinth Walk, at ease in labyrinths; 5 silver")),
                ],
                Default = CharacterBuilder.Villager,
            })[0];

        var trade = replay.Answer(new(T("Famille", "Family"), T("Quel est le métier de ses parents ?", "What is their parents' trade?"), CreationInputKind.Choice)
            {
                Options = [.. catalog.Fields.Where(f => f.Trade).Select(f => new CreationOption(f.Id, f.Name))],
                Help = T("Un domaine d'aptitude tant qu'il est Villageois : un bonus (Rang + 2) aux tests qui relèvent de ce métier.",
                    "A field of aptitude as long as they are a Villager: a bonus (Rank + 2) to the checks this trade covers."),
            })[0];

        return CharacterBuilder.Native("new", name[0].Trim(), species, attributes, start, trade) with { OriginKind = origin.Kind };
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
