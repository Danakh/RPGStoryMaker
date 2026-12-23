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
| T10 | **Several vocabularies of effects**: magic weapons' hits are written with the primitives (`Definitions/Effects.cs`), item uses and monster actions still with each family's own fields, turned into a `SaveEffect` by a property | — | New content, when it is written |
| T11 | **The whole catalog in the GM's schema and prompt**, but for `start_combat`, filtered by context | 330 monsters (filtered), every item | Small models under grammar |
| T13 | **`GameHost` is a single class** (characters, content, games, views, portraits, stories) | ≈ 1,000 lines in 6 files | Pictures after the turn, budgets (3bis): give each a class of its own (`GameHost` asks it), not a seventh file |
| T14 | **The SRD's `Fight` is a single class**: partial files over one shared state (its geometry left it on 2026-12-23) | ≈ 13,900 lines in 58 files | Nothing planned, by itself. What the grid brings (areas from templates, the member the player commands) gets classes of its own, given the fight, as in the game engine |

### What the review of 2026-12-22 changes in the plan

- **"A partial file becomes a class when a milestone needs to plug into it" did not work.** Trade, oracle, threats, options, memory, open world and judge were each added as one more partial file, because extracting first was always the longer way. The engine was split into classes first, on 2026-12-23 (`src/Rpg.Game/CLAUDE.md`, "Engine"): a new feature of the engine is one more class, a new action one more family or a member of one. The game page, which had grown the same way, was split the same day (`src/Rpg.Server/CLAUDE.md`, "The play page"): a new panel is one more component.
- **`GameSession.Directives` and a public `IAnswerCheck` are dropped.** They were to carry what the engine imposes on the GM (oracle, events, threats, X card). These features are there without them: an engine entry of the transcript says what is true, the session zero section keeps what lasts, the judge's check verifies it. Nothing planned needs more.
- **No `assets` nor `usage` table in SQLite**: the page has no SQLite. What a new feature stores is a collection of documents, like the portraits.

### Dependency map between pieces of work

```
4.1 Rpg.Tactics ──▶ 4.3 GridField ──▶ 4.5 party control, 4.6 ──▶ M6 dungeons, regions
M3b page on a phone, PWA ──▶ 4.7 map of the fight
```

## 2. Milestone 2 — What is left of the content's architecture

No new architecture: this is done when a piece of content needs it.

### Effects as data (T10)

- `Push` (Thunderwave's only) and `Recharge` (monster save actions' only) wait for a second user; Divine Spark keeps its own roll (one roll for healing or damage).
- Content written with the primitives themselves, as `HitEffect` does, instead of new fields on `SaveItemUse` or `MonsterSaveAttackDefinition`: when one of them needs what `SaveEffect` already has. The hazard stays a `HazardSpec` (no save, Exhaustion, a damage type without dice are its own) that exposes its `SaveEffect`.
- **`CompanionTactics`** still calls Second Wind and Lay on Hands through their `Fight` wrappers; to be plugged into `Tactic` when its rules change.
- **`special` spells**: the sheet's evaluator still reads a few ids of lasting effects (Mage Armor, Barkskin, Aid); to go through the handlers (`SpecialSpell`) when a new effect needs it.
- **Targets**: a `TargetSpec` on spell and ability effects (self, ally, foe, creature; number; range) when a spell needs more than `Spellcasting.AllyEffects`; commands then accept a target by number whatever its side, and `FightCommands.TrailingAlly` goes away. The grid's templates (§4) are the likely moment.

### Fights

- **Turn order**: legendary actions are resolved like a Reaction right after another combatant's turn, without a slot of their own: the SRD 5.2.1 has no lair action at initiative 20. To revisit the day a system has one.
- **Monster spells and the Multiattack**: a spell cast by a monster takes its whole action (`Fight.MonsterCastSpell`); stat blocks whose Multiattack replaces one attack with a spell keep that spell as an attack or save action. Let `MultiattackTrait.Replace` name a spell once a third stat block needs it.
- **Player's choice during a resolution**: outside fights, a roll can wait for a choice (`GmRollResolution.Held` + `PendingChoices`). In fights, do not suspend a resolution (`Fight` would have to be reentrant): reactions by choice (Shield, Uncanny Dodge) become preferences on the sheet, like Heroic Inspiration.
- Morale: a `morale` field of the stat block only if monsters must depart from the engine's rule (fearless, cowardly).

### Sheet and catalog

- Multiclassing: one pool of hit dice per die type (today those of the initial class); any new "per level" computation of a class feature goes through `ClassLevel`.
- Catalog per context (T11): the place's terrain in `GmContext`; the rest is obtained through a search tool (world MCP) for models that can use it, or through a correction that offers close names. Same principle for items (`give_item`).
- Mounts: an owned mount stays an item (galloping on journeys); make it a creature of the party (a follower, like the Find Steed mount) when an adventure needs it.

## 3. Milestone 3bis — Complete application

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

- A set of models is wrapped as a whole, like `RecordedModelSet`: every role is kept, whatever is added to `ModelRole`.
- Budgets: `LlmUsage` is already in the answers. A wrapper counts it per game and per day in a `usage` collection; `GameHost` checks it with the existing quotas.

### Stories told in play

`StoryKeeper` gets "a scene told": the story written by the author model takes the place of the scene's narration, its summary enters the story memory and the chronicle like any other. No action comes out of it.

### Second rule system: what is left to share

What both systems need is in the core ([RULE_SYSTEMS.md](RULE_SYSTEMS.md), "Shared building blocks"). Still only in the SRD, to move up when Hitloaw gets the feature, not before:

- `TravelEncounters` holds the encounter tables on the way and the fitting to the party's budget: move the "one draw per leg tranche" loop, leave only the interpretation of a line to the system.
- A consumable or a light the player announced and the GM forgot (`Srd521PlayerCharacter.MissedOwn`), with the split of the input between the members it names.
- Many behaviors of the engine are tested in the SRD's project only, because they need real rules: when one of those tests is touched, move it to `RuleSystemContract` if it says nothing of the SRD.

## 4. Milestone 4 — Tactical grid mode

The roadmap sets its steps; here is how they hook into the rest.

### The battlefield: what the grid adds to it

The rules of a fight count in feet and ask `IBattlefield` for every distance and every move (`systems/Srd521/CLAUDE.md`, "Positions"). The line of zones is its first implementation (`LineField`), the grid the second (`GridField`). The interface holds what a line needs; the grid brings the rest, the line answering what the zones answer today:

| To add | Today, on zones |
|---|---|
| `InArea(shape, origin, target)`: who an area reaches | A number of feet, or `Together` (same distance from who aims), written in each rule. Allies suffer neither the monsters' areas nor their spells, whose targets are the party's characters: they will through `InArea` |
| `CoverBetween(attacker, target)`, `LightAt(c)` | One cover for the whole fight (`Fight.Cover`); the hero's lights and the distance to them |
| Where an area stays on the ground | `LingeringArea.Band` (Grease, Wall of Fire): whoever is at that distance from the hero, or from the monster that laid it |
| How far to `Push` (5, 10, 15 feet), a square to go or teleport to | One zone, whatever the distance; a step toward or away from someone; a teleport (Misty Step, Dimension Door, Etherealness, Cloud's Jaunt) pushes every enemy away instead of moving who casts it |
| The reach of each creature, for Opportunity Attacks | `Fight.Reach`, 5 feet for everyone (an attack's own reach already counts in feet) |
| `Save()`, `FightState.Field` polymorphic (`"kind"`, absent = the line) | A zone per combatant (`CombatantState.Range`, `Advance`). A fight in progress keeps its field: it does not change mode |

One habit of the line stays in `Fight` and will have to go: the hero leads the party. Their approach brings one enemy into melee **with everyone** (`Approach`), their retreat takes everyone along (`GatherParty`); on a grid the hero moves alone, among all the opponents they come to, as `Step` already plays it for everyone else.

### Steps

- **`src/Rpg.Tactics`** (4.1): a generic project that only depends on `Rpg.Core` and `Rpg.Localization`. Abstract topology from the start (`IGridTopology`: square cells, then hexes for milestone 6); `TacticalMap`, occupation, paths (A* with a provided cost), line of sight, templates. Added to the isolation tests.
- **The system's contract**: `IGridRules` (cost of entering a square, space occupied depending on size, moving through, cover from an occupant) passed to the algorithms; implemented in the SRD.
- **Plugging into combat**: `GridField : IBattlefield`, areas of effect through `InArea` with the templates of `Rpg.Tactics`. If a rule of grid mode requires changing `Fight` anywhere other than in the battlefield, the interface is to be completed rather than worked around. The fight chooses its field when it starts (`Fight.Field`).
- **Content** (4.2): `TacticalMapDefinition` in `Rpg.Game/Settings`, carried by `SettingLocation.Map` and `AdventureEncounter.Map`; goes through import, the author schema and the editor like the rest.
- **Views**: `EncounterView.Map` (`TacticalMapView`: squares, tokens, reachable and visible squares, template preview) → `EncounterDto.Map`; the `EncounterUpdated` hub event is enough. Commands stay text (`move e5`): CLI, web and automatic player keep the same way in.
- **Party control** (4.5): `Combatant.Control` (`Player`, `Tactics`) and the sheets per member (`PartySheetsPanel`); delegating a companion is a game option. Hitloaw's fights in formation already do both inside its `Fight` (`Commanded`, `Delegated`), with command menus shown one at a time (`EncounterView.Menus`): compare before writing it for the SRD, and share what is the same.
- **Game engine** (4.6): `EncounterRunner`. The game's mode is a per-system option (`GameOptionDefinition.PerSystem`, `IGameRules.OwnOptions`).

## 5. Milestone 5 — Solo play tools

Every tool is a `GameOptions` entry; what is left hooks into what exists.

- Options still to add: tactical combat, delegation of companions, GM quality. `GameEngineOptions` only keeps what belongs to the application (tokens, temperatures, tools).
- Reputation: the starting attitude of an NPC the GM creates is read from its factions' reputation in the world family's `create_npc`, not in the prompt.
- Correctable memory and journal: `CorrectMemory(id)` already takes stable ids; `PlayerKnowledge.Journal` gives them with the entries the player may correct.
- Adult content (milestone 7): the public server's setting and account flag, and filtering adult content out of lists and exports.

## 6. Milestone 6 — Structured exploration

Reuses `Rpg.Tactics` (milestone 4) and the existing world rather than adding a third model of space.

- Dungeon: each room is a **named region of the map** and a **child `Location`** of the place — visited, items, light, facts, NPCs already work. Refactoring: `LocationLink` gains a state (`open / closed / locked / stuck`, secret); `travel` and `Route` respect it. Doors and searches are a family of actions. Hitloaw's labyrinths (`Location.Rules`, guild maps) are the first user to compare with.
- 10-minute exploration turn = `PassTime`; light sources through `TimedEffect`; wandering encounters through `RandomTable` and the threats' clocks.
- Region: hexagonal `IGridTopology` (4.1), terrain per cell → pace (`TravelPace`) and encounter terrain; a discovered place is a `create_location` done by the engine.
- Marching order: `GameSession.MarchingOrder` (members and followers per rank, generic), set by a command of the player like the companions' tactics (no GM call, logged), told to the GM in the party's reminder, and read by the system when a fight starts (`IPartyRules`: where the SRD places each one on its battlefield, zone or square; Hitloaw: the rows of its formation).

## 7. Milestone 7 — Public server with accounts

Moved to the end on 2026-12-06: nothing in milestones 3bis to 6 may require an account or a model provided by the server; the server keeps working as it is.

- Creation MCP server over HTTP: the tools of `Rpg.Mcp` are already transport-independent; `MapMcp` in `Rpg.Server` under a token policy (same mechanism as bridge tokens, kind "mcp"), `ContentTools` built on the account's `IDocumentStore`. Route to add on purpose to the `NoRoute_IsAnonymous_ButThePublicOnes` test.

## 8. Invariants to keep in every milestone

1. `src/` knows no system; every new generic project enters `IsolationTests`.
2. The GM computes nothing: every novelty that changes the state is a validated action or a decision of the engine.
3. All randomness goes through `IRandomSource`, including oracle, tables, events, placement on the grid.
4. A single way in for the player: text commands and structured views, identical for the web, the CLI and the automatic player.
5. Content describes, code interprets: abilities, effects, monsters, items as data; code per element only when the primitives are not enough, and then behind a registered id.
6. Every change of a save's shape increments `GameSession.Format` (or `SheetVersion`) and adds a test save of the old format.
7. What the player sees goes through `PlayerKnowledge`; what the GM sees goes through `GmPrompts`: no secret takes another path.
8. What is stored goes through `IDocumentStore`, what is asked of a model through `ILlmProvider`: the page has neither files nor processes.
9. Refactorings are done under unchanged golden tests, separate from behavior changes (distinct commits).

## 9. Decisions that bind the work ahead

Validated on 2026-11-11 and since; all applied. Kept for the alternatives they rule out.

| Decision | Choice made | Alternative ruled out |
|---|---|---|
| Ability registry | Two contexts (in fights, outside fights), abilities written against `IRulesContext` | One method per ability in `Fight` |
| Saves | JSON documents with a header, entries appended (a game's log, its content, its past scenes: a turn writes little); the world chronicle is one more collection, its links computed when read | Relational model of the world (tables of places, NPCs, scenes) |
| Main way to play | The page (Soroto's site and GitHub Pages), engine in the browser, the visitor's own model; the downloaded Soroto as the alternative | Hosted server with accounts (cost, abuse); game master without a model (it gave a false idea of the game); Blazor Hybrid application |
| Local Soroto | A mode of `Rpg.Server` with a launcher, in portable zips attached to the GitHub Releases | The bridge shipped with a local server (two processes, a token to exchange); an installer (later, with signing) |
| Releases | The tag `v*` builds the packages and the GitHub page; `deploy/deploy-ovh.ps1` uploads the page alone to Soroto's site | Everything on the site (480 MB of packages for a 100 MB hosting); everything on GitHub (the site is the author's address) |
| Model per turn | One more role of `IModelSet` (`KeyMoments`) | A router deciding for each call |
