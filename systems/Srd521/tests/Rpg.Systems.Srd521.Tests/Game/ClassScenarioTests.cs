using System.Text;
using Rpg.AI;
using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>
/// One scripted run of the first adventure per class (systems/Srd521/scenarios/sanctuaire-*.json), played without a model:
/// they lock the engine's handling of the GM's answer fields (scene, check, fight, rest), fights, spells and rewards.
/// </summary>
public class ClassScenarioTests
{
    private static readonly Srd521GameRules Rules = Srd521GameRules.Instance;

    /// <summary>The result of a scripted run: the engine, the scripted GM and everything shown to the player.</summary>
    internal sealed record Run(GameEngine Engine, ScriptedProvider Provider, IReadOnlyList<GameOutput> Outputs)
    {
        public GameSession Session => Engine.Session;

        public CharacterSheet Sheet => ((Srd521PlayerCharacter)Engine.Character).Sheet;

        /// <summary>What the player saw, for failure messages.</summary>
        public string Transcript()
        {
            var sb = new StringBuilder();
            foreach (var output in Outputs)
                sb.AppendLine($"[{output.Kind}] {output.Text.French}");
            sb.AppendLine($"-- GM answers left: {Provider.RemainingResponses}");
            foreach (var rejected in Session.Log.OfType<ActionRejected>())
                sb.AppendLine($"-- rejected {rejected.Type}: {rejected.Reason.French}");
            foreach (var rejected in Session.Log.OfType<GmAnswerRejected>())
                sb.AppendLine($"-- answer rejected: {string.Join(" / ", rejected.Errors)}");
            return sb.ToString();
        }
    }

    /// <summary>
    /// Plays a scenario like <c>rpg play new … --llm mock --script … --no-highlights</c>: player inputs go to the GM, or to the
    /// fight while one is in progress; rolls are confirmed right away.
    /// </summary>
    internal static async Task<Run> Play(string file, CharacterSheet sheet, ulong seed)
    {
        // RPG_SCENARIO_SEED: another seed for every scenario, to look for the one a changed scenario needs.
        if (ulong.TryParse(Environment.GetEnvironmentVariable("RPG_SCENARIO_SEED"), out var forced))
            seed = forced;
        var script = ScenarioScript.Load(Path.Combine(RepositoryRoot(), "systems", "Srd521", "scenarios", file));
        var adventure = Rules.Adventures.Single(a => a.Id == script.Adventure);
        var session = GameSession.Create(Path.GetFileNameWithoutExtension(file), adventure.Title.French, Rules, Rules.CreateCharacter(sheet),
            Language.French, seed, script.Premise, adventure);
        var provider = script.CreateProvider();
        var engine = new GameEngine(session, Rules, provider, options: new GameEngineOptions { NarrateEncounterHighlights = false });
        var outputs = new List<GameOutput>();
        var run = new Run(engine, provider, outputs);
        try
        {
            outputs.AddRange((await engine.StartAsync()).Outputs);
            foreach (var input in script.Player)
            {
                if (input == ScenarioScript.FightToTheEnd)
                {
                    // The fight played automatically until it ends, however many turns it takes.
                    for (int turn = 0; turn < 200 && engine.Encounter?.AutoCommand is { } auto; turn++)
                    {
                        outputs.Add(new GameOutput(GameOutputKind.Player, LocalizedText.Invariant(auto)));
                        outputs.AddRange((await engine.ActAsync(auto)).Outputs);
                    }
                }
                else
                {
                    outputs.Add(new GameOutput(GameOutputKind.Player, LocalizedText.Invariant(input)));
                    outputs.AddRange((engine.Encounter is not null ? await engine.ActAsync(input) : await engine.PlayAsync(input)).Outputs);
                }
                while (session.PendingRolls.Count > 0)
                    outputs.AddRange((await engine.RollAsync()).Outputs);
            }
        }
        catch (Exception ex)
        {
            Dump(run, file, seed, ex.Message);
            throw new Xunit.Sdk.XunitException($"{ex.GetType().Name}: {ex.Message}\n{run.Transcript()}");
        }
        Dump(run, file, seed, "ok");
        return run;
    }

    /// <summary>
    /// Rogue: a scene change asked along with the GM's own roll waits for its result, a stealthy way around the wolf,
    /// a failed pickpocketing whose fight starts in melee, a creature lured away with food, the ending asked by the engine.
    /// </summary>
    [Fact]
    public async Task Rogue_SneaksAndSteals()
    {
        var before = Combat.FightTests.Pip();
        var run = await Play("sanctuaire-roublard-fr.json", before, seed: 36);

        CommonChecks(run, before);
        Check(run, run.Session.Log.OfType<AdventureSceneStarted>().Select(s => s.SceneId).SequenceEqual(["forest", "ruins", "crypt", "return"]), "Every scene after the inn is visited.");
        var texts = run.Outputs.Select(o => o.Text.French).ToList();
        Check(run, texts.FindIndex(t => t.StartsWith("Test d’Intelligence (Investigation)")) < texts.IndexOf("Aventure : « Le sentier des Ronces »"),
            "The scene changes once the roll is narrated.");
        Check(run, texts.Contains("Combat : Grisk, Combattant gobelin (au contact)") && texts.Contains("Combat : Sbire gobelin (au contact)"),
            "The failed pickpocketing starts the fight in melee.");
        Check(run, run.Session.Log.OfType<EncounterEnded>().Count() == 1, "One fight.");
        Check(run, run.Session.Log.OfType<RollResolved>().Count(r => r.Type == "request_check") == 4, "Four checks.");
        // XP (planned rewards and fights): investigation 25, wolf avoided 50, trail 25, goblins 50 + 25, Toby freed 50, rat lured away 25, chalice 100, zombie 50, Toby back 100.
        Check(run, run.Sheet.Experience == 500, $"500 XP (got {run.Sheet.Experience}).");
        static int Rations(CharacterSheet sheet) => sheet.Inventory.Where(i => i.ItemId == "rations").Sum(i => i.Quantity);
        Check(run, Rations(run.Sheet) == Rations(before) - 1,
            "One ration thrown to the rat.");
        Check(run, run.Session.Story.Chapters.Count == 2, "The adventure's chapter is over.");
    }

    /// <summary>
    /// Cleric: spells cast outside fights (Bless with the Magic Initiate free cast, Cure Wounds and its healing roll),
    /// a failed check starting a planned fight, a negotiation, faith against the zombie, slots restored by the final long rest.
    /// </summary>
    [Fact]
    public async Task Cleric_PraysAndTalks()
    {
        var before = SpellActionTests.Mira();
        var run = await Play("sanctuaire-clerc-fr.json", before, seed: 11);

        CommonChecks(run, before);
        Check(run, run.Session.Log.OfType<AdventureSceneStarted>().Select(s => s.SceneId).SequenceEqual(["forest", "ruins", "crypt", "return"]), "Every scene after the inn is visited.");
        Check(run, run.Session.Log.OfType<EncounterEnded>().Count() == 2, "Two fights (wolf, rat).");
        Check(run, run.Session.Log.OfType<RollResolved>().Count(r => r.Type == "request_check") == 4, "Four checks.");
        Check(run, run.Session.Log.OfType<ActionApplied>().Any(a => a.Type == "cast_spell" && a.Note.French.Contains("Bénédiction")), "Bless is cast.");
        Check(run, run.Session.Log.OfType<RollResolved>().Any(r => r.Type == "cast_spell" && r.Detail.French.StartsWith("Soins")), "Cure Wounds heals.");
        // XP (planned rewards and fights): investigation 25, wolf 50, trail 25, Toby freed 50 + 75, rat 25, chalice 100, zombie 50, Toby back 100.
        Check(run, run.Sheet.Experience == 500, $"500 XP (got {run.Sheet.Experience}).");
        Check(run, run.Sheet.ExpendedUses.Count == 0, "The long rest restores slots and free casts.");
    }

    /// <summary>
    /// Wizard: a spell cast in the answer that changes scene, a fight won with cantrips, a short rest with a Hit Point Die and
    /// Arcane Recovery (not repeated when the GM repeats the field), Sleep cast outside a fight (the goblins' save), stealth.
    /// </summary>
    [Fact]
    public async Task Wizard_CastsHerWayThrough()
    {
        var before = Characters.MagicTests.Elora();
        var run = await Play("sanctuaire-magicien-fr.json", before, seed: 4);

        CommonChecks(run, before);
        Check(run, run.Session.Log.OfType<AdventureSceneStarted>().Select(s => s.SceneId).SequenceEqual(["forest", "ruins", "crypt", "return"]), "Every scene after the inn is visited.");
        Check(run, run.Session.Log.OfType<ActionApplied>().Any(a => a.Type == "cast_spell" && a.Note.French.Contains("Armure du mage")), "Mage Armor is cast.");
        Check(run, run.Session.Log.OfType<EncounterEnded>().Count() == 1, "One fight.");
        Check(run, run.Session.Log.OfType<RollResolved>().Count(r => r.Type == "rest") == 1, "One short rest, not repeated.");
        Check(run, run.Session.Log.OfType<RollResolved>().Single(r => r.Type == "rest").Detail.French.Contains("Restauration magique"), "Arcane Recovery.");
        Check(run, run.Session.Log.OfType<RollResolved>().Single(r => r.Type == "cast_spell").Detail.French.Contains("le sort fait effet"),
            "The goblins fail their save against Sleep.");
        // XP (planned rewards and fights): wolf 50, trail 25, Toby freed 50 + 75, rat avoided 25, chalice 100, zombie 50, Toby back 100.
        Check(run, run.Sheet.Experience == 475, $"475 XP (got {run.Sheet.Experience}).");
    }

    /// <summary>Writes the transcript to the directory in RPG_SCENARIO_DUMP, if set (to write or update a scenario).</summary>
    private static void Dump(Run run, string file, ulong seed, string status)
    {
        if (Environment.GetEnvironmentVariable("RPG_SCENARIO_DUMP") is { Length: > 0 } directory)
            File.WriteAllText(Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(file)}-{seed}.txt"), $"{status}\n{run.Transcript()}");
    }

    /// <summary>
    /// Plays a scenario with each seed of RPG_SCENARIO_SEEDS ("file:first-last"), dumping the runs (<see cref="Dump"/>):
    /// to pick the seed of a new scenario. Does nothing otherwise.
    /// </summary>
    [Fact]
    public async Task Explore()
    {
        if (Environment.GetEnvironmentVariable("RPG_SCENARIO_SEEDS") is not { Length: > 0 } spec)
            return;
        var file = spec[..spec.IndexOf(':')];
        var seeds = spec[(spec.IndexOf(':') + 1)..].Split('-').Select(ulong.Parse).ToArray();
        var sheet = file switch
        {
            var f when f.Contains("guerrier") => Combat.FightTests.Thorin(),
            var f when f.Contains("roublard") => Combat.FightTests.Pip(),
            var f when f.Contains("clerc") => SpellActionTests.Mira(),
            _ => Characters.MagicTests.Elora(),
        };
        for (ulong seed = seeds[0]; seed <= seeds[^1]; seed++)
        {
            try { await Play(file, sheet, seed); }
            catch (Xunit.Sdk.XunitException) { }
        }
    }

    /// <summary>
    /// Fighter: a planned check (threat), three planned fights started by the "fight" field, a short rest from the "rest"
    /// field (not applied twice when the GM repeats it), a reward given before a fight held back, a long rest at the end.
    /// </summary>
    [Fact]
    public async Task Fighter_FightsHisWayThrough()
    {
        var before = Combat.FightTests.Thorin();
        var run = await Play("sanctuaire-guerrier-fr.json", before, seed: 3);

        CommonChecks(run, before);
        Check(run, run.Session.Log.OfType<AdventureSceneStarted>().Select(s => s.SceneId).SequenceEqual(["forest", "ruins", "crypt", "return"]), "Every scene after the inn is visited.");
        Check(run, run.Session.Log.OfType<EncounterEnded>().Count() == 3, "Three fights.");
        Check(run, run.Session.Log.OfType<RollResolved>().Count(r => r.Type == "request_check") == 1, "One check.");
        Check(run, run.Session.Log.OfType<RollResolved>().Count(r => r.Type == "rest") == 1, "One short rest, not repeated.");
        Check(run, run.Session.Log.OfType<ActionRejected>().Count(r => r.Type == "give_item") == 1, "The chalice given before the fight is held back.");
        // XP: wolf 50, Toby's trail 25, goblins 50 + 25, Toby freed 50, rat 25, chalice 100, zombie avoided 50, Toby back 100.
        Check(run, run.Sheet.Experience == 475, $"475 XP (got {run.Sheet.Experience}).");
        Check(run, run.Session.Log.OfType<RewardsForgone>().Single().Labels.Single().French.StartsWith("Enquête menée"), "The failed investigation earns nothing.");
        // 475 XP: level 2 (+9 HP: 6 + CON 3), then the long rest heals to the new maximum.
        Check(run, run.Sheet.Level == 2 && run.Sheet.CurrentHitPoints == before.CurrentHitPoints + 9, "Level 2, and the long rest heals.");
        Check(run, !run.Sheet.StoryItems.Any(i => i.Name == "Calice d'argent"), "The chalice is back on the altar.");
    }

    /// <summary>Asserts with the transcript of the run in the failure message.</summary>
    private static void Check(Run run, bool condition, string what)
    {
        if (!condition)
            throw new Xunit.Sdk.XunitException($"{what}\n{run.Transcript()}");
    }

    /// <summary>What every run ends with: the whole script used, no rejected answer, the adventure completed and Bertha's reward paid.</summary>
    private static void CommonChecks(Run run, CharacterSheet before, Money extraGold = default)
    {
        Check(run, run.Provider.RemainingResponses == 0, "Every GM answer of the script is used.");
        // Only the planned rewards net (a scene left without a reward the character did not earn) and the rest beside the
        // zombie not fought yet (kept by the GM) send an answer back.
        Check(run, run.Session.Log.OfType<GmAnswerRejected>().All(r => r.Nets.SequenceEqual([GmAnswerRejected.MissedRewards]) || r.Nets.SequenceEqual([GmAnswerRejected.PeacefulNearFoe])),
            "No GM answer is rejected, but for planned rewards not earned and the rest near the zombie.");
        Check(run, !run.Engine.IsOver && run.Engine.Encounter is null && run.Session.PendingRolls.Count == 0, "The game ends calmly.");
        Check(run, run.Session.CompletedAdventures.Count == 1 && run.Session.Adventure is null, "The adventure is completed, and the game free from then on.");
        Check(run, run.Session.World.Quests.Single().Status == QuestStatus.Completed, "The quest is completed.");
        Check(run, run.Sheet.Purse == before.Purse + Money.Gp(25) + extraGold, "Bertha paid, once.");
    }

    internal static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Rpg.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
