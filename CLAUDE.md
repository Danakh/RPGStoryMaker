# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

**Soroto** (Solo Roleplaying Toolkit): solo tabletop RPG supporting **several rule systems** (SRD 5.2.1, CC-BY-4.0, complete; LIH99, original, first playable slice): an LLM acts as game master, a deterministic C# rules engine arbitrates everything else. Web UI for play, CLI for testing. **Bilingual product, English by default, French as an option** (every default language — CLI, server, web, bridge, local app — is English; French is chosen by the player or detected from the browser/OS); code identifiers, comments, developer-facing messages (logs, content validation, programming errors) and **all documentation (README, `docs/`, `CLAUDE.md`) in English** — only player guides carry a French section after the English one.

**Core rule — the engine arbitrates, the LLM narrates.** The LLM never computes game results or mutates state; it emits structured intents (JSON) that the engine validates and resolves. All randomness goes through `IRandomSource` so games are reproducible from a seed.

**Story rule — when there is a story, it is coherent.** What sets Soroto apart from similar projects: the GM does not wander off in every direction. A story has a precise objective and things to do written **in advance** (by the content or by the author model, `ModelRole.Author`), and the GM plays it. Improvising around it stays allowed, never forbidden, but it leads back to the story: that is what the detour scenes (`GenerateScenes`) are for. When a feature has to choose, a coherent story is worth a longer wait for the player.

### Documentation

- `docs/ROADMAP.md`: what remains (state, order of work, milestones). When completing work, remove the finished item (its detail goes in the relevant `CLAUDE.md` and the commit message), rewrite what is left, keep the tables up to date; a feature only a model or a browser can judge goes to its list "Finished, never tried for real".
- `systems/Srd521/docs/COVERAGE.md`: what is missing from the SRD and what the game simplifies.
- `docs/ARCHITECTURE.md`: planned refactorings per milestone; read it before starting a milestone, remove finished items.
- `docs/GM_ISSUES.md`: what the LLM game master gets wrong, per model.
- `docs/SERVER.md` (public server, accounts, `soroto-bridge`, `soroto-server`), `docs/DEPLOYMENT.md`, `docs/GETTING_STARTED.md` (players, EN then FR), `docs/RULE_SYSTEMS.md` (adding a system).
- **Per-project `CLAUDE.md`** (component details, loaded when working in that folder): `src/Rpg.Core`, `src/Rpg.Tactics`, `src/Rpg.AI`, `src/Rpg.Game`, `src/Rpg.Server` (+ Server.Data, Web), `src/Rpg.Mcp`, `src/Rpg.Desktop`, `src/Rpg.Bridge`, `src/Rpg.Local`, `src/Rpg.ServerManager`, `systems/Srd521`, `systems/Lih99`. Document new components there, not here.

## Commits

When a feature is finished (built, tests pass, docs updated) and there is nothing left for the user to validate, commit it without asking first. If a point needs the user's decision or review, ask before committing.

## Rule systems — isolation rules

- `src/` is the **generic core**: it must never reference a rule system. Only the applications (`Rpg.Cli`, `Rpg.Server`, `Rpg.Local`, `Rpg.Web.Demo`) may reference systems, to ship and register them. Enforced by `tests/Rpg.Core.Tests/Systems/IsolationTests.cs`.
- Everything system-specific (rules, content, terminology, units, reference PDFs, license text, CLI commands, tests) lives in `systems/<Name>/`. The SRD 5.2.1 is in `systems/Srd521/` (id `srd-5.2.1`, the default system), LIH99 in `systems/Lih99/` (id `lih99`).
- A generic feature that needs system behavior defines an interface in the core and each system implements it. Main contracts: `IRuleSystem` + `RuleSystemRegistry` (`Rpg.Core.Systems`), `IGameRules` + `IPlayerCharacter` + `IPartyRules` (`Rpg.Game.Rules`), `ICliModule` (`Rpg.Cli.Abstractions`). Anything that depends on the situation of the party asks `IPartyRules`, not the hero.
- What two systems have in common goes to the core as a building block the systems call (list in `docs/RULE_SYSTEMS.md`), never from one system to the other. **A bug fixed in one system that another could have**: fix it in the shared block, and test it in `tests/Rpg.RuleSystem.Contract` (`RuleSystemContract`, inherited by every system's tests).
- System ids are stored in saves: never rename them. Saves are per system: space `<system id>` of the saves database `<saves>/saves.db` (`Rpg.Storage`), files in `<saves>/<system id>/`.
- Libraries reach storage only through `IDocumentStore` (enforced by `IsolationTests`).

## Localization rules (French / English)

- Each system's reference documents define its official terms. For the SRD: `systems/Srd521/docs/SRD_CC_v5.2.1.pdf` (English) and `FR_SRD_CC_v5.2.1.pdf` (official French translation), with their text extracted next to them (`.txt`). **Always use the exact terms of each document** (e.g. Insight = « Intuition », Quarterstaff = « Bâton de combat », Weapon Mastery = « Bottes d’arme »). SRD units follow each document: feet/pounds/GP in English, meters/kilograms/po in French (5 ft = 1,50 m, 1 lb = 0,5 kg).
- Libraries never return user-facing `string`s: they return `LocalizedText` (`Rpg.Localization`) and throw `LocalizedException`; only the presentation layer (CLI, server endpoints, web components) picks a `Language`. Build composite texts with `LocalizedText.Create(l => l.Pick(fr, en))`. `LocalizedText.ToString()` shows both languages on purpose — seeing "x | y" in output means a language was not chosen.
- Content JSON: every name/description/prompt is `{ "fr": "…", "en": "…" }`; a missing translation fails at load time. Player-written content is monolingual (`"language"` + plain strings).
- CLI: `--lang fr|en` or `RPG_LANG` (default en). Server: `?lang=` then `Accept-Language`. Web: `UiLanguage` service + `LocalizedComponent` base class (`T(fr, en)`).

## Solution (`Rpg.slnx`, all net10.0)

| Project | Role |
|---|---|
| `src/Rpg.Localization` | `Language`, `LocalizedText`, `LocalizedException`, `TextKeys.Normalize`; no dependencies |
| `src/Rpg.Core` | Dice, random tables, rule system abstraction |
| `src/Rpg.Tactics` | Fights on a grid without any rule: map, paths, sight and cover, areas, procedural maps |
| `src/Rpg.AI` | `ILlmProvider` and providers without heavy dependencies (OpenAI-compatible, Claude Code, Codex, Server Test Model, scripted), `IModelSet` / `ModelRole` |
| `src/Rpg.AI.Providers` | `LlmProviderFactory`, `LlmDiagnostics` and the Anthropic provider with its SDK: kept out of the browser demo |
| `src/Rpg.AI.Configuration` | Model settings kept on a player's machine (`ModelSettings`, `ModelDetection`, `SecretProtector`, `JsonFile<T>`), no UI |
| `src/Rpg.Game` | GM loop (`GameEngine`, `GameSession`), world, story memory, adventures/worlds/campaigns, party, automatic player, bench; `IDocumentStore` |
| `src/Rpg.Contracts` | DTOs shared by server and web client (no logic), one file per domain |
| `src/Rpg.Storage` | Saves database: `SavesDatabase` (`<saves>/saves.db`, spaces, move, backup) and `SqliteDocumentStore` (`IDocumentStore` over `Microsoft.Data.Sqlite`) |
| `src/Rpg.Hosting` | `GameHost` (games, characters, content and their DTO views for one player), `ContentViews`, `LlmTraceStore`; `IPlayerSpace` = what comes from accounts (storage, quotas). No ASP.NET: shared by the server and the browser demo |
| `src/Rpg.Cli.Abstractions` | `CliArgs`, `CliOptions`, `ICliModule`, `CliContext`, console creation wizard |
| `src/Rpg.Cli` | Console app `rpg`: generic commands (`systems`, `roll`, `llm`, `play`, `author`, `mcp`, `bench`), dispatches the rest to the system's module |
| `src/Rpg.Mcp` | MCP servers: content creation (`rpg mcp`), game world read-only (`rpg mcp world <game>`) |
| `src/Rpg.Server.Data` | EF Core SQLite database of the server (accounts, invitations, bridge tokens, model choices, settings) |
| `src/Rpg.Server` | ASP.NET Core minimal API + SignalR hubs, runs games (`GameHost`), hosts `Rpg.Web`; http://localhost:5000 |
| `src/Rpg.Web` | The web interface: Razor class library (pages, components, services), no rule system |
| `src/Rpg.Web.Client` | Blazor WebAssembly app of the server (same origin as the API) |
| `src/Rpg.Web.Demo` | Blazor WebAssembly app of Soroto in the browser (on Soroto's site through `deploy/deploy-ovh.ps1` and on GitHub Pages, the main way to play): engine in the page, `DemoBackend`, the visitor's own model (`PageModels`), no server |
| `src/Rpg.Desktop` | Shared Avalonia 11 components (UI in C#, no AXAML) |
| `src/Rpg.Bridge` | `soroto-bridge`: lends a player's own models (Claude Code, Codex…) to the web page (local API with a key) and to a server |
| `src/Rpg.Local` | `soroto`: Soroto on the player's machine (server in local mode in its own process, tray icon, the machine's models) |
| `src/Rpg.ServerManager` | `soroto-server`: database, accounts, publishing and running the server |
| `systems/Srd521/src/Rpg.Systems.Srd521` | SRD 5.2.1 rules + content + `Srd521System` |
| `systems/Srd521/src/Rpg.Systems.Srd521.Cli` | SRD commands for the CLI (`Srd521CliModule`) |
| `systems/Lih99/src/Rpg.Systems.Lih99` | LIH99 rules + content + `Lih99System` |
| `systems/Lih99/src/Rpg.Systems.Lih99.Cli` | LIH99 commands for the CLI (`--system lih99`) |
| `tests/*`, `systems/*/tests/*` | xUnit; **no test may require a running model** (use `ScriptedProvider`) |

`Directory.Build.props` sets net10.0, nullable, implicit usings and **TreatWarningsAsErrors**.

## Commands

```powershell
dotnet build Rpg.slnx
dotnet test Rpg.slnx

# Web (API + client) on http://localhost:5000 — Development environment required when not published (launch profile sets it)
dotnet run --project src/Rpg.Server -- db migrate          # account database first (refuses to start without it)
dotnet run --project src/Rpg.Server -- invite me@example.com --BaseUrl http://localhost:5000   # prints the invitation link
dotnet run --project src/Rpg.Server
dotnet tool run dotnet-ef migrations add <Name> --project src/Rpg.Server.Data   # after changing the database model

# CLI
dotnet run --project src/Rpg.Cli -- systems
dotnet run --project src/Rpg.Cli -- roll 1d20+5 --adv --seed 42
dotnet run --project src/Rpg.Cli -- character create            # interactive, saves to ./saves/saves.db (space srd-5.2.1)
dotnet run --project src/Rpg.Cli -- check Thorin stealth --dc 15 --lang en
dotnet run --project src/Rpg.Cli -- llm ping --preset lmstudio

# Game with the GM (saved in ./saves/saves.db)
dotnet run --project src/Rpg.Cli -- play new Thorin --adventure willowford-shrine --preset lmstudio --model qwen4-35b-a3b
dotnet run --project src/Rpg.Cli -- play continue thorin --preset lmstudio [--no-highlights] [--no-suggestions]
dotnet run --project src/Rpg.Cli -- play new Mira --adventure willowford-shrine --preset claude-code --model sonnet --timeout 600
dotnet run --project src/Rpg.Cli -- play new Pip --llm mock --script systems/Srd521/scenarios/sanctuaire-fr.json --seed 4   # no model
dotnet run --project src/Rpg.Cli -- play adventures            # or: play worlds / play campaigns
dotnet run --project src/Rpg.Cli -- play quests escort --world sunreach-lands --place highcairn --levels 3,3 --seed 1   # a generic quest as the engine fills it
dotnet run --project src/Rpg.Cli -- play auto Thorin --world sunreach-lands --quest escort --place highcairn --preset lmstudio --model qwen4-35b-a3b --seed 1   # play one; --quests 2 without --quest: a free game, two quests

# Content written by a chatbot / MCP
dotnet run --project src/Rpg.Cli -- author prompt world --request "Un archipel nordique" --out prompt.txt
dotnet run --project src/Rpg.Cli -- author import answer.txt
dotnet run --project src/Rpg.Cli -- author generate world --request "Un archipel nordique" --preset claude-code --model sonnet --timeout 600
dotnet run --project src/Rpg.Cli -- author portraits world my-world --image-preset sd-cpp --preset lmstudio --model qwen4-35b-a3b   # its characters' portraits; or --npc ada --file ada.png; generate … --portraits
dotnet run --project src/Rpg.Cli -- mcp config

# Pictures shipped with a system (creatures, named NPCs): systems/<Name>/pictures/prompts.json, then what is missing is drawn (sd-server, port 1235)
python tools/pictures.py Srd521 [--only wolf,willowford-shrine/bertha --force] [--sheet out.jpg]

# Balance (no model), GM bench, automatic player
dotnet run --project src/Rpg.Cli -- simulate all --seeds 200 [--companions auto] [--allies] [--scene-light] [--map [theme]] [--classes fighter,rogue] [--log]
dotnet run --project src/Rpg.Cli -- bench run all --preset lmstudio --model qwen4-35b-a3b --judge-preset claude-code --judge-model sonnet --timeout 600
dotnet run --project src/Rpg.Cli -- bench run shrine-inn-en --llm walkthrough      # no model; also: bench list|judge|compare
dotnet run --project src/Rpg.Cli -- bench run all --cases systems/Srd521/bench/fr ...   # French bench: only when explicitly asked (English is the target)
dotnet run --project src/Rpg.Cli -- play auto Thorin --campaign willow-vale-chronicles --preset lmstudio --model qwen4-35b-a3b --seed 1 [--max-inputs 400] [--force-progress 30] [--vary]
dotnet run --project src/Rpg.Cli -- play auto continue thorinauto

# Fight against SRD monsters (turn by turn, or --auto; --save writes HP/uses/XP back)
dotnet run --project src/Rpg.Cli -- combat Thorin --monsters "2 goblin-warrior, wolf:far" --seed 1 [--auto] [--save] [--light ténèbres] [--map [theme]]

# Release: the tag makes GitHub build the packages (GitHub Release) and the page (GitHub Pages); then the page on Soroto's site over SFTP (deploy/secret.ini)
git tag v0.1.1; git push origin v0.1.1
.\deploy\deploy-ovh.ps1 -Version 0.1.1 [-SkipBuild] [-KeepStale]
```

A release lives in two places (details in [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md)): **GitHub** has the packages (GitHub Release, `release.yml`) and a copy of the page (GitHub Pages, `pages.yml`), both built from the tag `v*`; **Soroto's site**, https://www.ratzngodz.fr/soroto/ (an OVH hosting of 100 MB), has only the page, whose "Download" link goes to the GitHub Release. Both pages show the version at the top right. The update notice of `soroto` and `soroto-bridge` reads the latest GitHub Release (`Program.Repository`); `Program.Site` of `soroto` is the page it opens.

When running the CLI with `--no-build`, rebuild first: the CLI bin holds its own copies of the library DLLs.
The CLI character wizard reads answers line by line: it can be scripted by piping input (see `systems/Srd521/tests/Rpg.Systems.Srd521.Cli.Tests`).

## Content licensing

Each system's content must respect its license and display its attribution (`IRuleSystem.Attribution`, empty for LIH99, which is under Soroto's own license). SRD 5.2.1: CC-BY-4.0, official attribution statement in both languages (system README, web footer, `rpg systems`); never use the "D&D" trademark in product naming; "compatible 5E" is acceptable.

## Local models

The app does not load GGUF files directly (`models/`, gitignored): serve them through Ollama, LM Studio or llama.cpp server and point the app at its OpenAI-compatible URL.
