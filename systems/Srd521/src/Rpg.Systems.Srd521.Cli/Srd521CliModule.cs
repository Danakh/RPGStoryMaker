using Rpg.Systems.Srd521.Characters;
using Rpg.Cli.Abstractions;
using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Game;
using Rpg.Localization;
using Rpg.Systems.Srd521.Cli.Commands;

namespace Rpg.Systems.Srd521.Cli;

/// <summary>SRD 5.2.1 commands of the <c>rpg</c> CLI: content listing, characters, checks, saving throws and combat.</summary>
public sealed class Srd521CliModule : ICliModule
{
    public string SystemId => Srd521System.SystemId;

    public IReadOnlySet<string> Flags { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "sight", "hearing", "auto", "save", "log", "allies", "scene-light" };

    public string Usage(Language language) => language.Pick(
        $"""
          rpg content <type>
              Liste le contenu du SRD : {ContentCommands.Kinds}.

          rpg character create [--seed N]          Création interactive d’un personnage
          rpg character list                       Liste les personnages
          rpg character show <nom>                 Affiche la fiche
          rpg character delete <nom>               Supprime le personnage
          rpg character raise <nom> --level <n>    Enregistre une copie du personnage au niveau n [--name <nom>]
          rpg character condition <nom> add|remove <état>
          rpg character condition <nom> exhaustion <0-6>
          rpg character condition <nom> clear

          rpg check <nom> <compétence|caractéristique> [--dc N] [--adv | --dis] [--sight] [--hearing] [--seed N]
              Test de caractéristique. Ex. : rpg check Thorin discrétion --dc 15
          rpg save <nom> <caractéristique> [--dc N] [--against <état>] [--adv | --dis] [--seed N]
              Jet de sauvegarde. Ex. : rpg save Thorin Con --dc 12 --against empoisonné
          rpg rest <nom> court|long [--dice N] [--seed N]
              Repos court (dés de vie dépensés tant que des PV manquent, au plus N) ou long ; enregistré sur la fiche.

          rpg combat <nom> --monsters "<n> <monstre>[:distance], …" [--distance contact|proche|loin] [--light vive|soleil|faible|ténèbres] [--sous-leau] [--auto] [--save] [--seed N]
              Combat contre des monstres du SRD (rpg content monsters), joué tour par tour ou automatiquement (--auto).
              Ex. : rpg combat Thorin --monsters "2 goblin-warrior, wolf:loin" --seed 1
              --save enregistre PV, états, utilisations et PX (victoire) sur la fiche.

          rpg simulate <aventure|all> [--classes guerrier,magicien|all] [--characters Thorin,Pip] [--level N] [--seeds N] [--seed N] [--companions auto|Mira,Pip:fighter] [--allies] [--scene-light] [--log]
              Équilibre : les combats prévus d'une aventure joués automatiquement (200 fois par défaut) par chaque classe,
              avec son personnage prétiré monté au niveau de l'aventure. Victoires, PV restants, morts ; --log : le déroulé des combats de la première graine. Sans modèle.
        """,
        $"""
          rpg content <type>
              List SRD content: {ContentCommands.Kinds}.

          rpg character create [--seed N]          Interactive character creation
          rpg character list                       List characters
          rpg character show <name>                Show the character sheet
          rpg character delete <name>              Delete the character
          rpg character raise <name> --level <n>   Save a copy of the character at level n [--name <name>]
          rpg character condition <name> add|remove <condition>
          rpg character condition <name> exhaustion <0-6>
          rpg character condition <name> clear

          rpg check <name> <skill|ability> [--dc N] [--adv | --dis] [--sight] [--hearing] [--seed N]
              Ability check. E.g.: rpg check Thorin stealth --dc 15
          rpg save <name> <ability> [--dc N] [--against <condition>] [--adv | --dis] [--seed N]
              Saving throw. E.g.: rpg save Thorin Con --dc 12 --against poisoned
          rpg rest <name> short|long [--dice N] [--seed N]
              Short Rest (Hit Point Dice spent while HP are missing, at most N) or Long Rest; stored on the sheet.

          rpg combat <name> --monsters "<n> <monster>[:distance], …" [--distance melee|near|far] [--light bright|sunlight|dim|darkness] [--underwater] [--lair] [--auto] [--save] [--seed N]
              Fight against SRD monsters (rpg content monsters), played turn by turn or automatically (--auto).
              E.g.: rpg combat Thorin --monsters "2 goblin-warrior, wolf:far" --seed 1
              --save stores HP, conditions, uses and XP (victory) on the sheet.

          rpg simulate <adventure|all> [--classes fighter,wizard|all] [--characters Thorin,Pip] [--level N] [--seeds N] [--seed N] [--companions auto|Mira,Pip:fighter] [--allies] [--scene-light] [--log]
              Balance: the planned fights of an adventure played automatically (200 times by default) by each class,
              with its pregenerated character raised to the adventure's level. Wins, HP left, deaths; --log: the fights of the first seed, line by line. No model.
        """);

    public IGameRules GameRules => Srd521GameRules.Instance;

    public IPlayerCharacter LoadCharacter(CliContext context, string nameOrId) =>
        Srd521GameRules.Instance.CreateCharacter(new CharacterRepository(context.Store).Find(nameOrId));

    public Task<int?> RunAsync(CliContext context)
    {
        var args = context.Args.Positional;
        int? result = (args.ElementAtOrDefault(0)?.ToLowerInvariant(), args.ElementAtOrDefault(1)?.ToLowerInvariant()) switch
        {
            ("content", _) => ContentCommands.List(context),
            ("character", "create") => CharacterCommands.Create(context),
            ("character", "list") => CharacterCommands.List(context),
            ("character", "show") => CharacterCommands.Show(context),
            ("character", "delete") => CharacterCommands.Delete(context),
            ("character", "raise") => CharacterCommands.Raise(context),
            ("character", "condition") => CharacterCommands.Condition(context),
            ("rest", _) => CharacterCommands.Rest(context),
            ("check", _) => CharacterCommands.Check(context),
            ("save", _) => CharacterCommands.Save(context),
            ("combat", _) => CombatCommands.Run(context),
            ("simulate", _) => SimulateCommands.Run(context),
            _ => null,
        };
        return Task.FromResult(result);
    }
}
