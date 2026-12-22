# Architecture — upcoming refactorings and architectures, per milestone

This document goes with the [roadmap](ROADMAP.md): for each milestone, it says **what must be restructured in the existing code** and **which architecture to set up** before writing the features. It describes neither what is done (see the `CLAUDE.md` files) nor the functional detail (see the roadmap). Written on 2026-11-11, reviewed as a whole on 2026-12-22 against the code and the roadmap.

Like the roadmap, it keeps only what remains: a finished piece of work leaves this page, its result is described in the concerned project's `CLAUDE.md`.

## 1. Current state

### What holds well and must not change

| Asset | Why keep it |
|---|---|
| Layers `Rpg.Localization` ← `Rpg.Core` ← `Rpg.AI` ← `Rpg.Game` ← systems ← applications, checked by `IsolationTests` | No cycle, no system referenced from `src/`; a second system (Hitloaw) came in without touching them |
| "The engine arbitrates, the LLM narrates": constrained JSON answer, actions validated on a cloned world, randomness through `IRandomSource` | This is what makes the game testable without a model and replayable from a seed |
| Effects as data (`Grant`, `SpellEffect`, `ItemUse`), sheet = decisions + state, derived values never stored | The only way to handle 339 spells, 330 monsters, 20 levels |
| Fixed content copied into the save, dynamic state beside it | Games do not break when the content changes |
| Structured views (`CharacterView`, `EncounterView`) and text commands shared by the web, the CLI and the automatic player | A single way into the engine; grid mode and party control go through it |
| One storage contract (`IDocumentStore`), one filter for the player (`PlayerKnowledge`), one place for the GM's texts (`GmPrompts`) | The page in the browser, which has neither files nor SQLite, runs the same engine as the server |
| Scripted scenarios, walked campaigns and golden event log | The safety net of every refactoring below |

### Pain points

Measures taken on the code on 2026-12-22 (lines), in the order in which the work ahead needs them fixed.

| # | Finding | Measure | Hinders |
|---|---|---|---|
| T1 | **`GameEngine` does everything**: dialogue with the GM and corrections, safety nets, applying actions, adventure, town, memory and summaries, time, encounters, party, trade, threats, oracle, options. Split into partial files, but **a single class** with some 25 private fields that every part reads and writes | ≈ 5,200 lines in 17 files (2,900 in 10 on 2026-11-24) | Everything that adds an action, a phase of the turn or a line of the prompt: stories told in play (3bis), party control and grid (4), marching order and dungeons (6) |
| T2 | **An action of the engine is declared in five places**: its definition (`BuildActions`), whether it is offered (`RefreshCatalog` and flags set while building), its check (an `if` chain in `ValidateAll`), its application (another chain in `GmStepAsync`), and the schema rebuilt by hand wherever the party or an option changes | 9 actions of the engine in 3 families; 5 copies of the rebuild | Same as T1; forgetting one place is only seen in a game |
| T3 | **Combat geometry inside the SRD's `Fight`**: positions per creature (line of zones) read and written directly by the attacks, spells, conditions and tactics | `Range` / `Advance` / `RangeBetween` in some 40 files; `Fight` alone is a partial class of ≈ 14,000 lines | Milestone 4 (grid), then 6 (marching order) |
| T4 | **`Play.razor` is the whole game page**: story, streaming, input, oracle, engine commands, choices, traces and the client of a turn | 937 lines (600 on 2026-11-24): journal, map, points and memory were added before it was split | The page on a phone, the installable app (3bis), the map of a fight (4.7) |
| T5 | **The page writes all its saves at each change**: the store of a system is exported whole into one IndexedDB value, several times per turn | One value for every game, chronicle, character and undo point of the system | Long campaigns and the world chronicle, in what is now the main way to play |
| T6 | **The API is written twice**, in `Endpoints` (server) and `InProcessApi` (browser), and nothing checks that they agree | 66 shared routes | Every new route: one forgotten in the page only shows when a player clicks |
| T7 | **Sets of models rebuilt by hand**: a role forgotten there falls back to the game master's model without a word | Recorded turns forget the author and the judge; the bench these two and the key moments; `rpg play` the author and the judge | Model per role: bench of a pair of models, author in `rpg play` |
| T8 | **The SRD's tests take 9 minutes**, two classes alone keeping one core busy most of that time (xUnit runs the tests of a class one after the other) | `CampaignWalkthroughTests` ≈ 6 min, `FightSimulationTests` ≈ 5 min | Every change, every release |
| T10 | **Several vocabularies of effects**: the primitives exist (`Definitions/Effects.cs`), the data is still written with each family's own fields | — | New content, when it is written |
| T11 | **The whole catalog in the GM's schema and prompt**, but for `start_combat`, filtered by context | 330 monsters (filtered), every item | Small models under grammar |
| T13 | **`GameHost` is a single class** (characters, content, games, views, portraits, stories) | ≈ 1,000 lines in 6 files | Pictures after the turn, budgets (3bis): give each a class of its own (`GameHost` asks it), not a seventh file |

### What the review of 2026-12-22 changes in the plan

- **"A partial file becomes a class when a milestone needs to plug into it" did not work.** Trade, oracle, threats, options, memory, open world and judge were each added as one more partial file, because extracting first was always the longer way. The engine is now split first (§2), and a new feature of the engine is a class.
- **`GameSession.Directives` and a public `IAnswerCheck` are dropped.** They were to carry what the engine imposes on the GM (oracle, events, threats, X card). These features are there without them: an engine entry of the transcript says what is true, the session zero section keeps what lasts, the judge's check verifies it. Nothing planned needs more.
- **No `assets` nor `usage` table in SQLite**: the page has no SQLite. What a new feature stores is a collection of documents, like the portraits.

### Dependency map between pieces of work

```
T1, T2 engine in classes ──▶ M3b stories told in play ──▶ M5 what is left ──▶ M6 marching order, dungeon actions
T3 IBattlefield, LineField ──▶ 4.1 Rpg.Tactics ──▶ 4.3 GridField ──▶ 4.5 party control, 4.6 ──▶ M6 dungeons, regions
T4 game page in components ──▶ M3b phone, PWA ──▶ 4.7 map of the fight
T5 saves written per document ──▶ M3b long campaigns in the page, chronicle
T6 one list of routes ──▶ every new route
T7 sets of models ──▶ M3b bench of a pair, author in rpg play, budgets
```

## 2. The engine in classes (T1, T2)

`GameEngine` stays the facade: the entry points (`StartAsync`, `PlayAsync`, `RollAsync`, `ActAsync`…), the order of a turn, and the game in play (session, hero, party, adventure, encounter) kept in step with the session. Each part becomes a class of the engine's folder with its own private state; parts read the game through the engine and call each other by name. No generic pipeline of "turn modules": named classes are enough.

| Class | Takes over |
|---|---|
| `ActionCatalog` | The GM's actions and the answer schema, built in **one** place from an ordered list of families |
| Families of actions (`IGmActionFamily`: `Definitions`, `Handles`, `Validate(action, world)`, `Apply(action)`) | World, rule system, trade, party, threats. **A new action is one class added to the list** |
| `GmDialogue` | Prompt, schema of a call, correction loop, streaming, prompt budget, model of the call |
| `AnswerChecks` | The nets, in order |
| `AnswerApplier` | What a valid answer does, in named steps (planned rolls and fights, rewards, services, actions, narration kept or dropped, what comes next) |
| `EncounterRunner` | The player's commands in a fight, what the GM tells of it, its end |
| `StoryKeeper` | Ends of scenes and chapters, summaries, time and journeys, threats' clocks, chaos factor |
| `AdventureDirector` | Scenes, rewards, forced progress, detour scenes, next adventure, town of an open world |

Order: families and catalog first (they remove the duplicates), then the steps of `GmStepAsync`, then the classes one by one. Each step under unchanged outputs, in its own commit.

## 3. The page, the server and the tests (T4, T5, T6, T8)

- **`Play.razor`** (T4): the story and its streaming, the player's input (oracle and choices included), the engine's commands and the trace become components; the client of a turn (hub, in-page or plain HTTP) becomes a service. What is left lays the panels out: the collapsible panels of the phone and the map of a fight then have a place to go.
- **Saves of the page** (T5): one IndexedDB entry per document, written when that document changes; the value written today is read once and kept until every document is there.
- **Routes** (T6): a test compares the routes of the server with those of `InProcessApi`; the ones that exist on one side only (accounts and administration on the server, models and pictures' server in the page) are listed on purpose.
- **Tests** (T8): the campaigns walked and the fights simulated are cut into classes of their own, which xUnit runs side by side.

## 4. Milestone 2 — What is left of the content's architecture

No new architecture: this is done when a piece of content needs it.

### Effects as data (T10)

- `Push` (Thunderwave's only) and `Recharge` (monster save actions' only) wait for a second user; Divine Spark keeps its own roll (one roll for healing or damage).
- Content written with the primitives themselves (an item use or a monster action whose effect is just a `SaveEffect`) instead of a new `ItemUse` kind or new fields on `MonsterSaveAttackDefinition`. The hazard stays a `HazardSpec` (no save, Exhaustion, a damage type without dice are its own) that exposes its `SaveEffect`.
- **`CompanionTactics`** still calls Second Wind and Lay on Hands through their `Fight` wrappers; to be plugged into `Tactic` when its rules change.
- **`special` spells**: the sheet's evaluator still reads a few ids of lasting effects (Mage Armor, Barkskin, Aid); to go through the handlers (`SpecialSpell`) when a new effect needs it.
- **Targets**: a `TargetSpec` on spell and ability effects (self, ally, foe, creature; number; range) when a spell needs more than `Spellcasting.AllyEffects`; commands then accept a target by number whatever its side, and `FightCommands.TrailingAlly` goes away. The grid's templates (§6) are the likely moment.

### Fights

- **Turn order**: legendary actions are resolved like a Reaction right after another combatant's turn, without a slot of their own: the SRD 5.2.1 has no lair action at initiative 20. To revisit the day a system has one.
- **Monster spells and the Multiattack**: a spell cast by a monster takes its whole action (`Fight.MonsterCastSpell`); stat blocks whose Multiattack replaces one attack with a spell keep that spell as an attack or save action. Let `MultiattackTrait.Replace` name a spell once a third stat block needs it.
- **Player's choice during a resolution**: outside fights, a roll can wait for a choice (`GmRollResolution.Held` + `PendingChoices`). In fights, do not suspend a resolution (`Fight` would have to be reentrant): reactions by choice (Shield, Uncanny Dodge) become preferences on the sheet, like Heroic Inspiration.
- Morale: a `morale` field of the stat block only if monsters must depart from the engine's rule (fearless, cowardly).

### Sheet and catalog

- Multiclassing: one pool of hit dice per die type (today those of the initial class); any new "per level" computation of a class feature goes through `ClassLevel`.
- Catalog per context (T11): the place's terrain in `GmContext`; the rest is obtained through a search tool (world MCP) for models that can use it, or through a correction that offers close names. Same principle for items (`give_item`).
- Mounts: an owned mount stays an item (galloping on journeys); make it a creature of the party (a follower, like the Find Steed mount) when an adventure needs it.

## 5. Milestone 3bis — Complete application

Everything goes through `IDocumentStore` and `ILlmProvider`: whatever needs a file, a process or SQLite does not exist in the page, the main way to play.

### World tools through the bridge

`WorldTools` only needs the game (`Func<GameSession>`), no rule system: the bridge can ship `Rpg.Mcp`. The page and the local Soroto hold the save, the bridge runs `claude`: the call (`BridgeCallDto`) carries the game's state without its log; the bridge keeps it for the time of the call and gives the model its own stdio server (`soroto-bridge mcp-world`) reading it. Protocol version to increment; a bridge without the tool answers as today. The world tools read the world themselves: what they show must stay the GM's view, never handed to the player. With accounts (milestone 7) the save is on the server: the same command, the state sent through the hub.

### World chronicle

A dossier of a place and its people (`WorldChronicle.Places` / `People`, within a number of characters) given to `SceneGenerator` and `ContentAuthoring.Prompt`; the page needs a way to browse it and to delete it (a world's documents of the `chronicles` collection).

### Pictures and sound

- Portraits drawn **after** the turn: a queue of its own class, drained between turns and never during one (the graphics card is the game master's), dropped without a word on a failure; the page learns of a new picture by an event of the turn's client (`AssetReady`).
- Pictures are found by a fixed id (`game.<id>.npc.<npc id>`); places would use `game.<id>.place.<id>`. Exporting a game takes its pictures from there.
- The public server: an `IImageModels` through the bridge (an `image` module; protocol version to increment). `ISpeechProvider` and `ITranscriptionProvider` in `Rpg.AI` follow the same pattern: an interface, an implementation per server, a module of the bridge.

### Models: roles, budgets, cost

- A set of models is wrapped as a whole (record, count, limit): every role is kept, whatever is added to `ModelRole` (T7). The bench and the automatic player take a set of models, not one model.
- Budgets: `LlmUsage` is already in the answers. A wrapper counts it per game and per day in a `usage` collection; `GameHost` checks it with the existing quotas.

### Stories told in play

`StoryKeeper` (§2) gets "a scene told": the story written by the author model takes the place of the scene's narration, its summary enters the story memory and the chronicle like any other. No action comes out of it.

### Second rule system: what is left to share

What both systems need is in the core ([RULE_SYSTEMS.md](RULE_SYSTEMS.md), "Shared building blocks"). Still only in the SRD, to move up when Hitloaw gets the feature, not before:

- `TravelEncounters` holds the encounter tables on the way and the fitting to the party's budget: move the "one draw per leg tranche" loop, leave only the interpretation of a line to the system.
- A consumable or a light the player announced and the GM forgot (`Srd521PlayerCharacter.MissedOwn`), with the split of the input between the members it names.
- Many behaviors of the engine are tested in the SRD's project only, because they need real rules: when one of those tests is touched, move it to `RuleSystemContract` if it says nothing of the SRD.

## 6. Milestone 4 — Tactical grid mode

The roadmap sets its steps; here is how they hook into the rest.

### Abstract battlefield (T3) — before anything else

Positions per creature exist at the scale of zones: a line of zones seen from the hero (always at 0), foes at their `Range`, members of the party's side at their `Combatant.Advance`. Move this geometry out of `Fight` behind an interface, the line of zones becoming the first implementation (`LineField`, current behavior unchanged) and the grid the second (`GridField`).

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

`LineField` only needs the first part of it (distances, who stands with whom, movements); areas, cover and light per position come with the grid. `FightState.Field` will be polymorphic (`"kind"`); a fight in progress keeps its field (a fight does not change mode). 10-foot reach and several separate melees within one zone only make sense at that scale. Allies, which today suffer neither monsters' areas nor spells (targets: the party's characters), suffer them through `InArea`.

### Steps

- **`src/Rpg.Tactics`** (4.1): a generic project that only depends on `Rpg.Core` and `Rpg.Localization`. Abstract topology from the start (`IGridTopology`: square cells, then hexes for milestone 6); `TacticalMap`, occupation, paths (A* with a provided cost), line of sight, templates. Added to the isolation tests.
- **The system's contract**: `IGridRules` (cost of entering a square, space occupied depending on size, moving through, cover from an occupant) passed to the algorithms; implemented in the SRD.
- **Plugging into combat**: `GridField : IBattlefield`. Attacks, spells, conditions, abilities only see the interface; areas of effect go through `InArea` with the templates of `Rpg.Tactics`. If a rule of grid mode requires changing `Fight` anywhere other than in the battlefield, the interface is to be completed rather than worked around.
- **Content** (4.2): `TacticalMapDefinition` in `Rpg.Game/Settings`, carried by `SettingLocation.Map` and `AdventureEncounter.Map`; goes through import, the author schema and the editor like the rest.
- **Views**: `EncounterView.Map` (`TacticalMapView`: squares, tokens, reachable and visible squares, template preview) → `EncounterDto.Map`; the `EncounterUpdated` hub event is enough. Commands stay text (`move e5`): CLI, web and automatic player keep the same way in.
- **Party control** (4.5): `Combatant.Control` (`Player`, `Tactics`) and the sheets per member (`PartySheetsPanel`); delegating a companion is a game option. Hitloaw's fights in formation already do both inside its `Fight` (`Commanded`, `Delegated`), with command menus shown one at a time (`EncounterView.Menus`): compare before writing it for the SRD, and share what is the same.
- **Game engine** (4.6): `EncounterRunner` (§2). The game's mode is a per-system option (`GameOptionDefinition.PerSystem`, `IGameRules.OwnOptions`).

## 7. Milestone 5 — Solo play tools

Every tool is a `GameOptions` entry; what is left hooks into what exists.

- Options still to add: tactical combat, delegation of companions, GM quality. `GameEngineOptions` only keeps what belongs to the application (tokens, temperatures, tools).
- Reputation: the starting attitude of an NPC the GM creates is read from its factions' reputation in the world family's `create_npc` (§2), not in the prompt.
- Correctable memory and journal: `CorrectMemory(id)` already takes stable ids; `PlayerKnowledge.Journal` gives them with the entries the player may correct.
- Adult content (milestone 7): the public server's setting and account flag, and filtering adult content out of lists and exports.

## 8. Milestone 6 — Structured exploration

Reuses `Rpg.Tactics` (milestone 4) and the existing world rather than adding a third model of space.

- Dungeon: each room is a **named region of the map** and a **child `Location`** of the place — visited, items, light, facts, NPCs already work. Refactoring: `LocationLink` gains a state (`open / closed / locked / stuck`, secret); `travel` and `Route` respect it. Doors and searches are a family of actions (§2). Hitloaw's labyrinths (`Location.Rules`, guild maps) are the first user to compare with.
- 10-minute exploration turn = `PassTime`; light sources through `TimedEffect`; wandering encounters through `RandomTable` and the threats' clocks.
- Region: hexagonal `IGridTopology` (4.1), terrain per cell → pace (`TravelPace`) and encounter terrain; a discovered place is a `create_location` done by the engine.
- Marching order: `GameSession.MarchingOrder` (members and followers per rank, generic), set by a command of the player like the companions' tactics (no GM call, logged), told to the GM in the party's reminder, and read by the system when a fight starts (`IPartyRules`: the starting `Advance` of each in zones, their squares on a grid; Hitloaw: the rows of its formation).

## 9. Milestone 7 — Public server with accounts

Moved to the end on 2026-12-06: nothing in milestones 3bis to 6 may require an account or a model provided by the server; the server keeps working as it is.

- Creation MCP server over HTTP: the tools of `Rpg.Mcp` are already transport-independent; `MapMcp` in `Rpg.Server` under a token policy (same mechanism as bridge tokens, kind "mcp"), `ContentTools` built on the account's `IDocumentStore`. Route to add on purpose to the `NoRoute_IsAnonymous_ButThePublicOnes` test.

## 10. Invariants to keep in every milestone

1. `src/` knows no system; every new generic project enters `IsolationTests`.
2. The GM computes nothing: every novelty that changes the state is a validated action or a decision of the engine.
3. All randomness goes through `IRandomSource`, including oracle, tables, events, placement on the grid.
4. A single way in for the player: text commands and structured views, identical for the web, the CLI and the automatic player.
5. Content describes, code interprets: abilities, effects, monsters, items as data; code per element only when the primitives are not enough, and then behind a registered id.
6. Every change of a save's shape increments `GameSession.Format` (or `SheetVersion`) and adds a test save of the old format.
7. What the player sees goes through `PlayerKnowledge`; what the GM sees goes through `GmPrompts`: no secret takes another path.
8. What is stored goes through `IDocumentStore`, what is asked of a model through `ILlmProvider`: the page has neither files nor processes.
9. Refactorings are done under unchanged golden tests, separate from behavior changes (distinct commits).

## 11. Decisions that bind the work ahead

Validated on 2026-11-11 and since; all applied. Kept for the alternatives they rule out.

| Decision | Choice made | Alternative ruled out |
|---|---|---|
| Ability registry | Two contexts (in fights, outside fights), abilities written against `IRulesContext` | One method per ability in `Fight` |
| Saves | JSON documents with a header, entries appended (a game's log); the world chronicle is one more collection, its links computed when read | Relational model of the world (tables of places, NPCs, scenes) |
| Main way to play | The page (Soroto's site and GitHub Pages), engine in the browser, the visitor's own model; the downloaded Soroto as the alternative | Hosted server with accounts (cost, abuse); game master without a model (it gave a false idea of the game); Blazor Hybrid application |
| Local Soroto | A mode of `Rpg.Server` with a launcher, in portable zips attached to the GitHub Releases | The bridge shipped with a local server (two processes, a token to exchange); an installer (later, with signing) |
| Releases | The tag `v*` builds the packages and the GitHub page; `deploy/deploy-ovh.ps1` uploads the page alone to Soroto's site | Everything on the site (480 MB of packages for a 100 MB hosting); everything on GitHub (the site is the author's address) |
| Model per turn | One more role of `IModelSet` (`KeyMoments`) | A router deciding for each call |
