# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

Solo tabletop RPG supporting **several rule systems** (currently one: SRD 5.2.1, CC-BY-4.0): an LLM acts as game master, a deterministic C# rules engine arbitrates everything else. Web UI for play, CLI for testing. **Bilingual product, French and English**; code identifiers, comments and developer-facing messages (logs, content validation, programming errors) in English.

Roadmap, validated design decisions and phase checklist: **`docs/ROADMAP.md`** — keep its checkboxes up to date when completing work. Multi-system architecture and how to add a system: **`docs/RULE_SYSTEMS.md`**. The previous prototype (RPGStoryMaker) was replaced; it remains in git history (commit `e2c6e66`).

**Core rule — the engine arbitrates, the LLM narrates.** The LLM never computes game results or mutates state; it emits structured intents (JSON) that the engine validates and resolves. All randomness goes through `IRandomSource` so games are reproducible from a seed.

## Rule systems — isolation rules

- `src/` is the **generic core**: it must never reference a rule system. Only the applications `Rpg.Cli` and `Rpg.Server` reference systems, to ship and register them. Enforced by `tests/Rpg.Core.Tests/Systems/IsolationTests.cs`.
- Everything system-specific (rules, content, terminology, units, reference PDFs, license text, CLI commands, tests) lives in `systems/<Name>/`. The SRD 5.2.1 is in `systems/Srd521/` (id `srd-5.2.1`).
- A generic feature that needs system behavior (GM tools/prompts, combat, web character screens…) defines an interface in the core and each system implements it. Current contracts: `IRuleSystem` + `RuleSystemRegistry` (`Rpg.Core.Systems`), `IGameRules` + `IPlayerCharacter` (`Rpg.Game.Rules`), `ICliModule` (`Rpg.Cli.Abstractions`).
- System ids are stored in saves: never rename them. Saves are per system: `<saves>/<system id>/`.

## Localization rules (French / English)

- Each system's reference documents define its official terms. For the SRD: `systems/Srd521/docs/SRD_CC_v5.2.1.pdf` (English) and `systems/Srd521/docs/FR_SRD_CC_v5.2.1.pdf` (official French translation). **Always use the exact terms of each document** (e.g. Insight = « Intuition », Quarterstaff = « Bâton de combat », Weapon Mastery = « Bottes d’arme »). Extract text with `pdftotext -raw -enc UTF-8` to look terms up. SRD units follow each document: feet/pounds/GP in English, meters/kilograms/po in French (5 ft = 1,50 m, 1 lb = 0,5 kg).
- Libraries never return user-facing `string`s: they return `LocalizedText` (`Rpg.Localization`) and throw `LocalizedException`; only the presentation layer (CLI commands/formatters, server endpoints, web components) picks a `Language`. Build composite texts with `LocalizedText.Create(l => l.Pick(fr, en))`. `LocalizedText.ToString()` shows both languages on purpose — seeing "x | y" in output means a language was not chosen.
- Content JSON: every name/description/prompt is `{ "fr": "…", "en": "…" }`; a missing translation fails at load time.
- CLI: `--lang fr|en` or `RPG_LANG` (default fr). Server: `?lang=` then `Accept-Language`. Web: `UiLanguage` service + `LocalizedComponent` base class (`T(fr, en)`).

## Solution (`Rpg.slnx`, all net10.0)

| Project | Role |
|---|---|
| `src/Rpg.Localization` | `Language`, `LocalizedText`, `LocalizedException`, `TextKeys.Normalize`; no dependencies |
| `src/Rpg.Core` | Dice (`Dice/`), rule system abstraction (`Systems/`) |
| `src/Rpg.AI` | `ILlmProvider` abstraction, `OpenAiCompatibleProvider`, `ScriptedProvider`, `LlmPresets` |
| `src/Rpg.Game` | GM loop: `GameEngine`, `GameSession`, world state, scenes/chapters, event log, `GameRepository` (JSON files), `ScenarioScript`; contracts `IGameRules` / `IPlayerCharacter` |
| `src/Rpg.Contracts` | DTOs shared by server and web client (no logic) |
| `src/Rpg.Cli.Abstractions` | `CliArgs`, `CliOptions`, `ICliModule` (commands + `GameRules` + `LoadCharacter`), `CliContext` |
| `src/Rpg.Cli` | Console app `rpg`: generic commands (`systems`, `roll`, `llm`, `play`), dispatches the rest to the selected system's module |
| `src/Rpg.Server` | ASP.NET Core minimal API (`Endpoints.cs`), registers systems and their `IGameRules`, runs games (`GameHost`), hosts `Rpg.Web`; binds http://localhost:5000 |
| `src/Rpg.Web` | Blazor WebAssembly client, same origin as the API (no CORS): games list / new game (`/`), play (`/play/{system}/{id}`), tools (`/tools`: dice, LLM settings) |
| `systems/Srd521/src/Rpg.Systems.Srd521` | SRD 5.2.1 rules + content + `Srd521System` |
| `systems/Srd521/src/Rpg.Systems.Srd521.Cli` | SRD commands for the CLI (`Srd521CliModule`) |
| `tests/*`, `systems/*/tests/*` | xUnit; no test may require a running model. `tests/Rpg.Server.Tests`: API end to end (`WebApplicationFactory`, scripted `IGameMasterModels`, temporary saves) |

Planned (see roadmap): SQLite persistence, spells and class features (phase 5).

`Directory.Build.props` sets net10.0, nullable, implicit usings and **TreatWarningsAsErrors**.

## Commands

```powershell
dotnet build Rpg.slnx
dotnet test Rpg.slnx

# Web (API + client) on http://localhost:5000 — Development environment is required
# for static web assets when not published (the launch profile sets it)
dotnet run --project src/Rpg.Server

# CLI
dotnet run --project src/Rpg.Cli -- systems
dotnet run --project src/Rpg.Cli -- roll 1d20+5 --adv --seed 42
dotnet run --project src/Rpg.Cli -- character create            # interactive, saves to ./saves/srd-5.2.1/characters
dotnet run --project src/Rpg.Cli -- check Thorin discrétion --dc 15
dotnet run --project src/Rpg.Cli -- check Thorin stealth --dc 15 --lang en
dotnet run --project src/Rpg.Cli -- save Thorin Con --dc 12 --against empoisonné
dotnet run --project src/Rpg.Cli -- rest Thorin court --seed 2                 # or long; --dice N caps Hit Point Dice
dotnet run --project src/Rpg.Cli -- llm ping --preset lmstudio
dotnet run --project src/Rpg.Cli -- llm chat "Bonjour" --model qwen3:14b --stream --system-prompt "Tu es le MJ."

# Game with the GM (saves to ./saves/srd-5.2.1/games/<id>.json)
dotnet run --project src/Rpg.Cli -- play new Thorin --premise "Une auberge…" --preset lmstudio --model qwen3-14b
dotnet run --project src/Rpg.Cli -- play continue thorin --preset lmstudio [--summary-model qwen3-4b] [--no-highlights]
dotnet run --project src/Rpg.Cli -- play new Pip --llm mock --script systems/Srd521/scenarios/cave-fr.json --seed 1   # no model
dotnet run --project src/Rpg.Cli -- play new Pip --llm mock --script systems/Srd521/scenarios/embuscade-fr.json --seed 2   # fight
dotnet run --project src/Rpg.Cli -- play adventures                                         # written adventures of the system
dotnet run --project src/Rpg.Cli -- play new Thorin --adventure willowford-shrine --preset lmstudio
dotnet run --project src/Rpg.Cli -- play new Pip --llm mock --script systems/Srd521/scenarios/sanctuaire-fr.json --seed 4   # adventure

# Fight against SRD monsters (played turn by turn, or --auto; --save writes HP/uses/XP back)
dotnet run --project src/Rpg.Cli -- content monsters
dotnet run --project src/Rpg.Cli -- combat Thorin --monsters "2 goblin-warrior, wolf:far" --seed 1 [--auto] [--save]
```

When running the CLI with `--no-build`, rebuild first: the CLI bin holds its own copies of the library DLLs.
The SRD character wizard (`Rpg.Systems.Srd521.Cli/CharacterWizard.cs`) reads answers line by line: it can be scripted by piping input (see `systems/Srd521/tests/Rpg.Systems.Srd521.Cli.Tests`).

## Key components — core

### Dice (`Rpg.Core/Dice`)
- `DiceExpression`: parses `1d20+5`, `d20`, `4d6kh3`, `2d20kl1`, `1d8+1d6-2`. Whitespace allowed around operators only (`1d20 5` is an error). Limits: 100 dice, 1000 sides, 20 terms.
- `DiceRoller(IRandomSource)`: `RollMode.Advantage/Disadvantage` applies to the first plain `1d20` term only (error otherwise). `DiceRollResult.NaturalD20`, `Describe(language)` (dropped dice in parentheses).
- `SeededRandomSource`: xoshiro256** seeded via SplitMix64; `GetState()` / `FromState()` for save/restore. Not thread-safe — one per session. `ScriptedRandomSource`: fixed values, for tests and scripted runs.

### Rule systems (`Rpg.Core/Systems`)
- `IRuleSystem`: `Id`, `Name`, `Description`, `Attribution` (mandatory license text, shown by `rpg systems` and the web footer), `Documents`, `Initialize()` (load + validate content at startup). `RuleSystemRegistry`: registration order defines the default system.

### LLM (`Rpg.AI`)
- `ILlmProvider`: `CompleteAsync`, `StreamAsync` (text chunks), `ListModelsAsync` (also the connectivity check). Errors surface as `LlmException` (a `LocalizedException`).
- `OpenAiCompatibleProvider`: `/chat/completions` (+ SSE streaming, optional `response_format: json_schema`) and `/models`; Bearer auth when `ApiKey` set. Covers Ollama, LM Studio, llama.cpp, vLLM, OpenRouter, OpenAI.
- `ScriptedProvider`: canned responses in order + records requests; use it in every test needing a model.
- `LlmProviderFactory.Create(options, httpClient)` — add new `LlmProviderKind`s here (Anthropic native etc.).

### Server
- `LlmSettingsStore`: settings per `ModelRole` (`GameMaster`, `Summarizer` — the summarizer uses the GM's settings unless it has its own). Defaults from `appsettings.json` sections `Llm` and optional `LlmSummarizer`; UI changes persisted to `src/Rpg.Server/data/llm-settings.json` (gitignored — may contain API keys, never returned to the browser; a pre-roles file is read as the GM's). Config `LlmSettingsFile` overrides the path (tests use it: never let a test write the user's file). `/api/llm/settings|ping|chat` take `?role=gm|summarizer`.
- Adventures: `GET /api/systems/{system}/adventures` → `AdventureSummaryDto`; `NewGameRequest.AdventureId`; `GameStateDto.Adventure` (`AdventureProgressDto`: title, scenes reached, count, completed — upcoming scene titles are never sent); `GameSummaryDto.Adventure`.
- Endpoints: `GET /api/health`, `GET /api/systems`, `POST /api/dice/roll`, `GET /api/llm/presets`, `GET|POST /api/llm/settings` (`ApiKey`: null keeps, "" clears), `POST /api/llm/ping`, `POST /api/llm/chat`. Unknown `/api/*` routes return 404 JSON; everything else falls back to `index.html`.
- Games under `/api/systems/{system}/`: `GET characters`, `GET|POST games`, `GET|DELETE games/{id}`, `POST games/{id}/start|input|roll` (`input` = message to the GM, or encounter command during a fight) → `GameTurnResponse { Outputs, State }`. `GameHost` loads the save, runs a `GameEngine` and saves under a per-game lock (a failed model call leaves the save untouched); game ids are checked (slug) before touching files. Saves dir: config `Saves`, else `RPG_SAVES_DIR`, else `./saves` — shared with the CLI. `LocalizedException` → 400, `LlmException` → 502. Models come from `IGameMasterModels` (`SettingsGameMasterModels` = the LLM settings).
- Streaming: `GameHub` (`/hubs/game`, methods `Start`/`Input`/`Roll(system, id, [text,] language)` → `GameTurnResponse`) sends `NarrationDelta(text)`, `NarrationDiscarded`, `Output(GameOutputDto)` to the caller during the turn; errors are `HubException`s with a localized message. It sets `GameEngine.Observer` (`IGameObserver`): with an observer, GM calls use `StreamAsync` and `NarrationExtractor` decodes the "narration" value as it arrives; a rejected answer (correction) → `NarrationDiscarded`; the kept narration always comes as a `Narration` output. The play page uses the hub, with the REST API as fallback.
- `GameHistory.Replay(session)` (Rpg.Game) rebuilds what the player saw from the event log (`GameOutputKind.Player` for their inputs; encounter commands are not shown, their lines are).
- Structured views for the web (`Rpg.Game.Rules/Views.cs`): `IPlayerCharacter.View()` → `CharacterView` (gauges, stat tiles, sections of label/value/hint), `IEncounter.View` → `EncounterView` (participants in turn order, resources, command buttons whose `Command` is sent as the player's input). Defaults wrap the text forms. Sent as `GameStateDto.Sheet` / `EncounterDto` and rendered by `CharacterSheetPanel`, `EncounterPanel`, `DiceLogPanel`.
- Characters: `IGameRules.Characters(systemSavesDir)` → `ICharacterStore` (`List`, `Load` = a copy for a new game, `Creator`); the SRD's `CharacterRepository` lives in `Rpg.Systems.Srd521/Characters`.
- Character creation (`Rpg.Game.Rules/CharacterCreation.cs`): `ICharacterCreator.Next(answers)` → `CreationStep` (next `CreationQuestion` of kind Text / Choice / MultiChoice / Assign / Numbers, or the error on the answer at `AnswerIndex`, + a `CharacterView` preview); stateless, the client sends every answer each time. `Create(answers)` saves. SRD: `Srd521CharacterCreator` (replays answers; a random generation's seed is in the option id `roll:<seed>`). Endpoints `POST /api/systems/{system}/characters/creation` and `POST /api/systems/{system}/characters` (`CreationRequest`); page `/characters/new/{system}`. `Program.cs` adds SPA fallbacks for `play/**` and `characters/**` because system ids contain dots (the default fallback skips file-like paths).

### Game master loop (`Rpg.Game`)
- **The GM answers one JSON object** `{ "narration", "actions": [{ "type", …params }] }`, constrained by a JSON schema (`GmResponse.Schema`: one strict `anyOf` variant per action, every parameter required, enums for system terms) so local servers enforce it with a grammar. No native tool calling.
- `GameEngine(session, rules, gm, summarizer?)`: `StartAsync` (opening), `PlayAsync(text)`, `RollAsync()` → `TurnOutcome { Outputs, PendingRolls }`. Rolls requested by the GM wait for the player's confirmation, then their results are sent back to the GM to narrate. Correction loop: invalid JSON or invalid actions are sent back with the errors (`MaxCorrections` = 2), then fallback (keep narration + known actions, or raw text). World actions of one answer are validated in order on a cloned world.
- Generic actions (`WorldActions`): `change_location`, `create_npc`, `update_npc`, `update_quest`, `record_fact`, `end_scene`, `end_chapter`. System actions come from `IGameRules.Actions(language)`; `IPlayerCharacter` validates, applies (`GmActionApplied` / `GmRollRequired` / `GmActionRejected`) and rolls. `GmActionApplied.NeedsFollowUp` makes the GM answer again right away; an empty `Note` means "nothing changed" (not shown).
- Prompt (`GmPrompts`, written in the game's language): rules, action catalog, `IGameRules.GmGuidelines`, character sheet (`IPlayerCharacter.Describe`), world state, premise, summaries of ended chapters and of the current chapter's scenes; then the current scene's transcript as alternating messages (`[Moteur]`/`[Engine]` tags for engine messages, consecutive same-role messages merged) and a short reminder appended to the last message (small models follow recent instructions better; `IGameRules.GmReminder` adds a system-specific one — the SRD's says "fights → start_combat" — and each `GmDecision` its instruction). A scene ends on `end_scene`/`end_chapter` or past `MaxSceneEntries`, and is summarized by a separate call (no schema).
- `GameSession` holds everything persisted (language, seed + `RandomState`, character JSON from `IPlayerCharacter.Save`, world, story, event log, pending rolls). Games copy the character: playing never changes the character repository.
- `ScenarioScript` (JSON with comments): `player` inputs + `gm` answers in call order (objects, or strings for summaries / invalid output); used by `--llm mock --script` and golden tests.
- **Written adventures** (`Rpg.Game/Adventures/Adventure.cs`): bilingual JSON (`Adventure.Parse`, `Validate(rules)`: slug id, NPC/exit references, a final scene = no exits, every scene reachable, foes checked by `IGameRules.ValidateFoe`). Shipped by systems through `IGameRules.Adventures`; `IGameRules.DescribeFoe` renders a foe for the GM (SRD: name, XP and `start_combat` parameters). `GameSession.Create(..., adventure)` stores `AdventureProgress` (`SceneId`, `Visited`, `Completed`) and adds the quest to the world. `GameEngine.Adventure` is resolved from the rules by id (missing → `LocalizedException`). `AdventureActions`: prompt section (background, scene list, current scene in detail), reminder, opening. **Required answer fields** (`GmResponse.Check/Fight/Scene`, enums in `GmResponse.Schema`, rebuilt per call by `GameEngine.CurrentSchema`) because small models forget optional actions, decisions before the narration: `scene` first, then `check` ("aucun"/"none" or a planned `AdventureCheck.Action` → the engine applies its `Roll` GmAction, "reason" filled), `fight` (a planned `AdventureEncounter.Label` → the engine applies `IGameRules.FoeAction` for each foe), `scene` (current title, an exit → ends + summarizes the story scene, logs `AdventureSceneStarted`, the GM presents the next one; in the last scene `AdventureActions.EndLabel` → completed, rewards asked unless the answer already applied system actions, epilogue, chapter ends). Each planned check/fight is used once (`AdventureProgress.Used`) and ignored when the scene changes. When an answer requests a roll or starts an encounter (planned or emitted by the GM), its narration is dropped (`NarrationDiscarded`; models narrate the outcome before the dice), and during an adventure its other system actions (rewards…) are not applied (the GM is told to apply them after the result). A planned check's result goes to the GM with its planned outcome (`AdventureActions.PlannedOutcome`). A scene change asked along with rolls waits in `AdventureProgress.PendingScene` and happens once the GM has narrated the result (unless a fight broke out). A `change_location` in the answer leaving a scene that has its own place is ignored; the next scene's start message lists what the leaving answer applied (no double rewards). A planned check named along with a planned fight comes first. `end_scene`/`end_chapter` during the final scene also completes the adventure; afterwards free play.
- **System decision fields** (`Rpg.Game.Rules/GmDecision.cs`, `IGameRules.Decisions(language)`): required enum fields after the actions (placed first, the model copied its previous values); the engine applies the chosen value's `GmAction` unless the answer has an action of that type or an earlier answer to the same player input gave the same value (the GM repeats it when narrating rolls). SRD: `rest` (« aucun » / « pause d'une heure (repos court) » / « nuit de sommeil (repos long) »). Parsed into `GmResponse.Decisions` (any unknown string property).
- **Death of the PC**: `IPlayerCharacter.IsDead` (SRD: `CharacterSheet.Dead`, set when a fight kills the character; SRD rules kept for death saves; a Stable PC after a defeat wakes up with 1 HP, "1d4 hours later" in the report) → `GameEngine.IsOver`: the GM narrates an epilogue (narration only), `CharacterDied` is logged, `PlayAsync`/`RollAsync` throw `LocalizedException`; `GameStateDto.IsOver`. SRD: right after a won fight, an `award_xp` of the same amount is refused once (the engine already gave it). SRD adventures: `systems/Srd521/src/Rpg.Systems.Srd521/Content/Adventures/*.json` (embedded, `Content/AdventureLoader`); first one `willowford-shrine`; demo `systems/Srd521/scenarios/sanctuaire-fr.json` (`ScenarioScript.Adventure`).
- **Encounters** (`IEncounter`, e.g. a fight): an action whose `Apply` returns `GmEncounterRequired` (all of them in one answer together) makes the engine call `IPlayerCharacter.StartEncounter`; pending rolls of that answer are cancelled. While `GameEngine.Encounter` is set, `PlayAsync` is forbidden and player inputs go to `ActAsync` (no GM call; invalid commands → warning, nothing changes; `TurnOutcome.InEncounter`). `TakeNewLines` returns `EncounterLine`s; a line's `Highlight` marks a decisive moment: unless `GameEngineOptions.NarrateEncounterHighlights` is off (`rpg play --no-highlights`), the GM narrates it right away in an answer without actions (`GmResponse.NarrationSchema`, `GmPrompts.EncounterHighlights` + `HighlightReminder`; stray actions are ignored with a warning). When it is over, its `Report` (+ the last exchange's highlights) goes to the GM (`GmPrompts.EncounterOver`) who narrates. Saved in `GameSession.Encounter`; events `EncounterStarted` / `EncounterActed` / `EncounterEnded`.

## Key components — SRD 5.2.1 (`systems/Srd521/src/Rpg.Systems.Srd521`)

- `Abilities/`: `Ability`, `AbilityScores` (modifiers), `Skill` + `Skills.AbilityOf`, `Proficiency.BonusForLevel`.
- `Checks/D20Test.cs`: `D20TestSpec` (kind, ability, skill, DC, `Against` condition, sight/hearing, situational mode) → `D20TestSetup` (named modifiers, advantage sources, auto-fail sources, reroll-1s) → `D20TestResolver.Resolve` → `D20TestResult`. Any advantage + any disadvantage = normal roll. Natural 20/1 only matter for attack rolls.
- `Conditions/`: `Condition` enum, `ConditionState` (set + exhaustion 0–6), `ConditionRules.ApplyToOwnTest`.
- `Definitions/`: content types deserialized from JSON (items, species, backgrounds, classes, feats, languages) and **`Grant`** — polymorphic (`"kind"` discriminator) data-driven effects. New rules = new grant kind handled in `CharacterEvaluator.GrantWalker`, not per-feature code. `ChoiceGrant`s carry a globally unique `ChoiceId` (validated). `WeaponDefinition.WeaponKind` marks variants (Arcane Focus staff = Quarterstaff) sharing a mastery choice.
- `Characters/`: `CharacterSheet` = persisted player decisions + mutable state only (choices keyed by `ChoiceId`, base scores, background increases, inventory, purse, HP, conditions). `CharacterEvaluator.Evaluate(sheet, catalog)` → `CharacterEvaluation { Stats, PendingChoices, Errors }`; never store derived values. `CharacterStats.BuildTest(spec)` gathers every modifier for a d20 test. `CharacterCreation`: starting equipment (packs unpacked, `@choice:<choiceId>` item refs), auto-equip, full HP. `AbilityScoreGeneration`: standard array, point buy, 4d6kh3. `Rests`: Short Rest (Hit Point Dice spent while HP are missing, `LimitedUse.ShortRestRecovery`) / Long Rest; spent dice in `CharacterSheet.ExpendedHitDice`.
- `Text/RulesText`: official FR/EN terms of both SRDs, lenient parsing (either language, accents ignored), per-language units (`Distance`, `Weight`; `Money.Format(language)`).
- `Game/`: `Srd521GameRules` (actions `cast_spell` (`spell`, `target`, `mode` normal/rituel — outside fights; offensive spells refused; healing and NPC saves are pending rolls; `Magic/Spellcasting` plans the cost and keeps lasting effects in `CharacterSheet.ActiveSpells`, ended by rests and fights), `request_check` — `test` = a skill or "<Ability> (sans compétence)" —, `request_save`, `give_item`, `take_item`, `give_money`, `take_money`, `award_xp`, `rest` (`kind` court/long; a Short Rest with Hit Point Dice to spend is a pending roll), `start_combat` (`monster` enum of catalog names, `count`, `distance`; one action per group → one fight); GM guidelines list monsters with XP) and `Srd521PlayerCharacter` (items from the catalog by id/name in either language, else `StoryItem`s on the sheet; `StartEncounter`/`LoadEncounter` → `Srd521Encounter`, which keeps the character's sheet in sync with the fight and adds the victory XP at the end; its `View` builds the buttons from `FightCommands` syntax — `attack <enemy#> <attack#>`, `approach`, `dash`… — keep them valid, `ViewsTests` checks every button). `Checks/D20TestText` renders roll results (shared with the CLI). Demo scenarios: `systems/Srd521/scenarios/cave-fr.json`, `embuscade-fr.json` (fight).
- `Combat/` (phase 3): zones relative to the PC (`CombatRange` Melee 5 ft / Near 30 ft / Far 60 ft; steps cost 25 / 30 ft). `Fight.Start(catalog, sheet, EnemyGroup[], random)` rolls initiative and plays monsters until the PC's turn; commands act for `Current` (`Attack`, `LightExtraAttack`, `Approach`, `Retreat` (escape when all far), `Dash`, `Disengage`, `Dodge`, `SecondWind`, `EndTurn`); everything goes to `Log` (`CombatLogEntry`: `LocalizedText` + optional `Highlight` for the GM — Critical Hit, kill, PC down, notable death saves). `AttackOptions` builds attacks from the PC's weapons (thrown variants, unarmed strike, masteries, Archery) or the stat block. `BuildAttack` adds target-dependent advantage (conditions, Dodge, Pack Tactics, Vex/Sap, long range, enemy adjacent). Monsters stop attacking a PC at 0 HP (solo); death saves at the start of the PC's turn. `CombatTactics`: deterministic expected-damage heuristic for monsters and `PlayPlayerTurn`/`AutoResolve`. `Fight.Save()`/`Restore()` via `FightState`. `FightCommands`: text commands (FR/EN) + status/help shared by `rpg combat` and `rpg play`. `EncounterDifficulty`: SRD XP budget per character. Spells (`FightSpells.cs`, partial `Fight`): `CastSpell(spell, target?)`, `CanCast`, `CombatSpells()`, `NeedsTarget`; spell attacks reuse `ResolveAttack` through `SpellAttackOption` (`AttackOption.SpellId`); zones: melee area = every enemy in melee, group = enemies at the target's distance; spell state on `Combatant` (Guiding Bolt, Sleep stage, Command, conditions of the Concentration spell, Shield, slot spent this turn), persisted in `FightState`. Shield is cast automatically as a Reaction when +5 AC turns a hit into a miss. Monsters: `Definitions/Monsters.cs` + `Content/Data/monsters.json` (validated: XP matches CR, HP = average of hit dice). Combat feature grants: `rangedAttackBonus`, `greatWeaponFighting`, `twoWeaponFighting`, `sneakAttack`, `secondWind` (expended uses in `CharacterSheet.ExpendedUses`), `initiativeProficiency` (Alert), `savageAttacker` (the engine keeps the higher roll). Scripted-dice tests with Thorin (Soldier) must provide Savage Attacker's second damage roll.
- Magic (`Definitions/Spells.cs`, `Content/Data/spells.json`, `Text/SpellText`): `SpellDefinition` (level, school, casting time, range in feet — null = self, 0 = touch —, components, concentration, ritual, lists, FR/EN description) + optional polymorphic `SpellEffect` (`attack`, `save` with `SpellArea`, `heal`, `missiles`, `special` by id; null = narrative). Only the classic level 0–1 spells of the Cleric, Wizard and Druid lists (first-adventure scope). Grants: `spellcasting` (class ability per list + slots), `spellChoice` (cantrips / prepared / `spellbook` / `fromChoice` / `abilityChoiceId` / `freeCast`), `spellcastingAbilityChoice`, `knownSpell`, `ritualAdept`, `arcaneRecovery`. `CharacterStats.Spells` (`CharacterSpell`: spell, ability, source, free cast), `Spellbook`, `SpellSlots` / `FreeCasts` / `ArcaneRecovery` as `LimitedUse`s (ids `spell-slots-<level>`, `free-cast:<spell>`, `arcane-recovery`), `SpellSaveDc` / `SpellAttackBonus`. Spell choices are resolved last (`GrantWalker.Finish`); prepared-from-spellbook choices appear once the spellbook is chosen. Rests: Long Rest restores slots and free casts; Arcane Recovery is applied automatically on a Short Rest.
- `Content/`: `Data/*.json` embedded resources (camelCase, enums camelCase). `ContentLoader.LoadSrd()` (cached; also `Srd521System.Instance.Catalog`) deserializes and runs `ContentValidator` (cross-references, unique choice ids) — invalid content throws at load. Subset for now: 4 species, 4 backgrounds, 4 classes at level 1, 33 spells, checked against both PDFs. Edit content JSON textually (keep the compact hand-written layout; never re-serialize whole files).

## Content licensing

Each system's content must respect its license and display its attribution (`IRuleSystem.Attribution`). SRD 5.2.1: CC-BY-4.0, official attribution statement in both languages (system README, web footer, `rpg systems`); never use the "D&D" trademark in product naming; "compatible 5E" is acceptable.

## Local models

`models/` (gitignored) holds GGUF files from the prototype. The app does not load GGUF files directly: serve them through Ollama, LM Studio or llama.cpp server and point the app at its OpenAI-compatible URL.
