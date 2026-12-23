using System.Text.Json;
using Rpg.AI;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>The GM's actions, each in one family (<see cref="Engine.ActionCatalog"/>).</summary>
public class ActionCatalogTests
{
    private static GameEngine NewEngine(FakeRules rules, params string[] options)
    {
        var session = GameSession.Create("test", "Test", rules, rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.English, seed: 7,
            options: GameOptions.With(options));
        session.World.Factions.Add(new Faction { Id = "ash", Name = "The Ashen Court", Description = "A secret society." });
        return new GameEngine(session, rules, new ScriptedProvider([]));
    }

    [Fact]
    public void AnActionNotOffered_IsUnknown_UnlessItsFamilySaysWhy()
    {
        var catalog = NewEngine(new FakeRules()).Catalog;

        // The option is off, the system has no prices: the GM was never told of them.
        Assert.Equal(["unknown action \"create_threat\""], catalog.Validate([GmAction.Create(EngineActions.CreateThreat, new { faction = "The Ashen Court" })]));
        Assert.Equal(["unknown action \"buy_item\""], catalog.Validate([GmAction.Create(EngineActions.BuyItem, new { item = "Rope" })]));
        // Alone, the hero has nobody to send away: the action exists, and its family answers.
        Assert.False(catalog.Offers(EngineActions.CompanionLeaves));
        Assert.Equal(["companion_leaves : \"Bram\" is not a member of the party (Ana)."], catalog.Validate([GmAction.Create(EngineActions.CompanionLeaves, new { name = "Bram" })]));
    }

    [Fact]
    public void WhatTheEarlierActionsOfAnAnswerDo_CountsForTheNextOnes_AndChangesNothing()
    {
        var engine = NewEngine(new FakeRules());

        var errors = engine.Catalog.Validate(
        [
            GmAction.Create(WorldActions.CreateNpc, new { name = "Bram", description = "A guard.", attitude = "indifferent" }),
            GmAction.Create(WorldActions.UpdateNpc, new { name = "Bram", attitude = "friendly", status = "alive", note = "He smiled." }),
        ]);

        Assert.Empty(errors);
        Assert.Null(engine.Session.World.FindNpc("Bram"));
    }

    [Fact]
    public void TheActions_AreBuiltAgain_OnlyWhenWhatTheyDependOnChanged()
    {
        var engine = NewEngine(new FakeRules());
        var before = engine.Actions;

        engine.Catalog.Refresh();
        Assert.Same(before, engine.Actions);

        engine.SetOption(GameOptions.ThreatsId, enabled: true);
        Assert.NotSame(before, engine.Actions);
        Assert.Equal([EngineActions.CreateThreat, EngineActions.FactionReputation], engine.Actions.Select(a => a.Type).Except(before.Select(a => a.Type)));
        Assert.Contains(EngineActions.CreateThreat, engine.Catalog.Schema.Schema.GetRawText());
    }

    /// <summary>A system cannot take the name of an action of the engine: which family does it would depend on their order.</summary>
    [Fact]
    public void TwoFamilies_CannotOfferTheSameAction()
    {
        var error = Assert.Throws<InvalidOperationException>(() => NewEngine(new FakeRules { ActionNamed = WorldActions.CreateNpc }));

        Assert.Equal("Duplicate GM action types in system fake.", error.Message);
    }
}
