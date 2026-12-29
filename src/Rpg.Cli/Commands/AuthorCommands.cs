using Rpg.Cli.Abstractions;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Cli.Commands;

/// <summary>
/// rpg author prompt | import | generate | portraits | steps | list | export: worlds, campaigns and adventures written by a chatbot (copy and
/// paste) or by a configured model, and files exchanged between players (export, then import).
/// </summary>
public static class AuthorCommands
{
    public static async Task<int> RunAsync(CliContext context, ICliModule module)
    {
        var (cli, l) = (context.Args, context.Language);
        var rules = module.GameRules ?? throw new LocalizedException(LocalizedText.Create(language => language.Pick(
            $"Le système {context.System.Name[language]} ne peut pas encore être joué.",
            $"The {context.System.Name[language]} system cannot be played yet.")));
        var library = new SettingLibrary(rules, context.Store);

        switch (cli.Positional.ElementAtOrDefault(1)?.ToLowerInvariant())
        {
            case "prompt":
            {
                var kind = ParseKind(cli.Positional.ElementAtOrDefault(2) ?? cli.Get("kind"));
                var prompt = ContentAuthoring.Prompt(
                    new AuthoringRequest(kind, l, cli.Get("request"), cli.Get("world"), cli.Get("campaign"), Example: !cli.HasFlag("no-example"), Revise: cli.Get("revise")), rules, library);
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
                if (ContentPackages.IsPackage(text))
                    return ImportPackage(ContentPackages.Import(text, context.System.Id, l, rules, library), library, cli.HasFlag("check"), l);
                var kind = cli.Get("kind") is { } given ? ParseKind(given)
                    : ContentAuthoring.GuessKind(text) ?? ContentKind.World;
                var import = ContentAuthoring.Import(kind, text, l, rules, library);
                if (!import.IsValid)
                {
                    Rejected(import, l);
                    Console.WriteLine();
                    Console.WriteLine(l.Pick("Message à renvoyer au chatbot :", "Message to send back to the chatbot:"));
                    Console.WriteLine("------------------------------------------------------------");
                    Console.WriteLine(import.Correction);
                    Console.WriteLine("------------------------------------------------------------");
                    return 1;
                }
                return Accepted(import, library, cli.HasFlag("check"), l);
            }

            case "generate":
            {
                var kind = ParseKind(cli.Positional.ElementAtOrDefault(2) ?? cli.Get("kind"));
                var request = new AuthoringRequest(kind, l, cli.Get("request"), cli.Get("world"), cli.Get("campaign"), Example: !cli.HasFlag("no-example"), Revise: cli.Get("revise"));
                // Checks the request (world, language) before calling the model.
                ContentAuthoring.Prompt(request, rules, library);
                var (model, options) = await LlmCommands.CreateChatProviderAsync(cli);
                var maxCorrections = cli.GetInt("corrections", ContentGenerator.DefaultMaxCorrections);
                Console.WriteLine(l.Pick(
                    $"Écriture {(kind == ContentKind.World ? "du monde" : kind == ContentKind.Campaign ? "de la campagne" : "de l'aventure")} par {options.Model} @ {options.BaseUrl} (jusqu'à {maxCorrections + 1} essais, cela peut prendre plusieurs minutes)…",
                    $"Writing the {ContentKinds.Name(kind).English} with {options.Model} @ {options.BaseUrl} (up to {maxCorrections + 1} attempts, this may take several minutes)…"));
                var generation = await ContentGenerator.GenerateAsync(model, request, rules, library, useSchema: !cli.HasFlag("no-schema"), maxCorrections,
                    (attempt, import) => Console.WriteLine(import.IsValid
                        ? l.Pick($"  Essai {attempt} : valide.", $"  Attempt {attempt}: valid.")
                        : l.Pick($"  Essai {attempt} : {import.Errors.Count} erreur(s), renvoyée(s) au modèle.", $"  Attempt {attempt}: {import.Errors.Count} error(s), sent back to the model.")));
                if (cli.Get("out") is { } path)
                    File.WriteAllText(path, generation.Text);
                if (!generation.Import.IsValid)
                {
                    Rejected(generation.Import, l);
                    if (cli.Get("out") is { } written)
                        Console.WriteLine(l.Pick(
                            $"Dernière réponse dans {written} : corrigez-la, puis rpg author import {written}",
                            $"Last answer in {written}: fix it, then rpg author import {written}"));
                    return 1;
                }
                if (generation.Import.Summary is { } summary)
                    Console.WriteLine("  " + summary[l]);
                var code = Accepted(generation.Import, library, cli.HasFlag("check"), l);
                // The content is saved whatever happens to its pictures: they can be drawn later.
                return cli.HasFlag("portraits") && !cli.HasFlag("check") ? await PortraitCommands.RunAsync(context, library, kind, generation.Import.Id!) : code;
            }

            case "portraits":
            {
                var kind = ParseKind(cli.Positional.ElementAtOrDefault(2) ?? cli.Get("kind"));
                var id = cli.Positional.ElementAtOrDefault(3)
                    ?? throw new LocalizedException("Id manquant : rpg author portraits <type> <id>.", "Missing id: rpg author portraits <type> <id>.");
                return await PortraitCommands.RunAsync(context, library, kind, id);
            }

            case "steps":
            {
                // rpg author steps --world <id> [--request …]: an open campaign, one step after the other; --draft <id> goes on with one.
                var drafts = new CampaignDrafts(context.Store);
                var draft = cli.Get("draft") is { } kept ? drafts.Find(kept)
                    : drafts.Create(cli.Get("world") ?? throw new LocalizedException("Une campagne se joue dans un monde : --world <id>.", "A campaign is played in a world: --world <id>."), l, library);
                Console.WriteLine(l.Pick($"Brouillon : {draft.Id}", $"Draft: {draft.Id}"));
                var (model, _) = await LlmCommands.CreateChatProviderAsync(cli);
                while (draft.Next is { } step)
                {
                    Console.WriteLine($"{CampaignSteps.Name(step)[l]}…");
                    var result = await CampaignAssistant.GenerateAsync(model, draft, step, cli.Get("request"), rules, library, useSchema: !cli.HasFlag("no-schema"),
                        cli.GetInt("corrections", ContentGenerator.DefaultMaxCorrections));
                    if (!result.Accepted)
                    {
                        foreach (var error in result.Errors)
                            Console.Error.WriteLine("  - " + error);
                        Console.Error.WriteLine(l.Pick($"Étape refusée après {result.Attempts} essais. Pour reprendre : rpg author steps --draft {draft.Id}",
                            $"Step refused after {result.Attempts} attempts. To go on: rpg author steps --draft {draft.Id}"));
                        return 1;
                    }
                    drafts.Save(draft = result.Draft);
                    var campaign = CampaignSteps.Assemble(draft, rules, library)!;
                    foreach (var line in CampaignSteps.Outline(campaign, step, new ResolvedSetting(library.FindWorld(draft.World), campaign)))
                        Console.WriteLine("  " + line[l]);
                }
                var finished = CampaignAssistant.Finish(draft, rules, library);
                if (!finished.IsValid)
                {
                    Rejected(finished, l);
                    return 1;
                }
                var code = Accepted(finished, library, checkOnly: false, l);
                drafts.Delete(draft.Id);
                return code;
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
                Console.WriteLine(l.Pick($"Dossiers : {library.WorldsLocation}, …/campaigns, …/adventures", $"Folders: {library.WorldsLocation}, …/campaigns, …/adventures"));
                return 0;
            }

            case "export":
            {
                // rpg author export [<kind> <id> [--with-world]] [--out <file>]: without a content, all of the player's.
                ContentPackage package;
                string fileName;
                if (cli.Positional.ElementAtOrDefault(2) is { } kindText)
                {
                    var kind = ParseKind(kindText);
                    var id = cli.Positional.ElementAtOrDefault(3)
                        ?? throw new LocalizedException("Id manquant : rpg author export <type> <id>.", "Missing id: rpg author export <type> <id>.");
                    package = ContentPackages.Export(library, context.System.Id, kind, id, cli.HasFlag("with-world"));
                    fileName = ContentPackages.FileName(package, kind, id);
                }
                else
                {
                    package = ContentPackages.ExportAll(library, context.System.Id);
                    fileName = $"{context.System.Id}-content.json";
                }
                var path = cli.Get("out") ?? fileName;
                File.WriteAllText(path, package.ToJson());
                Console.WriteLine(l.Pick(
                    $"{package.Worlds.Count} monde(s), {package.Campaigns.Count} campagne(s), {package.Adventures.Count} aventure(s) exporté(s) dans {path}. À importer avec : rpg author import {path}",
                    $"{package.Worlds.Count} world(s), {package.Campaigns.Count} campaign(s), {package.Adventures.Count} adventure(s) exported to {path}. Import with: rpg author import {path}"));
                return 0;
            }

            default:
                throw new LocalizedException("Sous-commande attendue : prompt, import, generate, portraits, steps, list ou export.", "Expected subcommand: prompt, import, generate, portraits, steps, list or export.");
        }
    }

    /// <param name="checkOnly">Only check (--check).</param>
    private static int ImportPackage(ContentPackageImport import, SettingLibrary library, bool checkOnly, Language l)
    {
        foreach (var error in import.Errors)
            Console.Error.WriteLine(error[l]);
        foreach (var item in import.Items)
        {
            var name = Capitalize(ContentKinds.Name(item.Kind)[l]);
            Console.WriteLine($"{(item.IsValid ? "✔" : "✘")} {name} {item.Id}: {item.Title}" + (item.Replaces ? l.Pick(" (remplace le vôtre)", " (replaces yours)") : ""));
            foreach (var warning in item.Warnings)
                Console.WriteLine("  ⚠ " + warning[l]);
            foreach (var change in item.Changes)
                Console.WriteLine("  " + change[l]);
            foreach (var error in item.Errors)
                Console.Error.WriteLine("  - " + error);
        }
        if (!import.IsValid)
        {
            Console.Error.WriteLine(l.Pick("Fichier refusé : rien n'a été importé.", "File rejected: nothing was imported."));
            return 1;
        }
        if (checkOnly)
        {
            Console.WriteLine(l.Pick("Fichier valide.", "Valid file."));
            return 0;
        }
        ContentPackages.Save(import, library);
        Console.WriteLine(l.Pick($"{import.Items.Count} contenu(s) importé(s).", $"{import.Items.Count} piece(s) of content imported."));
        return 0;
    }

    private static void Rejected(ContentImport import, Language l)
    {
        var name = Capitalize(ContentKinds.Name(import.Kind)[l]);
        Console.Error.WriteLine(l.Pick($"{name} refusé{E(import.Kind)} :", $"{name} rejected:"));
        foreach (var error in import.Errors)
            Console.Error.WriteLine("  - " + error);
    }

    /// <param name="checkOnly">Only say it is valid (--check).</param>
    private static int Accepted(ContentImport import, SettingLibrary library, bool checkOnly, Language l)
    {
        var (kind, name) = (import.Kind, ContentKinds.Name(import.Kind)[l]);
        foreach (var change in import.Changes)
            Console.WriteLine("  " + change[l]);
        if (checkOnly)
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

    private static ContentKind ParseKind(string? text) => ContentKinds.TryParse(text, out var kind)
        ? kind
        : throw new LocalizedException(
            $"Type de contenu attendu : world, campaign ou adventure (monde, campagne, aventure), pas « {text} ».",
            $"Expected content type: world, campaign or adventure, not \"{text}\".");

    /// <summary>French agreement: "monde" is masculine, "campagne" and "aventure" feminine.</summary>
    private static string E(ContentKind kind) => kind == ContentKind.World ? "" : "e";

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
