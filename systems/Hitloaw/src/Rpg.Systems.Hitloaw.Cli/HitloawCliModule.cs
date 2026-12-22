using System.Globalization;
using Calendar = Rpg.Systems.Hitloaw.Game.Calendar;
using Rpg.Cli.Abstractions;
using Rpg.Game.Adventures;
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

    public IReadOnlySet<string> Flags { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "auto", "save", "log", "formation" };

    public string Usage(Language language) => language.Pick(
        """
          rpg character create | list | show <nom> | delete <nom>
          rpg check <nom> <attribut> [--field <domaine>] [--difficulty <N>] [--adv | --dis] [--seed N]
              Test 2d10 + attribut + aptitude. Ex. : rpg check Maren agilité --field discrétion --difficulty 13 --system hitloaw
          rpg combat <nom[,nom…]> --monsters "<n> <monstre>-<étage>, …" [--auto] [--save] [--seed N] [--formation]
              Combat ; le premier nommé est joué, les autres suivent leur tactique (--formation : combat en formation, tous sont joués). Ex. : rpg combat Maren,Sive --monsters "2 kobold-digger-2" --system hitloaw
          rpg simulate <aventure|all> [--characters Maren,Sive] [--seeds N] [--log] [--formation]
          rpg simulate --monsters "<n> <monstre>-<étage>, …" [--characters Maren,Sive] [--seeds N] [--log]
              Équilibre : combats joués automatiquement (200 fois par défaut), au complet de PV et de PM. Sans modèle.
          rpg simulate economy [--days N]
              Économie : ce que paient et risquent les labyrinthes, pour des natifs et pour un héros isekai, et les bandits. Sans modèle, moins d'une minute.
        """,
        """
          rpg character create | list | show <name> | delete <name>
          rpg check <name> <attribute> [--field <field>] [--difficulty <N>] [--adv | --dis] [--seed N]
              Check: 2d10 + attribute + aptitude. E.g.: rpg check Maren agility --field stealth --difficulty 13 --system hitloaw
          rpg combat <name[,name…]> --monsters "<n> <monster>-<floor>, …" [--auto] [--save] [--seed N] [--formation]
              Fight; the first named is played, the others follow their tactics (--formation: fight in formation, all are played). E.g.: rpg combat Maren,Sive --monsters "2 kobold-digger-2" --system hitloaw
          rpg simulate <adventure|all> [--characters Maren,Sive] [--seeds N] [--log] [--formation]
          rpg simulate --monsters "<n> <monster>-<floor>, …" [--characters Maren,Sive] [--seeds N] [--log]
              Balance: fights played automatically (200 times by default), at full HP and MP. No model.
          rpg simulate economy [--days N]
              Economy: what labyrinths pay and risk, for natives and for an isekai hero, and bandits. No model, under a minute.
        """);

    public IGameRules GameRules => HitloawGameRules.Instance;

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
            ("simulate", "economy") => Economy(context),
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
        var repository = new CharacterRepository(context.Store);
        var sheet = repository.Find(Required(context, 2, "nom du personnage", "character name"));
        repository.Delete(sheet);
        Console.WriteLine(context.Language.Pick($"Supprimé : {sheet.Name}", $"Deleted: {sheet.Name}"));
        return 0;
    }

    // ───── Checks ─────

    private static int Check(CliContext context)
    {
        var l = context.Language;
        var character = new HitloawCharacter(new CharacterRepository(context.Store).Find(Required(context, 1, "nom du personnage", "character name")));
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
    internal static IReadOnlyList<FoeGroup> ParseMonsters(string text)
    {
        var groups = ReadMonsters(text);
        if (HitloawGameRules.Instance.ValidateEncounter([.. groups.Select(g => new AdventureFoe(g.Foe.Id, g.Count))]) is { } error)
            throw new LocalizedException(error);
        return groups;
    }

    private static List<FoeGroup> ReadMonsters(string text) =>
    [
        .. text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(part =>
        {
            var words = part.Split(' ', 2, StringSplitOptions.TrimEntries);
            var (count, id) = words.Length == 2 && int.TryParse(words[0], out int n) && n is >= 1 and <= 20 ? (n, words[1]) : (1, part);
            return new FoeGroup(Catalog.Instance.FindCreature(id)
                ?? throw new LocalizedException($"Monstre inconnu : « {id} » (ex. : kobold-digger-2, boss-walking-bramble-1, outlaw-8).", $"Unknown monster: \"{id}\" (e.g. kobold-digger-2, boss-walking-bramble-1, outlaw-8)."), count);
        }),
    ];

    private static IReadOnlyList<FoeGroup> Monsters(CliContext context) => ParseMonsters(context.Args.Get("monsters")
        ?? throw new LocalizedException("Option manquante : --monsters.", "Missing option: --monsters."));

    private static List<HitloawCharacter> PartyOf(CliContext context, string names)
    {
        var store = new CharacterRepository(context.Store);
        return [.. names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(n => new HitloawCharacter(store.Find(n)))];
    }

    private static int Combat(CliContext context)
    {
        var l = context.Language;
        var party = PartyOf(context, Required(context, 1, "nom du personnage", "character name"));
        var fight = Fight.Start([.. party.Select((c, i) => new FightMember($"c{i}", c))], Monsters(context), CliOptions.Random(context.Args), formation: context.Args.HasFlag("formation"));
        var encounter = new HitloawEncounter(fight);
        var console = new ConsoleFight
        {
            IsOver = () => encounter.IsOver,
            NewLines = () => encounter.TakeNewLines().Select(line => line.Text),
            PlayAutomatically = () => encounter.Act("auto"),
            Execute = encounter.Act,
            Status = () => encounter.Status,
            Help = () => encounter.Help,
        };
        if (!console.Run(context.Args.HasFlag("auto"), Console.In, Console.Out, l))
            return 1;
        Console.WriteLine();
        Console.WriteLine(encounter.Report[l]);
        if (context.Args.HasFlag("save"))
        {
            var store = new CharacterRepository(context.Store);
            foreach (var member in party.Where(m => !store.IsPregenerated(m.Sheet.Id)))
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
            Console.WriteLine($"{title} : {string.Join(", ", foes.Select(f => $"{f.Count} × {f.Foe.Name[l]} ({(f.Person is null ? l.Pick("étage", "floor") : l.Pick("niveau", "level"))} {f.Foe.Level})"))}");
            foreach (var party in parties)
            {
                var result = Simulation.Run(party, foes, seeds, formation: context.Args.HasFlag("formation"));
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {string.Join(" + ", party.Select(c => c.Name)),-24} {l.Pick("victoires", "wins")} {result.WinRate,4:P0}  rounds {result.Rounds,4:0.0}  {l.Pick("PV restants", "HP left")} {result.HitPoints,4:P0}  {l.Pick("combats avec un mort", "fights with a death")} {result.Deaths}"));
                if (context.Args.HasFlag("log"))
                    foreach (var line in Simulation.Play([.. party.Select(s => new HitloawCharacter(s))], foes, new Core.Dice.SeededRandomSource(1), context.Args.HasFlag("formation")).Log)
                        Console.WriteLine($"      {line.Text[l]}");
            }
        }
        return 0;
    }

    /// <summary>What a labyrinth pays and risks (<see cref="Livelihood"/>): natives of several levels, then two careers.</summary>
    private static int Economy(CliContext context)
    {
        var l = context.Language;
        int days = context.Args.GetInt("days", 12);
        if (days is < 1 or > 10_000)
            throw new LocalizedException("--days : de 1 à 10 000.", "--days: from 1 to 10,000.");
        var labyrinth = Livelihood.Shipped("thousand-steps");
        string Silver(double copper) => (copper / Terms.CopperPerSilver).ToString("0.0", CultureInfo.InvariantCulture);
        string Gold(double copper) => (copper / Terms.CopperPerGold).ToString("0.0", CultureInfo.InvariantCulture);

        Console.WriteLine(l.Pick("Quatre natifs, une journée d'exploration (argent par personne, avant dépenses) :", "Four natives, a day of exploration (silver per head, before expenses):"));
        var cases = new[] { 5, 10, 20, 30, 40 }.SelectMany(level => new[] { level / 4, level / 2, level * 3 / 4, level }.Distinct().Select(floor => (level, floor: Math.Max(1, floor)))).ToList();
        var results = cases.Select(c => Livelihood.Days(Livelihood.Natives(c.level), labyrinth, c.floor, days));
        foreach (var ((level, floor), result) in cases.Zip(results))
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {l.Pick("niveau", "level")} {level,2}  {l.Pick("étage", "floor")} {floor,2}  {Silver(result.Income / 4),6}  {result.Kills,5:0.0} {l.Pick("monstres", "monsters")}  {l.Pick("journées perdues", "days lost")} {result.Lost,6:P1}"));


        Console.WriteLine(l.Pick("Chasse aux bandits (Hors-la-loi) : victoires, combats avec un mort", "Hunting bandits (Outlaws): wins, fights with a death"));
        IReadOnlyList<CharacterSheet> Hero(int level, bool mighty) => [Livelihood.Spend(Livelihood.Isekai() with { Jobs = new Dictionary<string, JobLevel> { [CharacterBuilder.Villager] = new(level) } }, 99, mighty)];
        foreach (var (name, party) in new (string, IReadOnlyList<CharacterSheet>)[]
        {
            (l.Pick("deux natifs, niveau 6", "two natives, level 6"), [.. Livelihood.Natives(6).Take(2)]), (l.Pick("quatre natifs, niveau 10", "four natives, level 10"), Livelihood.Natives(10)),
            (l.Pick("isekai seul, niveau 1", "isekai alone, level 1"), Hero(1, false)), (l.Pick("isekai seul, niveau 5, arme de Palier 5", "isekai alone, level 5, Tier 5 weapon"), Hero(5, true)),
            (l.Pick("isekai seul, niveau 12, arme de Palier 5", "isekai alone, level 12, Tier 5 weapon"), Hero(12, true)),
        })
            Console.WriteLine($"  {name,-42} " + string.Join("  ", new[] { (5, 1), (5, 2), (10, 2), (10, 4) }.Select(f =>
            {
                var result = Simulation.Run(party, [new FoeGroup(Catalog.Instance.FindCreature($"outlaw-{f.Item1}")!, f.Item2)], 60);
                return string.Create(CultureInfo.InvariantCulture, $"{f.Item2} × {l.Pick("niv.", "lvl")} {f.Item1}: {result.WinRate:P0} / {(double)result.Deaths / result.Fights:P0}");
            })));
        const int RichFrom = 12;
        var careers = new (string Title, Func<IReadOnlyList<CareerPoint>> Run)[]
        {
            (l.Pick("Quatre natifs prudents, un jour sur deux au labyrinthe, 8 ans", "Four careful natives, one day in two in the labyrinth, 8 years"),
                () => Livelihood.Career(Livelihood.Natives(5), labyrinth, 8 * Calendar.DaysPerYear, Livelihood.ResidentCost, 5, 0.5, Calendar.DaysPerYear)),
            (l.Pick("Héros isekai seul, tous les jours, 40 jours", "Isekai hero alone, every day, 40 days"),
                () => Livelihood.Career([Livelihood.Isekai()], labyrinth, 40, Livelihood.TravelerCost, 0, 1, 4, s => Livelihood.Spend(s, RichFrom))),
            (l.Pick("Le même, avec l'arme de Palier 5 dès le niveau 3", "The same, with the Tier 5 weapon from level 3"),
                () => Livelihood.Career([Livelihood.Isekai()], labyrinth, 40, Livelihood.TravelerCost, 0, 1, 4, s => Livelihood.Spend(s, RichFrom, mighty: true))),
        };
        foreach (var career in careers)
        {
            Console.WriteLine($"{career.Title}{l.Pick(" (économies en or, par personne, impôt payé) :", " (savings in gold, per head, tax paid):")}");
            foreach (var p in career.Run())
                Console.WriteLine($"  {l.Pick("jour", "day")} {p.Day,4}  {l.Pick("niveau", "level")} {p.Level,2}  {l.Pick("étage", "floor")} {p.Floor,2}  {Gold(p.Savings),7}");
        }
        return 0;
    }

}
