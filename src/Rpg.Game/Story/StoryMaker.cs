using System.Text;
using System.Text.RegularExpressions;
using Rpg.AI;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Story;

/// <summary>Who a person of a told story is in the game.</summary>
public enum StoryPersonKind
{
    /// <summary>The player character.</summary>
    Hero,
    /// <summary>A companion of the party.</summary>
    Companion,
    /// <summary>An NPC following the party for a while.</summary>
    Follower,
    /// <summary>An NPC the character knows of.</summary>
    Npc,
    /// <summary>Someone the player made up for the story.</summary>
    Other,
}

/// <param name="Description">Who they are (the player may rewrite it).</param>
/// <param name="Mood">Their state of mind when the story starts; null: none given.</param>
/// <param name="Portrait">For the illustrations: the English prompt their portrait was drawn from; null: none.</param>
public sealed record StoryPerson(string Name, StoryPersonKind Kind, string Description, string? Mood = null, string? Portrait = null);

/// <summary>What a game offers to a story: the party, the NPCs the character knows of and where the story stands.</summary>
/// <param name="Party">The hero first, then the living companions and the followers.</param>
/// <param name="Npcs">The living NPCs of the campaign glossary, not in the party.</param>
/// <param name="Context">The world, the place and what happened so far, in the game's language.</param>
public sealed record StoryCast(Language Language, IReadOnlyList<StoryPerson> Party, IReadOnlyList<StoryPerson> Npcs, string Context);

/// <summary>A story to write.</summary>
/// <param name="Frame">How to tell it (tone, point of view, style); null: the writer's choice.</param>
/// <param name="Scene">What happens.</param>
/// <param name="Words">About how many words.</param>
/// <param name="Context">What the writer should know of the world and the story so far; null: nothing.</param>
public sealed record StoryCommission(Language Language, IReadOnlyList<StoryPerson> People, string? Frame, string Scene, int Words, string? Context = null);

/// <param name="Title">The story's title, when the model gave one.</param>
public sealed record WrittenStory(string? Title, string Text, int Words);

/// <summary>
/// The story maker: a whole short story told in one go, without the player, about the hero and the people around them (a
/// slice-of-life scene told instead of played: an evening at the fair, a night at the inn). The model only writes prose:
/// nothing of the game changes.
/// </summary>
public static partial class StoryMaker
{
    public const int DefaultWords = 2000;
    public const int MinWords = 200;
    public const int MaxWords = 6000;
    public const int MaxPeople = 20;
    /// <summary>Longest scene, frame, description or mood (characters).</summary>
    public const int MaxTextLength = 4000;
    /// <summary>Longest context (characters).</summary>
    public const int MaxContextLength = 20000;

    /// <summary>What <paramref name="engine"/>'s game offers to a story, in the game's language.</summary>
    public static StoryCast Cast(GameEngine engine)
    {
        var session = engine.Session;
        var l = session.Language;
        var world = session.World;
        var party = new List<StoryPerson> { new(engine.Character.Name, StoryPersonKind.Hero, engine.Character.Portrait[l]) };
        foreach (var companion in engine.Companions.Where(c => !c.Character.IsDead))
        {
            var npc = companion.NpcId is { } npcId ? world.Npcs.FirstOrDefault(n => n.Id == npcId) : null;
            party.Add(new(companion.Character.Name, StoryPersonKind.Companion, Join(companion.Character.Portrait[l], npc?.Description)));
        }
        var alive = world.Npcs.Where(n => n.Status == NpcStatus.Alive && !n.Companion).ToList();
        party.AddRange(alive.Where(n => n.Following).Select(n => new StoryPerson(n.Name, StoryPersonKind.Follower, n.Description)));
        var npcs = alive.Where(n => !n.Following && n.InGlossary)
            .OrderBy(n => TextKeys.Normalize(n.Name), StringComparer.Ordinal)
            .Select(n => new StoryPerson(n.Name, StoryPersonKind.Npc, n.Description))
            .ToList();
        return new StoryCast(l, party, npcs, Context(session));
    }

    /// <summary>The world, the place where the party stands and the recap of the story so far.</summary>
    private static string Context(GameSession session)
    {
        var l = session.Language;
        var lines = new List<string>();
        if (session.Setting?.World is { } world)
            lines.Add(l.Pick($"Monde : {world.Title[l]}. {world.Summary[l]}", $"World: {world.Title[l]}. {world.Summary[l]}"));
        if (session.World.CurrentLocation is { } place)
            lines.Add(l.Pick($"Lieu : {place.Name}. {place.Description}", $"Place: {place.Name}. {place.Description}"));
        if (GameHistory.Recap(session)[l] is { Length: > 0 } recap)
            lines.Add(l.Pick($"L’histoire jusqu’ici :\n{recap}", $"The story so far:\n{recap}"));
        else if (session.Premise is { } premise)
            lines.Add(l.Pick($"Point de départ : {premise}", $"Starting point: {premise}"));
        return string.Join("\n\n", lines);
    }

    private static string Join(string first, string? second) => string.IsNullOrWhiteSpace(second) ? first : $"{first}. {second}";

    /// <summary>Checks a commission; throws <see cref="LocalizedException"/> when it cannot be written.</summary>
    public static void Check(StoryCommission commission)
    {
        if (string.IsNullOrWhiteSpace(commission.Scene))
            throw new LocalizedException("Dites ce que raconte l’histoire.", "Say what the story is about.");
        if (commission.People.Count == 0)
            throw new LocalizedException("Ajoutez au moins une personne à l’histoire.", "Add at least one person to the story.");
        if (commission.People.Count > MaxPeople)
            throw new LocalizedException($"{MaxPeople} personnes au plus.", $"{MaxPeople} people at most.");
        if (commission.People.Any(p => string.IsNullOrWhiteSpace(p.Name)))
            throw new LocalizedException("Chaque personne a besoin d’un nom.", "Each person needs a name.");
        if (commission.Words is < MinWords or > MaxWords)
            throw new LocalizedException($"Longueur entre {MinWords} et {MaxWords} mots.", $"Length between {MinWords} and {MaxWords} words.");
        var texts = commission.People.SelectMany(p => new[] { p.Name, p.Description, p.Mood }).Append(commission.Scene).Append(commission.Frame);
        if (texts.Any(t => t?.Length > MaxTextLength) || commission.Context?.Length > MaxContextLength)
            throw new LocalizedException("Texte trop long.", "Text too long.");
    }

    /// <summary>The model's request: how to write, then who, how and what.</summary>
    public static LlmRequest Prompt(StoryCommission commission)
    {
        var l = commission.Language;
        var system = l.Pick(
            $"""
            Tu es un écrivain de fantasy. Tu écris une nouvelle courte, complète et autonome, en prose, qui remplace une scène d’une partie de jeu de rôle : le joueur ne joue pas cette scène, il la lit.
            - Environ {commission.Words} mots, en français.
            - Un début, un milieu et une fin : l’histoire se referme sur un moment de calme d’où la partie peut reprendre.
            - Respecte les personnes données : leur nom, ce qu’on sait d’elles, leur état d’esprit au début (il peut évoluer au fil de l’histoire). Fais-les parler et agir chacune à sa façon. Le héros est le personnage du joueur.
            - Tu peux inventer des figurants et des détails de décor, mais aucun événement qui changerait la partie : pas de mort, de combat décisif, de trésor, de secret révélé ni de départ définitif.
            - Aucune mécanique de jeu : ni points de vie, ni dés, ni niveaux, ni classes au sens des règles.
            - Suis le cadre demandé (ton, point de vue, style) ; sans indication, raconte à la troisième personne, au passé.
            Réponds par l’histoire seule : son titre sur la première ligne, précédé de « # », puis le texte, sans aucun commentaire.
            """,
            $"""
            You are a fantasy writer. You write a short, complete, self-contained story in prose, which replaces a scene of a roleplaying game: the player does not play this scene, they read it.
            - About {commission.Words} words, in English.
            - A beginning, a middle and an end: the story closes on a quiet moment the game can go on from.
            - Respect the people given: their names, what is known of them, their state of mind at the start (it may change along the story). Make each of them speak and act in their own way. The hero is the player's character.
            - You may make up extras and details of the setting, but no event that would change the game: no death, decisive fight, treasure, revealed secret or departure for good.
            - No game mechanics: no hit points, dice, levels, nor classes in the rules' sense.
            - Follow the frame asked for (tone, point of view, style); without one, tell it in the third person, in the past tense.
            Answer with the story alone: its title on the first line, after "#", then the text, without any comment.
            """);
        var user = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(commission.Context))
            user.Append(l.Pick("## Contexte\n", "## Context\n")).Append(commission.Context.Trim()).Append("\n\n");
        user.Append(l.Pick("## Personnes présentes\n", "## People present\n"));
        foreach (var person in commission.People)
        {
            user.Append("- ").Append(person.Name.Trim()).Append(" (").Append(KindLabel(person.Kind, l)).Append(')');
            if (!string.IsNullOrWhiteSpace(person.Description))
                user.Append(l.Pick(" : ", ": ")).Append(person.Description.Trim());
            if (!string.IsNullOrWhiteSpace(person.Mood))
                user.Append(l.Pick(" — état d’esprit : ", " — state of mind: ")).Append(person.Mood.Trim());
            user.Append('\n');
        }
        if (!string.IsNullOrWhiteSpace(commission.Frame))
            user.Append(l.Pick("\n## Cadre (comment raconter)\n", "\n## Frame (how to tell it)\n")).Append(commission.Frame.Trim()).Append('\n');
        user.Append(l.Pick("\n## La scène\n", "\n## The scene\n")).Append(commission.Scene.Trim()).Append('\n');
        return new LlmRequest([LlmMessage.System(system), LlmMessage.User(user.ToString())]) { Temperature = 0.9 };
    }

    private static string KindLabel(StoryPersonKind kind, Language l) => kind switch
    {
        StoryPersonKind.Hero => l.Pick("le héros", "the hero"),
        StoryPersonKind.Companion => l.Pick("compagnon du héros", "the hero's companion"),
        StoryPersonKind.Follower => l.Pick("accompagne le héros", "travelling with the hero"),
        StoryPersonKind.Npc => l.Pick("connaissance du héros", "known to the hero"),
        _ => l.Pick("personnage de la scène", "character of the scene"),
    };

    /// <summary>Has <paramref name="writer"/> write the story.</summary>
    public static async Task<WrittenStory> WriteAsync(ILlmProvider writer, StoryCommission commission, CancellationToken cancellationToken = default)
    {
        Check(commission);
        var answer = await writer.CompleteAsync(Prompt(commission), cancellationToken);
        return Read(answer.Content);
    }

    /// <summary>
    /// What to show of an answer still being written (<see cref="ILlmProvider.StreamAsync"/>): reasoning blocks left out, an
    /// unfinished one included, and the code fence around the story. The "#" title line stays.
    /// </summary>
    public static string Visible(string answer)
    {
        var text = ThinkBlock().Replace(answer, "");
        if (text.IndexOf("<think>", StringComparison.Ordinal) is var open and >= 0)
            text = text[..open];
        text = text.TrimStart();
        if (text.StartsWith("```", StringComparison.Ordinal))
            text = text.IndexOf('\n') is var line and >= 0 ? text[(line + 1)..] : "";
        var end = text.TrimEnd();
        return end.EndsWith("```", StringComparison.Ordinal) ? end[..^3].TrimEnd() : text;
    }

    /// <summary>The story in a model's answer: a code fence or a reasoning block dropped, the "#" title line apart.</summary>
    public static WrittenStory Read(string answer)
    {
        var text = ThinkBlock().Replace(answer, "").Trim();
        if (text.StartsWith("```", StringComparison.Ordinal))
            text = Fence().Replace(text, "").Trim();
        if (text.Length == 0)
            throw new LlmException("Le modèle n’a rien écrit.", "The model wrote nothing.");
        string? title = null;
        var firstLine = text.Split('\n', 2);
        if (firstLine[0].TrimStart().StartsWith('#'))
        {
            title = firstLine[0].Trim().TrimStart('#').Trim().Trim('*').Trim();
            text = firstLine.Length > 1 ? firstLine[1].Trim() : "";
        }
        return new WrittenStory(string.IsNullOrEmpty(title) ? null : title, text, Words().Count(text));
    }

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline)]
    private static partial Regex ThinkBlock();

    [GeneratedRegex(@"^```\w*\s*|\s*```$")]
    private static partial Regex Fence();

    [GeneratedRegex(@"[\p{L}\p{N}]+(?:['’-][\p{L}\p{N}]+)*")]
    private static partial Regex Words();
}
