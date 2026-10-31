# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

Solo tabletop RPG on the **SRD 5.2.1 rules (CC-BY-4.0)**: an LLM acts as game master, a deterministic C# rules engine arbitrates everything else. Web UI for play, CLI for testing. **Bilingual product, French and English**; code identifiers, comments and developer-facing messages (logs, content validation, programming errors) in English.

Roadmap, validated design decisions and phase checklist: **`docs/ROADMAP.md`** — keep its checkboxes up to date when completing work. The previous prototype (RPGStoryMaker) was replaced; it remains in git history (commit `e2c6e66`).

## Localization rules (French / English)

- Reference documents: `docs/SRD_CC_v5.2.1.pdf` (English) and `docs/FR_SRD_CC_v5.2.1.pdf` (official French translation). **Always use the exact terms of each document** (e.g. Insight = « Intuition », Quarterstaff = « Bâton de combat », Weapon Mastery = « Bottes d’arme »). Extract text with `pdftotext -raw -enc UTF-8` to look terms up. Units follow each document: feet/pounds/GP in English, meters/kilograms/po in French (5 ft = 1,50 m, 1 lb = 0,5 kg).
- Libraries never return user-facing `string`s: they return `LocalizedText` (`Rpg.Localization`) and throw `LocalizedException`; only the presentation layer (CLI `SheetFormatter`/commands, server endpoints, web components) picks a `Language`. Build composite texts with `LocalizedText.Create(l => l.Pick(fr, en))`. `LocalizedText.ToString()` shows both languages on purpose — seeing "x | y" in output means a language was not chosen.
- Content JSON: every name/description/prompt is `{ "fr": "…", "en": "…" }`; a missing translation fails at load time.
- CLI: `--lang fr|en` or `RPG_LANG` (default fr). Server: `?lang=` then `Accept-Language`. Web: `UiLanguage` service + `LocalizedComponent` base class (`T(fr, en)`).

**Core rule — the engine arbitrates, the LLM narrates.** The LLM never computes game results or mutates state; it emits structured intents (JSON) that the engine validates and resolves. All randomness goes through `IRandomSource` so games are reproducible from a seed.

## Solution (`Rpg.slnx`, all net10.0)

| Project | Role |
|---|---|
| `src/Rpg.Localization` | `Language`, `LocalizedText`, `LocalizedException`; no dependencies |
| `src/Rpg.Rules` | Pure rules engine: no I/O, no LLM, depends only on Rpg.Localization (dice, checks, conditions, content definitions, characters) |
| `src/Rpg.Content` | SRD content as embedded JSON + loader + validator → `RulesCatalog` |
| `src/Rpg.AI` | `ILlmProvider` abstraction, `OpenAiCompatibleProvider`, `ScriptedProvider`, `LlmPresets` |
| `src/Rpg.Contracts` | DTOs shared by server and web client (no logic) |
| `src/Rpg.Server` | ASP.NET Core minimal API (`Endpoints.cs`), hosts `Rpg.Web`; binds http://localhost:5000 |
| `src/Rpg.Web` | Blazor WebAssembly client, same origin as the API (no CORS) |
| `src/Rpg.Cli` | Console client, assembly name `rpg` |
| `tests/Rpg.*.Tests` | xUnit (Localization, Rules, Content, AI, Cli); no test may require a running model |

Planned (see roadmap): `Rpg.Game` (session, event log, game loop).

`Directory.Build.props` sets net10.0, nullable, implicit usings and **TreatWarningsAsErrors**.

## Commands

```powershell
dotnet build Rpg.slnx
dotnet test Rpg.slnx

# Web (API + client) on http://localhost:5000 — Development environment is required
# for static web assets when not published (the launch profile sets it)
dotnet run --project src/Rpg.Server

# CLI
dotnet run --project src/Rpg.Cli -- roll 1d20+5 --adv --seed 42
dotnet run --project src/Rpg.Cli -- character create            # interactive, saves to ./saves/characters
dotnet run --project src/Rpg.Cli -- check Thorin discrétion --dc 15
dotnet run --project src/Rpg.Cli -- check Thorin stealth --dc 15 --lang en
dotnet run --project src/Rpg.Cli -- save Thorin CON --dc 12 --against empoisonné
dotnet run --project src/Rpg.Cli -- llm ping --preset lmstudio
dotnet run --project src/Rpg.Cli -- llm chat "Bonjour" --model qwen3:14b --stream
```

When running the CLI with `--no-build`, rebuild first: the CLI bin holds its own copies of the library DLLs.
The character wizard (`Rpg.Cli/CharacterWizard.cs`) reads answers line by line: it can be scripted by piping input (see `tests/Rpg.Cli.Tests`).

## Key components

### Dice (`Rpg.Rules/Dice`)
- `DiceExpression`: parses `1d20+5`, `d20`, `4d6kh3`, `2d20kl1`, `1d8+1d6-2`. Whitespace allowed around operators only (`1d20 5` is an error). Limits: 100 dice, 1000 sides, 20 terms.
- `DiceRoller(IRandomSource)`: `RollMode.Advantage/Disadvantage` applies to the first plain `1d20` term only (error otherwise). `DiceRollResult.NaturalD20`, `Describe()` (dropped dice in parentheses).
- `SeededRandomSource`: xoshiro256** seeded via SplitMix64; `GetState()` / `FromState()` for save/restore. Not thread-safe — one per session.

### Rules (`Rpg.Rules`)
- `Abilities/`: `Ability`, `AbilityScores` (modifiers), `Skill` + `Skills.AbilityOf`, `Proficiency.BonusForLevel`.
- `Checks/D20Test.cs`: `D20TestSpec` (kind, ability, skill, DC, `Against` condition, sight/hearing, situational mode) → `D20TestSetup` (named modifiers, advantage sources, auto-fail sources, reroll-1s) → `D20TestResolver.Resolve` → `D20TestResult`. Any advantage + any disadvantage = normal roll. Natural 20/1 only matter for attack rolls.
- `Conditions/`: `Condition` enum, `ConditionState` (set + exhaustion 0–6), `ConditionRules.ApplyToOwnTest`.
- `Definitions/`: content types deserialized from JSON (items, species, backgrounds, classes, feats, languages) and **`Grant`** — polymorphic (`"kind"` discriminator) data-driven effects. New rules = new grant kind handled in `CharacterEvaluator.GrantWalker`, not per-feature code. `ChoiceGrant`s carry a globally unique `ChoiceId` (validated).
- `Characters/`: `CharacterSheet` = persisted player decisions + mutable state only (choices keyed by `ChoiceId`, base scores, background increases, inventory, purse, HP, conditions). `CharacterEvaluator.Evaluate(sheet, catalog)` → `CharacterEvaluation { Stats, PendingChoices, Errors }`; never store derived values. `CharacterStats.BuildTest(spec)` gathers every modifier for a d20 test. `CharacterCreation`: starting equipment (packs unpacked, `@choice:<choiceId>` item refs), auto-equip, full HP. `AbilityScoreGeneration`: standard array, point buy, 4d6kh3.
- `Text/RulesText`: official FR/EN terms of both SRDs, lenient parsing (either language, accents ignored), per-language units (`Distance`, `Weight`; `Money.Format(language)`).

### Content (`Rpg.Content`)
- `Data/*.json` embedded resources (camelCase, enums camelCase). `ContentLoader.LoadSrd()` (cached) deserializes and runs `ContentValidator` (cross-references, unique choice ids) — invalid content throws at load. Subset for now: 4 species, 4 backgrounds, 4 classes at level 1. Values must be checked against the official SRD 5.2.1 (see roadmap debts).

### LLM (`Rpg.AI`)
- `ILlmProvider`: `CompleteAsync`, `StreamAsync` (text chunks), `ListModelsAsync` (also the connectivity check). Errors surface as `LlmException` with a French message.
- `OpenAiCompatibleProvider`: `/chat/completions` (+ SSE streaming, optional `response_format: json_schema`) and `/models`; Bearer auth when `ApiKey` set. Covers Ollama, LM Studio, llama.cpp, vLLM, OpenRouter, OpenAI.
- `ScriptedProvider`: canned responses in order + records requests; use it in every test needing a model.
- `LlmProviderFactory.Create(options, httpClient)` — add new `LlmProviderKind`s here (Anthropic native etc.).

### Server
- `LlmSettingsStore`: defaults from `appsettings.json` section `Llm`; UI changes persisted to `src/Rpg.Server/data/llm-settings.json` (gitignored — may contain an API key, never returned to the browser).
- Endpoints: `GET /api/health`, `POST /api/dice/roll`, `GET /api/llm/presets`, `GET|POST /api/llm/settings` (`ApiKey`: null keeps, "" clears), `POST /api/llm/ping`, `POST /api/llm/chat`. Unknown `/api/*` routes return 404 JSON; everything else falls back to `index.html`.

## Content licensing

Only SRD 5.2.1 content (CC-BY-4.0) may be added, with the official attribution statement (README, web footer) in both languages. Never use the "D&D" trademark in product naming; "compatible with fifth edition" is acceptable.

## Local models

`models/` (gitignored) holds GGUF files from the prototype. The app does not load GGUF files directly: serve them through Ollama, LM Studio or llama.cpp server and point the app at its OpenAI-compatible URL.
