# Systèmes de règles

Le jeu est conçu pour accueillir plusieurs systèmes de règles. Le cœur (`src/`) ne connaît aucun système en particulier : chaque système vit entièrement dans son dossier `systems/<Nom>/` (règles, contenu, terminologie, documents de référence, licence, module CLI, tests) et se branche sur le cœur par quelques interfaces.

Système disponible : [`systems/Srd521`](../systems/Srd521/README.md) — SRD 5.2.1, identifiant `srd-5.2.1` (système par défaut).

## Ce qui est générique (cœur) / ce qui appartient au système

| Générique (`src/`) | Propre au système (`systems/<Nom>/`) |
|---|---|
| Dés, hasard seedable (`Rpg.Core.Dice`) | Caractéristiques, compétences, tests, états, combat, sorts |
| Localisation (`Rpg.Localization`) | Terminologie officielle et unités du système, dans chaque langue |
| Abstraction `IRuleSystem`, `RuleSystemRegistry` (`Rpg.Core.Systems`) | Implémentation de `IRuleSystem` (identité, description, attribution, documents) |
| LLM (`Rpg.AI`), serveur, web, CLI | Contenu (JSON), fiches de personnage, module CLI (`ICliModule`) |

Des tests (`tests/Rpg.Core.Tests/Systems/IsolationTests.cs`) vérifient qu'aucun projet générique ne référence un système ; seules les applications (`Rpg.Cli`, `Rpg.Server`) les référencent, pour les embarquer.

## Contrats actuels

- **`IRuleSystem`** (`src/Rpg.Core/Systems`) : `Id` stable (stocké dans les sauvegardes, à ne jamais changer), `Name`, `Description`, `Attribution` (mention de licence obligatoire, affichée par le web et `rpg systems`), `Documents` (PDF de référence par langue), `Initialize()` (charge et valide le contenu au démarrage).
- **`IGameRules`** et **`IPlayerCharacter`** (`src/Rpg.Game/Rules`) : la part du système dans la boucle du MJ. `IGameRules` fournit le nom donné au MJ, ses consignes de règles (`GmGuidelines`, dans chaque langue) un rappel court ajouté en fin de conversation (`GmReminder`, facultatif), des champs obligatoires de la réponse du MJ (`Decisions(language)` → `GmDecision` : valeurs imposées par le schéma JSON, chacune traduite en action par le moteur ; ex. SRD : `rest`), les actions propres au système (`Actions(language)` : paramètres décrits par un schéma JSON, énumérations avec les termes officiels de la langue de la partie) et recharge le personnage d'une sauvegarde. `IPlayerCharacter` décrit le personnage pour le MJ, valide et applique les actions du système, et résout les jets que le joueur a confirmés. Le moteur générique (`GameEngine`) gère le reste : conversation, monde, scènes, résumés, journal.
- **`IEncounter`** (`src/Rpg.Game/Rules`) : une séquence mécanique du système (un combat) lancée par une action du MJ qui renvoie `GmEncounterRequired` ; `IPlayerCharacter.StartEncounter` / `LoadEncounter` la créent ou la restaurent (méthodes par défaut : « pas de rencontre » pour les systèmes qui n'en ont pas). Pendant la rencontre, les saisies du joueur sont des commandes (`GameEngine.ActAsync`) traitées sans le MJ ; à la fin, son compte rendu (`Report`) est envoyé au MJ qui raconte l'issue. Son état est sauvegardé avec la partie (`GameSession.Encounter`).
- **Aventures écrites** (`src/Rpg.Game/Adventures`) : format générique `Adventure` (accroche, contexte secret, quête, PNJ, graphe de scènes avec objectif, notes, lieu, indices, rencontres, récompenses et suites ; tous les textes en français et en anglais), suivi par le MJ grâce à des champs obligatoires de sa réponse (`scene`, `check`, `fight`). Le système fournit ses aventures (`IGameRules.Adventures`, contenu embarqué validé au chargement) et interprète leurs adversaires : `ValidateFoe` (créature et distance connues), `DescribeFoe` (nom, force et paramètres de son action de combat, pour le prompt du MJ) et `FoeAction` (l'action qui lance le combat, quand le MJ choisit un combat prévu). Les tests prévus portent l'action de jet du système (`roll`, ex. `request_check`).
- **`ICliModule`** (`src/Rpg.Cli.Abstractions`) : commandes du système dans le CLI `rpg`, ses règles de partie (`GameRules`, null si le système n'est pas encore jouable) et le chargement d'un personnage sauvegardé pour `rpg play new` (`LoadCharacter`). Le CLI traite lui-même les commandes génériques (`systems`, `roll`, `llm`) et confie les autres au module du système choisi (`--system <id>` ou `RPG_SYSTEM`). Chaque système dispose de son propre dossier de sauvegarde `<saves>/<id>/`. Un système ne lit ni n'écrit jamais de fichier lui-même : ses personnages (`IGameRules.Characters(IDocumentStore)`) passent par le `IDocumentStore` que l'application lui donne (`Rpg.Game.Storage` ; fichiers aujourd'hui, base de données plus tard), ce qu'un test d'architecture vérifie.

Ces contrats sont volontairement minimaux et grandiront avec les fonctionnalités génériques qui en ont besoin : écrans web de création de personnage (phase 4)… Chaque fonctionnalité générique définit l'interface dont elle a besoin dans le cœur ; chaque système l'implémente à sa manière.

## Ajouter un système

1. Créer `systems/<Nom>/` avec `docs/` (documents de référence, versionnés), `README.md` (identifiant, contenu, licence), `src/Rpg.Systems.<Nom>/` et `tests/`.
2. Implémenter `IRuleSystem` (identifiant unique, attribution exacte exigée par la licence, documents dans chaque langue supportée).
3. Respecter les règles de localisation : tout texte visible existe en français et en anglais, avec la terminologie officielle des documents du système.
4. Pour le CLI : créer `Rpg.Systems.<Nom>.Cli` implémentant `ICliModule`.
5. Pour jouer avec le MJ : implémenter `IGameRules` et `IPlayerCharacter`, et les exposer par `ICliModule.GameRules` / `LoadCharacter`. Fournir un scénario scripté (`systems/<Nom>/scenarios/`) et un test qui le joue de bout en bout. Facultatif : des aventures écrites (`IGameRules.Adventures`, `ValidateFoe`, `DescribeFoe`), des mondes et des campagnes (`IGameRules.Worlds` / `Campaigns`, contenu bilingue embarqué ; les PNJ d'un monde peuvent porter une créature du système, vérifiée par `ValidateFoe`).
6. Enregistrer le système dans les applications : `Rpg.Cli/Program.cs` (registre + module) et `Rpg.Server/Program.cs` (registre), et référencer ses projets dans leurs `.csproj`.
7. Ajouter les projets à `Rpg.slnx` dans un dossier de solution `/systems/<Nom>/`.
