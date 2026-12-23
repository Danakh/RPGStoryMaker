using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>What a member of the party did, told with their name when it is a companion ("Mira — …"), for the player and the GM.</summary>
internal static class MemberNotes
{
    public static LocalizedText Done(PartyMember? companion, LocalizedText text) =>
        companion is null || companion.IsHero || text == LocalizedText.Empty ? text : LocalizedText.Create(l => $"{companion.Name} — {text[l]}");

    public static GmActionResult Done(PartyMember? companion, GmActionResult result) => companion is null || companion.IsHero ? result : result switch
    {
        GmActionApplied applied => applied with { Note = Done(companion, applied.Note), GmReport = applied.GmReport is { } report ? Done(companion, report) : null },
        GmRollRequired roll => roll with { Description = Done(companion, roll.Description) },
        GmActionRejected rejected => rejected with { Reason = Done(companion, rejected.Reason) },
        _ => result,
    };

    public static GmRollResolution Done(PartyMember? companion, GmRollResolution resolution) => companion is null || companion.IsHero ? resolution
        : resolution with { Detail = Done(companion, resolution.Detail), GmReport = Done(companion, resolution.GmReport) };
}
