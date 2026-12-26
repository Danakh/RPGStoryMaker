using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Game;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>The player sets beforehand when a member of the party takes their Reactions.</summary>
public class ReactionSettingsTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static CharacterStats Stats(CharacterSheet sheet) => CharacterEvaluator.Evaluate(sheet, Catalog).Stats!;

    private static CharacterSheet With(CharacterSheet sheet, string command)
    {
        var (_, kind, setting) = ReactionSettings.Parse(command.Split(' '));
        return ReactionSettings.Set(sheet, Stats(sheet), kind, setting).Sheet;
    }

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.English));

    /// <summary>The first fights of a class against a monster, automatic: whether <paramref name="told"/> is ever in the log.</summary>
    private static bool EverTold(CharacterSheet hero, string monster, string told) => Enumerable.Range(1, 40).Any(seed =>
    {
        var fight = Fight.Start(Catalog, hero, [new EnemyGroup(monster, 2, CombatRange.Melee)], new SeededRandomSource((ulong)seed));
        for (int turn = 0; turn < 6 && !fight.IsOver; turn++)
            CombatTactics.PlayPlayerTurn(fight);
        return Text(fight).Contains(told);
    });

    [Theory]
    [InlineData("wizard", "shield", "bandit", "casts Shield as a Reaction")]
    [InlineData("rogue", "uncanny-dodge", "bandit", "÷ 2 (Uncanny Dodge)")]
    [InlineData("monk", "deflect-attacks", "bandit", "Deflect Attacks")]
    [InlineData("wizard", "counterspell", "mage", "casts Counterspell (Reaction")]
    public void AReactionSetToNever_IsNeverTaken_AndIsTakenOtherwise(string @class, string reaction, string monster, string told)
    {
        var hero = reaction == "counterspell" ? Level3SpellTests.Elora5("counterspell") : Builds.AtLevel(Pregenerated.OfClass(@class)!, 5, Catalog);
        Assert.True(EverTold(hero, monster, told));
        Assert.True(EverTold(With(hero, $"{reaction} always"), monster, told));
        Assert.False(EverTold(With(hero, $"{reaction} never"), monster, told));
    }

    [Fact]
    public void AThreshold_KeepsTheReactionForWhatIsWorthIt()
    {
        var pip = With(Builds.AtLevel(Pregenerated.OfClass("rogue")!, 5, Catalog), "uncanny-dodge 10");
        Assert.False(ReactionSettings.Allows(pip, "uncanny-dodge", 9, 30, 30));
        Assert.True(ReactionSettings.Allows(pip, "uncanny-dodge", 10, 30, 30));
        // Another Reaction keeps the engine's judgment.
        Assert.True(ReactionSettings.Allows(pip, "opportunity-attack", 0, 30, 30));

        var wizard = pip with { Reactions = new Dictionary<string, int> { ["shield"] = 50, ["counterspell"] = 3 } };
        Assert.False(ReactionSettings.Allows(wizard, "shield", 0, 16, 30));
        Assert.True(ReactionSettings.Allows(wizard, "shield", 0, 15, 30));
        Assert.False(ReactionSettings.Allows(wizard, "counterspell", 2, 30, 30));
        Assert.True(ReactionSettings.Allows(wizard, "counterspell", 3, 30, 30));
    }

    [Fact]
    public void AnOpportunityAttackSetToNever_LetsTheEnemyGo()
    {
        foreach (bool never in new[] { false, true })
        {
            var thorin = never ? With(FightTests.Thorin(), "opportunity-attack never") : FightTests.Thorin();
            Assert.Equal(!never, Enumerable.Range(1, 60).Any(seed =>
            {
                var fight = Fight.Start(Catalog, thorin, [new EnemyGroup("scout", 1, CombatRange.Melee)], new SeededRandomSource((ulong)seed),
                    map: new() { Theme = Rpg.Tactics.MapThemes.Clearing, Rows = [.. Enumerable.Repeat(new string('.', 20), 12)], Start = new(3, 6) });
                for (int turn = 0; turn < 6 && !fight.IsOver; turn++)
                    fight.EndTurn();
                return fight.Log.Any(e => e.Text.English.StartsWith("Thorin →") && e.Text.English.Contains("(Opportunity Attack)"));
            }));
        }
    }

    [Theory]
    [InlineData("shield 50", "", "shield", 50)]
    [InlineData("Bouclier jamais", "", "shield", -1)]
    [InlineData("Mira attaque d'opportunité toujours", "Mira", "opportunity-attack", 0)]
    [InlineData("Old Mira Uncanny Dodge auto", "Old Mira", "uncanny-dodge", null)]
    public void ACommand_NamesTheMember_TheReaction_AndTheSetting(string command, string member, string reaction, int? setting)
    {
        var parsed = ReactionSettings.Parse(command.Split(' '));
        Assert.Equal((member, reaction, setting), (parsed.Member, parsed.Kind.Id, parsed.Setting));
    }

    [Theory]
    [InlineData("shield")]
    [InlineData("shield perhaps")]
    [InlineData("opportunity-attack 5")]
    [InlineData("backflip never")]
    public void AnUnreadableCommand_IsRefused(string command) => Assert.Throws<LocalizedException>(() => ReactionSettings.Parse(command.Split(' ')));

    [Fact]
    public void TheSheet_OffersTheOtherChoices_AndACompanionsNamesThem()
    {
        var rules = Srd521GameRules.Instance;
        var session = GameSession.Create("party", "The party", rules, rules.CreateCharacter(FightTests.Thorin()), Language.English, 3, "A path.",
            companions: [new NewCompanion(rules.CreateCharacter(SpellActionTests.Mira()))]);
        var engine = new GameEngine(session, rules, new Rpg.AI.ScriptedProvider([]));
        static SheetEntry Entry(IPlayerCharacter c) => c.View().Sections.Single(s => s.Title.English == "Reactions in fights").Entries.Single(e => e.Label.English == "Opportunity Attack");

        Assert.Equal("automatic", Entry(engine.Character).Value.English);
        engine.CharacterCommand(Entry(engine.Character).Commands.Single(c => c.Label.English == "never").Command);
        Assert.Equal("never", Entry(engine.Character).Value.English);

        var mira = engine.Companions[0].Character;
        var button = Entry(mira).Commands.Single(c => c.Label.English == "never");
        Assert.True(button.NamesMember);
        engine.CharacterCommand(button.Command);
        // Kept in the save.
        var restored = new GameEngine(GameRepository.Deserialize(GameRepository.Serialize(engine.Session)), rules, new Rpg.AI.ScriptedProvider([]));
        Assert.Equal("never", Entry(restored.Companions[0].Character).Value.English);
        Assert.Equal("never", Entry(restored.Character).Value.English);
    }

    [Fact]
    public void InAFight_TheSettingHoldsAtOnce_AndStaysOnTheSheet()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("ogre", 1, CombatRange.Near)], new SeededRandomSource(1), companions: [new("mira", SpellActionTests.Mira(), CompanionTactics.Default)]);
        FightCommands.Execute(fight, "reaction Mira opportunity-attack never");
        Assert.Equal(ReactionSettings.Never, ReactionSettings.Setting(fight.ResultingSheetOf(fight.Companions[0]), "opportunity-attack"));
        Assert.Null(ReactionSettings.Setting(fight.ResultingSheet, "opportunity-attack"));
        FightCommands.Execute(fight, "réaction attaque d'opportunité jamais");
        Assert.Equal(ReactionSettings.Never, ReactionSettings.Setting(fight.ResultingSheet, "opportunity-attack"));
        // Thorin has no Shield spell.
        Assert.Throws<LocalizedException>(() => FightCommands.Execute(fight, "reaction shield never"));
    }
}
