using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Game;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// The lycanthropes' curse: a bite (the wereboar's Gore) that hits a Humanoid calls for a Constitution save; on a failure the
/// target is cursed, and if it then drops to 0 Hit Points it becomes a lycanthrope under the GM's control with 10 Hit Points.
/// </summary>
public class LycanthropyTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static CharacterSheet Cursed(CharacterSheet sheet) => Curses.Lay(sheet, MonsterCurse.Lycanthropy, "werewolf");

    [Theory]
    [InlineData("wererat", "bite", 11)]
    [InlineData("werewolf", "bite", 12)]
    [InlineData("wereboar", "gore", 12)]
    [InlineData("weretiger", "bite", 13)]
    [InlineData("werebear", "bite", 14)]
    public void TheCurse_IsData(string monster, string attack, int dc)
    {
        var cursing = Catalog.Monsters[monster].Attacks.Single(a => a.Curse is not null);
        Assert.Equal((attack, MonsterCurse.Lycanthropy, dc), (cursing.Id, cursing.Curse!.Value, cursing.CurseDc!.Value));
    }

    [Fact]
    public void AFailedSave_CursesTheCharacter()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("werewolf", 1, CombatRange.Melee)],
            new ScriptedRandomSource(1, 20, 19, 1, 1, 2, 1));
        Assert.Equal(["lycanthropy-werewolf"], Curses.Of(fight.ResultingSheet));
        Assert.Contains("Thorin est maudit (lycanthropie (Loup-garou))", Text(fight));
        Assert.Equal("lycanthropie (Loup-garou)", Curses.Name("lycanthropy-werewolf").French);
    }

    [Fact]
    public void ASuccessfulSave_MakesTheCharacterImmuneToThatLycanthrope()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("werewolf", 1, CombatRange.Melee)],
            new ScriptedRandomSource(1, 20, 19, 1, 1, 20, 1));
        Assert.Empty(Curses.Of(fight.ResultingSheet));
        Assert.Contains("y est immunisé pour 24 heures", Text(fight));
    }

    [Fact]
    public void ACursedHero_DroppingToZero_BecomesALycanthrope_AndTheFightIsLost()
    {
        var fight = Fight.Start(Catalog, Cursed(FightTests.Thorin()) with { CurrentHitPoints = 1 }, [new EnemyGroup("werewolf", 1, CombatRange.Melee)],
            new ScriptedRandomSource(1, 20, 19, 1, 1, 1));
        Assert.True(fight.Player.Dead, Text(fight));
        Assert.Equal("werewolf", fight.ResultingSheet.BecameMonster);
        Assert.Contains("devient Loup-garou sous le contrôle du MJ, avec 10 PV", Text(fight));
        Assert.Contains(fight.Log, e => e.Highlight?.French.Contains("se transforme en Loup-garou") == true);
        Assert.Equal(CombatOutcome.Defeat, fight.Outcome);
    }

    [Fact]
    public void ACursedCompanion_DroppingToZero_JoinsTheEnemies()
    {
        var thorin = Cursed(FightTests.Thorin()) with { CurrentHitPoints = 1 };
        // Two werewolves: the second one goes for the companion.
        var fight = Fight.Start(Catalog, SpellActionTests.Mira(), [new EnemyGroup("werewolf", 2, CombatRange.Melee)],
            new ScriptedRandomSource(1, 2, 20, 19, 1, 1, 1, 1, 19, 19, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1),
            companions: [new FightCompanion("thorin", thorin, CompanionTactics.Default)]);
        var companion = fight.Companions.Single();
        Assert.True(companion.Dead, Text(fight));
        Assert.Equal("werewolf", companion.BecameMonster);
        var turned = Assert.Single(fight.Enemies, e => e.Id == "werewolf-3");
        Assert.Equal(("Thorin (Loup-garou)", 10), (turned.Name.French, turned.HitPoints));
        Assert.Equal(0, Fight.ExperienceOf(turned));
        Assert.Equal("werewolf", fight.ResultingSheetOf(companion).BecameMonster);
    }

    [Fact]
    public void ACursedCharacter_DroppingToZeroOutsideAFight_BecomesALycanthrope()
    {
        var mira = (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(Cursed(SpellActionTests.Mira()) with { CurrentHitPoints = 2 });
        var fall = GmAction.Create(Srd521GameRules.Hazard, new { damage = "1d6", damage_type = "contondants", save = "aucun", dc = 10,
            on_success = "aucun effet", condition = "aucun", until = "repos long", targets = "un personnage", reason = "chute" });
        var resolution = mira.Roll(fall, new ScriptedRandomSource([5]));
        Assert.True(mira.Sheet.Dead);
        Assert.Equal("werewolf", mira.Sheet.BecameMonster);
        Assert.Contains("Mira devient Loup-garou sous le contrôle du MJ", resolution.Detail.French);
    }

    [Fact]
    public void EndCondition_LiftsTheLycanthropy()
    {
        var thorin = (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(Cursed(FightTests.Thorin()));
        Assert.Contains("lycanthropie (Loup-garou) (à 0 point de vie, devient Loup-garou sous le contrôle du MJ", thorin.Describe().French);
        var end = GmAction.Create(Srd521GameRules.EndCondition, new { condition = "lycanthropie", reason = "Délivrance des malédictions" });
        Assert.Null(thorin.Validate(end));
        thorin.Apply(end);
        Assert.Empty(Curses.Of(thorin.Sheet));
    }
}
