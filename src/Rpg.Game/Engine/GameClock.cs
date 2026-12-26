using Rpg.Game.Rules;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>The game's clock: what passing time ends, regains and changes in the light.</summary>
internal sealed class GameClock(GameEngine engine) : EnginePart(engine)
{
    private static LocalizedText Join(LocalizedText first, LocalizedText then) => LocalizedText.Create(l => first[l] + "\n" + then[l]);

    /// <summary>
    /// Moves the game clock by <paramref name="minutes"/> (counted in the current scene's duration unless
    /// <paramref name="inScene"/> is false) and lets the character's effects run out (<see cref="IPartyRules.TimePasses"/>).
    /// Returns what ended.
    /// </summary>
    /// <param name="uncertain">The rest of a scene's duration, when it ends (<see cref="IPartyRules.TimePasses"/>).</param>
    public LocalizedText PassTime(int minutes, bool inScene = true, bool uncertain = false)
    {
        if (minutes <= 0)
            return LocalizedText.Empty;
        var light = Engine.CurrentLight;
        long before = Session.Story.Time;
        Session.Story.Time += minutes;
        if (inScene)
            Scene.Elapsed += minutes;
        var ended = PartyRules.TimePasses(minutes, uncertain, Random);
        foreach (var moved in Threats.AdvanceThreats(minutes))
            ended = ended == LocalizedText.Empty ? moved : Join(ended, moved);
        // Dawn: what comes back "at dawn", once however many dawns went by.
        if (GameTime.DawnsBetween(before, Session.Story.Time) > 0 && PartyRules.Dawn(Random) is var dawn && dawn != LocalizedText.Empty)
            ended = ended == LocalizedText.Empty ? dawn : Join(ended, dawn);
        // Under the sky the hour changes the light: the character is told as when arriving somewhere.
        var now = Engine.CurrentLight;
        var notice = Perceive();
        Sync();
        if (now == light)
            return ended;
        var change = LocalizedText.Create(l => (now, light) switch
            {
                (LightLevel.Darkness, _) => l.Pick("La nuit est tombée", "Night has fallen"),
                (LightLevel.Dim, LightLevel.Bright) => l.Pick("Le jour décline", "The daylight is fading"),
                (LightLevel.Dim, _) => l.Pick("Le jour se lève", "Day is breaking"),
                _ => l.Pick("Il fait jour", "It is daylight"),
            } + l.Pick($" ({now.Label()[l]}).", $" ({now.Label()[l]}).") + (notice[l].Length > 0 ? " " + notice[l] : ""));
        return ended == LocalizedText.Empty ? change : Join(ended, change);
    }
}
