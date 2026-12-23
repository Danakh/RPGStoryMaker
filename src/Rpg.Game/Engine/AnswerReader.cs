using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Story;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// What an answer of the GM means beyond the actions it lists: those of its decision fields, whether it takes the character
/// away, what the player announced and what the scene told so far.
/// </summary>
internal sealed class AnswerReader(GameEngine engine) : EnginePart(engine)
{
    /// <summary>The answer's actions plus those the engine derives from its planned check and fight fields.</summary>
    public List<GmAction> DerivedActions(GmResponse response)
    {
        var actions = response.Actions.ToList();
        if (Adventure is null)
            return actions;
        if (AdventureActions.PlannedRoll(response.Check, Adventure, Session.Adventure!, Catalog.Actions, Language, out _).Roll is { } roll)
            actions.Add(roll);
        if (AdventureActions.PlannedFight(response.Fight, Adventure, Session.Adventure!, Rules, Language, out _, Session.World).Actions is { } fight)
            actions.AddRange(fight);
        return actions;
    }

    /// <summary>
    /// <see cref="DerivedActions"/> plus the actions of the system's decision fields (a rest chosen in "rest"), for the
    /// rule system's check of a forgotten intent.
    /// </summary>
    public List<GmAction> DecidedActions(GmResponse response)
    {
        var actions = DerivedActions(response);
        foreach (var decision in Catalog.Decisions)
            if (decision.Find(response.Decision(decision.Name))?.Action is { } action && actions.All(a => a.Type != action.Type))
                actions.Add(action);
        return actions;
    }

    /// <summary>Whether the answer takes the character away: to another adventure scene, or another place.</summary>
    public bool Leaves(GmResponse response) =>
        Adventure is not null && (AdventureActions.Resolve(response.Scene, Adventure, Session.Adventure!).Next is not null || Detours.CanGenerateScene && AdventureActions.IsOffScript(response.Scene))
        || response.Actions.Any(a => a.Type is WorldActions.ChangeLocation or WorldActions.Travel);

    /// <summary>
    /// What the player announced in the current scene: their last input and the intents listed since (by this answer and the
    /// earlier ones); empty when the player has not spoken in this scene yet.
    /// </summary>
    public List<string> Announced(GmResponse answer)
    {
        var input = Scene.Transcript.LastOrDefault(e => e.Role == TranscriptRole.Player)?.Content;
        if (input is null)
            return [];
        return [input, .. answer.Intents ?? [], .. AnswersSincePlayerInput().SelectMany(a => a.Intents ?? [])];
    }

    /// <summary>The GM's answers in the current scene since the player's last input.</summary>
    public List<GmResponse> AnswersSincePlayerInput()
    {
        var answers = new List<GmResponse>();
        for (int i = Scene.Transcript.Count - 1; i >= 0 && Scene.Transcript[i].Role != TranscriptRole.Player; i--)
            if (Scene.Transcript[i].Role == TranscriptRole.GameMaster && GmResponse.TryParse(Scene.Transcript[i].Content, out var answer, out _))
                answers.Add(answer);
        return answers;
    }

    /// <summary>
    /// What may bring back an NPC who is not with the character: the current scene's transcript and the summary of the scene
    /// before it (the GM continues from it).
    /// </summary>
    public List<string> PartyContext()
    {
        var context = Scene.Transcript.Select(e => e.Content).ToList();
        if (Session.Story.CurrentChapter.Scenes.LastOrDefault(s => s != Scene && s.Summary is not null)?.Summary is { } previous)
            context.Add(previous);
        return context;
    }
}
