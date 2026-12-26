using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>Reactions left to the player: the fight stops at the question, and goes on with the answer as if it had never stopped.</summary>
public class ReactionAskedTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static CharacterSheet Hero(string @class, int setting)
    {
        var sheet = @class == "counterspell" ? Level3SpellTests.Elora5("counterspell") : Builds.AtLevel(Pregenerated.OfClass(@class)!, 5, Catalog);
        return sheet with { Reactions = ReactionSettings.All.ToDictionary(k => k.Id, _ => setting) };
    }

    private static Srd521Encounter Start(CharacterSheet hero, string monster, ulong seed, out Srd521PlayerCharacter character)
    {
        character = (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(hero);
        var dice = new RewindableDice(new SeededRandomSource(seed));
        return new(character, dice, Fight.Start(Catalog, hero, [new EnemyGroup(monster, 2, CombatRange.Melee)], dice));
    }

    private static string Text(Srd521Encounter encounter) => string.Join("\n", encounter.Fight.Log.Select(e => e.Text.English));

    private static bool Asks(Srd521Encounter encounter) => encounter.AutoCommand == "yes";

    [Theory]
    [InlineData("wizard", "bandit")]
    [InlineData("rogue", "bandit")]
    [InlineData("monk", "bandit")]
    [InlineData("barbarian", "ogre")]
    [InlineData("counterspell", "mage")]
    public void AnsweringYes_PlaysTheSameFight_AsNeverBeingAsked(string @class, string monster)
    {
        int questions = 0;
        for (ulong seed = 1; seed <= 8; seed++)
        {
            var straight = Start(Hero(@class, ReactionSettings.Always), monster, seed, out _);
            var asked = Start(Hero(@class, ReactionSettings.Ask), monster, seed, out var character);
            for (int turn = 0; turn < 12 && !straight.IsOver; turn++)
            {
                straight.Act("auto");
                asked.Act("auto");
                for (int guard = 0; guard < 30 && Asks(asked); guard++)
                {
                    questions++;
                    // Left there and taken up again: the question is still asked.
                    if (questions % 2 == 0)
                    {
                        var saved = asked.Save();
                        // The dice go on from where the game saved them; here nothing was rolled after the question.
                        var question = asked.View.Commands[0].Title.English;
                        Assert.Equal(question, ((Srd521Encounter)character.LoadEncounter(saved, new SeededRandomSource(99))).View.Commands[0].Title.English);
                    }
                    asked.Act("yes");
                }
                Assert.Equal(Text(straight), Text(asked));
            }
            Assert.Equal(straight.IsOver, asked.IsOver);
        }
        Assert.True(questions > 0);
    }

    [Fact]
    public void AnsweringNo_KeepsTheReaction_AndTellsNothingTwice()
    {
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var encounter = Start(Hero("wizard", ReactionSettings.Ask), "bandit", seed, out _);
            var told = encounter.TakeNewLines().Select(l => l.Text.English).ToList();
            encounter.Act("end");
            if (!Asks(encounter))
                continue;
            told.AddRange(encounter.TakeNewLines().Select(l => l.Text.English));
            var group = Assert.Single(encounter.View.Commands);
            Assert.Contains("Reaction", group.Title.English);
            Assert.Equal(["yes", "no"], group.Commands.Select(c => c.Command));
            Assert.Throws<LocalizedException>(() => encounter.Act("dodge"));
            for (int guard = 0; guard < 20 && Asks(encounter); guard++)
            {
                encounter.Act("non");
                told.AddRange(encounter.TakeNewLines().Select(l => l.Text.English));
            }
            Assert.DoesNotContain("as a Reaction", Text(encounter));
            Assert.Equal(Text(encounter), string.Join("\n", told));
            return;
        }
        Assert.Fail("No question asked.");
    }

    [Fact]
    public void TheSetting_IsWrittenInACommand()
    {
        Assert.Equal(ReactionSettings.Ask, ReactionSettings.Parse(["shield", "ask"]).Setting);
        Assert.Equal(ReactionSettings.Ask, ReactionSettings.Parse(["bouclier", "demander"]).Setting);
    }
}
