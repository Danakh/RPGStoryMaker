using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Features;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Classes;
using Rpg.Systems.Srd521.Tests.Combat;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>Activated abilities of the registry outside fights: the GM's use_ability action, the sheet's buttons, the party as targets.</summary>
public class ActivatedAbilityTests
{
    private static Srd521PlayerCharacter Character(CharacterSheet sheet) => (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(sheet);

    private static GmAction Use(string ability, string target = "soi-même", int amount = 0) =>
        GmAction.Create(Srd521GameRules.UseAbility, new { ability, target, amount });

    [Fact]
    public void LayOnHands_OutsideAFight_SpendsThePool_OnOneselfOrACompanion()
    {
        var sigrun = Character(PaladinTests.Sigrun() with { CurrentHitPoints = 4 });
        var mira = Character(SpellActionTests.Mira() with { CurrentHitPoints = 2 });
        sigrun.JoinCompanions([new Companion("mira", mira, null)]);
        Assert.Contains("Aptitudes utilisables hors combat (use_ability) : Imposition des mains", sigrun.Describe().French);

        // Three points for the companion, then what is left for oneself.
        var given = Assert.IsType<GmActionApplied>(sigrun.Apply(Use("Imposition des mains", "Mira", 3)));
        Assert.Equal("Sigrun — Imposition des mains → Mira : +3 PV (5/" + mira.View().Gauges[0].Maximum + "), 2 PV restants dans la réserve.", given.Note.French);
        Assert.Equal(5, mira.Sheet.CurrentHitPoints);
        var self = Assert.IsType<GmActionApplied>(sigrun.Apply(Use("Lay On Hands")));
        Assert.Contains("+2 PV (6/", self.Note.French);
        Assert.Equal(6, sigrun.Sheet.CurrentHitPoints);

        // The pool is empty: refused, with the reason.
        Assert.Contains("La réserve d’Imposition des mains est vide", sigrun.Validate(Use("Imposition des mains"))!.French);
        // Someone who is not of the party, an ability the character lacks.
        Assert.Contains("Aptitudes possibles : aucune", Character(SpellActionTests.Mira()).Validate(Use("Imposition des mains"))!.French);
    }

    [Fact]
    public void SecondWind_OutsideAFight_IsAPendingRoll()
    {
        var thorin = Character(FightTests.Thorin() with { CurrentHitPoints = 3 });
        Assert.IsType<GmRollRequired>(thorin.Apply(Use("Second souffle")));
        var resolution = thorin.Roll(Use("Second souffle"), new ScriptedRandomSource(6));
        Assert.Contains("Thorin — Second souffle : 1d10 [6] + 1 = 7 → +7 PV (10/", resolution.Detail.French);
        Assert.Equal(10, thorin.Sheet.CurrentHitPoints);
        Assert.Equal(1, thorin.Sheet.ExpendedUses["second-wind"]);
        // At full Hit Points there is nothing to regain.
        var fresh = Character(FightTests.Thorin());
        Assert.Contains("déjà tous vos points de vie", fresh.Validate(Use("Second souffle"))!.French);
    }

    [Fact]
    public void TheSheet_OffersTheAbilitiesUsableNow_AndTheButtonUsesThem()
    {
        var sigrun = Character(PaladinTests.Sigrun() with { CurrentHitPoints = 4 });
        var entry = sigrun.View().Sections.Single(s => s.Title.French == "Aptitudes à utiliser").Entries.Single();
        Assert.Equal("Imposition des mains", entry.Label.French);
        var button = entry.Commands.Single();
        Assert.Equal("ability lay-on-hands", button.Command);
        Assert.Contains("+5 PV (9/", sigrun.Command(button.Command, new ScriptedRandomSource()).French);
        // Nothing left to offer once the pool is empty.
        Assert.DoesNotContain(sigrun.View().Sections, s => s.Title.French == "Aptitudes à utiliser");
    }

    [Fact]
    public void TheRegistry_ServesFightsToo_WithTheTurnsEconomy()
    {
        var sigrun = Character(PaladinTests.Sigrun() with { CurrentHitPoints = 4 });
        var encounter = (Srd521Encounter)sigrun.StartEncounter(
            [GmAction.Create(Srd521GameRules.StartCombat, new { monster = "Combattant gobelin", count = 1, distance = "loin" })], new SeededRandomSource(3));
        var fight = encounter.Fight;
        if (fight.IsOver || fight.Current != fight.Player)
            return;
        Assert.Contains(fight.Abilities, a => a.Id == ActivatedAbilities.LayOnHands);
        int before = fight.Player.HitPoints;
        fight.UseAbility(ActivatedAbilities.LayOnHands, new AbilityUse(Amount: 2));
        Assert.Equal(before + 2, fight.Player.HitPoints);
        Assert.True(fight.Player.BonusActionUsed);
        Assert.Contains("Bonus", fight.CanUseAbility(ActivatedAbilities.LayOnHands)!.French);
    }

    [Fact]
    public void EveryAbility_IsNamedByItsOwnCommand_AndNoWordNamesTwo()
    {
        var all = ActivatedAbilities.All;
        Assert.Equal(all.Count, all.Select(a => a.Id).Distinct().Count());
        var words = all.SelectMany(a => a.Aliases.Select(alias => (alias, a.Id))).ToList();
        Assert.Equal(words.Count, words.Select(w => w.alias).Distinct().Count());
        foreach (var ability in all)
        {
            // The button's command is read back as this ability: its first word, or its first two joined ("second wind").
            var command = ability.Command.Split(' ');
            var named = ActivatedAbilities.ByCommand(command[0]) ?? ActivatedAbilities.ByCommand(string.Concat(command.Take(2)));
            Assert.Same(ability, named);
            Assert.True(ability.FightRun is not null || ability.Run is not null, ability.Id);
        }
    }

    [Fact]
    public void FightButtons_ComeFromTheRegistry_AndTheirCommandsWork()
    {
        var pip = Character(FightTests.Pip() with { Level = 5 });
        var encounter = (Srd521Encounter)pip.StartEncounter(
            [GmAction.Create(Srd521GameRules.StartCombat, new { monster = "Combattant gobelin", count = 1, distance = "proche" })], new SeededRandomSource(4));
        var fight = encounter.Fight;
        if (fight.IsOver || fight.Current != fight.Player)
            return;
        var usable = fight.UsableAbilities().ToList();
        var buttons = encounter.View.Commands.SelectMany(g => g.Commands).ToList();
        foreach (var ability in usable)
            Assert.Contains(buttons, b => b.Command == ability.Command && b.Label.French == ability.Label.French);
        // A rogue of level 5 aims: the command of the button is the one the registry reads.
        var aim = usable.Single(a => a.Ability.Id == "steady-aim");
        Assert.True(encounter.Act(aim.Command));
        Assert.DoesNotContain(fight.UsableAbilities(), a => a.Ability.Id == "steady-aim");
    }
}
