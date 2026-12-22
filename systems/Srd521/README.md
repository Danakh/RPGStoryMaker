# Rule system: SRD 5.2.1

Id: `srd-5.2.1` — fifth edition rules (2024 version), 5E compatible, in English and in the official French translation.

## Contents of this folder

| Path | Role |
|---|---|
| `docs/SRD_CC_v5.2.1.pdf` | English reference document (source of the English terms and values) |
| `docs/FR_SRD_CC_v5.2.1.pdf` | « Document de Référence du Système 5.2.1 », official French translation (source of the French terms) |
| `docs/COVERAGE.md` | What the engine does not play, or plays more simply than the document |
| `src/Rpg.Systems.Srd521` | Rules (abilities, d20 tests, conditions, characters, `Grant` effects), official terminology (`Text/RulesText`), bilingual JSON content (`Content/Data`) and its loader / validator, `Srd521System` (implementation of `IRuleSystem`) |
| `src/Rpg.Systems.Srd521/Combat` | Zone combat (melee / near / far): `Fight` (initiative, actions, attacks, damage, death, Opportunity Attacks, Weapon Mastery), `CombatTactics` (deterministic heuristic tactics of monsters and the PC's automatic mode), `EncounterDifficulty` (XP budget), `Encounters` (monster search), `FightCommands` (commands and display shared by the CLI and the game) |
| `src/Rpg.Systems.Srd521/Game` | The SRD's part in the GM loop: actions `request_check`, `request_save`, `give_item`, `take_item`, `give_money`, `take_money`, `award_xp`, `start_combat` and the GM's rules instructions (`Srd521GameRules`), character in a game (`Srd521PlayerCharacter`), combat in a game (`Srd521Encounter`) |
| `src/Rpg.Systems.Srd521.Cli` | Module of the `rpg` CLI: `content`, `character …`, `check`, `save`, `combat` (`Srd521CliModule`); also provides the game rules to `rpg play` |
| `scenarios/` | Scripted games playable without a model (`rpg play new <character> --llm mock --script systems/Srd521/scenarios/cave-fr.json --seed 1`; combat: `embuscade-fr.json --seed 2`; written adventure: `sanctuaire-fr.json --seed 4`), also used by the tests |
| `src/Rpg.Systems.Srd521/Content/Adventures/` | Written adventures (bilingual JSON, generic format `Rpg.Game.Adventures.Adventure`), beside the `Worlds/` and `Campaigns/` that use them |
| `tests/` | Tests of the rules, the content, the official terminology and the CLI module |

The saves of this system (characters, games with their own copy of the character) are in the space `srd-5.2.1` of the saves database (`<saves>/saves.db`); files (reports, bench runs) go to `<saves>/srd-5.2.1/`.

## Finding a term in the PDFs

```bash
pdftotext -raw -enc UTF-8 docs/FR_SRD_CC_v5.2.1.pdf fr.txt
grep -n "Intuition" fr.txt
```

## License

This work includes material from the System Reference Document 5.2.1 (“SRD 5.2.1”) by Wizards of the Coast LLC, available at https://www.dndbeyond.com/srd. The SRD 5.2.1 is licensed under the Creative Commons Attribution 4.0 International License, available at https://creativecommons.org/licenses/by/4.0/legalcode.

Cette œuvre inclut du matériel issu du System Reference Document 5.2.1 (« SRD 5.2.1 ») de Wizards of the Coast LLC, disponible à l’adresse https://www.dndbeyond.com/srd. Le SRD 5.2.1 est régi par la Licence Creative Commons Attribution 4.0 International, disponible à l’adresse https://creativecommons.org/licenses/by/4.0/legalcode.
