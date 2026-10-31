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
- **`ICliModule`** (`src/Rpg.Cli.Abstractions`) : commandes du système dans le CLI `rpg`. Le CLI traite lui-même les commandes génériques (`systems`, `roll`, `llm`) et confie les autres au module du système choisi (`--system <id>` ou `RPG_SYSTEM`). Chaque système dispose de son propre dossier de sauvegarde `<saves>/<id>/`.

Ces contrats sont volontairement minimaux et grandiront avec les fonctionnalités génériques qui en ont besoin : catalogue d'outils et prompts du MJ (phase 2), combat (phase 3), écrans web de création de personnage (phase 4)… Chaque fonctionnalité générique définit l'interface dont elle a besoin dans le cœur ; chaque système l'implémente à sa manière.

## Ajouter un système

1. Créer `systems/<Nom>/` avec `docs/` (documents de référence, versionnés), `README.md` (identifiant, contenu, licence), `src/Rpg.Systems.<Nom>/` et `tests/`.
2. Implémenter `IRuleSystem` (identifiant unique, attribution exacte exigée par la licence, documents dans chaque langue supportée).
3. Respecter les règles de localisation : tout texte visible existe en français et en anglais, avec la terminologie officielle des documents du système.
4. Pour le CLI : créer `Rpg.Systems.<Nom>.Cli` implémentant `ICliModule`.
5. Enregistrer le système dans les applications : `Rpg.Cli/Program.cs` (registre + module) et `Rpg.Server/Program.cs` (registre), et référencer ses projets dans leurs `.csproj`.
6. Ajouter les projets à `Rpg.slnx` dans un dossier de solution `/systems/<Nom>/`.
