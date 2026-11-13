using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Combat;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>Ability checks with tools (request_check's "test" naming a tool) and Heroic Inspiration (GM, Human Resourceful, reroll).</summary>
public class ToolAndInspirationTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static Srd521PlayerCharacter Character(CharacterSheet sheet) => (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(sheet);

    private static GmAction Check(string test, int dc, string reason = "") =>
        GmAction.Create(Srd521GameRules.RequestCheck, new { test, dc, mode = "normal", reason });

    private static IEnumerable<string> TestEnum(Language language)
    {
        var action = Srd521GameRules.Instance.Actions(language).Single(a => a.Type == Srd521GameRules.RequestCheck);
        return action.Parameters.Single(p => p.Name == "test").Schema["enum"]!.AsArray().Select(v => v!.GetValue<string>());
    }

    [Fact]
    public void ToolCheck_UsesTheToolsAbility_AndTheProficiencyBonusWithToolProficiency()
    {
        // Pip (Criminal, Rogue): Thieves' Tools proficiency and the tools in the pack; DEX 17 (+3), PB 2.
        var pip = Character(FightTests.Pip());
        var pick = Check("Outils de voleur", 15, "crocheter la serrure");

        var required = Assert.IsType<GmRollRequired>(pip.Apply(pick));
        Assert.Equal("Test de Dextérité (Outils de voleur), DD 15 — crocheter la serrure", required.Description.French);
        Assert.Equal("Dexterity (Thieves’ Tools) check, DC 15 — crocheter la serrure", required.Description.English);

        // Proficient in Sleight of Hand too, a skill used with the tools: Advantage ("Tool Proficiency").
        var resolution = pip.Roll(pick, new ScriptedRandomSource([4, 10]));
        Assert.True(resolution.Success);
        Assert.Contains("+3 Dex +2 Maîtrise = 15 contre DD 15 → réussite", resolution.Detail.French);
        Assert.Contains("maîtrise d’Escamotage", resolution.Detail.French);
        Assert.Contains("Thieves’ Tools", TestEnum(Language.English));
        Assert.Contains("Accessoires de déguisement", TestEnum(Language.French));
        Assert.Contains("Outils maîtrisés : Outils de voleur", pip.Describe().French);
    }

    [Fact]
    public void ToolCheck_WithoutProficiency_HasNoBonus_AndWithoutTheTool_IsRefused()
    {
        var sheet = FightTests.Pip();
        var withKit = Character(sheet with { Inventory = [.. sheet.Inventory, new InventoryEntry("herbalism-kit")] });
        var plant = Check("Herbalism Kit", 10, "identifier la plante");
        var resolution = withKit.Roll(plant, new ScriptedRandomSource([8]));
        Assert.Contains("[8] +1 Int = 9 contre DD 10 → échec", resolution.Detail.French);

        var error = Character(sheet).Validate(plant);
        Assert.Contains("Pip n'a pas Matériel d’herboriste sur lui", error!.French);
        // A planned roll (adventure content) may name a tool.
        Assert.Null(Srd521GameRules.Instance.ValidateRoll(Check("Outils de voleur", 15)));
    }

    [Fact]
    public void HeroicInspiration_GivenByTheGm_RerollsTheNextFailedCheck()
    {
        var mira = Character(SpellActionTests.Mira()); // Perception +5
        var grant = GmAction.Create(Srd521GameRules.HeroicInspiration, new { reason = "a sauvé l'enfant" });
        var applied = Assert.IsType<GmActionApplied>(mira.Apply(grant));
        Assert.Equal("Mira reçoit l'Inspiration héroïque.", applied.Note.French);
        Assert.True(mira.Sheet.HeroicInspiration);
        Assert.Contains("Inspiration héroïque : oui", mira.Describe().French);
        Assert.Contains(mira.View().Sections.SelectMany(s => s.Entries), e => e.Label.French == "Inspiration héroïque");
        Assert.Equal("", Assert.IsType<GmActionApplied>(mira.Apply(grant)).Note.French); // one at a time

        var resolution = mira.Roll(Check("Perception", 20, "guetter"), new ScriptedRandomSource([2, 18]));
        Assert.True(resolution.Success);
        Assert.Contains("= 23 contre DD 20 → réussite", resolution.Detail.French);
        Assert.Contains("Inspiration héroïque dépensée : premier jet", resolution.Detail.French);
        Assert.False(mira.Sheet.HeroicInspiration);

        // Without it, a failure stays a failure.
        Assert.False(mira.Roll(Check("Perception", 20, "guetter"), new ScriptedRandomSource([2])).Success);
    }

    [Fact]
    public void HeroicInspiration_KeptByThePlayer_IsNotSpentOnAFailedRoll()
    {
        var mira = Character(SpellActionTests.Mira() with { HeroicInspiration = true });
        var keep = mira.View().Sections.SelectMany(s => s.Entries).Single(e => e.Label.French == "Inspiration héroïque").Commands.First();
        Assert.Equal("inspiration keep", keep.Command);
        Assert.Equal("Mira garde son Inspiration héroïque pour plus tard.", mira.Command(keep.Command).French);
        Assert.Contains("le joueur la garde pour plus tard", mira.Describe().French);

        var failed = mira.Roll(Check("Perception", 20, "guetter"), new ScriptedRandomSource([2]));
        Assert.False(failed.Success);
        Assert.True(mira.Sheet.HeroicInspiration);

        mira.Command("inspiration auto");
        Assert.True(mira.Roll(Check("Perception", 20, "guetter"), new ScriptedRandomSource([2, 18])).Success);
        Assert.False(mira.Sheet.HeroicInspiration);
    }

    [Fact]
    public void HeroicInspiration_AlreadyHeld_GoesToACompanionWhoLacksIt()
    {
        var thorin = Character(FightTests.Thorin() with { HeroicInspiration = true });
        var mira = Character(SpellActionTests.Mira());
        _ = new Srd521Party(new Party(thorin, [new PartyMember("mira", mira)]));
        var applied = Assert.IsType<GmActionApplied>(thorin.Apply(GmAction.Create(Srd521GameRules.HeroicInspiration, new { reason = "bravoure" })));
        Assert.Contains("il la donne à Mira", applied.Note.French);
        Assert.True(mira.Sheet.HeroicInspiration);
    }

    [Fact]
    public void Resourceful_GivesHeroicInspiration_AfterEachLongRest_AndToANewHuman()
    {
        var stats = CharacterEvaluator.Evaluate(SpellActionTests.Mira(), Catalog).Stats!;
        Assert.NotNull(stats.ResourcefulSource);
        var rest = Rests.LongRest(stats);
        Assert.True(rest.Sheet.HeroicInspiration);
        Assert.Contains(rest.Lines, line => line.French == "Ingénieux : Inspiration héroïque.");

        var dwarf = Rests.LongRest(CharacterEvaluator.Evaluate(FightTests.Thorin(), Catalog).Stats!);
        Assert.False(dwarf.Sheet.HeroicInspiration);

        // Kept in the save.
        var json = JsonSerializer.Serialize(rest.Sheet, CharacterSheetJson.Options);
        Assert.True(JsonSerializer.Deserialize<CharacterSheet>(json, CharacterSheetJson.Options)!.HeroicInspiration);
    }
}
