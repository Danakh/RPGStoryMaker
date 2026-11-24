using Rpg.Localization;

namespace Rpg.Game.Adventures;

/// <summary>
/// The party an adventure or a campaign is balanced for (<see cref="Adventure.PartySize"/>,
/// <see cref="Settings.CampaignDefinition.PartySize"/>): advice for the player, never enforced by the engine.
/// </summary>
public static class PartySizeAdvice
{
    /// <summary>"advised party: hero + 1 companion"; null for a character alone.</summary>
    public static LocalizedText? Of(int partySize)
    {
        if (partySize <= 1)
            return null;
        var companions = partySize - 1;
        var plural = companions > 1 ? "s" : "";
        return LocalizedText.Create(l => l.Pick(
            $"groupe conseillé : héros + {companions} compagnon{plural}",
            $"advised party: hero + {companions} companion{plural}"));
    }

    /// <summary>A warning when the party (hero and companions) is smaller than advised; null otherwise.</summary>
    public static LocalizedText? Warning(int partySize, int members)
    {
        if (members >= partySize || Of(partySize) is not { } advice)
            return null;
        return LocalizedText.Create(l => l.Pick(
            $"Les combats prévus sont faits pour un groupe plus nombreux ({advice[l]}) ; votre groupe compte {members} membre{(members > 1 ? "s" : "")}.",
            $"The planned fights are meant for a larger party ({advice[l]}); yours has {members} member{(members > 1 ? "s" : "")}."));
    }
}
