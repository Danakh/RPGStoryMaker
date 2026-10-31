using System.Text;
using Rpg.Cli;
using Rpg.Cli.Commands;
using Rpg.Localization;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

const string UsageFr = $"""
    Usage :
      rpg roll <expression> [--adv | --dis] [--seed N] [--count N]
          Lance des dés. Ex. : rpg roll 1d20+5 --adv ; rpg roll 4d6kh3 --count 6

      rpg content <type>
          Liste le contenu du SRD : {ContentCommands.Kinds}.

      rpg character create [--seed N]          Création interactive d’un personnage
      rpg character list                       Liste les personnages
      rpg character show <nom>                 Affiche la fiche
      rpg character delete <nom>               Supprime le personnage
      rpg character condition <nom> add|remove <état>
      rpg character condition <nom> exhaustion <0-6>
      rpg character condition <nom> clear

      rpg check <nom> <compétence|caractéristique> [--dc N] [--adv | --dis] [--sight] [--hearing] [--seed N]
          Test de caractéristique. Ex. : rpg check Thorin discrétion --dc 15
      rpg save <nom> <caractéristique> [--dc N] [--against <état>] [--adv | --dis] [--seed N]
          Jet de sauvegarde. Ex. : rpg save Thorin Con --dc 12 --against empoisonné

      rpg llm presets
      rpg llm ping [options LLM]
      rpg llm chat "<message>" [--system "<prompt>"] [--stream] [options LLM]

    Options LLM :
      --preset <id>      ollama (défaut), lmstudio, llamacpp, openrouter, openai
      --url <url>        URL de base de l’API compatible OpenAI (remplace le preset)
      --model <id>       Modèle (ou variable RPG_LLM_MODEL) ; par défaut le premier du serveur
      --key <clé>        Clé d’API (ou variable RPG_LLM_API_KEY)
      --timeout <s>      Délai max en secondes (défaut 300)

    Options générales :
      --lang fr|en       Langue (ou variable RPG_LANG ; défaut fr). Les termes de jeu peuvent être saisis dans les deux langues.
      --saves <dossier>  Dossier des personnages (ou variable RPG_SAVES_DIR ; défaut ./saves)
    """;

const string UsageEn = $"""
    Usage:
      rpg roll <expression> [--adv | --dis] [--seed N] [--count N]
          Roll dice. E.g.: rpg roll 1d20+5 --adv; rpg roll 4d6kh3 --count 6

      rpg content <type>
          List SRD content: {ContentCommands.Kinds}.

      rpg character create [--seed N]          Interactive character creation
      rpg character list                       List characters
      rpg character show <name>                Show the character sheet
      rpg character delete <name>              Delete the character
      rpg character condition <name> add|remove <condition>
      rpg character condition <name> exhaustion <0-6>
      rpg character condition <name> clear

      rpg check <name> <skill|ability> [--dc N] [--adv | --dis] [--sight] [--hearing] [--seed N]
          Ability check. E.g.: rpg check Thorin stealth --dc 15
      rpg save <name> <ability> [--dc N] [--against <condition>] [--adv | --dis] [--seed N]
          Saving throw. E.g.: rpg save Thorin Con --dc 12 --against poisoned

      rpg llm presets
      rpg llm ping [LLM options]
      rpg llm chat "<message>" [--system "<prompt>"] [--stream] [LLM options]

    LLM options:
      --preset <id>      ollama (default), lmstudio, llamacpp, openrouter, openai
      --url <url>        Base URL of the OpenAI-compatible API (overrides the preset)
      --model <id>       Model (or RPG_LLM_MODEL); defaults to the server's first model
      --key <key>        API key (or RPG_LLM_API_KEY)
      --timeout <s>      Timeout in seconds (default 300)

    General options:
      --lang fr|en       Language (or RPG_LANG; default fr). Game terms can be typed in either language.
      --saves <dir>      Characters directory (or RPG_SAVES_DIR; default ./saves)
    """;

var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "adv", "dis", "stream", "help", "sight", "hearing" };
var language = Languages.Default;

try
{
    var cli = new CliArgs(args, flags);
    language = CliOptions.Language(cli);
    var usage = language.Pick(UsageFr, UsageEn);
    if (cli.HasFlag("help") || cli.Positional.Count == 0)
    {
        Console.WriteLine(usage);
        return 0;
    }

    return (cli.Positional[0].ToLowerInvariant(), cli.Positional.ElementAtOrDefault(1)?.ToLowerInvariant()) switch
    {
        ("roll", _) => DiceCommands.Roll(cli, language),
        ("content", _) => ContentCommands.List(cli, language),
        ("character", "create") => CharacterCommands.Create(cli, language),
        ("character", "list") => CharacterCommands.List(cli, language),
        ("character", "show") => CharacterCommands.Show(cli, language),
        ("character", "delete") => CharacterCommands.Delete(cli, language),
        ("character", "condition") => CharacterCommands.Condition(cli, language),
        ("check", _) => CharacterCommands.Check(cli, language),
        ("save", _) => CharacterCommands.Save(cli, language),
        ("llm", "presets") => LlmCommands.ListPresets(language),
        ("llm", "ping") => await LlmCommands.PingAsync(cli, language),
        ("llm", "chat") => await LlmCommands.ChatAsync(cli, language),
        _ => Fail(language.Pick("Commande inconnue : ", "Unknown command: ") + string.Join(' ', cli.Positional) + "\n\n" + usage),
    };
}
catch (LocalizedException ex)
{
    return Fail(ex.Text[language]);
}

int Fail(string message)
{
    Console.Error.WriteLine(language.Pick("Erreur : ", "Error: ") + message);
    return 1;
}
