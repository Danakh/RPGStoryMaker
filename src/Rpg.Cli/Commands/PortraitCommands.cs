using Rpg.AI;
using Rpg.Cli.Abstractions;
using Rpg.Game.Images;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Cli.Commands;

/// <summary>
/// rpg author portraits &lt;kind&gt; &lt;id&gt;: the portraits of the named characters of a content of the player, drawn by an image
/// server or taken from a file; also what <c>--portraits</c> does after a generation.
/// </summary>
public static class PortraitCommands
{
    public static async Task<int> RunAsync(CliContext context, SettingLibrary library, ContentKind kind, string id)
    {
        var (cli, l) = (context.Args, context.Language);
        if (!library.IsPlayerContent(kind, id))
            throw new LocalizedException($"Aucun contenu à vous avec l'id « {id} » (rpg author list).", $"No content of yours with the id \"{id}\" (rpg author list).");
        var store = new PortraitStore(context.Store);
        var people = WrittenPeople.Of(library, kind, id, l);
        if (cli.Get("npc") is { } npc)
            people = [people.FirstOrDefault(p => p.Id == npc || p.Subject.Name.Equals(npc, StringComparison.OrdinalIgnoreCase))
                ?? throw new LocalizedException($"PNJ inconnu : {npc}. Ceux de ce contenu : {string.Join(", ", people.Select(p => p.Id))}.",
                    $"Unknown NPC: {npc}. Those of this content: {string.Join(", ", people.Select(p => p.Id))}.")];

        if (cli.Get("file") is { } file)
        {
            if (cli.Get("npc") is null)
                throw new LocalizedException("De qui est cette image ? Ajoutez --npc <id>.", "Whose picture is it? Add --npc <id>.");
            var bytes = await File.ReadAllBytesAsync(file);
            if (!ImageProviders.IsPicture(bytes))
                throw new LocalizedException("Ce fichier n'est pas une image PNG, JPEG ou WebP.", "This file is not a PNG, JPEG or WebP picture.");
            store.Write(PortraitStore.Written(new WrittenIn(kind, id, people[0].Id)), new GeneratedImage(bytes, ImageProviders.MediaType(bytes)), null);
            Console.WriteLine(l.Pick($"Portrait de {people[0].Subject.Name} enregistré.", $"Portrait of {people[0].Subject.Name} saved."));
            return 0;
        }

        // Someone named is drawn again; the others only when they have none.
        if (cli.Get("npc") is null && !cli.HasFlag("force"))
        {
            var kept = store.Ids();
            people = [.. people.Where(p => !kept.Contains(PortraitStore.Written(new WrittenIn(kind, id, p.Id))))];
        }
        if (people.Count == 0)
        {
            Console.WriteLine(l.Pick("Aucun portrait à dessiner.", "No portrait to draw."));
            return 0;
        }

        var (images, preset) = CreateImages(cli);
        var (author, options) = await LlmCommands.CreateChatProviderAsync(cli);
        Console.WriteLine(l.Pick(
            $"{people.Count} portrait(s) : consignes par {options.Model} @ {options.BaseUrl}, dessins par {preset.DisplayName}…",
            $"{people.Count} portrait(s): prompts by {options.Model} @ {options.BaseUrl}, drawn by {preset.DisplayName}…"));
        int drawn = 0;
        await foreach (var portrait in Portraits.DrawAllAsync([.. people.Select(p => p.Subject)], author, images, cli.Get("image-style"),
            cli.GetInt("image-width", preset.Width), cli.GetInt("image-height", preset.Height)))
        {
            var person = people[drawn++];
            store.Write(PortraitStore.Written(new WrittenIn(kind, id, person.Id)), portrait.Image, portrait.Prompt);
            Console.WriteLine($"  {drawn}/{people.Count} {person.Subject.Name}");
        }
        return 0;
    }

    /// <summary>The image server: --image-preset, --image-url, --image-model, --image-key, --image-steps.</summary>
    private static (IImageProvider Images, ImagePreset Preset) CreateImages(CliArgs cli)
    {
        var id = cli.Get("image-preset") ?? ImagePresets.StableDiffusionCpp.Id;
        var preset = ImagePresets.Find(id) ?? throw new LocalizedException(
            $"Type de modèle d'image inconnu : {id} ({string.Join(", ", ImagePresets.All.Select(p => p.Id))}).",
            $"Unknown image model type: {id} ({string.Join(", ", ImagePresets.All.Select(p => p.Id))}).");
        var steps = cli.Get("image-steps") is null ? preset.Steps : cli.GetInt("image-steps", 20);
        return (ImageProviders.Create(new ImageProviderOptions(preset.Kind, (cli.Get("image-url") ?? preset.BaseUrl).TrimEnd('/'), cli.Get("image-model"),
            cli.Get("image-key"), steps), new HttpClient { Timeout = TimeSpan.FromMinutes(10) }), preset);
    }
}
