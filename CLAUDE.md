# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Solution structure

Five projects in `RPGStoryMaker.sln`:

| Project | Type | Target | Role |
|---|---|---|---|
| `StoryMaker` | Class library | net10.0 | Core domain + LLM integration |
| `Backend` | ASP.NET Core Web | net10.0 | REST API + static file host |
| `Frontend` | Blazor WebAssembly | net8.0 | Browser UI |
| `LlamaConsole` | Console exe | net10.0 | Interactive story loop for manual testing |
| `StoryMakerTests` | xUnit | net10.0 | Integration tests (require real models) |

## Build & run commands

```powershell
# Build entire solution
dotnet build RPGStoryMaker.sln

# Run backend (serves API + frontend static files on http://localhost:5000)
dotnet run --project backend/Backend.csproj

# Run frontend dev server (hot-reload; talks to backend at http://localhost:5000)
dotnet run --project frontend/Frontend.csproj

# Run interactive story loop in console
dotnet run --project LlamaConsole/LlamaConsole.csproj

# Run tests (require GGUF model files to be present on disk)
dotnet test StoryMakerTests/StoryMakerTests.csproj

# Run a single test
dotnet test StoryMakerTests/StoryMakerTests.csproj --filter "FullyQualifiedName~CanCreateWrapper"
```

## Architecture

### Core library (`StoryMaker`)

#### LLM layer (`Agents/`)

- `LLMModel`: loads a GGUF file via LLamaSharp; holds `LLamaWeights` and creates `LLamaContext` instances via `CreateContext()`
- `LLMAgent`: wraps one `LLamaContext` + `ChatSession`; each agent has its own isolated context and conversation history; call `StartSession(ChatHistory)` then `GenerateAnswer(prompt)`
- `LLMFactory`: singleton model cache keyed by name (`GetDarkChampionModel()`, `GetGemmaModel()`); `CreateDarkChampion()` / `CreateGemma()` are backward-compat helpers that wrap a new `LLMAgent` around the cached model

**Context isolation rule**: one `LLMAgent` = one context. The Narrator and each `AgentPlayer` get a brand-new `LLMAgent` (hence a fresh context) at the start of every scene. Past scenes are injected as a text summary in the system prompt, not carried as live context.

#### Domain layer (`Games/`, `Actors/`)

**Scene lifecycle** (managed by `Coordinator`):

```
StartScene(type, title)
  → resets all players via Player.ResetForScene(context)
  → Narrator creates new LLMAgent, generates opening
NextTurn()        → alternates player actions / narrator narration
FastEndScene()    → narrator concludes + summarizes + suggests next scene
EndScene()        → narrator summarizes (natural end)
```

Key classes:
- `Scene`: holds `SceneType`, title, `List<SceneTurn>`, and an optional `Summary` set when the scene closes
- `SceneTurn`: immutable record of one turn (`CharacterName`, `Content`, `IsNarration`)
- `StoryContext`: accumulates `ArchivedSummaries` across scenes; injected into every new agent's system prompt
- `Narrator`: creates a new `LLMAgent` per scene; exposes `StartScene`, `ContinueScene`, `FastEndScene`, `SummarizeScene`, `SuggestNextScene` (all async)
- `Coordinator`: orchestrates the turn loop; holds `CurrentScene` and `StoryContext`

**Player types** (`Actors/`, namespace `StoryMaker.Players`):
- `Player` (abstract): `Name`, `Description`, `Class`, `RequestAction(narration)`, `ResetForScene(context)`
- `AgentPlayer`: LLM-backed; `ResetForScene` creates a new `LLMAgent` with the character's system prompt + context summary
- `HumanPlayer`: event-based; raises `ActionRequested` event when the game loop needs input; caller calls `SubmitAction(string)` to unblock (console: synchronous ReadLine; Blazor: UI event)

#### Localization (`Localization/`)

`LocalizedStrings` is an abstract base with English defaults. `FrenchLocalizedStrings` overrides all prompts. The active language is registered as a DI singleton in the backend (`FrenchLocalizedStrings` by default). Pass it into `Narrator`, `AgentPlayer`, and `Coordinator`.

Key strings that must stay consistent: `NarratorSuggestNextScenePrompt` — the response is parsed line-by-line for `TYPE:`, `TITRE:`/`TITLE:`, `DESCRIPTION:`. If the format changes in the prompt, update `Narrator.ParseSceneSuggestion` accordingly.

### Backend (`backend`)

Minimal ASP.NET Core; all endpoints in `FrontendConnection.Register(app)`.

- `LLMManager` (singleton): loads `DarkChampion` model at startup, holds a dedicated `LLMAgent` for the `/api/message` chat endpoint
- `GameService` (singleton): in-memory lists of worlds and players
- `LocalizedStrings` (singleton, `FrenchLocalizedStrings`): injected into character creation
- Frontend static files served from `../frontend` via `PhysicalFileProvider`

Endpoints: `POST /api/message`, `GET /api/llm/diagnostics`, `POST /api/worlds`, `POST /api/characters`

### Frontend (`frontend`)

Blazor WebAssembly (net8.0). No reference to `StoryMaker` — communicates via HTTP/JSON only. `HttpClient` base address hardcoded to `http://localhost:5000`.

Tabs: **Chat** (`/api/message`), **Monde**, **Personnages** (stored in browser `localStorage`).

## Model files

```
C:\DEV\RPGStoryMaker\models\
  Llama Dark Champion\L3.2-8X3B-MOE-Dark-Champion-Inst-18.4B-uncen-ablit_D_AU-Q4_k_s.gguf
  Gemma\gemma-3-4b-it-Q4_K_M.gguf
```

Path hardcoded in `LLMFactory.GetModelsDirectory()`. Integration tests require model files — `CanCreateWrapper` is the only test that passes without them (expects `FileNotFoundException`).

## LlamaConsole commands (runtime)

| Input | Effect |
|---|---|
| Enter (empty) | Advance one turn |
| `/end` | Fast-end scene: narrator concludes, summarizes, proposes next scene |
| `/quit` | Exit |
