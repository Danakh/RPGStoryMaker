# Architecture — upcoming refactorings and architectures, per milestone

This document goes with the [roadmap](ROADMAP.md): for each milestone, it says **what must be restructured in the existing code** and **which architecture to set up** before writing the features. It describes neither what is done (see the `CLAUDE.md` files) nor the functional detail (see the roadmap). Written on 2026-11-11, updated on 2026-11-24 (milestones renumbered like the roadmap) then on 2026-12-01 (milestone 3 split: testing from GitHub, then 3bis).

Like the roadmap, it keeps only what remains: a finished piece of work leaves this page, its result is described in the concerned project's `CLAUDE.md`.

## 1. Current state

### What holds well and must not change

| Asset | Why keep it |
|---|---|
| Layers `Rpg.Localization` ← `Rpg.Core` ← `Rpg.AI` ← `Rpg.Game` ← systems ← applications, checked by `IsolationTests` | No cycle, no system referenced from `src/`; the whole plan below complies with it |
| "The engine arbitrates, the LLM narrates": constrained JSON answer, actions validated on a cloned world, randomness through `IRandomSource` | This is what makes the game testable without a model and replayable from a seed |
| Effects as data (`Grant`, `SpellEffect`, `ItemUse`), sheet = decisions + state, derived values never stored | The only way to handle ≈ 340 spells, ≈ 330 monsters, 20 levels |
| Fixed content copied into the save, dynamic state beside it | Games do not break when the content changes |
| Structured views (`CharacterView`, `EncounterView`) and text commands shared by the web, the CLI and the automatic player | A single way into the engine; grid mode and party control go through it |
| Scripted scenarios and golden event log | The safety net of every refactoring below |

### Pain points

Measures taken on the code on 2026-11-24 (lines).

| # | Finding | Measure | Hinders |
|---|---|---|---|
| T1 | **`GameEngine` does everything**: dialogue with the GM and corrections, safety nets, applying actions, adventure (scenes, rewards, forced progress, campaign chaining), memory and summaries, time, encounters, party — split into partial files, but **a single class** and a single shared state | ≈ 2,900 lines in 10 files | Milestones 3bis (model per turn, trade), 5 (oracle, events, limits, going back): all plug into that same turn |
| T3 | **Combat geometry inside `Fight`**: positions per creature (line of zones, `RangeBetween` between two combatants) read and written directly in `Fight` and `Combatant` | `Range` / `Advance` / `RangeBetween` in dozens of SRD files | Milestone 4 (grid) |
| T4 | **"Party side" and "has a sheet"** separated (`CombatSide.Ally`, `OnPartySide` / `IsEnemy`, `IsPlayer` = has a sheet), but the rules read either the sheet (`Stats()`) or the stat block, without a common `ICreatureStats` | ≈ 200 uses of `IsPlayer` in the SRD | Summons in fights, complete Wild Shape |
| T5 | **Class features written in `Fight`**: one file per class (`FightMonk`, `FightPaladin`…); the ability registry carries the activatable abilities (command, buttons and tactic derived), but only four have their rules outside `Fight` | `Fight*.cs` ≈ 12,000 lines, `FightState` ≈ 160 properties | Milestone 2 (15 more levels) |
| T6 | **A game = a single JSON document rewritten whole at each step**, log included; listing games deserializes them all; undo keeps up to 10 complete copies of the game (`undo` collection) | ≈ 1 MB per game after a campaign | Milestones 3 (local, demo), 3bis (SQLite), 5 (branches) |
| T7 | **Four model roles** (`ModelRole`: GM, summarizer, author, judge); `rpg play` still wires its models by hand (`--summary-model`) | — | Milestone 3bis (model per turn, image, voice) |
| T8 | **Scattered game options**: `GameEngineOptions` (application, including `GmQuality`), server configuration (`Game:SuggestActions`, `Game:Quality`), CLI flags; nothing is kept per game | — | Milestones 4 (tactical mode), 5 (session zero, campaign options, iron mode) |
| T9 | **A fight's effects do not outlive it**: the SRD sheet has only one clock (`CharacterSheet.Effects`), but everything a fight models dies out with it | — | Milestone 2 (long effects of monsters and spells) |
| T10 | **Four vocabularies of effects** that say the same thing (damage, save, condition, healing): `SpellEffect`, `ItemUse`, monster actions, `hazard` | — | Milestone 2 (monsters, spells and magic items of high levels) |
| T11 | **Catalog in the GM's schema and prompt**: `start_combat` filtered by context (`GmContext`), but not `give_item` and the rest of the catalog | ≈ 250 monsters today, ≈ 330 eventually | Milestone 2, small models under grammar |
| T13 | **`GameHost` remains a single class** (characters, content, games, views; four partial files) | ≈ 570 lines in 4 files | Milestone 3bis (journal, map, trade); already in `Rpg.Hosting` |

### From partial file to class (T1, T13)

The partial files of `GameEngine` all share the class's fields. Each becomes a real class **when a milestone needs to plug into it**, not before: that need is what says which state belongs to it. The extraction is placed in the milestone that triggers it (target classes: `GmDialogue`, `IAnswerCheck`, `AnswerApplier`, `AdventureDirector`, `StoryKeeper`, `EncounterRunner`). Do not look for a generic pipeline of "turn modules": named classes are enough. Same approach for `GameHost` (`.Characters`, `.Content`, `.Views`).

### Dependency map between pieces of work

```
M1  generated scenes
M2  common effects (T10), clock after fights (T9), abilities out of Fight (T5), ICreatureStats (T4) ─▶ levels 6 to 20
M3  version in the build ─▶ update notice; GmPrompts in sections ─▶ prompt budget; IndexedDB, providers out of Rpg.AI ─▶ demo follow-up
M3b GmDialogue + IModelRouter ─▶ model per turn        SQLite (Rpg.Storage) ─▶ M5 branches
    PlayerKnowledge ─▶ journal, map, world MCP ─▶ M5 correctable memory
M4  IBattlefield (LineField then GridField), Rpg.Tactics ─▶ M6 dungeons, regions
M5  GameOptions (T8), imposed instructions (Directive + IAnswerCheck) ─▶ oracle, events, threats, limits
```

## 2. Milestone 1 — Close v1

### Generated scenes

`AdventureScene` has no mark of its own (the `generated-N` ids stand for one); the NPCs a generated scene introduces are created by the GM, not defined in the scene. `rpg play` still passes the GM as the author of generated scenes (see "Model per turn" in milestone 3bis).

## 3. Milestone 2 — Content and levels 6 to 20

No new architecture if the refactorings below are done: this is the test of the previous milestones' choices. Complexity budget: before each tranche, check that `Fight` (outside migrated abilities) no longer grows — if a tranche requires adding per-class code there, the ability registry has a gap to fill first.

### Common effect vocabulary (T10)

Monster actions are already data (`MonsterSaveAttackDefinition`: area, range, recharge, uses per day, half damage, condition and repeated save, `ConditionEnd`, `Worsens`, `MonsterHitSave`, traits in `Combat/FightMonsterTraits.cs`). What remains is the common family: a small family of SRD primitives — `Damage`, `Save` (success / failure → effects), `ApplyCondition` (duration, repeated save, end), `Heal`, `TemporaryHitPoints`, `Push`, `Recharge` — referenced by spell effects, item uses (potions and items whose effect is just a primitive), monster actions and `hazard`. New code uses the primitives, old code migrates when touched.

### Effect clock: what outlives the fight (T9)

`ActiveSpells`, `ItemEffects` and `ActiveConditions` stay the lists of what is active; `Effects` only carries the duration and the end. A fight puts out everything it models: when a monster or a spell inflicts a longer effect (a one-hour poison), `AfterFight` will have to **pour** it into `Effects` (`WithLastingCondition(condition, end, minutes, source)` exists for that) instead of putting it out. `EffectEnd.Dawn` is read by rests but nothing sets it yet.

### Activatable abilities: continue the migration (T5)

The registry carries class abilities; the combat command, the buttons (`UsableAbilities`, `UsableAbilitiesOn`) and the automatic tactic (`Tactic`, `TacticPhase`, `Fight.UseTacticalAbilities`) derive from it. Four have their rules written against `IRulesContext` (Second Wind, Lay on Hands, Survival, Divine Spark); the others still name the `Fight` method that runs them (`FightCheck` / `FightRun`, `EnemyCheck` / `EnemyRun`).

- **An ability leaves `Fight` when touched**: a real definition (`Feature`, `Cost`, `Run`) against `IRulesContext`, widened only by what it needs (set a condition, move, Concentration). Wild Shape and Rage have their outside-fight part against the context (`TimedEffect.OfAbility`), their in-fight part stays in `Fight` — merge them when combat reads these states from the sheet rather than from `Combatant`.
- **`CompanionTactics`** still calls Second Wind and Lay on Hands through their methods; to be plugged into `Tactic` when its rules change.
- **`special` spells**: the sheet's evaluator still reads a few ids of lasting effects (Mage Armor, Barkskin, Aid); to go through the handlers (`SpecialSpell`) when a new effect needs it.

### Common creature stats (T4)

`ICreatureStats` (AC, max HP, Speed, saves, resistances, senses, attacks, spell save DC and attack bonus — adapters over `CharacterStats` and `MonsterDefinition`) to remove the "sheet or stat block" branches. A prerequisite of high-level summons and of a complete Wild Shape. Spellcasting monsters were done without it: the monster path covers every generic effect shape (attack, rays, save, missiles, healing) and the special spells whose handler reads only the caster, the target and the DC (`SpecialSpell.ForMonsters`); a new special spell a monster needs gets that flag rather than code of its own.

### Targeting as data

Lasting spells on an ally go through `Spellcasting.AllyEffects` and `Receive`. With spells of level 4 and up (number of targets per slot level, any creature as target), move to a `TargetSpec` on spell and ability effects (self, ally, foe, creature; number; range); commands will then accept a target by number whatever its side, and `FightCommands.TrailingAlly` will go away.

### Combat engine

- **Richer turn order**: **ruled out in milestone 2b**, deliberately. Legendary actions (`Combat/FightLegendaryActions.cs`) are resolved like an ordinary Reaction right after another combatant's turn, without `TurnSlot`: the SRD 5.2.1 has no lair action at initiative 20 (the lair only changes the number of uses, Legendary Resistance and XP), so a slot would serve nothing today while it would touch `_order` / `_turnIndex`, read by dozens of files. To revisit the day a system has real lair actions at their own initiative — the tactical mode of milestone 4 is the first candidate.
- **Monster spells and the Multiattack**: a spell cast by a monster takes its whole action (`Fight.MonsterCastSpell`); stat blocks whose Multiattack replaces one attack with a spell (the dragons' Guiding Bolt, Scorching Ray, Mind Spike, Shatter) keep that spell as an attack or save action of the stat block. Letting `MultiattackTrait.Replace` name a spell would remove that duplication, once a third stat block needs it.
- **Player's choice during a resolution**: outside fights, a roll can wait for a choice (`GmRollResolution.Held` + `PendingChoices`). In fights, do not suspend a resolution (`Fight` would have to be reentrant): reactions by choice (Shield, Uncanny Dodge) become preferences on the sheet, like Heroic Inspiration.
- Morale: an engine rule (`Fight.HasMorale`, `MoraleDc`); a `morale` field of the stat block only if monsters must depart from it (fearless, cowardly).

### Sheet and content

- Multiclassing: one pool of hit dice per die type (today those of the initial class); any new "per level" computation of a class feature goes through `ClassLevel`.
- Catalog per context (T11): the place's terrain in `GmContext`; the rest is obtained through a search tool (world MCP) for models that can use it, or through a correction that offers close names. Same principle for items (`give_item`).
- Mounts: an owned mount stays an item (galloping on journeys); make it a creature of the party (a follower, like the Find Steed mount) when an adventure needs it.

### Tooling

`Pregenerated.AtLevel(n)` (automatic choices through `AutoChoices`) to run scenarios and simulations at any level; an automatic player pass per tranche.

## 4. Milestone 3 — Testing from GitHub

The two ways to try Soroto without building anything are in place: **at home** with `soroto` (the server's local mode), **in the browser** with the demo (`Rpg.Web.Demo`), which share `Rpg.Hosting`. What follows remains.

### First-run assistant (local Soroto)

- The Tools page of the local mode (`ModelsDto.Local`) reads the detection (`ModelDetection`, already done at the first start by `LocalModules`) and a table of recommendations **as data** (video memory tranche → recommended models, `ollama pull` command, LM Studio link; updated at each bench), not coded in the pages. Video memory is detected as best the platform allows (next to `Rpg.Desktop.AutoStart` and `SystemKeychain`), otherwise the player picks their tranche. Setting up models from the browser (today in the `soroto` window) requires routes of the local mode only: the API key then goes through the browser, which is on the same machine.

### Update notice, feedback

- **Update notice**: `UpdateCheck` (in `Rpg.AI.Configuration` or a small shared project) reads `api.github.com/repos/<repository>/releases/latest` without authentication, at most once a day (limit of 60 calls per hour per address), result cached, can be turned off. The repository is a setting of the application, never coded in the libraries.
- **Diagnostic export**: an endpoint of the local mode only (same filter as `/api/admin`), which assembles a zip (server log, trace of the game's model calls if active, game save, versions, model used). It holds neither key nor module URL: the zip goes through the same filter as what the bridge never transmits. The player opens it before attaching it to an issue.

### Online demo (GitHub Pages): what remains

The demo is done (`Rpg.Web.Demo`: the engine in the page, `DemoBackend` = `InProcessApi` + `WalkthroughGameMaster` + `MemoryDocumentStore` copied into localStorage; details in `src/Rpg.Server/CLAUDE.md`). **Deliberate departure from the plan**: "refactoring 2" (typed services `IGamesApi`… instead of URLs) was not done. The demo serves the same API in process: an `HttpMessageHandler` (`InProcessApi`) calls `GameHost` as the server's endpoints do. The pages did not change and still speak HTTP, and the route table exists twice (`Endpoints`, `InProcessApi`), which typed services would have required too (one HTTP implementation, one in memory). `ClientFeatures` replaces `IBackendFeatures` (no hubs, demo, suggested adventure, download link).

- **Storage**: localStorage caps at ≈ 5 MB; a short game with its 10 undo points weighs ≈ 1 MB. Move to IndexedDB (asynchronous: the in-memory store stays, the copy leaves without waiting) and offer export / import of a game.
- **Size**: ≈ 30 MB raw, ≈ 10 MB gzipped (GitHub Pages compresses on the fly). `Anthropic.dll` (10.8 MB) comes from `Rpg.AI` without serving the demo: move the providers into their own assemblies, or lazy loading. Trimming leaves our assemblies whole, `System.Text.Json` by reflection works.
- **The visitor's model (step 2)**: `OpenAiCompatibleProvider` goes through `HttpClient`, which works in the browser; streaming requires `SetBrowserResponseStreamingEnabled` on the request, and the demo has no hub (`ClientFeatures.LiveUpdates`): an `IGameObserver` plugged into the page will be needed. Targets: OpenRouter (the visitor's key, kept in the browser, nowhere else) and Ollama / LM Studio on the visitor's machine, which must allow the page's origin (`OLLAMA_ORIGINS`, LM Studio's CORS setting). Claude Code and Codex are impossible in the browser (local processes).

### Local models: prompt size budget

Nothing is in place: the GM's prompt has no limit (up to ≈ 116,000 characters at the end of a campaign, beyond the 24k context of a local model, which LM Studio then silently truncates). The model's context must be known (setting of the preset or of the bridge module), the prompt built in named sections ordered by usefulness so the least useful are cut first, and `usage.prompt_tokens` compared with what was sent to detect a truncation. The bench and the automatic player's report count the sections cut.

## 5. Milestone 3bis — Complete application

### SQLite persistence (T6)

**Document** storage: the save stays a JSON document (its shape changes at every milestone), SQLite brings the index, the transaction and incremental appends.

- New generic project `Rpg.Storage` (`Microsoft.Data.Sqlite`, no EF: few tables, no object model), implementation `SqliteDocumentStore` of `IDocumentStore`. `Rpg.Server.Data` keeps the accounts.
- **Light header**: `IDocumentStore.List` returns only the id and the date, `GameHost.List` and `rpg play list` deserialize each game. The header (title, character, adventure, turn) enters the contract with the `header` column. `GameHost.Store(systemId)` is the only place in the server that chooses the storage.
- A database **separate** from the accounts' (`saves.db` next to `soroto.db`): independent backups and restores, and the same database serves the CLI and the local installation without a mandatory notion of account.

| Table | Contents |
|---|---|
| `documents(space, collection, id, title, updated, header, json)` | games (state without the log), characters, worlds, campaigns, adventures |
| `game_events(space, game, seq, turn, json)` | append-only log — leaves the game document |
| `game_snapshots(space, game, turn, json)` | undo points (today the `undo` collection, complete copies) and branches (milestone 5) |
| `assets(space, game, id, kind, bytes)` | generated images and sounds |
| `usage(space, game, day, role, prompt_tokens, completion_tokens)` | token and cost tracking |

- `GameSession.Log` stays an in-memory list during a turn (the engine reads it back in about ten places); the repository only **rewrites** the state and **appends** the new events. Writing a step goes from ≈ 1 MB to a few KB.
- The file format stays an **exchange** format: `rpg saves export|import`, export of a game, tests. Migration: a tool that walks the per-account tree and fills the database, the files renamed and kept.

### MCP

- Creation MCP server over HTTP: the tools of `Rpg.Mcp` are already transport-independent; `MapMcp` in `Rpg.Server` under a token policy (same mechanism as bridge tokens, kind "mcp"), `ContentTools` built on the account's `IDocumentStore`. Route to add on purpose to the `NoRoute_IsAnonymous_ButThePublicOnes` test.
- World tools through the bridge: the bridge runs `claude` at the player's, the save is on the server. The bridge therefore provides a **local MCP relay** (`soroto-bridge mcp-world`, stdio) that forwards requests to the server through the hub (`WorldQuery`); `BridgeCallDto` carries "world tools requested", the bridge substitutes its own command. Protocol version to increment.

### Player views: journal and map

- `PlayerKnowledge` (core): **the** filter of what the player knows (NPCs met, known places, non-secret facts, summaries). Today it is "null context" in `GmPrompts.DescribeWorld`, and `CampaignGlossary.Of` for known places and NPCs (without secrets, factions or links); extract it as a class, used by the journal, the world MCP tools, correctable memory (milestone 5) and the export of a game. A test checks that no secret or hidden item gets out of it.
- `PlayerViews` (`Rpg.Hosting`, next to `ContentViews`): `JournalDto`, `MapDto` (nodes = known places, edges = links with their duration, nesting); layout computed on the client side, with an optional `SettingLocation.MapPosition` in the content. This is the moment to split `GameHost` (T13).

### Trade

Prices belong to the system, the shop belongs to the world.
- Generic: `SettingNpc.Shop` / `Npc.Shop` (stock by item reference, purse), `ShopView` for the web.
- System: `buy_item` / `sell_item` actions validated (item in the catalog, price, funds, stock), `IGameRules.PriceOf`. Haggling is an ordinary check that changes the price. `give_item` + `take_money` by hand become a safety net ("go through `buy_item`").
- Refactoring (T1): `GameEngine.Answer` becomes `AnswerApplier`; first split `GmStepAsync` into named steps.

### Image and sound

- These are not `ILlmProvider`s: `IImageProvider`, `ISpeechProvider`, `ITranscriptionProvider` in `Rpg.AI`, matching `ModelRole` roles.
- Bridge protocol: capabilities per module (`chat`, `image`, `tts`, `stt`), new calls; version incremented.
- Files go into `assets` (never into the game's JSON), referenced by id from `Npc.ImageId` / `Location.ImageId`.
- Generation **after** the turn, without blocking it: a task queue per game (`IBackgroundTasks`), hub event `AssetReady`. A failure never breaks a turn.

### Model per turn, budget (T7)

- Refactoring (T1): `GameEngine.Dialogue` becomes `GmDialogue` (prompt, schema, correction loop, streaming).
- `IModelRouter.Choose(TurnKind)` consulted by `GmDialogue`; `TurnKind` computed by the engine (opening, start of a scene, conclusion, narrated fight, simple turn). Setting per account: one module per level, falling back to the GM.
- The CLI builds an `IModelSet` from its options (like the bench) instead of the `GameEngine(session, rules, gm, summarizer)` overload; the author of generated scenes becomes a role of its own there.
- `LlmUsage` already exists in the answers: accumulate it in `usage`; budgets checked by `GameHost` with the existing quotas.

### Web

Accessibility, mobile and PWA only touch `Rpg.Web`: component conventions (ARIA roles, an `aria-live` region for the streaming narration), collapsible panels of `Play.razor`. The service worker only caches the shell, never `/api`; the CSP gets `worker-src 'self'`. `Play.razor` (≈ 600 lines) is to be split into components before adding journal, map and grid to it.

### Second rule system (later)

`TravelEncounters` (SRD) holds the encounter tables on the way and the fitting to the party's budget. Before a second system, move up into the core the "one draw per leg tranche" loop and leave only the interpretation of a line to the system.

## 6. Milestone 4 — Tactical grid mode

The roadmap sets its steps; here is how they hook into the rest.

### Abstract battlefield (T3) — before anything else

Positions per creature exist at the scale of zones: a line of zones seen from the hero (always at 0), foes at their `Range`, members of the party's side at their `Combatant.Advance`; every distance goes through `Fight.RangeBetween` / `RangeOf`, movements through `Approach` (the hero leads, the party follows), `Step` (each on their own), `Rejoin`, `GatherParty`, `PushAway`. Move this geometry out of `Fight` behind an interface, the line of zones becoming the first implementation (`LineField`, current behavior unchanged) and the grid the second (`GridField`).

```csharp
public interface IBattlefield
{
    int Distance(Combatant a, Combatant b);                    // in feet
    bool InReach(Combatant attacker, Combatant target, int reach);
    IReadOnlyList<Combatant> InArea(AreaShape shape, Combatant origin, Combatant? target);
    Cover CoverBetween(Combatant attacker, Combatant target);
    LightLevel LightAt(Combatant c);
    MoveResult Move(Combatant mover, MoveIntent intent, int feet);   // towards / away from / up to
    IEnumerable<Combatant> LeavesReachOf(Combatant mover, MoveIntent intent);   // Opportunity Attacks
    JsonElement Save();
}
```

`FightState.Field` will be polymorphic (`"kind"`); a fight in progress keeps its field (a fight does not change mode). 10-foot reach and several separate melees within one zone only make sense at that scale. Allies, which today suffer neither monsters' areas nor spells (targets: the party's characters), suffer them through `InArea`.

### Steps

- **`src/Rpg.Tactics`** (4.1): a generic project that only depends on `Rpg.Core` and `Rpg.Localization`. Abstract topology from the start (`IGridTopology`: square cells, then hexes for milestone 6); `TacticalMap`, occupation, paths (A* with a provided cost), line of sight, templates. Added to the isolation tests.
- **The system's contract**: `IGridRules` (cost of entering a square, space occupied depending on size, moving through, cover from an occupant) passed to the algorithms; implemented in the SRD.
- **Plugging into combat**: `GridField : IBattlefield`. Attacks, spells, conditions, abilities only see the interface; areas of effect go through `InArea` with the templates of `Rpg.Tactics`. If a rule of grid mode requires changing `Fight` anywhere other than in the battlefield, the interface is to be completed rather than worked around.
- **Content** (4.2): `TacticalMapDefinition` in `Rpg.Game/Settings`, carried by `SettingLocation.Map` and `AdventureEncounter.Map`; goes through import, the author schema and the editor like the rest.
- **Views**: `EncounterView.Map` (`TacticalMapView`: squares, tokens, reachable and visible squares, template preview) → `EncounterDto.Map`; the `EncounterUpdated` hub event is enough. Commands stay text (`move e5`): CLI, web and automatic player keep the same way in.
- **Party control** (4.5): `Combatant.Control` (`Player`, `Tactics`) and the sheets per member (`PartySheetsPanel`); delegating a companion is a game option (`GameOptions`).
- **Game engine** (4.6): `GameEngine.Encounters` becomes `EncounterRunner` (T1). The game's mode is the first option kept per game: this is the moment to introduce `GameOptions` (T8, details in milestone 5).

## 7. Milestone 5 — Solo play tools

### Game options (T8)

`GameSession.Options`: a typed `GameOptions` object (tone, lines and veils, lethality, difficulty, pace, iron mode, tactical combat, delegation of companions, campaign options, GM quality) chosen at creation, changeable in play, logged when it changes. `GameEngineOptions` only keeps what belongs to the application (tokens, temperatures, tools). The system's own settings (lethality → death rule, difficulty → encounter budget) are read by `IGameRules` / `IPartyRules`, which receive the options.

### Instructions imposed on the GM

The oracle, random events, threat steps, the "X card" and remaining intents have the same shape: **the engine decided something, the GM must narrate with it**. A single mechanism instead of touching up `GmPrompts` per feature:

- `GameSession.Directives`: a list of `Directive { Kind, Text, Until (next answer / end of scene), Check? }`, rendered in the reminder at the end of the prompt by `GmDialogue` (milestone 3bis), removed once served.
- Safety nets behind a public `IAnswerCheck` interface (T1: `GameEngine.Checks`, today private records; the bench already counts them by name, `GmAnswerRejected.AllNets`); put `MissedRewards` there, which has its own rule (once per input, at any attempt). An optional safety net per instruction. For what cannot be checked by rules (does the narration contradict the oracle? is a forbidden subject touched?), a short call to the `Judge` role, enabled by an option — never a word list as the only guard.

### Oracle, events, threats

- Oracle: engine entry `AskOracleAsync(question, likelihood)`; draw through `IRandomSource`; answer = instruction + fact of the world; `OracleAnswered` event.
- Random events and chaos factor: `RandomTable` (`Rpg.Core/Tables`), state in `StoryState` (`Tension`), draw at fixed points of the turn (start of a scene, oracle double).
- Threats: `GameEngine.Story` becomes `StoryKeeper` (T1; `PassTime` stays the single passage point of time). `WorldState.Threats` (`Threat`: faction, steps, progress, speed), advanced by `StoryKeeper.PassTime` and by failures; a step reached = fact + instruction. Reputation: `Faction.Reputation`, a bounded generic action `faction_reputation`, read for the starting attitude of the faction's NPCs. Content: `SettingFaction.Goals`.

### Going back and branches

- Undo exists (`GameRepository.Undo`, complete copies before each turn, 10 at most); with SQLite (milestone 3bis) they move to `game_snapshots`.
- Regenerating a narration = replaying the last call in "narration only" (`GmResponse.NarrationSchema` exists) with the same actions applied; branch = a new game created from a snapshot (`ParentGame`, `ParentTurn`).
- Iron mode: no snapshot written.

### Correctable memory

Reading through `PlayerKnowledge` (milestone 3bis) extended to what the GM knows of the game (summaries, chronicle); writing through engine commands (`CorrectFact`, `RemoveNote`, `RewriteSummary`) that are logged (`MemoryCorrected`); a correction is shown to the GM as truth (mark in `Fact`).

### Campaign options

- Refactoring (T1): `GameEngine.Adventure` (with `.Scenes` and `.Progress`) becomes `AdventureDirector`.
- Isekai: pure prompt and creation content (GM instruction, opening, authors' instruction) — a `CampaignOption` of the core, without system code.
- Adult content: the check happens **at one point** (`AdultGate`, server) when the game is created and at each turn: server setting, account flag (`Rpg.Server.Data`), bridge module declared compatible (`BridgeModuleDto`, protocol), never Server Test Model. Content marked `Adult` filtered by `SettingLibrary` and by export. The absolute prohibitions are in the engine's base prompt, outside any option, with their safety net.

## 8. Milestone 6 — Structured exploration

Reuses `Rpg.Tactics` (milestone 4) and the existing world rather than adding a third model of space.

- Dungeon: each room is a **named region of the map** and a **child `Location`** of the place — visited, items, light, facts, NPCs already work. Refactoring: `LocationLink` gains a state (`open / closed / locked / stuck`, secret); `travel` and `Route` respect it.
- 10-minute exploration turn = `PassTime`; light sources through `TimedEffect`; wandering encounters through `RandomTable` and clocks (milestone 5).
- Region: hexagonal `IGridTopology` (4.1), terrain per cell → pace (`TravelPace`) and encounter terrain; a discovered place is a `create_location` done by the engine.

## 9. Invariants to keep in every milestone

1. `src/` knows no system; every new generic project enters `IsolationTests`.
2. The GM computes nothing: every novelty that changes the state is a validated action or a decision of the engine.
3. All randomness goes through `IRandomSource`, including oracle, tables, events, placement on the grid.
4. A single way in for the player: text commands and structured views, identical for the web, the CLI and the automatic player.
5. Content describes, code interprets: abilities, effects, monsters, items as data; code per element only when the primitives are not enough, and then behind a registered id.
6. Every change of a save's shape increments `GameSession.Format` (or `SheetVersion`) and adds a test save of the old format.
7. What the player sees goes through `PlayerKnowledge`; what the GM sees goes through `GmPrompts`: no secret takes another path.
8. Refactorings are done under unchanged golden tests, separate from behavior changes (distinct commits).

## 10. Validated decisions (2026-11-11) still to apply

| # | Decision | Choice made | Alternative ruled out |
|---|---|---|---|
| D3 | Ability registry | Progressive migration, two contexts (in fights, outside fights) | Continue in `Fight` and migrate in one block before levels 6 to 20 |
| D4 | SQLite (milestone 3bis) | JSON documents + index tables, append-only log, database separate from accounts | Relational model of the world |
| D5 | Local (milestone 3) | A mode of `Rpg.Server` + launcher | Complete desktop application (Blazor Hybrid) |
| D6 | Online demo (milestone 3, 2026-12-01) | GitHub Pages: engine in the browser, GM without a model (`WalkthroughGameMaster`) | Hosted demo server (cost, model to provide, abuse); video only |
| D7 | Packages (milestone 3, 2026-12-01) | Portable zips attached to GitHub Releases; installer and signing later | Bridge shipped with the local server (two processes, token to exchange: locally, the server runs the models itself) |
