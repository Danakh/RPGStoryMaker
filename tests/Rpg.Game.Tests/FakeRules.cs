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

    public ITradeRules? Trade { get; init; }

    public LocalizedText GmGuidelines { get; } = new("Règles factices.", "Fake rules.");

    public IReadOnlyList<GmActionDefinition> Actions(Language language) =>
    [
        new("gain_gold", new("Gagne de l'or.", "Gains gold."), [new("amount", GmSchema.Integer(1, 100), new("montant", "amount"))]),
        new("roll", new("Jet de d20.", "d20 roll."), [new("dc", GmSchema.Integer(1, 30), new("DD", "DC"))]),
        new("focus", new("Le personnage se concentre (+1 à son prochain jet).", "The character focuses (+1 to the next roll)."), [], Declared: true),
        .. WithXp ? [new GmActionDefinition("gain_xp", new("Gagne des PX.", "Gains XP."),
            [new("amount", GmSchema.Integer(1, 1000), new("PX", "XP")), new("reason", GmSchema.String(), new("raison", "reason"))], PlannedOnly: true),
            new GmActionDefinition("gain_item", new("Reçoit un objet.", "Receives an item."), [new("item", GmSchema.String(), new("objet", "item"))], GrantsItem: true)]
            : Array.Empty<GmActionDefinition>(),
        .. WithTime ? [new GmActionDefinition("nap", new("Le personnage fait une sieste de deux heures.", "The character naps for two hours."), [], Peaceful: true),
            new GmActionDefinition("days_off", new("Le personnage se repose deux jours.", "The character rests for two days."), [])]
            : Array.Empty<GmActionDefinition>(),
        .. ActionNamed is { } name ? [new GmActionDefinition(name, new("Autre action.", "Another action."), [])] : Array.Empty<GmActionDefinition>(),
    ];

    /// <summary>The generic quests (<see cref="IGameRules.Quests"/>); null: none.</summary>
    public Rpg.Game.Quests.IQuestRules? Quests { get; init; }

    /// <summary>The states the hero may be in (<see cref="IGameRules.HeroStates"/>).</summary>
    public IReadOnlyList<HeroState> HeroStates { get; init; } = [];

    /// <summary>Ids of the states the hero is in now (<see cref="IPartyRules.HeroStates"/>).</summary>
    public List<string> InStates { get; } = [];

    /// <summary>Adds an action without parameters of that name.</summary>
    public string? ActionNamed { get; init; }

    /// <summary>Adds "nap" (two hours of game time), "days_off" (two days) and a second travel pace, "allure rapide" (half the time).</summary>
    public bool WithTime { get; init; }

    public IReadOnlyList<TravelPace> TravelPaces => WithTime
        ? [TravelPace.Normal, new("fast", new("allure rapide", "fast pace"), 0.5, 8, new("Moins attentif.", "Less watchful."))]
        : [TravelPace.Normal];

    /// <summary>Adds "gain_xp", an action only planned rewards grant during an adventure that has some, and "gain_item".</summary>
    public bool WithXp { get; init; }

    public IPlayerCharacter LoadCharacter(JsonElement state) => new FakeCharacter(state.Deserialize<FakeCharacter.State>()!);

    public IPartyRules Party(Party party) => new FakeParty(party, Challenge, Surveyed, OnTheWay, InStates);

    /// <summary>What happens on every journey (<see cref="IPartyRules.TravelEvents"/>).</summary>
    public IReadOnlyList<TravelEvent> OnTheWay { get; init; } = [];

    /// <summary>Accepts places' own data (<see cref="IGameRules.ValidatePlace"/>) when set; refused otherwise, as by default.</summary>
    public bool ReadsPlaces { get; init; }

    /// <summary>The places told to the party's rules (<see cref="IPartyRules.Survey"/>), the last time.</summary>
    public List<RuledPlace> Surveyed { get; } = [];

    public LocalizedText? ValidatePlace(JsonElement data) => ReadsPlaces ? null : new("Pas de données de lieu.", "This system reads no data of its own on places.");

    /// <summary>How hard an adventure is for the party (<see cref="IPartyRules.ChallengeOf"/>); null: unknown.</summary>
    public Func<Party, Rpg.Game.Adventures.Adventure, Challenge?>? Challenge { get; init; }

    /// <summary>The party of a <see cref="FakeCharacter"/>: everything is asked of the hero.</summary>
    private sealed class FakeParty(Party party, Func<Party, Rpg.Game.Adventures.Adventure, Challenge?>? challenge, List<RuledPlace> surveyed,
        IReadOnlyList<TravelEvent> onTheWay, List<string> states) : IPartyRules
    {
        public IReadOnlyList<string> HeroStates => states;

        public IReadOnlyList<TravelEvent> TravelEvents(Journey journey, IRandomSource random) => onTheWay;

        public Party Party => party;

        public void Survey(IReadOnlyList<RuledPlace> places)
        {
            surveyed.Clear();
            surveyed.AddRange(places);
        }

        public Challenge? ChallengeOf(Rpg.Game.Adventures.Adventure adventure) => challenge?.Invoke(party, adventure);

        private FakeCharacter Hero => (FakeCharacter)party.Hero.Character;

        public LocalizedText Perceive(Rpg.Game.World.Surroundings surroundings) => Hero.Perceive(surroundings);

        public LocalizedText Situation => Hero.Situation;

        public LocalizedText? MissedIntent(string playerInput, IReadOnlyList<GmAction> actions, IReadOnlyList<string> remaining, IReadOnlyList<GmIntent>? intents = null, IReadOnlyList<GmAction>? refused = null) =>
            Hero.MissedIntent(playerInput, actions, remaining, intents);

        public LocalizedText? Downtime() => Hero.Downtime();

        public LocalizedText Travel(Journey journey, IRandomSource random) => Hero.Travel(journey, random);

        public LocalizedText TimePasses(int minutes, bool uncertain = false, Rpg.Core.Dice.IRandomSource? random = null) => Hero.TimePasses(minutes, uncertain);
    }

    public ICharacterStore Characters(Rpg.Game.Storage.IDocumentStore store) => throw new NotSupportedException();

    public IReadOnlyList<Adventure> Adventures { get; init; } = [];

    public IReadOnlyList<Rpg.Game.Settings.WorldDefinition> Worlds { get; init; } = [];

    public IReadOnlyList<Rpg.Game.Settings.CampaignDefinition> Campaigns { get; init; } = [];

    /// <summary>Optional "purse" decision field: "rien" / "bourse" (= gain_gold 5).</summary>
    public bool WithPurseDecision { get; init; }

    public IReadOnlyList<GmDecision> Decisions(Language language) => WithPurseDecision
        ? [new("purse", "Champ « purse » : « bourse » quand le personnage trouve une bourse.",
            [new("rien", null), new("bourse", GmAction.Create("gain_gold", new { amount = 5 }))])]
        : [];

    /// <summary>NPCs may join the party: one class, "Guerrier", and a parameter of the system, "mood".</summary>
    public bool WithRecruits { get; init; }

    public IReadOnlyList<CompanionTacticsOption> CompanionTactics => WithRecruits ? [new("bold", new("audacieux", "bold"), LocalizedText.Empty)] : [];

    public IReadOnlyList<string> RecruitClasses(Language language) => WithRecruits ? [language.Pick("Guerrier", "Fighter")] : [];

    public IReadOnlyList<GmActionParameter> RecruitParameters(Language language) => WithRecruits ? [new("mood", GmSchema.String(), new("humeur", "mood"))] : [];

    public IPlayerCharacter? CreateCompanion(Recruit recruit) => WithRecruits ? new FakeCharacter(new FakeCharacter.State(recruit.Name, 0, Items: [recruit.Option("mood") ?? "?"])) : null;

    /// <summary>Creatures: "rat" and "wolf".</summary>
    public LocalizedText? ValidateFoe(AdventureFoe foe) =>
        foe.Creature is "rat" or "wolf" ? null : new($"créature inconnue {foe.Creature}", $"unknown creature {foe.Creature}");
}

public sealed class FakeCharacter(FakeCharacter.State state) : IPlayerCharacter
{
    public sealed record State(string Name, int Gold, bool Focused = false, IReadOnlyList<string>? Items = null, int Downtimes = 0, int Xp = 0,
        int Minutes = 0, int UncertainMinutes = 0, int Journeys = 0, HeroOrigin? Origin = null);

    public HeroOrigin? Origin => Current.Origin;

    /// <summary>Counts the game time it was told about (and the end-of-scene part of it).</summary>
    public LocalizedText TimePasses(int minutes, bool uncertain = false, Rpg.Core.Dice.IRandomSource? random = null)
    {
        Current = Current with { Minutes = Current.Minutes + minutes, UncertainMinutes = Current.UncertainMinutes + (uncertain ? minutes : 0) };
        return LocalizedText.Empty;
    }

    public LocalizedText Travel(Journey journey, IRandomSource random)
    {
        Current = Current with { Journeys = Current.Journeys + 1 };
        return new($"Ana marche {journey.Days.Count} jour(s).", $"Ana walks {journey.Days.Count} day(s).");
    }

    public LocalizedText? Downtime()
    {
        Current = Current with { Downtimes = Current.Downtimes + 1 };
        return new("Ana se repose.", "Ana rests.");
    }

    public IReadOnlyList<LocalizedText> CarriedItems => [.. (Current.Items ?? []).Select(LocalizedText.Invariant)];

    public LocalizedText? CanRelease(string item, int quantity) =>
        (Current.Items ?? []).Any(i => Rpg.Game.World.WorldState.SameName(i, item)) ? null : new($"pas de {item}", $"no {item}");

    public LocalizedText Release(string item, int quantity)
    {
        var owned = Current.Items!.First(i => Rpg.Game.World.WorldState.SameName(i, item));
        Current = Current with { Items = [.. Current.Items!.Where(i => i != owned)] };
        return LocalizedText.Invariant(owned);
    }

    public LocalizedText Receive(string item, int quantity)
    {
        Current = Current with { Items = [.. Current.Items ?? [], item] };
        return LocalizedText.Invariant(item);
    }

    public State Current { get; private set; } = state;

    public string Name => Current.Name;

    public JsonElement Save() => JsonSerializer.SerializeToElement(Current);

    public LocalizedText Describe() => LocalizedText.Create(l => $"{Name}, {Current.Gold} {l.Pick("or", "gold")}");

    /// <summary>What the engine last told the character about where it is.</summary>
    public Rpg.Game.World.Surroundings Surroundings { get; private set; } = Rpg.Game.World.Surroundings.Unknown;

    public LocalizedText Perceive(Rpg.Game.World.Surroundings surroundings)
    {
        Surroundings = surroundings;
        return LocalizedText.Empty;
    }

    public LocalizedText Situation => Surroundings.Light == Rpg.Game.World.LightLevel.Darkness
        ? new("Ana ne voit rien.", "Ana sees nothing.") : LocalizedText.Empty;

    public LocalizedText? Validate(GmAction action) => action.Type switch
    {
        "gain_gold" => action.GetInt("amount") is >= 1 ? null : new("montant invalide", "invalid amount"),
        "roll" or "request_check" => action.GetInt("dc") is >= 1 ? null : new("DD invalide", "invalid DC"),
        "focus" => null,
        "gain_xp" => action.GetInt("amount") is >= 1 ? null : new("PX invalides", "invalid XP"),
        "gain_item" => action.GetText("item") is not null ? null : new("objet manquant", "missing item"),
        "nap" or "days_off" => null,
        _ => throw new ArgumentException(action.Type),
    };

    public GmActionResult Apply(GmAction action)
    {
        if (Validate(action) is { } error)
            return new GmActionRejected(error);
        if (action.Type == "nap")
            return new GmActionApplied(new("Sieste", "Nap")) { Elapsed = 120 };
        if (action.Type == "days_off")
            return new GmActionApplied(new("Repos", "Rest")) { Elapsed = 2 * 24 * 60 };
        if (action.Type == "focus")
        {
            Current = Current with { Focused = true };
            return new GmActionApplied(new("Concentré", "Focused"));
        }
        if (action.Type == "gain_item")
        {
            Current = Current with { Items = [.. Current.Items ?? [], action.GetText("item")!] };
            return new GmActionApplied(new($"Objet : {action.GetText("item")}", $"Item: {action.GetText("item")}"));
        }
        if (action.Type == "gain_xp")
        {
            Current = Current with { Xp = Current.Xp + action.GetInt("amount")!.Value };
            return new GmActionApplied(new($"+{action.GetInt("amount")} PX", $"+{action.GetInt("amount")} XP"));
        }
        if (action.Type is "roll" or "request_check")
            return new GmRollRequired(new($"d20 DD {action.GetInt("dc")}", $"d20 DC {action.GetInt("dc")}"));
        Current = Current with { Gold = Current.Gold + action.GetInt("amount")!.Value };
        return new GmActionApplied(new($"+{action.GetInt("amount")} or", $"+{action.GetInt("amount")} gold"));
    }

    /// <summary>"trésor" in the input needs a gain_gold action, or "trésor" in the remaining intents.</summary>
    public LocalizedText? MissedIntent(string playerInput, IReadOnlyList<GmAction> actions, IReadOnlyList<string> remaining, IReadOnlyList<GmIntent>? intents = null, IReadOnlyList<GmAction>? refused = null) =>
        playerInput.Contains("trésor") && actions.All(a => a.Type != "gain_gold") && !remaining.Any(r => r.Contains("trésor"))
            ? new("le joueur prend le trésor : gain_gold", "the player takes the treasure: gain_gold")
            : null;

    public GmRollResolution Roll(GmAction action, IRandomSource random)
    {
        int value = random.NextInt(1, 20);
        bool success = value >= action.GetInt("dc");
        var text = new LocalizedText($"d20 = {value} : {(success ? "réussite" : "échec")}", $"d20 = {value}: {(success ? "success" : "failure")}");
        return new GmRollResolution(text, text, success);
    }
}
