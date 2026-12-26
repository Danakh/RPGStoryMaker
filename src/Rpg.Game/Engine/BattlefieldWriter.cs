using Rpg.AI;
using Rpg.Game.GameMaster;
using Rpg.Game.Settings;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// The map of a place where a fight on a map breaks out, drawn by the author model (<see cref="MapWriter"/>, <see cref="GameEngineOptions.WriteMaps"/>)
/// when the content has none. Kept with the place (<see cref="Location.Map"/>): the next fight there is on the same ground.
/// </summary>
internal sealed class BattlefieldWriter(GameEngine engine) : EnginePart(engine)
{
    /// <summary>The place's map, written now when it has none; null: the rule system draws one.</summary>
    public async Task<TacticalMapDefinition?> MapOfAsync(TurnOutputs outputs, Location? place, IReadOnlyList<LocalizedText> fights, CancellationToken cancellationToken)
    {
        if (!Session.Options.TacticalCombat || place is null)
            return null;
        if (place.Map is not null || !Options.WriteMaps)
            return place.Map;
        // Said before the call: it is a long one.
        outputs.Note(new($"Le terrain se dessine : {place.Name}…", $"The battlefield is being drawn: {place.Name}…"));
        MapWriting writing;
        try
        {
            // What the player was told, never the place's secret nor the scene's notes: everything on a map is seen.
            var told = Scene.Transcript.Where(e => e.Role == TranscriptRole.GameMaster).Select(e => GmResponse.TryParse(e.Content, out var answer, out _) ? answer.Narration : "").LastOrDefault(n => n.Length > 0) ?? "";
            var terrain = Rules.Terrains.FirstOrDefault(t => t.Id == place.Terrain)?.Name[Language];
            var request = new MapRequest(place.Name, place.Description, terrain, place.Light, told, string.Join(" ; ", fights.Select(f => f[Language])), Language);
            writing = await MapWriter.WriteAsync(Models.For(ModelRole.Author), request, cancellationToken: cancellationToken);
        }
        catch (LlmException ex)
        {
            writing = new(null, 0, [ex.Text[Language]]);
        }
        Log(new MapWritten(place.Id, writing.Map is not null, writing.Attempts, writing.Errors));
        if (writing.Map is null)
            outputs.Warn(new($"Le terrain n'a pas pu être dessiné d'après le lieu ({string.Join(" ; ", writing.Errors.Take(3))}) : le moteur en tire un.",
                $"The battlefield could not be drawn from the place ({string.Join("; ", writing.Errors.Take(3))}): the engine makes one."));
        return place.Map = writing.Map;
    }
}
