using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>Minimal rule system: a character with gold, a "gain_gold" action and a d20 "roll" against a DC.</summary>
public sealed class FakeRules : IGameRules
{
    public string SystemId => "fake";

    public LocalizedText Name { get; } = LocalizedText.Invariant("Fake");

    public LocalizedText GmGuidelines { get; } = new("Règles factices.", "Fake rules.");

    public IReadOnlyList<GmActionDefinition> Actions(Language language) =>
    [
        new("gain_gold", new("Gagne de l'or.", "Gains gold."), [new("amount", GmSchema.Integer(1, 100), new("montant", "amount"))]),
        new("roll", new("Jet de d20.", "d20 roll."), [new("dc", GmSchema.Integer(1, 30), new("DD", "DC"))]),
    ];

    public IPlayerCharacter LoadCharacter(JsonElement state) => new FakeCharacter(state.Deserialize<FakeCharacter.State>()!);

    public ICharacterStore Characters(string systemSavesDirectory) => throw new NotSupportedException();

    public IReadOnlyList<Adventure> Adventures { get; init; } = [];

    /// <summary>Optional "purse" decision field: "rien" / "bourse" (= gain_gold 5).</summary>
    public bool WithPurseDecision { get; init; }

    public IReadOnlyList<GmDecision> Decisions(Language language) => WithPurseDecision
        ? [new("purse", "Champ « purse » : « bourse » quand le personnage trouve une bourse.",
            [new("rien", null), new("bourse", GmAction.Create("gain_gold", new { amount = 5 }))])]
        : [];

    /// <summary>Creatures: "rat" and "wolf".</summary>
    public LocalizedText? ValidateFoe(AdventureFoe foe) =>
        foe.Creature is "rat" or "wolf" ? null : new($"créature inconnue {foe.Creature}", $"unknown creature {foe.Creature}");
}

public sealed class FakeCharacter(FakeCharacter.State state) : IPlayerCharacter
{
    public sealed record State(string Name, int Gold);

    public State Current { get; private set; } = state;

    public string Name => Current.Name;

    public JsonElement Save() => JsonSerializer.SerializeToElement(Current);

    public LocalizedText Describe() => LocalizedText.Create(l => $"{Name}, {Current.Gold} {l.Pick("or", "gold")}");

    public LocalizedText? Validate(GmAction action) => action.Type switch
    {
        "gain_gold" => action.GetInt("amount") is >= 1 ? null : new("montant invalide", "invalid amount"),
        "roll" => action.GetInt("dc") is >= 1 ? null : new("DD invalide", "invalid DC"),
        _ => throw new ArgumentException(action.Type),
    };

    public GmActionResult Apply(GmAction action)
    {
        if (Validate(action) is { } error)
            return new GmActionRejected(error);
        if (action.Type == "roll")
            return new GmRollRequired(new($"d20 DD {action.GetInt("dc")}", $"d20 DC {action.GetInt("dc")}"));
        Current = Current with { Gold = Current.Gold + action.GetInt("amount")!.Value };
        return new GmActionApplied(new($"+{action.GetInt("amount")} or", $"+{action.GetInt("amount")} gold"));
    }

    public GmRollResolution Roll(GmAction action, IRandomSource random)
    {
        int value = random.NextInt(1, 20);
        bool success = value >= action.GetInt("dc");
        var text = new LocalizedText($"d20 = {value} : {(success ? "réussite" : "échec")}", $"d20 = {value}: {(success ? "success" : "failure")}");
        return new GmRollResolution(text, text, success);
    }
}
