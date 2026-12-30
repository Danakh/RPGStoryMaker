# Rule systems

The game is designed to host several rule systems. The core (`src/`) knows no particular system: each system lives entirely in its folder `systems/<Name>/` (rules, content, terminology, reference documents, license, CLI module, tests) and plugs into the core through a few interfaces.

Available system: [`systems/Srd521`](../systems/Srd521/README.md) — SRD 5.2.1, id `srd-5.2.1` (default system).

[`systems/Lih99`](../systems/Lih99/README.md) — classic isekai, original: a first playable slice, a smaller example than the SRD of what a system must provide.

A way of playing that only some systems have (LIH99's fights in formation, the SRD's tactical combat on a map) is a **per-system game option**: a `GameOptions` entry marked `PerSystem`, listed by the system in `IGameRules.OwnOptions` and read in `IPartyRules.Configure`. It is offered in that system's games only. A system that plays on a map builds on `src/Rpg.Tactics` and fills `EncounterView.Map`: the web draws it as it is.

## What is generic (core) / what belongs to the system

| Generic (`src/`) | Specific to the system (`systems/<Name>/`) |
|---|---|
| Dice, seedable randomness (`Rpg.Core.Dice`) | Abilities, skills, tests, conditions, combat, spells |
| Localization (`Rpg.Localization`) | Official terminology and units of the system, in each language |
| `IRuleSystem` abstraction, `RuleSystemRegistry` (`Rpg.Core.Systems`) | Implementation of `IRuleSystem` (identity, description, attribution, documents) |
| LLM (`Rpg.AI`), server, web, CLI | Content (JSON), character sheets, CLI module (`ICliModule`) |

Tests (`tests/Rpg.Core.Tests/Systems/IsolationTests.cs`) check that no generic project references a system, and that no system uses another; only the applications (`Rpg.Cli`, `Rpg.Server`, `Rpg.Local`, `Rpg.Web.Demo`) may reference them, to ship them.

## Current contracts

- **`IRuleSystem`** (`src/Rpg.Core/Systems`): a stable `Id` (stored in saves, never to be changed), `Name`, `Description`, `Attribution` (license statement, empty for content under Soroto's own license, shown by the web and `rpg systems`), `ContentWarning` (optional: harsh themes to know of before choosing the system, a ⚠ beside its name in the web), `Documents` (reference PDFs per language), `Initialize()` (loads and validates the content at startup).
- **`IGameRules`** and **`IPlayerCharacter`** (`src/Rpg.Game/Rules`): the system's part in the GM loop. `IGameRules` provides the name given to the GM, its rules instructions (`GmGuidelines`, in each language), a short reminder added at the end of the conversation (`GmReminder`, optional), required fields of the GM's answer (`Decisions(language)` → `GmDecision`: values imposed by the JSON schema, each turned into an action by the engine; e.g. SRD: `rest`), the system's own actions (`Actions(language)`: parameters described by a JSON schema, enumerations with the official terms of the game's language) and reloads the character from a save. `IPlayerCharacter` describes the character to the GM, validates and applies the system's actions, and resolves the rolls the player confirmed. The generic engine (`GameEngine`) handles the rest: conversation, world, scenes, summaries, log.
- **`IEncounter`** (`src/Rpg.Game/Rules`): a mechanical sequence of the system (a fight) started by a GM action that returns `GmEncounterRequired`; `IPlayerCharacter.StartEncounter` / `LoadEncounter` create or restore it (default methods: "no encounter" for systems without one). During the encounter, the player's inputs are commands (`GameEngine.ActAsync`) handled without the GM; at the end, its report (`Report`) is sent to the GM, who narrates the outcome. Its state is saved with the game (`GameSession.Encounter`).
- **Written adventures** (`src/Rpg.Game/Adventures`): generic `Adventure` format (hook, secret background, quest, NPCs, graph of scenes with goal, notes, place, clues, encounters, rewards and follow-ups; every text in French and English), followed by the GM through required fields of its answer (`scene`, `check`, `fight`). The system provides its adventures (`IGameRules.Adventures`, embedded content validated at load) and interprets their foes: `ValidateFoe` (known creature and distance), `DescribeFoe` (name, strength and parameters of its combat action, for the GM's prompt) and `FoeAction` (the action that starts the fight, when the GM chooses a planned fight). Planned checks carry the system's roll action (`roll`, e.g. `request_check`).
- **`ICliModule`** (`src/Rpg.Cli.Abstractions`): the system's commands in the `rpg` CLI, its game rules (`GameRules`, null if the system is not playable yet); `rpg play new` loads a saved character from them (`LoadCharacter`, by default through `IGameRules.Characters`). The CLI handles the generic commands itself (`systems`, `roll`, `llm`) and hands the others to the chosen system's module (`--system <id>` or `RPG_SYSTEM`). Each system has its own space in the saves database (`<saves>/saves.db`, space `<id>`) and its own folder `<saves>/<id>/` for files (reports, bench runs). A system never reads or writes a file itself: its characters (`IGameRules.Characters(IDocumentStore)`) go through the `IDocumentStore` the application gives it (`Rpg.Game.Storage`; a SQLite database, `Rpg.Storage`), which an architecture test checks.
- **Generic quests** (`IQuestRules`, `src/Rpg.Game/Quests`, optional through `IGameRules.Quests`): the system's quest frames and the values only its rules give (DCs, foes sized to the party, rewards); places, people, drawing and validation are the core's (`QuestFiller`). `IQuestRules.Tailored` (`ITailoredQuestRules`, optional): the skills, checks and foes the author model may pick when it writes a quest for one game; its values then also need `grants.goal` and `grants.way`, the bounty's XP without its money, for a goal the player sets themselves.
- **Pictures** (`IGameRules.Pictures`, optional): the creatures and the named characters of the content. Prompts in `systems/<Name>/pictures/prompts.json` (embedded as `Rpg.Systems.<Name>.Pictures.json`, read by `ShippedPictures.Load`), pictures in the project's `wwwroot/portraits` (the project uses `Microsoft.NET.Sdk.Razor` for these static files), drawn by `python tools/pictures.py <Name>`; the views of a fight fill `Picture`. The ready-made characters' portraits (`characters` in the prompts) are embedded instead (`Characters/Portraits/<name>.jpg`, `GeneratedImage.Embedded`) and given by `ICharacterStore.ShippedPortrait`, required by the contract tests.
- **States of the hero** (`IGameRules.HeroStates`, `IPartyRules.HeroStates`, optional): what the rules make of the hero that the world would react to (LIH99: an outlaw). Campaigns read them as conditions and tie effects to them (`stateRules`).

These contracts are deliberately minimal and will grow with the generic features that need them. Each generic feature defines the interface it needs in the core; each system implements it its own way.

## Shared building blocks

The contracts say what a system must answer; these classes of the core do the part that does not depend on the rules. A system calls them with what is its own (its sheet, its terms, its numbers) and never rewrites them.

| Need | Block |
|---|---|
| Comparing names, cutting a text into words | `TextKeys.Same`, `TextKeys.Words` (`Rpg.Localization`) |
| Embedded adventures, worlds, campaigns, checked at load | `EmbeddedContent` (`Rpg.Game/Settings`) |
| Saved characters: list, find, save, delete, new id, pregenerated ones read-only | `SheetRepository<TSheet>` (`Rpg.Game/Storage`) |
| Creation and level choices replayed from their answers | `CreationReplay<TSheet>` (`Rpg.Game/Rules`) |
| The hero's origin: native, reincarnated, transported, summoned | `HeroOrigin.Ask` (`Rpg.Game/Rules`), returned by `IPlayerCharacter.Origin` |
| Names, places of arrival and summoners proposed at creation | `CreationSuggestions` (`Rpg.Game/Rules`) |
| Names of the actions the engine's texts mention | `GmActionNames` |
| Glossary terms a text names, as links to their articles | `CompendiumIndex` (`Rpg.Game/Rules`; the system gives its terms, without the ordinary words nor what the player must not learn) |
| A foe that is an NPC, the difficulty option | `FoeGroups` |
| A rest the player announced and the GM forgot, or a night taken as a break | `RestIntent` (reads the kinds of the player's intents that `IPartyRules.MissedIntent` receives, never the words, and who acts in `GmIntent.By`; the system words the remark and says what a break gives back) |
| An advance paid on a quest's reward, taken off the final payment | `ITradeRules.MoneyGained` and `Payment` (`QuestAdvance`) |
| XP given twice after a fight; XP or money given as an item | `FightExperienceGuard`, `NotAnItem` |
| A count written in an item's name ("Ration (3 jours)" = 3 Rations) | `CountedName` (`Rpg.Game/Rules`; the system says which names its catalog knows) |
| The `combat` command of the CLI | `ConsoleFight` (`Rpg.Cli.Abstractions`) |

**A mistake of the models, or a bug, found in one system is a question for all of them**: put the fix in a shared block and its test in `tests/Rpg.RuleSystem.Contract`. Each system's tests hold a class deriving from `RuleSystemContract`, which runs the same expectations on it; a new system that forgets one fails there.

## Adding a system

1. Create `systems/<Name>/` with `docs/` (reference documents, versioned), `README.md` (id, contents, license), `src/Rpg.Systems.<Name>/` and `tests/`.
2. Implement `IRuleSystem` (unique id, exact attribution required by the license, documents in each supported language).
3. Follow the localization rules: every visible text exists in English and French, with the official terminology of the system's documents.
4. For the CLI: create `Rpg.Systems.<Name>.Cli` implementing `ICliModule`.
5. To play with the GM: implement `IGameRules` and `IPlayerCharacter`, and expose them through `ICliModule.GameRules`. Provide a scripted scenario (`systems/<Name>/scenarios/`) and a test that plays it end to end. Optional: written adventures (`IGameRules.Adventures`, `ValidateFoe`, `DescribeFoe`), worlds and campaigns (`IGameRules.Worlds` / `Campaigns`, embedded bilingual content; a world's NPCs may carry a creature of the system, checked by `ValidateFoe`; a place may carry the system's own data, `"rules"`, checked by `ValidatePlace` and told to `IPartyRules.Survey`).
   In the system's tests, derive `RuleSystemContract` (`tests/Rpg.RuleSystem.Contract`): it needs the rules, a character and the rest action.
6. Register the system in the applications, and reference its projects in their `.csproj`: `Rpg.Cli/Program.cs` (registry + module), `Rpg.Server/ServerApplication.cs` (registry + `IGameRules`; the downloaded Soroto runs this server) and `Rpg.Web.Demo/Program.cs` (the page; add it to `PageSystemsTests` too).
7. Add the projects to `Rpg.slnx` in a solution folder `/systems/<Name>/`.
