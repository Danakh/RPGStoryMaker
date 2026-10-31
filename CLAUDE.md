# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

Solo tabletop RPG on the **SRD 5.2 rules (CC-BY-4.0)**: an LLM acts as game master, a deterministic C# rules engine arbitrates everything else. Web UI for play, CLI for testing. French-language product (UI, prompts, user-facing messages); code identifiers and comments in English.

Roadmap, validated design decisions and phase checklist: **`docs/ROADMAP.md`** — keep its checkboxes up to date when completing work. The previous prototype (RPGStoryMaker) was replaced; it remains in git history (commit `e2c6e66`).

**Core rule — the engine arbitrates, the LLM narrates.** The LLM never computes game results or mutates state; it emits structured intents (JSON) that the engine validates and resolves. All randomness goes through `IRandomSource` so games are reproducible from a seed.

## Solution (`Rpg.slnx`, all net10.0)

| Project | Role |
|---|---|
| `src/Rpg.Rules` | Pure rules engine: no I/O, no LLM, no dependencies. Currently: `Dice/` |
| `src/Rpg.AI` | `ILlmProvider` abstraction, `OpenAiCompatibleProvider`, `ScriptedProvider`, `LlmPresets` |
| `src/Rpg.Contracts` | DTOs shared by server and web client (no logic) |
| `src/Rpg.Server` | ASP.NET Core minimal API (`Endpoints.cs`), hosts `Rpg.Web`; binds http://localhost:5000 |
| `src/Rpg.Web` | Blazor WebAssembly client, same origin as the API (no CORS) |
| `src/Rpg.Cli` | Console client, assembly name `rpg` |
| `tests/Rpg.Rules.Tests`, `tests/Rpg.AI.Tests` | xUnit; no test may require a running model |

Planned (see roadmap): `Rpg.Content` (SRD data), `Rpg.Game` (session, event log, game loop).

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
dotnet run --project src/Rpg.Cli -- llm ping --preset lmstudio
dotnet run --project src/Rpg.Cli -- llm chat "Bonjour" --model qwen3:14b --stream
```

When running the CLI with `--no-build`, rebuild first: the CLI bin holds its own copy of `Rpg.Rules.dll`.

## Key components

### Dice (`Rpg.Rules/Dice`)
- `DiceExpression`: parses `1d20+5`, `d20`, `4d6kh3`, `2d20kl1`, `1d8+1d6-2`. Whitespace allowed around operators only (`1d20 5` is an error). Limits: 100 dice, 1000 sides, 20 terms.
- `DiceRoller(IRandomSource)`: `RollMode.Advantage/Disadvantage` applies to the first plain `1d20` term only (error otherwise). `DiceRollResult.NaturalD20`, `Describe()` (dropped dice in parentheses).
- `SeededRandomSource`: xoshiro256** seeded via SplitMix64; `GetState()` / `FromState()` for save/restore. Not thread-safe — one per session.

### LLM (`Rpg.AI`)
- `ILlmProvider`: `CompleteAsync`, `StreamAsync` (text chunks), `ListModelsAsync` (also the connectivity check). Errors surface as `LlmException` with a French message.
- `OpenAiCompatibleProvider`: `/chat/completions` (+ SSE streaming, optional `response_format: json_schema`) and `/models`; Bearer auth when `ApiKey` set. Covers Ollama, LM Studio, llama.cpp, vLLM, OpenRouter, OpenAI.
- `ScriptedProvider`: canned responses in order + records requests; use it in every test needing a model.
- `LlmProviderFactory.Create(options, httpClient)` — add new `LlmProviderKind`s here (Anthropic native etc.).

### Server
- `LlmSettingsStore`: defaults from `appsettings.json` section `Llm`; UI changes persisted to `src/Rpg.Server/data/llm-settings.json` (gitignored — may contain an API key, never returned to the browser).
- Endpoints: `GET /api/health`, `POST /api/dice/roll`, `GET /api/llm/presets`, `GET|POST /api/llm/settings` (`ApiKey`: null keeps, "" clears), `POST /api/llm/ping`, `POST /api/llm/chat`. Unknown `/api/*` routes return 404 JSON; everything else falls back to `index.html`.

## Content licensing

Only SRD 5.2 content (CC-BY-4.0) may be added, with attribution. Never use the "D&D" trademark in product naming; "compatible with fifth edition" is acceptable.

## Local models

`models/` (gitignored) holds GGUF files from the prototype. The app does not load GGUF files directly: serve them through Ollama, LM Studio or llama.cpp server and point the app at its OpenAI-compatible URL.
