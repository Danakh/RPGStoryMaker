using Rpg.Cli.Abstractions;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Cli.Commands;

/// <summary>rpg author prompt | import | list: worlds, campaigns and adventures written by a chatbot (copy and paste).</summary>
public static class AuthorCommands
{
    public static int Run(CliContext context, ICliModule module)
    {
        var (cli, l) = (context.Args, context.Language);
        var rules = module.GameRules ?? throw new LocalizedException(LocalizedText.Create(language => language.Pick(
            $"Le système {context.System.Name[language]} ne peut pas encore être joué.",
            $"The {context.System.Name[language]} system cannot be played yet.")));
        var library = new SettingLibrary(rules, context.SavesDirectory);

        switch (cli.Positional.ElementAtOrDefault(1)?.ToLowerInvariant())
        {
            case "prompt":
            {
                var kind = ParseKind(cli.Positional.ElementAtOrDefault(2) ?? cli.Get("kind"));
                var prompt = ContentAuthoring.Prompt(
                    new AuthoringRequest(kind, l, cli.Get("request"), cli.Get("world"), cli.Get("campaign"), Example: !cli.HasFlag("no-example")), rules, library);
                if (cli.Get("out") is { } path)
                {
                    File.WriteAllText(path, prompt);
                    Console.WriteLine(l.Pick(
                        $"Consigne écrite dans {path} ({prompt.Length} caractères). Collez-la dans votre chatbot, puis : rpg author import <réponse.txt>",
                        $"Instructions written to {path} ({prompt.Length} characters). Paste them into your chatbot, then: rpg author import <answer.txt>"));
                }
                else
                {
                    Console.WriteLine(prompt);
                }
                return 0;
            }

            case "import":
            {
                var source = cli.Positional.ElementAtOrDefault(2)
                    ?? throw new LocalizedException("Fichier manquant : rpg author import <fichier | ->.", "Missing file: rpg author import <file | ->.");
                var text = source == "-" ? Console.In.ReadToEnd() : File.ReadAllText(source);
                var kind = cli.Get("kind") is { } given ? ParseKind(given)
                    : ContentAuthoring.GuessKind(text) ?? ContentKind.World;
                var import = ContentAuthoring.Import(kind, text, l, rules, library);
                var name = ContentKinds.Name(kind)[l];
                if (!import.IsValid)
                {
                    Console.Error.WriteLine(l.Pick($"{Capitalize(name)} refusé{E(kind)} :", $"{Capitalize(name)} rejected:"));
                    foreach (var error in import.Errors)
                        Console.Error.WriteLine("  - " + error);
                    Console.WriteLine();
                    Console.WriteLine(l.Pick("Message à renvoyer au chatbot :", "Message to send back to the chatbot:"));
                    Console.WriteLine("------------------------------------------------------------");
                    Console.WriteLine(import.Correction);
                    Console.WriteLine("------------------------------------------------------------");
                    return 1;
                }
                if (cli.HasFlag("check"))
                {
                    Console.WriteLine(l.Pick($"{Capitalize(name)} valide : {import.Title} ({import.Id}).", $"Valid {name}: {import.Title} ({import.Id})."));
                    return 0;
                }
                ContentAuthoring.Save(import, library);
                Console.WriteLine(import.Replaces
                    ? l.Pick($"{Capitalize(name)} remplacé{E(kind)} : {import.Title} ({import.Id}).", $"{Capitalize(name)} replaced: {import.Title} ({import.Id}).")
                    : l.Pick($"{Capitalize(name)} enregistré{E(kind)} : {import.Title} ({import.Id}).", $"{Capitalize(name)} saved: {import.Title} ({import.Id})."));
                Console.WriteLine(kind switch
                {
                    ContentKind.World => l.Pick($"Jouer : rpg play new <personnage> --world {import.Id}", $"Play: rpg play new <character> --world {import.Id}"),
                    ContentKind.Campaign => l.Pick($"Jouer : rpg play new <personnage> --campaign {import.Id}", $"Play: rpg play new <character> --campaign {import.Id}"),
                    _ => l.Pick($"Jouer : rpg play new <personnage> --adventure {import.Id}", $"Play: rpg play new <character> --adventure {import.Id}"),
                });
                return 0;
            }

            case "list":
            {
                var mine = library.Worlds.Where(w => w.Language is not null).Select(w => (ContentKind.World, w.Id, w.Title, w.Language))
                    .Concat(library.Campaigns.Where(c => c.Language is not null).Select(c => (ContentKind.Campaign, c.Id, c.Title, c.Language)))
                    .Concat(library.Adventures.Where(a => a.Language is not null).Select(a => (ContentKind.Adventure, a.Id, a.Title, a.Language)))
                    .ToList();
                if (mine.Count == 0)
                    Console.WriteLine(l.Pick("Aucun contenu à vous. Commencez par : rpg author prompt world", "No content of yours. Start with: rpg author prompt world"));
                foreach (var (kind, id, title, language) in mine)
                    Console.WriteLine($"{ContentKinds.Name(kind)[l],-10} {id,-24} {title[l]} [{language!.Value.Code()}]");
                foreach (var error in library.Errors)
                    Console.Error.WriteLine(l.Pick("Fichier refusé : ", "Rejected file: ") + error);
                Console.WriteLine(l.Pick($"Dossiers : {library.WorldsDirectory}, …/campaigns, …/adventures", $"Folders: {library.WorldsDirectory}, …/campaigns, …/adventures"));
                return 0;
            }

            default:
                throw new LocalizedException("Sous-commande attendue : prompt, import ou list.", "Expected subcommand: prompt, import or list.");
        }
    }

    private static ContentKind ParseKind(string? text) => ContentKinds.TryParse(text, out var kind)
        ? kind
        : throw new LocalizedException(
            $"Type de contenu attendu : world, campaign ou adventure (monde, campagne, aventure), pas « {text} ».",
            $"Expected content type: world, campaign or adventure, not \"{text}\".");

    /// <summary>French agreement: "monde" is masculine, "campagne" and "aventure" feminine.</summary>
    private static string E(ContentKind kind) => kind == ContentKind.World ? "" : "e";

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
