# Hitloaw system (`systems/Hitloaw`)

Loaded with the root `CLAUDE.md` when working in this folder. Rules: `docs/RULES.md`; wording: `docs/GLOSSARY.md` (authoritative); what is ours and what is undecided: `docs/OPEN_QUESTIONS.md`. Paths below are under `src/Rpg.Systems.Hitloaw/`.

## Constraints

- `docs/wiki_reference.jsonl` is gitignored: its text belongs to others. **No character, place, text or invented name of the reference work** in content: grep a new proper name in it before using it.
- `docs/SECRETS.md` is for the GM and the engine: secret jobs never appear in a list, a prompt or an error shown to the player. More generally the player is never told what unlocks a job or that one is unlocked; an altar answers or stays silent (`change_job`).
- Nobody in the world sees a level, an attribute or HP: `GmGuidelines` and `GmReminder` say so. Every character is an adult.

## Where things are

- `Content/Data/*.json` (species, fields, jobs, skills, items, monsters, cards), read and checked by `Definitions/Catalog.cs` at load; `Content/Worlds`, `Content/Adventures`, checked against the rules by the core's `EmbeddedContent`. A creature id is `<species>-<floor>` or `boss-<species>-<floor>`: its figures are computed (`MonsterStats`), never written. `band` gives a species its floors (`Catalog.Walks`: eleven, three more below, and level 1 outside a labyrinth).
- **A racial job** has `unlock.species`: its altar and `ValidateRecruit` refuse the others openly, since everyone knows it. Its other conditions stay secret like any.
- **Monster cards** (`cards.json`: powers by species, what each is fused with). An item with powers is not in items.json: its id describes it, `<item>+<species>[!]` (`!`: with a Kobold card), like `card-<species>` and `blank-card-<species>`; `Catalog.Item`/`FindItem` build it (`Derive`), so saves, shops and content use the id. A blank card's name never tells its species: go through `CharacterSheet.Find`/`FindCard`/`HeldBlankCard`, not the catalog, for what a character holds. Powers are read by `CharacterStats.Power(card, weapon)` (0, 1, or 2 with a Kobold card; never added up). `Game/HitloawSmithing.cs`: `identify_card`, `fuse_card`, `forge_item`. A failed fusion never says whether the slot or the power was missing.
- **The ruin orb** (fight command `orb N`) kills its user unless a sacrifice charm breaks: no text shown to the player or the GM says so beforehand (it is the native's way to the Mage job).
- **The terrain `labyrinth`** marks a labyrinth's places, in a player's own world too: standing there is a deed (`HitloawParty.Perceive`, from `Surroundings.Terrain`).
- `Characters/`: `CharacterSheet` = decisions and mutable state (missing HP and MP, not current ones), `CharacterStats` = everything derived, with the party's effects (pass the party's sheets); `CharacterBuilder` (native hero, recruits), `Pregenerated`.
- `Dice2d10.cs`: checks (`CheckRoll`), favorable/unfavorable (`RollBias`, any of both = normal).
- `Combat/`: `Fight` (rounds, attacks, chants, monsters) + `FightActions.cs` (hero's commands in both languages, `Finish`: XP, loot, deeds) + `Tactics` (companions and `auto`). `FightState` is saved as is; sheets follow after each command (`SaveMembers`), death only when the fight is over. **Write a deed or any state before `LoseHitPoints`**: the last blow ends the fight, which writes the sheets. What a kill counts for: `KillDeeds`. Damage to a member goes through `Endured` (Dragon Hide, cards, Plating, sacrifice charm). Double Grip: the second two-handed weapon is in the off-hand slot; `CharacterSheet.Settled` empties that hand when it no longer fits (job changed, item gone).
- **Exploration and hunting** (`Game/HitloawExploration.cs`, `explore_labyrinth` and `hunt`): tracks on the hero's sheet (`FloorTrack`), keyed by `Surroundings.Area` (the outermost labyrinth place: a floor's rooms share its track) and the floor. The engine draws the encounter, the GM starts it: which species lives on a floor is the world's. `Combat/Spoils.cs`: XP and loot, shared with fights.
- `Game/`: `HitloawGameRules` (+ `HitloawActions.cs`: the GM's actions and their reading), `HitloawCharacter` (validates and applies them), `HitloawParty` (rests, poison by the hour, shared XP, fights; the difficulty option changes the number of monsters, never a boss), `HitloawEncounter`, `HitloawTrade` (copper; a sale through the engine is a deed), `HitloawCharacterCreator`.
- **Monsters in a fight: 1 + ⌊log₂ floor⌋ at most, absolute** (`MonsterStats.MaximumInFight`; every monster of the fight, floor of the deepest). `ValidateFight` and `ValidateEncounter` refuse more; `WithinLimit` holds it when a fight starts (several actions, difficulty, survivors). `Fight` itself does not check: tests may go beyond.
- CLI (`src/Rpg.Systems.Hitloaw.Cli`): `HitloawCliModule`, `Simulation` (balance, also used by the tests).

## Not implemented yet

Floors 23 and more (area attacks, monsters that paralyze or petrify), equipment of Tier 3 and more, auctions, item box limits, heavy armor, people as opponents, followers in fights, the Epicurean, the guarded jobs of level 30 and more (Knight, Assassin…), advanced and secret jobs, the Oracle, the whole of part II (isekai: the core's `isekai` option only changes the story, the hero stays a native), slavery, Trust, duels, taxes, glossary pages.

## Tests

`tests/Rpg.Systems.Hitloaw.Tests`: `ContractTests` (what every system must do, `tests/Rpg.RuleSystem.Contract`), balance against the paper figures, every monster of every floor fought by every job, save and restore in the middle of a fight, every declared value of every action read back in both languages, the adventure walked through without a model.
