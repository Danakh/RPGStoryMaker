using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>A Reaction a member of the party can take right now, left to the player (<see cref="ReactionSettings.Ask"/>).</summary>
public sealed record ReactionQuestion(Combatant Member, ReactionKind Kind, LocalizedText Name, int Measure)
{
    public LocalizedText Text => LocalizedText.Create(l =>
    {
        var why = Kind.Threshold switch
        {
            ReactionThreshold.Damage => l.Pick($"{Measure} dégâts", $"{Measure} damage"),
            ReactionThreshold.SpellLevel => l.Pick($"un sort de niveau {Measure}", $"a level {Measure} spell"),
            ReactionThreshold.HitPoints => l.Pick("une attaque le touche et pourrait rater", "an attack hits them and could miss"),
            _ => null,
        };
        return l.Pick($"{Member.Name[l]} peut utiliser sa Réaction : {Name[l]}", $"{Member.Name[l]} can use their Reaction: {Name[l]}")
            + (why is null ? "" : $" ({why})") + l.Pick($". PV {Member.HitPoints}/{Member.MaxHitPoints}.", $". HP {Member.HitPoints}/{Member.MaxHitPoints}.");
    });
}

/// <summary>
/// The fight has come to a Reaction only the player can decide: it stops there and is abandoned. Whoever plays it starts the command again
/// from before, with the same dice and the answer (<see cref="Game.Srd521Encounter"/>).
/// </summary>
internal sealed class ReactionPending(ReactionQuestion question) : Exception(question.Text.English)
{
    public ReactionQuestion Question { get; } = question;
}

/// <summary>A command stopped at a question: what is needed to play it again up to there.</summary>
public sealed record PendingCommand(string Command, IReadOnlyList<bool> Answers, IReadOnlyList<int> Rolls);

public sealed partial class Fight
{
    /// <summary>Who answers for the player when a Reaction is to be asked; null: it is taken.</summary>
    internal Func<ReactionQuestion, bool>? Asker { get; set; }

    /// <summary>Whether a Reaction of the party may have to be asked.</summary>
    internal bool AsksReactions => Party.Any(p => p.Sheet.Reactions?.Values.Contains(ReactionSettings.Ask) == true);
}
