using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Combat;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>Structured views for the web client: character sheet, fight state and fight buttons.</summary>
public class ViewsTests
{
    private static readonly Srd521GameRules Rules = Srd521GameRules.Instance;

    [Fact]
    public void CharacterView_ShowsResourcesFiguresAndSections()
    {
        var thorin = FightTests.Thorin().WithExpendedUse(CharacterStats.SecondWindId) with { CurrentHitPoints = 9 };
        var view = Rules.CreateCharacter(thorin).View();

        Assert.Equal("Nain, Guerrier niveau 1 — historique Soldat — 0 PX", view.Subtitle.French);
        Assert.Equal(
            [("Points de vie", 9, 13), ("Dés de vie (d10)", 1, 1), ("Second souffle", 1, 2)],
            view.Gauges.Select(g => (g.Label.French, g.Value, g.Maximum)));
        Assert.Equal("17", view.Stats.Single(s => s.Label.French == "CA").Value.French);
        var abilities = view.Sections.Single(s => s.Title.French == "Caractéristiques");
        var strength = abilities.Entries.Single(e => e.Label.French == "Force");
        Assert.Equal(("17 (+3)", "Saving throw +5 (proficient)"), (strength.Value.English, strength.Hint!.English));
        Assert.Contains(view.Sections.Single(s => s.Title.English.StartsWith("Skills")).Entries, e => e.Label.French == "Athlétisme ●" && e.Value.French == "+5");
    }

    /// <summary>Initiative 20 for Thorin, 1 for the goblin, then seeded dice.</summary>
    private sealed class Dice() : IRandomSource
    {
        private readonly Queue<int> _first = new([20, 1]);
        private readonly SeededRandomSource _then = new(4);

        public int NextInt(int minInclusive, int maxInclusive) =>
            _first.TryDequeue(out var value) ? value : _then.NextInt(minInclusive, maxInclusive);
    }

    private static CharacterSheet Hero(string name) => name switch
    {
        "Elora" => Characters.MagicTests.Elora(),
        "Mira" => SpellActionTests.Mira(),
        "Thorin2" => Combat.Level2FightTests.Level2(FightTests.Thorin()),
        "Pip2" => Combat.Level2FightTests.Level2(FightTests.Pip()),
        "Mira2" => Combat.Level2FightTests.Level2(SpellActionTests.Mira()) with { CurrentHitPoints = 6 },
        "Mira3" => Combat.FightSpellTests.MiraLevel3() with { CurrentHitPoints = 6 },
        "Thorin5" => Combat.Level5Tests.Thorin5(),
        "Pip5" => Combat.Level5Tests.Pip5(),
        "Elora5" => Combat.Level3SpellTests.Elora5("haste", "vampiric-touch") with { CurrentHitPoints = 20 },
        "Mira5" => Combat.Level3SpellTests.Mira5() with { CurrentHitPoints = 20 },
        "Korga" => Classes.BarbarianTests.Korga(),
        "Korga5" => Classes.BarbarianTests.Korga(5),
        "Sigrun2" => Classes.PaladinTests.Sigrun(2) with { CurrentHitPoints = 8 },
        "Sigrun5" => Classes.PaladinTests.Sigrun(5),
        "Lyra" => Classes.RangerTests.Lyra(),
        "Lyra5" => Classes.RangerTests.Lyra(5, "horde-breaker"),
        "Shen5" => Classes.MonkTests.Shen(5),
        "Vesper5" => Classes.SorcererTests.Vesper(5),
        "Morwen5" => Classes.WarlockTests.Morwen(5),
        "Lirien5" => Classes.BardTests.Lirien(5),
        "Brin5" => Classes.DruidTests.Brin(5),
        _ => FightTests.Thorin(),
    };

    private static IEncounter Fight(string distance, string hero = "Thorin")
    {
        var character = Rules.CreateCharacter(Hero(hero));
        var action = GmAction.Create(Srd521GameRules.StartCombat, new { monster = "Combattant gobelin", count = 2, distance });
        return character.StartEncounter([action], new Dice());
    }

    [Fact]
    public void EncounterView_OffersSpellButtons()
    {
        var view = Fight("proche", "Elora").View;

        Assert.Contains(view.Commands[0].Commands, c => c.Label.French == "Trait de feu" && c.Command == "cast fire-bolt 1");
        Assert.Contains(view.Commands[0].Commands, c => c.Label.French == "Projectile magique (niv. 1)");
        Assert.DoesNotContain(view.Commands[0].Commands, c => c.Command.StartsWith("cast shocking-grasp")); // not in reach
        var spells = view.Commands.Single(g => g.Title.French == "Sorts");
        Assert.Contains(spells.Commands, c => c.Command == "cast mage-armor");
        Assert.Contains("Sorts — emplacements du niveau 1 : 2/2", Fight("proche", "Elora").Status.French);
    }

    [Fact]
    public void EncounterView_OffersHigherLevelSlots_ForSpellsTheyStrengthen()
    {
        var view = Fight("proche", "Mira3").View;

        Assert.Contains(view.Commands[0].Commands, c => c.Label.French == "Rayon traçant (niv. 1)" && c.Command == "cast guiding-bolt 1");
        Assert.Contains(view.Commands[0].Commands, c => c.Label.French == "Rayon traçant (niv. 2)" && c.Command == "cast guiding-bolt 1 level 2");
        var spells = view.Commands.Single(g => g.Title.French == "Sorts");
        Assert.Contains(spells.Commands, c => c.Label.French == "Soins (niv. 2)");
        Assert.DoesNotContain(spells.Commands, c => c.Label.French == "Bouclier de la foi (niv. 2)"); // nothing gained
    }

    [Fact]
    public void EncounterView_ListsParticipantsAndButtonsOnThePlayersTurn()
    {
        var view = Fight("proche").View;

        Assert.Equal("Round 1 — à vous de jouer", view.Title.French);
        Assert.Equal(3, view.Participants.Count);
        Assert.True(view.Participants[0].IsPlayer && view.Participants[0].IsActive);
        Assert.Equal("proche (9 m), CA 15", view.Participants[1].State.French);
        Assert.Contains(view.Resources, r => r.Label.French == "Action Bonus" && r.Value.French == "disponible");

        var goblin = view.Commands[0];
        Assert.StartsWith("Combattant gobelin 1", goblin.Title.French);
        Assert.DoesNotContain(goblin.Commands, c => c.Label.French == "Javeline (lancer)"); // put away
        Assert.DoesNotContain(goblin.Commands, c => c.Label.French == "Épée à deux mains"); // not in reach
        Assert.Contains(goblin.Commands, c => c.Command == "approach 1");
        Assert.Equal(["Pointe", "Désengagement", "Esquive", "Second souffle (×2)", "Intention", "Assommer", "Fuir", "Fin du tour", "Tour automatique"],
            view.Commands[^1].Commands.Select(c => c.Label.French));
    }

    [Fact]
    public void EncounterView_OffersToMoveNextToEachEnemy_AndToFleeUntilTheActionIsUsed()
    {
        var view = Fight("proche").View;
        foreach (var goblin in view.Commands.Take(2))
        {
            Assert.Contains(goblin.Commands, c => c.Command.StartsWith("approach") && c.Hint!.French == "Déplacement : 7,50 m");
            Assert.Contains(goblin.Commands, c => c.Label.French == "Reculer" && c.Command == "retreat");
        }
        var others = view.Commands[^1].Commands;
        Assert.DoesNotContain(others, c => c.Command == "retreat");
        Assert.Contains(others, c => c.Label.French == "Fuir" && c.Command == "flee");

        var encounter = Fight("proche");
        Assert.True(encounter.Act("dodge"));          // the action is used: no more fleeing, retreating still
        Assert.DoesNotContain(encounter.View.Commands[^1].Commands, c => c.Command == "flee");
        Assert.Contains(encounter.View.Commands[0].Commands, c => c.Command == "retreat");
        Assert.True(encounter.Act("approach 1"));     // 7,50 m of 9 m: neither step is possible anymore
        Assert.DoesNotContain(encounter.View.Commands.SelectMany(g => g.Commands), c => c.Command is "retreat" or "approach 1" or "approach 2");
    }

    [Fact]
    public void ButtonColors_TellWhatACommandSpends()
    {
        var view = Fight("au contact").View;
        CommandColor Color(string command) => view.Commands.SelectMany(g => g.Commands).First(c => c.Command == command).Color;

        Assert.Equal(CommandColor.Red, Color("flee"));
        Assert.Equal(CommandColor.Orange, Color("attack 1 1"));
        Assert.StartsWith("Action : ", view.Commands.SelectMany(g => g.Commands).First(c => c.Command == "attack 1 1").Hint!.French);
        Assert.Equal(CommandColor.Orange, Color("dash"));
        Assert.Equal(CommandColor.Yellow, Color("retreat"));
        Assert.Equal(CommandColor.Green, Color("second wind"));
        Assert.Equal(CommandColor.None, Color("end"));

        var cleric = Fight("proche", "Mira").View.Commands.SelectMany(g => g.Commands).ToList();
        Assert.Equal(CommandColor.Green, cleric.First(c => c.Command.StartsWith("cast healing-word")).Color);
        Assert.Equal(CommandColor.Orange, cleric.First(c => c.Command.StartsWith("cast sacred-flame")).Color);
    }

    public static TheoryData<string, string, string> Commands()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var hero in new[] { "Thorin", "Elora", "Mira", "Thorin2", "Pip2", "Mira2", "Mira3", "Thorin5", "Pip5", "Elora5", "Mira5", "Korga", "Korga5", "Sigrun2", "Sigrun5", "Lyra", "Lyra5", "Shen5", "Vesper5", "Morwen5", "Lirien5", "Brin5" })
            foreach (var distance in new[] { "au contact", "proche" })
                foreach (var command in Fight(distance, hero).View.Commands.SelectMany(g => g.Commands))
                    data.Add(hero, distance, command.Command);
        return data;
    }

    [Theory]
    [MemberData(nameof(Commands))]
    public void EveryButton_IsAValidCommand(string hero, string distance, string command)
    {
        var encounter = Fight(distance, hero);
        Assert.True(encounter.Act(command));
        Assert.NotEmpty(encounter.TakeNewLines());
    }

    [Fact]
    public void Level5Buttons_OfferCunningStrike_TheHasteAction_AndVampiricTouch()
    {
        var pip = Fight("au contact", "Pip5").View.Commands[^1].Commands.Select(c => c.Command).ToList();
        Assert.Contains("strike trip", pip);
        Assert.Contains("strike withdraw", pip);

        var elora = Fight("au contact", "Elora5");
        Assert.True(elora.Act("cast haste"));
        Assert.True(elora.Act("end"));
        Assert.True(elora.Act("dodge"));
        var haste = elora.View.Commands.SelectMany(g => g.Commands).Where(c => c.Label.French.StartsWith("Hâte : ")).ToList();
        Assert.Contains(haste, c => c.Command == "disengage");
        Assert.True(elora.Act(haste.First(c => c.Command.StartsWith("attack ")).Command));
    }

    [Fact]
    public void Level2Buttons_OfferCunningAction_ThenActionSurgeOnceTheActionIsUsed()
    {
        var pip = Fight("proche", "Pip2").View.Commands[^1].Commands.Select(c => c.Command).ToList();
        Assert.Contains("dash bonus", pip);
        Assert.Contains("disengage bonus", pip);

        var thorin = Fight("au contact", "Thorin2");
        Assert.DoesNotContain(thorin.View.Commands[^1].Commands, c => c.Command == "action surge");
        Assert.True(thorin.Act("attack 1 1"));
        var surge = Assert.Single(thorin.View.Commands[^1].Commands, c => c.Command == "action surge");
        Assert.Equal("Fougue (×1)", surge.Label.French);
        Assert.True(thorin.Act(surge.Command));
        // One more Attack action (the first goblin may have died).
        Assert.Contains(thorin.View.Commands.SelectMany(g => g.Commands), c => c.Command.StartsWith("attack "));
    }
}
