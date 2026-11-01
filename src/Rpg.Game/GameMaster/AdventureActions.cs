using System.Text;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.GameMaster;

/// <summary>The GM's action and prompts for a written adventure (<see cref="Adventure"/>).</summary>
public static class AdventureActions
{
    public const string NextScene = "next_scene";

    public static GmActionDefinition Definition(Adventure adventure, Language l) =>
        new(NextScene, new(
            "Passe à une autre scène de l'aventure, quand la condition d'une des suites de la scène en cours est remplie. Termine ta narration sur la transition : le moteur clôt la scène et te donne les notes de la suivante pour la présenter.",
            "Moves on to another scene of the adventure, when the condition of one of the current scene's exits is met. End your narration on the transition: the engine closes the scene and gives you the next one's notes to present it."),
        [
            new("scene", GmSchema.Enum(adventure.Scenes.Select(s => s.Title[l])), new("titre de la scène suivante", "title of the next scene")),
        ]);

    /// <summary>The scene the action leads to, or the error for the GM.</summary>
    public static (AdventureScene? Scene, LocalizedText? Error) Resolve(GmAction action, Adventure adventure, AdventureProgress progress)
    {
        if (progress.Completed)
            return (null, new("L'aventure est terminée : il n'y a plus de scène suivante.", "The adventure is over: there is no next scene."));
        var current = adventure.FindScene(progress.SceneId)!;
        if (current.IsFinal)
            return (null, new("C'est la dernière scène de l'aventure : conclus-la avec end_chapter.", "This is the adventure's last scene: conclude it with end_chapter."));
        var title = action.GetText("scene");
        var exits = current.Exits.Select(e => adventure.FindScene(e.Scene)!).ToList();
        var scene = title is null ? null
            : exits.FirstOrDefault(s => WorldState.SameName(s.Title.French, title) || WorldState.SameName(s.Title.English, title));
        return scene is not null
            ? (scene, null)
            : (null, LocalizedText.Create(l => l.Pick(
                $"« {title} » n'est pas une suite de la scène « {current.Title[l]} ». Suites possibles : {string.Join(", ", exits.Select(s => $"« {s.Title[l]} »"))}.",
                $"\"{title}\" is not an exit of the scene \"{current.Title[l]}\". Possible exits: {string.Join(", ", exits.Select(s => $"\"{s.Title[l]}\""))}.")));
    }

    /// <summary>The adventure section of the GM's system prompt: background, scenes, and the current scene in detail.</summary>
    public static string Prompt(Adventure adventure, AdventureProgress progress, IGameRules rules, Language l)
    {
        var sb = new StringBuilder();
        sb.AppendLine(l.Pick($"## Aventure : {adventure.Title[l]}", $"## Adventure: {adventure.Title[l]}"));
        if (progress.Completed)
        {
            sb.AppendLine(l.Pick(
                "L'aventure écrite est terminée. La partie continue librement, dans la continuité de ce qui a été joué.",
                "The written adventure is over. The game goes on freely, consistent with what was played."));
            return sb.ToString();
        }

        sb.AppendLine(l.Pick(
            "Tu mènes cette aventure écrite. Suis sa trame et ses scènes, mais le joueur reste libre : s'il s'écarte, laisse-le faire et ramène-le vers l'intrigue par les PNJ et les événements, sans jamais décider à sa place. Ne révèle un secret ou un indice que quand le personnage le découvre (dialogue, exploration ou test réussi). Les combats prévus ne sont pas obligatoires : ruse, discrétion ou négociation peuvent les éviter.",
            "You run this written adventure. Follow its plot and scenes, but the player stays free: if they stray, let them, and steer them back toward the plot through NPCs and events, never deciding for them. Reveal a secret or a clue only when the character discovers it (dialogue, exploration or a successful check). Planned fights are not mandatory: cunning, stealth or negotiation can avoid them."));
        sb.AppendLine(l.Pick("Contexte secret (pour toi seul) : ", "Secret background (for you only): ") + adventure.Background[l]);
        if (adventure.Quest is { } quest)
            sb.AppendLine(l.Pick($"Quête principale : {quest.Title[l]} — {quest.Goal[l]}", $"Main quest: {quest.Title[l]} — {quest.Goal[l]}"));

        sb.AppendLine(l.Pick("Scènes :", "Scenes:"));
        foreach (var (scene, index) in adventure.Scenes.Select((s, i) => (s, i + 1)))
        {
            var state = scene.Id == progress.SceneId ? l.Pick("en cours", "current")
                : progress.Visited.Contains(scene.Id) ? l.Pick("jouée", "played")
                : l.Pick("à venir", "to come");
            sb.AppendLine($"{index}. {scene.Title[l]} [{state}] — {scene.Goal[l]}");
        }

        var current = adventure.FindScene(progress.SceneId)!;
        sb.AppendLine();
        sb.AppendLine(l.Pick($"### Scène en cours : {current.Title[l]}", $"### Current scene: {current.Title[l]}"));
        sb.AppendLine(l.Pick("Objectif : ", "Goal: ") + current.Goal[l]);
        if (current.Location is { } location)
            sb.AppendLine(l.Pick(
                $"Lieu : {location.Name[l]} — {location.Description[l]} (change_location avec ce nom)",
                $"Place: {location.Name[l]} — {location.Description[l]} (change_location with this name)"));
        sb.AppendLine(l.Pick("Déroulement : ", "What happens: ") + current.Notes[l]);

        var npcs = current.Npcs.Select(adventure.FindNpc).OfType<AdventureNpc>().ToList();
        if (npcs.Count > 0)
        {
            sb.AppendLine(l.Pick("PNJ (create_npc avec ce nom exact à sa première apparition) :", "NPCs (create_npc with this exact name when they first appear):"));
            foreach (var npc in npcs)
            {
                var secret = npc.Secret is { } s ? l.Pick(" Secret : ", " Secret: ") + s[l] : "";
                sb.AppendLine($"- {npc.Name[l]} [{WorldActions.Label(npc.Attitude)[l]}] : {npc.Description[l]}{secret}");
            }
        }

        if (current.Clues.Count > 0)
        {
            sb.AppendLine(l.Pick("Indices et secrets à découvrir (record_fact quand ils sont découverts) :", "Clues and secrets to discover (record_fact once discovered):"));
            foreach (var clue in current.Clues)
                sb.AppendLine($"- {clue[l]}");
        }

        if (current.Encounters.Count > 0)
        {
            sb.AppendLine(l.Pick("Combats possibles (seulement si la situation tourne à l'affrontement) :", "Possible fights (only if the situation turns violent):"));
            foreach (var encounter in current.Encounters)
                sb.AppendLine($"- {encounter.Description[l]} → {string.Join(" ; ", encounter.Foes.Select(f => rules.DescribeFoe(f)[l]))}");
        }

        if (current.Rewards is { } rewards)
            sb.AppendLine(l.Pick("Récompenses : ", "Rewards: ") + rewards[l]);

        if (current.IsFinal)
        {
            sb.AppendLine(l.Pick(
                "C'est la dernière scène : quand l'histoire est conclue, raconte l'épilogue et termine l'aventure avec end_chapter.",
                "This is the last scene: once the story is resolved, narrate the epilogue and end the adventure with end_chapter."));
        }
        else
        {
            sb.AppendLine(l.Pick("Suites (next_scene) :", "Exits (next_scene):"));
            foreach (var exit in current.Exits)
                sb.AppendLine(l.Pick(
                    $"- {exit.When[l]} → next_scene « {adventure.FindScene(exit.Scene)!.Title[l]} »",
                    $"- {exit.When[l]} → next_scene \"{adventure.FindScene(exit.Scene)!.Title[l]}\""));
        }
        return sb.ToString();
    }

    /// <summary>Short reminder of the current scene, appended to the end of the conversation.</summary>
    public static string Reminder(Adventure adventure, AdventureProgress progress, Language l)
    {
        if (progress.Completed)
            return "";
        var current = adventure.FindScene(progress.SceneId)!;
        return current.IsFinal
            ? l.Pick(
                $"Aventure : dernière scène « {current.Title[l]} » ({current.Goal[l]}) ; une fois l'histoire conclue, end_chapter.",
                $"Adventure: last scene \"{current.Title[l]}\" ({current.Goal[l]}); once the story is resolved, end_chapter.")
            : l.Pick(
                $"Aventure : scène « {current.Title[l]} » ({current.Goal[l]}) ; next_scene quand une de ses suites est atteinte.",
                $"Adventure: scene \"{current.Title[l]}\" ({current.Goal[l]}); next_scene once one of its exits is reached.");
    }

    public static string Opening(Adventure adventure, Language l)
    {
        var first = adventure.Scenes[0];
        return l.Pick(
            $"{GmPrompts.EngineTag(l)} La partie commence par l'aventure « {adventure.Title[l]} ». Accroche : {adventure.Hook[l]}\nPrésente la première scène « {first.Title[l]} » à partir de ses notes : lieu avec change_location, PNJ présents avec create_npc. Termine en laissant la main au joueur.",
            $"{GmPrompts.EngineTag(l)} The game begins with the adventure \"{adventure.Title[l]}\". Hook: {adventure.Hook[l]}\nPresent the first scene \"{first.Title[l]}\" from its notes: place with change_location, NPCs present with create_npc. End by handing the turn to the player.");
    }

    public static string SceneStart(AdventureScene scene, Language l) => l.Pick(
        $"{GmPrompts.EngineTag(l)} Nouvelle scène de l'aventure : « {scene.Title[l]} ». Présente-la à partir de ses notes (lieu avec change_location, PNJ présents avec create_npc), sans répéter la narration précédente, puis laisse la main au joueur.",
        $"{GmPrompts.EngineTag(l)} New scene of the adventure: \"{scene.Title[l]}\". Present it from its notes (place with change_location, NPCs present with create_npc), without repeating the previous narration, then hand the turn to the player.");
}
