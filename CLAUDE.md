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

- `LLMModel`: loads a GGUF file via LLamaSharp v0.25.0 (CUDA12 backend); holds `LLamaWeights` and creates `LLamaContext` instances via `CreateContext()`. Context size fixed at 4096 tokens; GPU layers set to 0 (CPU inference by default).
- `LLMAgent`: wraps one `LLamaContext` + `ChatSession`; each agent has its own isolated context and conversation history; call `StartSession(ChatHistory)` then `GenerateAnswer(prompt)`. Anti-prompt `["User:"]` stops generation. Default max tokens: 256.
- `LLMFactory`: singleton model cache keyed by name (`GetDarkChampionModel()`, `GetGemmaModel()`); `CreateDarkChampion()` / `CreateGemma()` are backward-compat helpers that wrap a new `LLMAgent` around the cached model.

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
- `Narrator`: creates a new `LLMAgent` per scene; exposes `StartScene`, `ContinueScene`, `FastEndScene`, `SummarizeScene`, `SuggestNextScene` (all async). `ParseSceneSuggestion()` parses the next-scene suggestion line-by-line (see Localization section).
- `Coordinator`: orchestrates the turn loop; holds `CurrentScene` and `StoryContext`; tracks `CurrentPlayer` and `IsNarratorTurn`; exposes `SubmitHumanAction(string)` for web API integration
- `Game`: container holding `World`, a list of `Player`s, and `CompletedScenes`
- `World`: holds world name and description

**Player types** (`Actors/`, namespace `StoryMaker.Players`):
- `Player` (abstract): `Name`, `Description`, `Class`, `RequestAction(narration)`, `ResetForScene(context)`
- `AgentPlayer`: LLM-backed; `ResetForScene` creates a new `LLMAgent` with the character's system prompt + context summary
- `HumanPlayer`: event-based; raises `ActionRequested` event when the game loop needs input; caller calls `SubmitAction(string)` to unblock (console: synchronous ReadLine; Blazor: UI event)

#### Raw data DTOs (`RawData/`)

`WorldData` and `CharacterData` are plain data records used by the API and localStorage. `CharacterData` includes an `IsHuman` flag to distinguish `HumanPlayer` from `AgentPlayer` at creation time.

#### Localization (`Localization/`)

`LocalizedStrings` is an abstract base with English defaults. `FrenchLocalizedStrings` overrides all prompts. The active language is registered as a DI singleton in the backend (`FrenchLocalizedStrings` by default). Pass it into `Narrator`, `AgentPlayer`, and `Coordinator`.

`NarratorSuggestNextScenePrompt` must remain consistent with `Narrator.ParseSceneSuggestion`: the LLM response is parsed line-by-line for `TYPE:`, `TITRE:`/`TITLE:`, `DESCRIPTION:`. French locale also accepts `SceneType` aliases `"Épreuve"` → `Trial` and `"Autre"` → `Other`.

### Backend (`backend`)

Minimal ASP.NET Core; all endpoints in `FrontendConnection.Register(app)`.

DI registrations (all singletons):
```csharp
builder.Services.AddSingleton<LocalizedStrings, FrenchLocalizedStrings>()
builder.Services.AddSingleton<LLMManager>()
builder.Services.AddSingleton<GameService>()
builder.Services.AddSingleton<GameSession>()
```

Key services:
- `LLMManager`: loads `DarkChampion` model at startup; holds a dedicated `LLMAgent` for the `/api/message` chat endpoint
- `GameService`: in-memory lists of worlds and players; factory methods for world/character creation from `WorldData`/`CharacterData`
- `GameSession`: holds the active `Coordinator` instance; exposes `StartGame()`, `Advance()`, `FastEndScene()`, `SubmitHumanAction()` — all game state lives here (not persisted)
- Frontend static files served from `../frontend` via `PhysicalFileProvider` with default files enabled

Full endpoint list:

| Method | Path | Purpose |
|---|---|---|
| `POST` | `/api/message` | Freeform chat (uses LLMManager's dedicated agent) |
| `GET` | `/api/llm/diagnostics` | Returns `{ available: bool }` |
| `POST` | `/api/worlds` | Create world from `WorldData` |
| `POST` | `/api/characters` | Create player from `CharacterData` |
| `POST` | `/api/game/start` | Start game; returns `GameTurnResponse` |
| `POST` | `/api/game/advance` | Advance one turn; returns `GameTurnResponse` |
| `POST` | `/api/game/action` | Submit human player action |
| `POST` | `/api/game/fast-end` | Fast-end scene; returns `FastEndResponse` (conclusion + suggestion) |
| `POST` | `/api/game/next-scene` | Start next scene from type/title |

### Frontend (`frontend`)

Blazor WebAssembly (net8.0). No reference to `StoryMaker` — communicates via HTTP/JSON only.

- `Program.cs`: configures `HttpClient` with base address `http://localhost:5000` and 120-second timeout (to accommodate slow LLM responses); registers `ServerConnection` as a scoped service
- `Utils/ServerConnection.cs`: HTTP client wrapper for all API calls; defines all request/response DTOs (`GameStartRequest`, `GameTurnResponse`, `FastEndResponse`, etc.)
- `Pages/Index.razor`: main shell with three tabs
- `Shared/Chat.razor`: full game UI — setup panel → scene header → message list (color-coded: italic/gray narration, green agent actions, blue human actions) → human input form (`WaitingForHuman`) → scene suggestion panel after scene ends
- `Shared/WorldTab.razor`, `CharacterTab.razor`: forms for creating worlds/characters

**localStorage keys**:
- `worlds` — JSON array of `WorldData`
- `characters` — JSON array of `CharacterData`

Default first scene: exploration type, titled `"Le début de l'aventure"`.

### Console application (`LlamaConsole`)

Standalone net10.0 app; creates one `HumanPlayer` (Dan) and one `AgentPlayer` (Roxy), then runs the `Coordinator` loop.

| Input | Effect |
|---|---|
| Enter (empty) | Advance one turn |
| `/end` | Fast-end scene: narrator concludes, summarizes, proposes next scene |
| `/quit` | Exit |

## Model files

```
C:\DEV\RPGStoryMaker\models\
  Llama Dark Champion\L3.2-8X3B-MOE-Dark-Champion-Inst-18.4B-uncen-ablit_D_AU-Q4_k_s.gguf
  Gemma\gemma-3-4b-it-Q4_K_M.gguf
```

Path hardcoded in `LLMFactory.GetModelsDirectory()`. Integration tests require model files — `CanCreateWrapper` is the only test that passes without them (expects `FileNotFoundException`). Both model tests expect French responses (`"Test reussi"`).
