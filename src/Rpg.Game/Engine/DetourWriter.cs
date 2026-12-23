using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.Story;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// Scenes written during a game when the player leaves the adventure's frame (<see cref="GameEngineOptions.GenerateScenes"/>).
/// </summary>
internal sealed class DetourWriter(GameEngine engine) : EnginePart(engine)
{
    /// <summary>
    /// A scene may be written now: the option is on, a written adventure is being followed from the game's own copy, and
    /// fewer than <see cref="GameEngineOptions.MaxGeneratedScenes"/> were written for it, and the current scene is not the final
    /// one (a detour adds an exit to the scene it leaves: the adventure would have no final scene left).
    /// </summary>
    public bool CanGenerateScene =>
        Options.GenerateScenes && Adventure is not null && Session.Adventure is { Completed: false } progress
        && Session.Setting?.FindAdventure(progress.AdventureId) is { } copy
        && copy.FindScene(progress.SceneId) is { IsFinal: false }
        && copy.Scenes.Count(s => s.Id.StartsWith(AdventureActions.GeneratedScenePrefix, StringComparison.Ordinal)) < Options.MaxGeneratedScenes;

    /// <summary>
    /// The GM answered "out of the frame" in its "scene" field: the author model writes a scene for where the player goes
    /// (<see cref="SceneGenerator"/>), added to the game's copy of the adventure with an exit from the current scene, and the
    /// answer moves there like through any exit. When no scene could be written, the character stays in the current scene
    /// and the GM improvises there.
    /// </summary>
    public async Task<GmResponse> GenerateSceneIfAskedAsync(GmResponse response, List<GameOutput> warnings, CancellationToken cancellationToken)
    {
        if (!AdventureActions.IsOffScript(response.Scene) || Adventure is null)
            return response;
        var progress = Session.Adventure!;
        var current = Adventure.FindScene(progress.SceneId)!;
        if (!CanGenerateScene)
            return response with { Scene = current.Title[Language] };
        var source = Session.Setting!.FindAdventure(progress.AdventureId)!;
        int number = 1;
        while (source.FindScene($"{AdventureActions.GeneratedScenePrefix}{number}") is not null)
            number++;
        var intent = Scene.Transcript.LastOrDefault(e => e.Role == TranscriptRole.Player)?.Content ?? string.Join(" ; ", response.Intents ?? []);
        var request = new SceneRequest(source, current.Id, intent, response.Narration, [.. Party.Living.Select(m => m.Character.Level ?? 1)], Language,
            $"{AdventureActions.GeneratedScenePrefix}{number}", Session.Setting.Resolve());

        SceneGeneration generation;
        try
        {
            generation = await SceneGenerator.GenerateAsync(Models.For(ModelRole.Author), request, Rules, cancellationToken: cancellationToken);
        }
        catch (LlmException ex)
        {
            generation = new SceneGeneration(null, null, 0, [ex.Text[Language]]);
        }

        if (generation is { Scene: { } scene, Adventure: { } written })
        {
            int index = Session.Setting.Adventures.FindIndex(a => a.Id == source.Id);
            Session.Setting.Adventures[index] = written;
            Engine.Adventure = written.Bind(Session.Setting.Resolve() ?? Engine.WorldOf(written.Id));
            Log(new SceneGenerated(written.Id, scene.Id, scene.Title[Language], intent));
            return response with { Scene = scene.Title[Language] };
        }

        var reason = new LocalizedText(
            $"Aucune scène n'a pu être écrite hors du cadre de l'aventure ({string.Join(" ; ", generation.Errors.Take(3))}) : le MJ improvise dans la scène actuelle.",
            $"No scene could be written outside the adventure's frame ({string.Join("; ", generation.Errors.Take(3))}): the GM improvises in the current scene.");
        warnings.Add(new GameOutput(GameOutputKind.Warning, reason));
        Log(new ActionRejected("scene", reason));
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, Language.Pick(
            $"{GmPrompts.EngineTag(Language)} Pas de nouvelle scène : improvise ce que cherche le joueur dans la scène « {current.Title[Language]} », sans y résoudre l'intrigue, puis ramène-le vers ses sorties.",
            $"{GmPrompts.EngineTag(Language)} No new scene: improvise what the player is looking for within the scene \"{current.Title[Language]}\", without solving the plot there, then lead them back to its exits.")));
        return response with { Scene = current.Title[Language] };
    }
}
