using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.Settings;

/// <summary>What the player wants that the adventure did not plan, and where the story stands.</summary>
/// <param name="Adventure">The game's copy of the adventure (<see cref="GameSession.Setting"/>), not bound to its world.</param>
/// <param name="SceneId">The scene the character leaves.</param>
/// <param name="Intent">The player's input that leads out of the frame.</param>
/// <param name="Narration">The GM's narration of that departure (may be empty).</param>
/// <param name="Levels">Levels of the party's members (the character first).</param>
/// <param name="NewSceneId">Id the new scene takes (unique in the adventure).</param>
public sealed record SceneRequest(Adventure Adventure, string SceneId, string Intent, string Narration, IReadOnlyList<int> Levels, Language Language,
    string NewSceneId, ResolvedSetting? Setting = null);

/// <summary>A scene written for the game: the scene, the adventure with it (and the way there from the scene left), the model calls made.</summary>
public sealed record SceneGeneration(AdventureScene? Scene, Adventure? Adventure, int Attempts, IReadOnlyList<string> Errors)
{
    public bool Succeeded => Scene is not null;
}

/// <summary>
/// Writes an adventure scene during a game when the player leaves the adventure's frame (an unplanned place, a lead the
/// adventure does not follow): the author model (<see cref="ModelRole.Author"/>) gets the adventure, the scene left and the
/// player's intent, answers one scene constrained by its JSON schema; the engine checks it like any content
/// (<see cref="Adventure.Validate(IGameRules?, Func{string, WorldDefinition?}?)"/> on the adventure with the new scene) and with the
/// rule system's bounds for a generated scene (<see cref="IGameRules.ValidateGeneratedScene"/>: fights the party can face,
/// bonus rewards). Errors go back to the model up to <c>maxCorrections</c>. The scene always has a way back to the scene left.
/// </summary>
public static class SceneGenerator
{
    public const int DefaultMaxCorrections = 1;

    public static async Task<SceneGeneration> GenerateAsync(ILlmProvider author, SceneRequest request, IGameRules rules,
        int maxCorrections = DefaultMaxCorrections, CancellationToken cancellationToken = default)
    {
        var l = request.Language;
        var messages = new List<LlmMessage> { LlmMessage.System(Instructions(request, rules)), LlmMessage.User(Material(request)) };
        var schema = new LlmJsonSchema("adventure_scene", JsonSerializer.SerializeToElement(ContentAuthoring.WithoutMaps(ContentAuthoring.SchemaOf(typeof(AdventureScene), rules))));
        IReadOnlyList<string> errors = [];
        for (int attempt = 1; ; attempt++)
        {
            var response = await author.CompleteAsync(new LlmRequest([.. messages]) { JsonSchema = schema }, cancellationToken);
            var (scene, adventure, found) = Check(response.Content, request, rules);
            if (scene is not null)
                return new SceneGeneration(scene, adventure, attempt, []);
            errors = found;
            if (attempt > maxCorrections)
                return new SceneGeneration(null, null, attempt, errors);
            messages.Add(LlmMessage.Assistant(response.Content));
            messages.Add(LlmMessage.User(ContentAuthoring.Correction(l, errors)));
        }
    }

    /// <summary>Reads and checks an answer: the scene and the adventure with it, or the errors for the model.</summary>
    public static (AdventureScene? Scene, Adventure? Adventure, IReadOnlyList<string> Errors) Check(string answer, SceneRequest request, IGameRules rules)
    {
        var l = request.Language;
        AdventureScene? scene;
        try
        {
            var json = ContentAuthoring.ExtractJson(answer) ?? answer;
            scene = JsonSerializer.Deserialize<AdventureScene>(json, ContentAuthoring.ImportJsonOptions);
        }
        catch (JsonException ex)
        {
            return (null, null, [l.Pick("JSON illisible : ", "Unreadable JSON: ") + ex.Message]);
        }
        if (scene is null)
            return (null, null, [l.Pick("réponse vide", "empty answer")]);

        var adventure = request.Adventure;
        var left = adventure.FindScene(request.SceneId)!;
        var errors = new List<string>();
        // Its id is the engine's; its title must be new (the GM names scenes by title).
        // Part of the same task as the scene left, which alone can do it.
        scene = scene with
        {
            Id = request.NewSceneId, Fails = false, Task = left.Task,
            PlannedRewards = [.. scene.PlannedRewards.Select(r => r with { Achieves = false })],
            Exits = [.. scene.Exits.Select(e => e with { Needs = left.Exits.FirstOrDefault(x => x.Scene == e.Scene)?.Needs })],
        };
        if (adventure.Scenes.Any(s => World.WorldState.SameName(s.Title[l], scene.Title[l])))
            errors.Add(l.Pick($"le titre « {scene.Title[l]} » est déjà celui d'une scène de l'aventure : donne-lui un titre nouveau",
                $"the title \"{scene.Title[l]}\" is already a scene's of the adventure: give it a new title"));
        // The story resumes where the player left it: the way back, or the ways the scene left had (Claude Haiku led a detour
        // from the temple straight to the lake road, past the market and its chalice).
        var allowed = AllowedExits(adventure, left);
        var allowedFr = string.Join(", ", allowed.Select(id => "« " + id + " »"));
        var allowedEn = string.Join(", ", allowed.Select(id => "\"" + id + "\""));
        foreach (var exit in scene.Exits.Where(e => !allowed.Contains(e.Scene) && adventure.FindScene(e.Scene) is not null))
            errors.Add(l.Pick($"la sortie vers « {exit.Scene} » saute des scènes de l'aventure : seulement vers {allowedFr}",
                $"the exit to \"{exit.Scene}\" skips scenes of the adventure: only to {allowedEn}"));
        // A way back to the scene left, always.
        if (scene.Exits.All(e => e.Scene != left.Id))
            scene = scene with
            {
                Exits = [.. scene.Exits, new AdventureExit(left.Id, LocalizedText.Invariant(l.Pick($"Le personnage revient vers « {left.Title[l]} ».", $"The character goes back to \"{left.Title[l]}\".")))],
            };
        // The way there is what the player wanted. They may have said nothing yet (the GM leaves the frame as it opens a scene):
        // never an empty text, a game saved with one cannot be read again.
        var wayThere = string.IsNullOrWhiteSpace(request.Intent)
            ? l.Pick($"Le personnage va vers « {scene.Title[l]} ».", $"The character goes to \"{scene.Title[l]}\".") : request.Intent;
        var withScene = adventure with
        {
            Scenes =
            [
                .. adventure.Scenes.Select(s => s.Id != left.Id ? s : s with
                {
                    Exits = [.. s.Exits, new AdventureExit(scene.Id, LocalizedText.Invariant(wayThere))],
                }),
                scene,
            ],
        };
        var structural = request.Setting is { } setting ? withScene.Validate(rules, setting) : withScene.Validate(rules);
        errors.AddRange(structural);
        errors.AddRange(rules.ValidateGeneratedScene(scene, request.Levels).Select(e => e[l]));
        return errors.Count == 0 ? (scene, withScene, []) : (null, null, errors);
    }

    /// <summary>The scenes a generated scene may lead to: the scene left and its own exits.</summary>
    private static IReadOnlyList<string> AllowedExits(Adventure adventure, AdventureScene left) =>
        [left.Id, .. left.Exits.Select(e => e.Scene).Where(id => id != left.Id).Distinct()];

    public static string Instructions(SceneRequest request, IGameRules rules)
    {
        var l = request.Language;
        var sb = new StringBuilder();
        sb.AppendLine(l.Pick(
            $"""
            Tu écris une scène de plus pour une aventure de jeu de rôle en solo en cours de partie ({rules.Name[l]}). Le joueur vient de sortir du cadre écrit : il va quelque part, ou suit une piste, que l'aventure n'a pas prévu. La scène que tu écris lui donne de quoi jouer là, en restant fidèle à l'aventure (ton, PNJ, secrets, enjeux), sans résoudre ni contredire son intrigue principale : elle ramène vers les scènes prévues.

            Règles :
            - Réponds par un unique objet JSON : une scène d'aventure, selon le schéma. Tous les textes en français.
            - « id » : n'importe lequel (le moteur le remplace). « title » : un titre nouveau, court. « goal » : ce que le personnage peut accomplir ici. « notes » : pour le MJ, la situation, ce qui s'y passe, comment les PNJ se comportent, et comment revenir vers l'aventure.
            - « location » : le lieu (nom et description) quand la scène se passe dans un lieu nouveau ; ou « place » : l'id d'un lieu du monde de l'aventure. Pas les deux.
            - « npcs » : seulement des ids de PNJ déjà définis par l'aventure (ou son monde), ou une liste vide : le MJ crée lui-même les PNJ de passage.
            - « exits » : seulement vers la scène quittée ou ses propres sorties (ids donnés plus bas), avec quand y aller : l'histoire reprend là où le joueur l'a laissée, sans sauter de scène ; le moteur ajoute toujours le retour vers la scène quittée.
            - Tests et combats prévus, récompenses prévues : facultatifs, modestes (voir les bornes ci-dessous). « items » : facultatif, rien d'unique ni de magique.
            - Ne donne pas au personnage ce que l'aventure réserve à ses scènes prévues (indices décisifs, récompenses, adversaires principaux).
            """,
            $"""
            You write one more scene for a solo roleplaying adventure during a game ({rules.Name[l]}). The player has just left the written frame: they head somewhere, or follow a lead, the adventure did not plan. Your scene gives them something to play there, true to the adventure (tone, NPCs, secrets, stakes), without solving or contradicting its main plot: it leads back to the planned scenes.

            Rules:
            - Answer with a single JSON object: an adventure scene, following the schema. Every text in English.
            - "id": anything (the engine replaces it). "title": a new, short title. "goal": what the character can achieve here. "notes": for the GM, the situation, what happens, how NPCs behave, and how to get back to the adventure.
            - "location": the place (name and description) when the scene happens in a new place; or "place": the id of a place of the adventure's world. Not both.
            - "npcs": only ids of NPCs the adventure (or its world) already defines, or an empty list: the GM creates passing NPCs itself.
            - "exits": only to the scene left or its own exits (ids given below), with when to go: the story resumes where the player left it, skipping no scene; the engine always adds the way back to the scene left.
            - Planned checks and fights, planned rewards: optional, modest (see the bounds below). "items": optional, nothing unique or magical.
            - Do not give the character what the adventure keeps for its planned scenes (decisive clues, rewards, main foes).
            """));
        if (rules.GeneratedSceneGuide(request.Levels)[l] is { Length: > 0 } bounds)
            sb.AppendLine().AppendLine(bounds);
        if (rules.AuthoringGuide[l] is { Length: > 0 } guide)
            sb.AppendLine().AppendLine(guide);
        return sb.ToString().TrimEnd();
    }

    /// <summary>The adventure (secrets included), the scene left, what the player wants.</summary>
    public static string Material(SceneRequest request)
    {
        var l = request.Language;
        var left = request.Adventure.FindScene(request.SceneId)!;
        var sb = new StringBuilder();
        sb.AppendLine(l.Pick("## L'aventure", "## The adventure"));
        sb.AppendLine(ContentAuthoring.InLanguage(request.Adventure, l)).AppendLine();
        sb.AppendLine(l.Pick($"## Scène quittée : {left.Title[l]} (id « {left.Id} »)", $"## Scene left: {left.Title[l]} (id \"{left.Id}\")"));
        var exits = AllowedExits(request.Adventure, left).Select(id => $"{id} ({request.Adventure.FindScene(id)!.Title[l]})");
        sb.AppendLine(l.Pick($"Sorties possibles de la nouvelle scène : {string.Join(", ", exits)}.", $"Possible exits of the new scene: {string.Join(", ", exits)}."));
        sb.AppendLine(l.Pick($"Niveaux du groupe : {string.Join(", ", request.Levels)}.", $"Party levels: {string.Join(", ", request.Levels)}."));
        sb.AppendLine(l.Pick($"Ce que veut le joueur : {request.Intent}", $"What the player wants: {request.Intent}"));
        if (request.Narration.Length > 0)
            sb.AppendLine(l.Pick($"Ce que le MJ vient de raconter : {request.Narration}", $"What the GM just narrated: {request.Narration}"));
        return sb.ToString().TrimEnd();
    }
}
