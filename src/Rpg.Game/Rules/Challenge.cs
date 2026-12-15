using Rpg.Localization;

namespace Rpg.Game.Rules;

/// <summary>How hard an adventure is for a party (<see cref="IPartyRules.ChallengeOf"/>), from its hardest planned fight.</summary>
public enum Challenge
{
    /// <summary>Easy for the party.</summary>
    Low,
    /// <summary>What the party is built for.</summary>
    Moderate,
    /// <summary>Hard: the party may lose members.</summary>
    High,
    /// <summary>Beyond the party's strength: potentially deadly.</summary>
    Deadly,
}

/// <summary>Words for <see cref="Challenge"/>.</summary>
public static class Challenges
{
    /// <summary>« facile », « moyenne », « difficile », « mortelle » / "easy", "moderate", "hard", "deadly".</summary>
    public static LocalizedText Name(this Challenge challenge) => challenge switch
    {
        Challenge.Low => new("facile", "easy"),
        Challenge.Moderate => new("moyenne", "moderate"),
        Challenge.High => new("difficile", "hard"),
        _ => new("mortelle", "deadly"),
    };
}
