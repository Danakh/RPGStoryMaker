# Système de règles : SRD 5.2.1

Identifiant : `srd-5.2.1` — règles de la cinquième édition (version 2024), compatibles 5E, en anglais et dans la traduction française officielle.

## Contenu de ce dossier

| Chemin | Rôle |
|---|---|
| `docs/SRD_CC_v5.2.1.pdf` | Document de référence anglais (source des termes et valeurs anglais) |
| `docs/FR_SRD_CC_v5.2.1.pdf` | « Document de Référence du Système 5.2.1 », traduction française officielle (source des termes français) |
| `src/Rpg.Systems.Srd521` | Règles (caractéristiques, tests d20, états, personnages, effets `Grant`), terminologie officielle (`Text/RulesText`), contenu JSON bilingue (`Content/Data`) et son chargeur / validateur, `Srd521System` (implémentation de `IRuleSystem`) |
| `src/Rpg.Systems.Srd521/Combat` | Combat en zones (contact / proche / loin) : `Fight` (initiative, actions, attaques, dégâts, mort, attaques d'Opportunité, bottes d'arme), `CombatTactics` (tactique heuristique déterministe des monstres et mode automatique du PJ), `EncounterDifficulty` (budget de PX), `Encounters` (recherche de monstres), `FightCommands` (commandes et affichage partagés par le CLI et la partie) |
| `src/Rpg.Systems.Srd521/Game` | Part du SRD dans la boucle du MJ : actions `request_check`, `request_save`, `give_item`, `take_item`, `give_money`, `take_money`, `award_xp`, `start_combat` et consignes de règles du MJ (`Srd521GameRules`), personnage en partie (`Srd521PlayerCharacter`), combat en partie (`Srd521Encounter`) |
| `src/Rpg.Systems.Srd521.Cli` | Module du CLI `rpg` : `content`, `character …`, `check`, `save`, `combat` (`Srd521CliModule`) ; fournit aussi les règles de partie à `rpg play` |
| `scenarios/` | Parties scriptées jouables sans modèle (`rpg play new <perso> --llm mock --script systems/Srd521/scenarios/cave-fr.json --seed 1` ; combat : `embuscade-fr.json --seed 2` ; aventure écrite : `sanctuaire-fr.json --seed 4`), aussi utilisées par les tests |
| `src/Rpg.Systems.Srd521/Content/Adventures/` | Aventures écrites (JSON bilingue, format générique `Rpg.Game.Adventures.Adventure`) : « Le sanctuaire du Gué-aux-Saules » (`willowford-shrine`, niveau 1, 5 scènes) |
| `tests/` | Tests des règles, du contenu, de la terminologie officielle et du module CLI |

Les sauvegardes de ce système sont rangées dans `<saves>/srd-5.2.1/` : `characters/` (personnages) et `games/` (parties, chacune avec sa propre copie du personnage).

## Chercher un terme dans les PDF

```bash
pdftotext -raw -enc UTF-8 docs/FR_SRD_CC_v5.2.1.pdf fr.txt
grep -n "Intuition" fr.txt
```

## Licence

Cette œuvre inclut du matériel issu du System Reference Document 5.2.1 (« SRD 5.2.1 ») de Wizards of the Coast LLC, disponible à l’adresse https://www.dndbeyond.com/srd. Le SRD 5.2.1 est régi par la Licence Creative Commons Attribution 4.0 International, disponible à l’adresse https://creativecommons.org/licenses/by/4.0/legalcode.

This work includes material from the System Reference Document 5.2.1 (“SRD 5.2.1”) by Wizards of the Coast LLC, available at https://www.dndbeyond.com/srd. The SRD 5.2.1 is licensed under the Creative Commons Attribution 4.0 International License, available at https://creativecommons.org/licenses/by/4.0/legalcode.
