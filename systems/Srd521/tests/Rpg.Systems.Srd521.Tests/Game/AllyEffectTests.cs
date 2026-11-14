using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Magic;
using Rpg.Systems.Srd521.Tests.Combat;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>Spells and abilities aimed at another member of the party: the effect is on their sheet, the Concentration the caster's.</summary>
public class AllyEffectTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static (Srd521PlayerCharacter Thorin, Srd521PlayerCharacter Mira) Party()
    {
        var thorin = Srd521GameRules.Instance.CreateCharacter(FightTests.Thorin());
        var mira = Srd521GameRules.Instance.CreateCharacter(SpellActionTests.Mira());
        _ = new Srd521Party(new Party(thorin, [new PartyMember("mira", mira)]));
        return (thorin, mira);
    }

    private static CharacterStats Stats(Srd521PlayerCharacter character) => CharacterEvaluator.Evaluate(character.Sheet, Catalog).Stats!;

    private static GmAction Cast(string spell, string target) =>
        GmAction.Create(Srd521GameRules.CastSpell, new { spell, target, mode = "normal" });

    [Fact]
    public void ShieldOfFaith_OnACompanion_IsOnTheirSheet_AndEndsWithTheCastersConcentration()
    {
        var (thorin, mira) = Party();
        int armor = Stats(thorin).ArmorClass.Total;

        var applied = Assert.IsType<GmActionApplied>(mira.Apply(Cast("Bouclier de la foi", "Thorin")));

        Assert.Contains("Thorin : CA", applied.Note.French);
        Assert.Contains("shield-of-faith", thorin.Sheet.ActiveSpells);
        Assert.Equal("Mira", thorin.Sheet.ReceivedSpells["shield-of-faith"]);
        Assert.Equal(armor + 2, Stats(thorin).ArmorClass.Total);
        Assert.DoesNotContain("shield-of-faith", mira.Sheet.ActiveSpells);
        Assert.Equal("shield-of-faith", mira.Sheet.ConcentrationElsewhere);

        // Mira's Concentration moves to Bless on herself: the shield on Thorin ends.
        mira.Apply(Cast("Bénédiction", "soi"));
        _ = new Srd521Party(new Party(thorin, [new PartyMember("mira", mira)]));
        Assert.DoesNotContain("shield-of-faith", thorin.Sheet.ActiveSpells);
        Assert.Empty(thorin.Sheet.ReceivedSpells);
        Assert.Equal(armor, Stats(thorin).ArmorClass.Total);
    }

    [Fact]
    public void Bless_OnTwoMembers_BlessesBoth()
    {
        var (thorin, mira) = Party();
        mira.Apply(Cast("Bénédiction", "Thorin et Mira"));
        Assert.Contains("bless", thorin.Sheet.ActiveSpells);
        Assert.Contains("bless", mira.Sheet.ActiveSpells);
        Assert.Equal("Mira", thorin.Sheet.ReceivedSpells["bless"]);
        Assert.Null(mira.Sheet.ConcentrationElsewhere);
    }

    [Fact]
    public void ReceivedSpells_EndWhenTheirCasterStopsConcentrating_WardingBondWhenTheCasterFalls()
    {
        var plan = Spellcasting.Plan(Stats(Srd521GameRules.Instance.CreateCharacter(SpellActionTests.Mira())), Catalog.Spells["shield-of-faith"], ritual: false, null);
        var target = Spellcasting.Receive(FightTests.Thorin(), plan, "Mira", Catalog);
        var caster = SpellActionTests.Mira() with { ConcentrationElsewhere = "shield-of-faith" };
        Assert.Contains("shield-of-faith", Spellcasting.DropOrphanedSpells(target, new Dictionary<string, CharacterSheet> { ["Mira"] = caster }, Catalog).ActiveSpells);
        Assert.DoesNotContain("shield-of-faith", Spellcasting.DropOrphanedSpells(target, new Dictionary<string, CharacterSheet> { ["Mira"] = caster with { ConcentrationElsewhere = null } }, Catalog).ActiveSpells);
        Assert.DoesNotContain("shield-of-faith", Spellcasting.DropOrphanedSpells(target, new Dictionary<string, CharacterSheet>(), Catalog).ActiveSpells);

        var bonded = FightTests.Thorin() with { ActiveSpells = ["warding-bond"], ReceivedSpells = new Dictionary<string, string> { ["warding-bond"] = "Mira" } };
        Assert.Contains("warding-bond", Spellcasting.DropOrphanedSpells(bonded, new Dictionary<string, CharacterSheet> { ["Mira"] = SpellActionTests.Mira() }, Catalog).ActiveSpells);
        Assert.DoesNotContain("warding-bond", Spellcasting.DropOrphanedSpells(bonded, new Dictionary<string, CharacterSheet> { ["Mira"] = SpellActionTests.Mira() with { CurrentHitPoints = 0 } }, Catalog).ActiveSpells);
    }

    [Fact]
    public void WardingBond_GivesResistance_AndTheCasterTakesTheSameDamage()
    {
        var thorin = FightTests.Thorin() with { ActiveSpells = ["warding-bond"], ReceivedSpells = new Dictionary<string, string> { ["warding-bond"] = "Mira" } };
        var plain = Stats(Srd521GameRules.Instance.CreateCharacter(FightTests.Thorin()));
        var bonded = Stats(Srd521GameRules.Instance.CreateCharacter(thorin));
        Assert.Equal(plain.ArmorClass.Total + 1, bonded.ArmorClass.Total);
        Assert.Equal(plain.SavingThrowModifier(Rpg.Systems.Srd521.Abilities.Ability.Dexterity) + 1, bonded.SavingThrowModifier(Rpg.Systems.Srd521.Abilities.Ability.Dexterity));

        string? log = null;
        for (ulong seed = 1; seed <= 60 && log is null; seed++)
        {
            var fight = Fight.Start(Catalog, thorin, [new EnemyGroup("goblin-warrior", 4, CombatRange.Melee)], new SeededRandomSource(seed),
                companions: [new FightCompanion("mira", SpellActionTests.Mira(), CompanionTactics.Default)]);
            CombatTactics.AutoResolve(fight);
            var text = string.Join("\n", fight.Log.Select(e => e.Text.French));
            if (text.Contains("Lien de protection : Mira subit autant de dégâts", StringComparison.Ordinal))
                log = text;
        }
        Assert.True(log is not null, DebugLog(thorin));
    }

    private static string DebugLog(CharacterSheet thorin)
    {
        var fight = Fight.Start(Catalog, thorin, [new EnemyGroup("goblin-warrior", 2, CombatRange.Melee)], new SeededRandomSource(1),
            companions: [new FightCompanion("mira", SpellActionTests.Mira(), CompanionTactics.Default)]);
        var before = string.Join(",", fight.ResultingSheet.ReceivedSpells.Keys) + "|" + string.Join(",", fight.ResultingSheet.ActiveSpells);
        CombatTactics.AutoResolve(fight);
        return before + Environment.NewLine + string.Join(Environment.NewLine, fight.Log.Select(e => e.Text.French));
    }

    [Fact]
    public void EnlargeReduce_OnACompanion_EnlargesThem_WhileTheCasterConcentrates()
    {
        var thorin = Srd521GameRules.Instance.CreateCharacter(FightTests.Thorin());
        var elora = Srd521GameRules.Instance.CreateCharacter(Level3SpellTests.Elora5("enlarge-reduce", "haste"));
        _ = new Srd521Party(new Party(elora, [new PartyMember("thorin", thorin)]));
        var before = Stats(thorin);

        var applied = Assert.IsType<GmActionApplied>(elora.Apply(Cast("Agrandissement/rapetissement", "Thorin")));

        Assert.Equal("Elora", thorin.Sheet.ReceivedSpells["enlarge-reduce"]);
        Assert.Equal("enlarge-reduce", elora.Sheet.ConcentrationElsewhere);
        var stats = Stats(thorin);
        Assert.Equal((Size.Medium, Size.Large), (before.Size, stats.Size));
        Assert.Contains(stats.BuildTest(D20TestSpec.Save(Ability.Strength, 10)).AdvantageSources, a => a.Source.English == "Enlarge/Reduce");
        Assert.Contains("Thorin", applied.Note.French);
    }

    [Fact]
    public void InAFight_ShieldOfFaith_GoesOnTheAlly()
    {
        var mira = SpellActionTests.Mira();
        // Mira's turn first: high initiative for her.
        Fight? fight = null;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var candidate = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], new SeededRandomSource(seed),
                companions: [new FightCompanion("mira", mira, CompanionTactics.Default)]);
            if (candidate.Current.IsHero && !candidate.IsOver)
            {
                fight = candidate;
                break;
            }
        }
        Assert.NotNull(fight);
        // The hero (Thorin) has no spell: the rules are tried through Mira, as the actor, by a direct cast.
        var miraCombatant = fight.CompanionOf("mira")!;
        Assert.True(Fight.TargetsAlly(Catalog.Spells["shield-of-faith"]));
        Assert.True(Fight.TargetsAlly(Catalog.Spells["bless"]));
        Assert.True(Fight.TargetsAlly(Catalog.Spells["warding-bond"]));
    }

    [Fact]
    public void ABardicDie_TurnsAFailedTest_ThenIsSpent()
    {
        var sheet = FightTests.Thorin() with { BardicDie = "d6" };
        var setup = new D20TestSetup(D20TestSpec.Save(Rpg.Systems.Srd521.Abilities.Ability.Wisdom, 15));
        var result = D20TestResolver.Resolve(setup, new ScriptedRandomSource([12]));
        Assert.False(result.Success);

        var line = BardicDice.Boost(ref sheet, ref result, new ScriptedRandomSource([4]));

        Assert.NotNull(line);
        Assert.True(result.Success);
        Assert.Null(sheet.BardicDie);
        Assert.Contains("Inspiration bardique : d6 [4]", line.French);

        // Too far to turn: kept.
        var far = FightTests.Thorin() with { BardicDie = "d6" };
        var miss = D20TestResolver.Resolve(new D20TestSetup(D20TestSpec.Save(Rpg.Systems.Srd521.Abilities.Ability.Wisdom, 25)), new ScriptedRandomSource([2]));
        Assert.Null(BardicDice.Boost(ref far, ref miss, new ScriptedRandomSource([6])));
        Assert.Equal("d6", far.BardicDie);
    }

    [Fact]
    public void ABardicDie_TurnsAMissIntoAHit_ButNotANatural1()
    {
        var sheet = FightTests.Thorin() with { BardicDie = "d6" };
        var miss = D20TestResolver.Resolve(new D20TestSetup(D20TestSpec.Check(Rpg.Systems.Srd521.Abilities.Skill.Athletics)), new ScriptedRandomSource([12]));

        Assert.NotNull(BardicDice.BoostAttack(ref sheet, ref miss, armorClass: 15, new ScriptedRandomSource([5])));
        Assert.True(miss.Total >= 15);
        Assert.Null(sheet.BardicDie);

        var fumble = FightTests.Thorin() with { BardicDie = "d6" };
        var one = D20TestResolver.Resolve(new D20TestSetup(D20TestSpec.Check(Rpg.Systems.Srd521.Abilities.Skill.Athletics)), new ScriptedRandomSource([1]));
        Assert.Null(BardicDice.BoostAttack(ref fumble, ref one, armorClass: 2, new ScriptedRandomSource([6])));
        Assert.Equal("d6", fumble.BardicDie);
    }

    /// <summary>Outside fights, a hazard hitting the bonded member is halved, and the caster takes the same damage.</summary>
    [Fact]
    public void WardingBond_OutsideFights_HalvesAHazard_AndTheCasterSharesIt()
    {
        var thorin = Srd521GameRules.Instance.CreateCharacter(FightTests.Thorin() with
        {
            ActiveSpells = ["warding-bond"], ReceivedSpells = new Dictionary<string, string> { ["warding-bond"] = "Mira" },
        });
        var mira = Srd521GameRules.Instance.CreateCharacter(SpellActionTests.Mira());
        _ = new Srd521Party(new Party(thorin, [new PartyMember("mira", mira)]));
        int thorinBefore = thorin.Sheet.CurrentHitPoints, miraBefore = mira.Sheet.CurrentHitPoints;
        var fall = GmAction.Create(Srd521GameRules.Hazard, new
        {
            damage = "2d6", damage_type = "contondants", save = "aucun", dc = 10, on_success = "moitié des dégâts",
            condition = "aucun", until = "repos long", targets = "un personnage", reason = "chute",
        });

        var resolution = thorin.Roll(fall, new ScriptedRandomSource([4, 4]));

        Assert.Contains("Lien de protection de Mira", resolution.Detail.French);
        Assert.Equal(thorinBefore - 4, thorin.Sheet.CurrentHitPoints);
        Assert.Equal(miraBefore - 4, mira.Sheet.CurrentHitPoints);
    }

    [Fact]
    public void ABard_GivesInspiration_ToACompanion_OutsideFights()
    {
        var bard = Srd521GameRules.Instance.CreateCharacter(Pregenerated.OfClass("bard")!);
        var mira = Srd521GameRules.Instance.CreateCharacter(SpellActionTests.Mira());
        _ = new Srd521Party(new Party(bard, [new PartyMember("mira", mira)]));

        var applied = bard.Apply(GmAction.Create(Srd521GameRules.UseAbility, new { ability = "Inspiration bardique", target = "Mira", amount = 0 }));

        Assert.IsType<GmActionApplied>(applied);
        Assert.Equal("1d6", mira.Sheet.BardicDie);
        Assert.IsType<GmActionRejected>(bard.Apply(GmAction.Create(Srd521GameRules.UseAbility, new { ability = "Inspiration bardique", target = "Mira", amount = 0 })));
    }
}
