using Rpg.Game.GameMaster;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// The state of the world every written rule reads and changes: standings, reputations and threats. The content's conditions
/// (<see cref="WorldCondition"/>) are judged here and its effects (<see cref="WorldEffect"/>) applied here, whatever they are written on: an
/// event's outcome, an adventure completed, a threat's step. Without the option <see cref="GameOptions.Threats"/>, effects change nothing.
/// </summary>
internal sealed class WorldForces(GameEngine engine) : EnginePart(engine)
{
    /// <summary>All of <paramref name="conditions"/> hold now.</summary>
    public bool Hold(IReadOnlyList<WorldCondition> conditions) => conditions.All(Holds);

    private bool Holds(WorldCondition condition)
    {
        if (condition.State is { } state)
            return PartyRules.HeroStates.Contains(state) == condition.Done;
        if (condition.Goal is { } goal)
            return Session.Goals.Reached.Contains(goal) == condition.Done;
        if (condition.Quest is { } quest)
            return condition.Failed ? Session.FailedAdventures.Any(Is) : Session.CompletedAdventures.Any(Is) == condition.Done;
        int? value = condition switch
        {
            { Standing: { } id } => Session.World.Standings.FirstOrDefault(s => s.Id == id)?.Value,
            { Faction: { } id } => FactionOf(id)?.Reputation,
            { Threat: { } id } => FactionOf(id)?.Threat?.Reached,
            { Measure: WorldMeasure.Level } => Character.Level ?? 1,
            { Measure: WorldMeasure.Companions } => Recruits.LivingCompanions,
            { Measure: WorldMeasure.Day } => GameTime.Day(Session.Story.Time),
            _ => null,
        };
        // Neither a standing nor a threat exists while the option is off: nothing written on them happens.
        return value is { } known && (condition.Measure is not null || Session.Options.Threats) && condition.Allows(known);

        bool Is(string adventure) => adventure == condition.Quest || Quests.BriefOf(adventure) == condition.Quest;
    }

    private Faction? FactionOf(string id) => Session.World.Factions.FirstOrDefault(f => f.SourceId == id);

    /// <summary>
    /// Applies <paramref name="effects"/> and returns what the player sees of them, for the caller to show and log (a threat's moves
    /// are told to the GM alone).
    /// </summary>
    public IReadOnlyList<LocalizedText> Apply(IReadOnlyList<WorldEffect> effects)
    {
        var notes = new List<LocalizedText>();
        // Where the hero lives depends on no option.
        foreach (var place in effects.Select(e => e.Hub).OfType<string>())
            if (Town.MoveHub(place) is { } moved)
                notes.Add(moved);
        if (!Session.Options.Threats)
            return notes;
        foreach (var effect in effects)
        {
            if (effect.Standing is { } standingId && Session.World.Standings.FirstOrDefault(s => s.Id == standingId) is { } standing)
            {
                int value = Math.Clamp(standing.Value + effect.Add, 0, standing.Max);
                if (value == standing.Value)
                    continue;
                standing.Value = value;
                string name = standing.Name, level = standing.Level;
                notes.Add(LocalizedText.Create(l => l.Pick($"{name} : {level} ({value}).", $"{name}: {level} ({value}).")));
                Log(new WorldEffectApplied(effect, value));
            }
            else if (effect.Faction is { } factionId && FactionOf(factionId) is { } faction)
            {
                // What the GM already counted of it this turn: Claude Haiku lowered it for a refusal whose price the engine then applied.
                int counted = Session.Log.OfType<ReputationChanged>().Where(r => r.Turn == Session.Turn && r.Faction == faction.Id
                    && Math.Sign(r.Change) == Math.Sign(effect.Add)).Sum(r => r.Change);
                int add = Math.Abs(counted) >= Math.Abs(effect.Add) ? 0 : effect.Add - counted;
                int reputation = Math.Clamp(faction.Reputation + add, Threat.MinReputation, Threat.MaxReputation);
                if (reputation == faction.Reputation)
                    continue;
                faction.Reputation = reputation;
                notes.Add(LocalizedText.Create(l => l.Pick($"Réputation auprès de {faction.Name} : {Threat.ReputationLabel(reputation)[l]}.",
                    $"Reputation with {faction.Name}: {Threat.ReputationLabel(reputation)[l]}.")));
                Log(new WorldEffectApplied(effect, reputation));
            }
            else if (effect.Threat is { } threatId && FactionOf(threatId) is { Threat: { } threat } threatening)
            {
                notes.AddRange(Threats.Move(threatening, effect.Add));
                Log(new WorldEffectApplied(effect, threat.Reached));
            }
        }
        return notes;
    }

    /// <summary>The adventure <paramref name="id"/> was completed or failed: what the campaign says it changes.</summary>
    public void QuestOver(string id, bool success, TurnOutputs outputs)
    {
        var campaign = Session.Setting?.Campaign;
        var effects = Session.Quests.Given.Remove(id, out var given) ? success ? given.OnSuccess : given.OnFailure
            : campaign?.RuleOf(id) is { } written ? success ? written.OnSuccess : written.OnFailure
            : campaign?.OpenWorld?.Generic?.Frames.FirstOrDefault(f => f.Frame == QuestDirector.FrameOf(id)) is { } generic ? success ? generic.OnSuccess : generic.OnFailure
            : [];
        Show(Apply(effects), outputs);
    }

    /// <summary>
    /// The rules put the hero in a state, or lifted it, since the last turn: what the campaign says it changes. Without the option, nothing is
    /// counted, so that turning it on later catches up.
    /// </summary>
    public void WatchStates(TurnOutputs outputs)
    {
        if (!Session.Options.Threats || Session.Setting?.Campaign is not { StateRules: { Count: > 0 } rules })
            return;
        var now = PartyRules.HeroStates;
        foreach (var rule in rules)
        {
            bool isIn = now.Contains(rule.State);
            if (isIn == Session.HeroStates.Contains(rule.State))
                continue;
            if (isIn)
                Session.HeroStates.Add(rule.State);
            else
                Session.HeroStates.Remove(rule.State);
            Show(Apply(isIn ? rule.OnGained : rule.OnLost), outputs);
        }
    }

    /// <summary>What <see cref="Apply"/> returned, when nothing else carries it: shown, logged and told to the GM.</summary>
    public void Show(IReadOnlyList<LocalizedText> notes, TurnOutputs outputs)
    {
        if (notes.Count == 0)
            return;
        var note = LocalizedText.Create(l => string.Join("\n", notes.Select(n => n[l])));
        outputs.Note(note);
        Log(new ActionApplied(EngineActions.WorldChange, note));
        TellGm(GmPrompts.Results(Language, [.. notes.Select(n => n[Language])]));
    }
}
