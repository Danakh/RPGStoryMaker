using System.Text;
using Rpg.AI;
using Rpg.Cli;
using Rpg.Cli.Commands;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

const string Usage = $"""
    Usage :
      rpg roll <expression> [--adv | --dis] [--seed N] [--count N]
          Lance des dés. Ex. : rpg roll 1d20+5 --adv ; rpg roll 4d6kh3 --count 6

      rpg content <type>
          Liste le contenu SRD : {ContentCommands.Kinds}.

      rpg character create [--seed N]          Création interactive d'un personnage
      rpg character list                       Liste les personnages
      rpg character show <nom>                 Affiche la fiche
      rpg character delete <nom>               Supprime le personnage
      rpg character condition <nom> add|remove <état>
      rpg character condition <nom> exhaustion <0-6>
      rpg character condition <nom> clear

      rpg check <nom> <compétence|caractéristique> [--dc N] [--adv | --dis] [--sight] [--hearing] [--seed N]
          Test de caractéristique. Ex. : rpg check Thorin discrétion --dc 15
      rpg save <nom> <caractéristique> [--dc N] [--against <état>] [--adv | --dis] [--seed N]
          Jet de sauvegarde. Ex. : rpg save Thorin CON --dc 12 --against empoisonné

      rpg llm presets
      rpg llm ping [options LLM]
      rpg llm chat "<message>" [--system "<prompt>"] [--stream] [options LLM]

    Options LLM :
      --preset <id>      ollama (défaut), lmstudio, llamacpp, openrouter, openai
      --url <url>        URL de base de l'API compatible OpenAI (remplace le preset)
      --model <id>       Modèle (ou variable RPG_LLM_MODEL) ; par défaut le premier du serveur
      --key <clé>        Clé d'API (ou variable RPG_LLM_API_KEY)
      --timeout <s>      Délai max en secondes (défaut 300)

    Personnages : dossier --saves <dossier>, ou variable RPG_SAVES_DIR, sinon ./saves
    """;

var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "adv", "dis", "stream", "help", "sight", "hearing" };

try
{
    var cli = new CliArgs(args, flags);
    if (cli.HasFlag("help") || cli.Positional.Count == 0)
    {
        Console.WriteLine(Usage);
        return 0;
    }

    return (cli.Positional[0].ToLowerInvariant(), cli.Positional.ElementAtOrDefault(1)?.ToLowerInvariant()) switch
    {
        ("roll", _) => DiceCommands.Roll(cli),
        ("content", _) => ContentCommands.List(cli),
        ("character", "create") => CharacterCommands.Create(cli),
        ("character", "list") => CharacterCommands.List(cli),
        ("character", "show") => CharacterCommands.Show(cli),
        ("character", "delete") => CharacterCommands.Delete(cli),
        ("character", "condition") => CharacterCommands.Condition(cli),
        ("check", _) => CharacterCommands.Check(cli),
        ("save", _) => CharacterCommands.Save(cli),
        ("llm", "presets") => LlmCommands.ListPresets(),
        ("llm", "ping") => await LlmCommands.PingAsync(cli),
        ("llm", "chat") => await LlmCommands.ChatAsync(cli),
        _ => Fail($"Commande inconnue : {string.Join(' ', cli.Positional)}\n\n{Usage}"),
    };
}
catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException or LlmException or KeyNotFoundException)
{
    return Fail(ex.Message);
}

static int Fail(string message)
{
    Console.Error.WriteLine($"Erreur : {message}");
    return 1;
}
