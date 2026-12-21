using System.Globalization;
using Rpg.Cli.Abstractions;
using Rpg.Game.Rules;
using Rpg.Game.Storage;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Cli;

/// <summary>Hitloaw commands of the <c>rpg</c> CLI (<c>--system hitloaw</c>): characters, checks, fights, balance.</summary>
public sealed class HitloawCliModule : ICliModule
{
    public string SystemId => HitloawSystem.SystemId;

    public IReadOnlySet<string> Flags { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "auto", "save", "log" };

    public string Usage(Language language) => language.Pick(
        """
          rpg character create | list | show <nom> | delete <nom>
          rpg check <nom> <attribut> [--field <domaine>] [--difficulty <N>] [--adv | --dis] [--seed N]
              Test 2d10 + attribut + aptitude. Ex. : rpg check Maren agilité --field discrétion --difficulty 13 --system hitloaw
          rpg combat <nom[,nom…]> --monsters "<n> <monstre>-<étage>, …" [--auto] [--save] [--seed N]
              Combat ; le premier nommé est joué, les autres suivent leur tactique. Ex. : rpg combat Maren,Sive --monsters "2 kobold-digger-2" --system hitloaw
          rpg simulate <aventure|all> [--characters Maren,Sive] [--seeds N] [--log]
          rpg simulate --monsters "<n> <monstre>-<étage>, …" [--characters Maren,Sive] [--seeds N] [--log]
              Équilibre : combats joués automatiquement (200 fois par défaut), au complet de PV et de PM. Sans modèle.
        """,
        """
          rpg character create | list | show <name> | delete <name>
          rpg check <name> <attribute> [--field <field>] [--difficulty <N>] [--adv | --dis] [--seed N]
              Check: 2d10 + attribute + aptitude. E.g.: rpg check Maren agility --field stealth --difficulty 13 --system hitloaw
          rpg combat <name[,name…]> --monsters "<n> <monster>-<floor>, …" [--auto] [--save] [--seed N]
              Fight; the first named is played, the others follow their tactics. E.g.: rpg combat Maren,Sive --monsters "2 kobold-digger-2" --system hitloaw
          rpg simulate <adventure|all> [--characters Maren,Sive] [--seeds N] [--log]
          rpg simulate --monsters "<n> <monster>-<floor>, …" [--characters Maren,Sive] [--seeds N] [--log]
              Balance: fights played automatically (200 times by default), at full HP and MP. No model.
        """);

    public IGameRules GameRules => HitloawGameRules.Instance;

    public IPlayerCharacter LoadCharacter(CliContext context, string nameOrId) => new CharacterStore(context.Store).Load(nameOrId);

    public Task<int?> RunAsync(CliContext context)
    {
        var args = context.Args.Positional;
        int? result = (args.ElementAtOrDefault(0)?.ToLowerInvariant(), args.ElementAtOrDefault(1)?.ToLowerInvariant()) switch
        {
            ("character", "create") => Create(context),
            ("character", "list") => List(context),
            ("character", "show") => Show(context),
            ("character", "delete") => Delete(context),
            ("check", _) => Check(context),
            ("combat", _) => Combat(context),
            ("simulate", _) => Simulate(context),
            _ => null,
        };
        return Task.FromResult(result);
    }

    private static string Required(CliContext context, int index, string fr, string en) =>
        context.Args.Positional.ElementAtOrDefault(index) ?? throw new LocalizedException($"Argument manquant : {fr}.", $"Missing argument: {en}.");

    // ───── Characters ─────

    private static int Create(CliContext context)
    {
        var creator = new CharacterStore(context.Store).Creator;
        var created = creator.Create(new ConsoleCreationWizard(Console.In, Console.Out, context.Language).Run(creator.Next));
        Console.WriteLine();
        Console.WriteLine(context.Language.Pick($"Personnage enregistré : {created.Name} ({created.Id})", $"Character saved: {created.Name} ({created.Id})"));
        return 0;
    }

    private static int List(CliContext context)
    {
        foreach (var character in new CharacterStore(context.Store).List())
            Console.WriteLine($"{character.Id,-16} {character.Name,-14} {character.Summary[context.Language]}");
        return 0;
    }

    private static int Show(CliContext context)
    {
        Console.WriteLine(new CharacterStore(context.Store).Load(Required(context, 2, "nom du personnage", "character name")).Describe()[context.Language]);
        return 0;
    }

    private static int Delete(CliContext context)
    {
        var sheet = new CharacterStore(context.Store).Find(Required(context, 2, "nom du personnage", "character name"));
        if (Pregenerated.IsPregenerated(sheet.Id))
            throw new LocalizedException("Un personnage prétiré ne se supprime pas.", "A pregenerated character cannot be deleted.");
        context.Store.Delete(Collections.Characters, sheet.Id);
        Console.WriteLine(context.Language.Pick($"Supprimé : {sheet.Name}", $"Deleted: {sheet.Name}"));
        return 0;
    }

    // ───── Checks ─────

    private static int Check(CliContext context)
    {
        var l = context.Language;
        var character = new HitloawCharacter(new CharacterStore(context.Store).Find(Required(context, 1, "nom du personnage", "character name")));
        var text = Required(context, 2, "attribut", "attribute");
        var stat = Terms.ParseStat(text) ?? throw new LocalizedException($"Attribut inconnu : « {text} ».", $"Unknown attribute: \"{text}\".");
        var field = context.Args.Get("field") is { } name
            ? Catalog.Instance.FindField(name) ?? throw new LocalizedException($"Domaine inconnu : « {name} ».", $"Unknown field: \"{name}\".") : null;
        int difficulty = context.Args.GetInt("difficulty", 13);
        var bias = CliOptions.RollMode(context.Args) switch
        {
            Core.Dice.RollMode.Advantage => RollBias.Favorable,
            Core.Dice.RollMode.Disadvantage => RollBias.Unfavorable,
            _ => RollBias.Normal,
        };
        var (roll, success) = character.RollCheck(stat, field?.Id, difficulty, bias, CliOptions.Random(context.Args));
        Console.WriteLine($"{character.Name} — {Terms.Name(stat)[l]}{(field is null ? "" : $" ({field.Name[l]})")} {l.Pick("contre", "against")} {difficulty} : {roll} → {(success ? l.Pick("réussite", "success") : l.Pick("échec", "failure"))}");
        return 0;
    }

    // ───── Fights ─────

    /// <summary>"2 kobold-digger-2, walking-bramble-1".</summary>
    internal static IReadOnlyList<FoeGroup> ParseMonsters(string text) =>
    [
        .. text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(part =>
        {
            var words = part.Split(' ', 2, StringSplitOptions.TrimEntries);
            var (count, id) = words.Length == 2 && int.TryParse(words[0], out int n) && n is >= 1 and <= 20 ? (n, words[1]) : (1, part);
            return new FoeGroup(Catalog.Instance.FindCreature(id)
                ?? throw new LocalizedException($"Monstre inconnu : « {id} » (ex. : kobold-digger-2, boss-walking-bramble-1).", $"Unknown monster: \"{id}\" (e.g. kobold-digger-2, boss-walking-bramble-1)."), count);
        }),
    ];

    private static IReadOnlyList<FoeGroup> Monsters(CliContext context) => ParseMonsters(context.Args.Get("monsters")
        ?? throw new LocalizedException("Option manquante : --monsters.", "Missing option: --monsters."));

    private static List<HitloawCharacter> PartyOf(CliContext context, string names)
    {
        var store = new CharacterStore(context.Store);
        return [.. names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(n => new HitloawCharacter(store.Find(n)))];
    }

    private static int Combat(CliContext context)
    {
        var l = context.Language;
        var party = PartyOf(context, Required(context, 1, "nom du personnage", "character name"));
        var fight = Fight.Start([.. party.Select((c, i) => new FightMember($"c{i}", c))], Monsters(context), CliOptions.Random(context.Args));
        var encounter = new HitloawEncounter(fight);
        bool auto = context.Args.HasFlag("auto");
        while (true)
        {
            foreach (var line in encounter.TakeNewLines())
                Console.WriteLine(line.Text[l]);
            if (encounter.IsOver)
                break;
            if (auto)
            {
                encounter.Act("auto");
                continue;
            }
            Console.WriteLine();
            Console.WriteLine(encounter.Status[l]);
            Console.Write("> ");
            if (Console.ReadLine() is not { } command)
                return 1;
            try
            {
                if (command.Length > 0 && !encounter.Act(command))
                    Console.WriteLine(encounter.Help[l]);
            }
            catch (LocalizedException ex)
            {
                Console.WriteLine($"  ✗ {ex.Text[l]}");
            }
        }
        Console.WriteLine();
        Console.WriteLine(encounter.Report[l]);
        if (context.Args.HasFlag("save"))
        {
            var store = new CharacterStore(context.Store);
            foreach (var member in party.Where(m => !Pregenerated.IsPregenerated(m.Sheet.Id)))
                store.Save(member.Sheet);
        }
        return 0;
    }

    private static int Simulate(CliContext context)
    {
        var l = context.Language;
        int seeds = context.Args.GetInt("seeds", 200);
        if (seeds is < 1 or > 10_000)
            throw new LocalizedException("--seeds : de 1 à 10 000.", "--seeds: from 1 to 10,000.");
        var parties = context.Args.Get("characters") is { } names ? [PartyOf(context, names).ConvertAll(c => c.Sheet)]
            : Pregenerated.All.Select(p => new List<CharacterSheet> { p, Pregenerated.CompanionFor(p) }).ToList();

        var fights = new List<(string Title, IReadOnlyList<FoeGroup> Foes)>();
        if (context.Args.Get("monsters") is { } monsters)
            fights.Add((monsters, ParseMonsters(monsters)));
        else
        {
            var id = Required(context, 1, "aventure, all ou --monsters", "adventure, all or --monsters");
            var adventures = HitloawGameRules.Instance.Adventures.Where(a => id == "all" || a.Id == id).ToList();
            if (adventures.Count == 0)
                throw new LocalizedException($"Aventure inconnue : « {id} ».", $"Unknown adventure: \"{id}\".");
            fights.AddRange(adventures.SelectMany(a => a.Scenes).SelectMany(s => s.Encounters.Select(e => (s.Title[l],
                (IReadOnlyList<FoeGroup>)[.. e.Foes.Select(f => new FoeGroup(Catalog.Instance.FindCreature(f.Creature)!, f.Count, f.Npc))]))));
        }

        foreach (var (title, foes) in fights)
        {
            Console.WriteLine($"{title} : {string.Join(", ", foes.Select(f => $"{f.Count} × {f.Monster.Name[l]} ({l.Pick("étage", "floor")} {f.Monster.Level})"))}");
            foreach (var party in parties)
            {
                var result = Simulation.Run(party, foes, seeds);
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {string.Join(" + ", party.Select(c => c.Name)),-24} {l.Pick("victoires", "wins")} {result.WinRate,4:P0}  rounds {result.Rounds,4:0.0}  {l.Pick("PV restants", "HP left")} {result.HitPoints,4:P0}  {l.Pick("combats avec un mort", "fights with a death")} {result.Deaths}"));
                if (context.Args.HasFlag("log"))
                    foreach (var line in Simulation.Play([.. party.Select(s => new HitloawCharacter(s))], foes, new Core.Dice.SeededRandomSource(1)).Log)
                        Console.WriteLine($"      {line.Text[l]}");
            }
        }
        return 0;
    }
}
