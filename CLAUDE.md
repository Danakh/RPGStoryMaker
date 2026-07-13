# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Solution structure

Five projects in `RPGStoryMaker.sln`:

| Project | Type | Target | Role |
|---|---|---|---|
| `StoryMaker` | Class library | net10.0 | Core domain + LLM integration |
| `Backend` | ASP.NET Core Web | net10.0 | REST API + JSON persistence + static file host |
| `Frontend` | Blazor WebAssembly | net8.0 | Browser UI |
| `LlamaConsole` | Console exe | net10.0 | Interactive story loop for manual testing |
| `StoryMakerTests` | xUnit | net10.0 | Parsing unit tests + integration tests (integration tests require real models) |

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

# Run all tests (integration tests require GGUF model files on disk)
dotnet test StoryMakerTests/StoryMakerTests.csproj

# Run only the tests that do NOT need model files
dotnet test StoryMakerTests/StoryMakerTests.csproj --filter "FullyQualifiedName~NarratorParsingTests|FullyQualifiedName~CanCreateWrapper"
```

## Product concept

Interactive (or AI-driven) story generation. One character is the **protagonist**; the player can control them or hand control to the AI **at any time** (toggle). Stories are split into **chapters** and **scenes**, archived as summaries. The **narrator LLM decides on its own** when a chapter ends (via the next-scene suggestion). Scene types are **configurable per story** (default list of 5). The player can ask the narrator to **cut a scene short** (`SkipScene`). Both the player and the narrator can create characters (name, main occupation, motivations, optional traits). Player-defined **story traits** must strongly shape the story. The recommended active party is 2–4 companions.

## Architecture

### Core library (`StoryMaker`)

#### LLM layer (`Agents/`)

- `LLMModel`: loads a GGUF file via LLamaSharp v0.25.0 (CUDA12 backend); context size 4096; GPU layers 0 (CPU inference).
- `LLMAgent`: wraps one `LLamaContext` + `ChatSession`; isolated context per agent; `StartSession(ChatHistory)` then `GenerateAnswer(prompt)`. Anti-prompt `["User:"]`; default max tokens 256.
- `LLMFactory`: singleton model cache (`GetDarkChampionModel()`, `GetGemmaModel()`); models directory hardcoded in `GetModelsDirectory()`.

**Context isolation rule**: one `LLMAgent` = one context. The narrator and each AI character get a brand-new `LLMAgent` at the start of every scene (or on resume). Past chapters/scenes are injected as text summaries in the system prompt, never carried as live context.

#### Data model (`RawData/`)

Plain serializable DTOs, used both for JSON persistence and the API:

- `StoryData`: the whole story — `World`, `Protagonist`, `Companions`, `SecondaryCharacters` (created during play, story-local), `Traits` (player story directives), `SceneTypes` (per-story list), `Chapters`, `ProtagonistControlledByHuman`.
- `ChapterData` → `SceneData` (string `Type`, `Title`, `Summary`, `Turns`, `IsEnded`) → `TurnData` (`CharacterName`, `Content`, `IsNarration`).
- `CharacterData`: `Name`, `Occupation`, `Motivations`, `Description`, `Traits`.
- `WorldData`: `Name` + `Description` (background/lore).
- Scene types are **strings** validated against `StoryData.SceneTypes` (no enum).

#### Domain layer (`Games/`, `Actors/`)

- `StoryEngine` (replaces the old `Coordinator`): orchestrates one story. All durable state lives in `StoryData`; the engine only holds live agents.
  - Turn loop: narration → protagonist (human input if `ProtagonistControlledByHuman`, else AI) → each companion (AI) → narration…
  - `StartStory()` / `StartNextScene(type, title)` — creates a new chapter first if the narrator closed the previous one.
  - `NextTurn()` (throws if `IsWaitingForHuman`; use `SubmitHumanAction`), `SkipScene()`, `SetProtagonistControl(bool)`.
  - `SkipScene()` = conclusion + scene summary + **NPC extraction** (new characters added to `SecondaryCharacters`, best-effort) + next-scene suggestion incl. the **chapter-end decision**; on chapter end, also generates the chapter summary.
  - `Resume()` rebuilds all agents for a story loaded from disk; the open scene's transcript is injected into system prompts and the round position is reconstructed from the trailing non-narration turns.
- `Narrator`: one fresh `LLMAgent` per scene. `StartScene`, `ResumeScene`, `ContinueScene`, `ConcludeScene`, `SummarizeScene`, `SummarizeChapter`, `SuggestNextScene`, `ExtractNewCharacters`. Line-based parsing (`ParseSceneSuggestion`, `ParseCharacters`) is `internal` and unit-tested (`NarratorParsingTests`, no model needed).
- `PromptBuilder`: composes narrator/character system prompts from `StoryData` (world, story traits, character sheets, chapter/scene summaries, optional open-scene transcript).
- `CharacterActor` (`Actors/`, namespace `StoryMaker.Players`): runtime wrapper around one `CharacterData`; `ResetForScene(story, includeSceneTranscript)` + `GenerateAction(narration)`. The protagonist is also a `CharacterActor` — human control is decided turn by turn by the engine, not by the class.

#### Localization (`Localization/`)

`LocalizedStrings` (English defaults) / `FrenchLocalizedStrings` — registered as DI singleton in the backend (French by default). Contains all prompts, prompt-section templates, the parsing keyword arrays (`TITRE`/`TITLE`, `CHAPITRE`/`CHAPTER`, `NOUVEAU`/`NEW`, `AUCUN`/`NONE`…) and `DefaultSceneTypes`. **`NarratorSuggestNextScenePrompt` and `NarratorExtractCharactersPrompt` must stay consistent with `Narrator` parsing and its keyword arrays.**

### Backend (`backend`)

Minimal ASP.NET Core; all endpoints in `FrontendConnection.Register(app)`. Binds http://localhost:5000 (`Program.OverrideUrl.cs`).

- `DataStore` (singleton): JSON file persistence under `backend/data/` (gitignored) — `worlds.json`, `characters.json`, `stories/{id}.json`. Worlds/characters cached in memory; stories read/written per file.
- `GameSession` (singleton): the one story currently being played; bridges HTTP to `StoryEngine` and **saves the story file after every mutation**. `OpenStory` generates the opening narration for a new story, or calls `Resume()` for an existing one.
- `LLMManager` (singleton): loads the `DarkChampion` model lazily (first resolution) + dedicated agent for `/api/message`.

Endpoints:

| Method | Path | Purpose |
|---|---|---|
| `POST` | `/api/message` | Freeform chat (LLMManager's agent) |
| `GET` | `/api/llm/diagnostics` | `{ available: bool }` |
| `GET/POST` | `/api/worlds`, `DELETE /api/worlds/{id}` | Worlds CRUD (POST upserts by `Id`) |
| `GET/POST` | `/api/characters`, `DELETE /api/characters/{id}` | Characters CRUD (POST upserts by `Id`) |
| `GET` | `/api/scene-types/defaults` | Default scene types (localized) |
| `GET/POST` | `/api/stories`, `GET/DELETE /api/stories/{id}` | Story list (summaries) / create / read / delete |
| `POST` | `/api/stories/{id}/open` | Open or resume a story → `StoryStateResponse` (full transcript state) |
| `GET` | `/api/game/state` | Current `StoryStateResponse` |
| `POST` | `/api/game/advance` | One turn → `GameTurnResponse` (or `WaitingForHuman`) |
| `POST` | `/api/game/action` | Submit the human protagonist's action |
| `POST` | `/api/game/control` | Toggle human/AI protagonist control |
| `POST` | `/api/game/skip-scene` | Cut scene short → `SkipSceneResponse` (conclusion, summaries, new NPCs, suggestion, chapter end) |
| `POST` | `/api/game/next-scene` | Start next scene from type/title |

### Frontend (`frontend`)

Blazor WebAssembly (net8.0). No reference to `StoryMaker` — HTTP/JSON only; all data lives server-side (no localStorage).

- `Program.cs`: `HttpClient` base `http://localhost:5000`, 120 s timeout; `ServerConnection` scoped service.
- `Utils/ServerConnection.cs`: API wrapper + all DTO mirrors of the backend contracts.
- `Pages/Index.razor`: three tabs — Histoires / Personnages / Mondes.
- `Shared/StoryTab.razor`: story list (resume/delete) + creation wizard (title, world, protagonist, companions with 2–4 warning, story traits one-per-line, editable scene types prefilled from `/api/scene-types/defaults`, human-control checkbox) + hosts `PlayView`.
- `Shared/PlayView.razor`: game UI — chapter/scene header, human-control toggle, "Abréger la scène" button, transcript (past chapters/scenes rendered as summary system messages, open scene in full), human input when it's the player's turn, next-scene panel (narrator suggestion prefilled, type/title editable).
- `Shared/CharacterTab.razor` / `WorldTab.razor`: CRUD forms against the API (characters: name, occupation, motivations, comma-separated traits, description).

### Console application (`LlamaConsole`)

Builds a sample `StoryData` in code (not persisted) and runs the `StoryEngine` loop.

| Input | Effect |
|---|---|
| Enter (empty) | Advance one turn |
| `/end` | Skip scene: conclusion, summary, NPC extraction, next-scene proposal |
| `/ia` | Toggle protagonist control human ↔ AI |
| `/quit` | Exit |

## Model files

```
C:\DEV\RPGStoryMaker\models\
  Llama Dark Champion\L3.2-8X3B-MOE-Dark-Champion-Inst-18.4B-uncen-ablit_D_AU-Q4_k_s.gguf
  Gemma\gemma-3-4b-it-Q4_K_M.gguf
```

Path hardcoded in `LLMFactory.GetModelsDirectory()`. Tests that pass without model files: `CanCreateWrapper` (expects `FileNotFoundException`) and `NarratorParsingTests`. `StoryEngineIntegrationTests.FullSceneLifecycle_WithGemma` runs a full scene lifecycle against Gemma (slow, CPU). Both model chat tests expect French responses (`"Test reussi"`).
