# Architecture — upcoming refactorings and architectures, per milestone

This document goes with the [roadmap](ROADMAP.md): for each milestone, it says **what must be restructured in the existing code** and **which architecture to set up** before writing the features. It describes neither what is done (see the `CLAUDE.md` files) nor the functional detail (see the roadmap). Written on 2026-11-11, updated on 2026-11-24 (milestones renumbered like the roadmap) then on 2026-12-01 (milestone 3 split: testing from GitHub, then 3bis), milestone 3 closed on 2026-12-19.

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
| T7 | **Five model roles** (`ModelRole`: GM, summarizer, author, judge, key moments); `rpg play` builds a `ModelSet` from its options, still without an author role (`--summary-model`) | — | Milestone 3bis (model per turn, image, voice) |
| T8 | **Scattered game options**: `GameEngineOptions` (application, including `GmQuality`), server configuration (`Game:SuggestActions`, `Game:Quality`), CLI flags; nothing is kept per game | — | Milestones 4 (tactical mode), 5 (session zero, campaign options, iron mode) |
| T10 | **Four vocabularies of effects** that say the same thing (damage, save, condition, healing): `SpellEffect`, `ItemUse`, monster actions, `hazard` | — | Milestone 2 (monsters, spells and magic items of high levels) |
| T11 | **Catalog in the GM's schema and prompt**: `start_combat` filtered by context (`GmContext`), but not `give_item` and the rest of the catalog | ≈ 250 monsters today, ≈ 330 eventually | Milestone 2, small models under grammar |
| T13 | **`GameHost` remains a single class** (characters, content, games, views; four partial files) | ≈ 570 lines in 4 files | Milestone 3bis (journal, map, trade); already in `Rpg.Hosting` |

### From partial file to class (T1, T13)

The partial files of `GameEngine` all share the class's fields. Each becomes a real class **when a milestone needs to plug into it**, not before: that need is what says which state belongs to it. The extraction is placed in the milestone that triggers it (target classes: `GmDialogue`, `IAnswerCheck`, `AnswerApplier`, `AdventureDirector`, `StoryKeeper`, `EncounterRunner`). Do not look for a generic pipeline of "turn modules": named classes are enough. Same approach for `GameHost` (`.Characters`, `.Content`, `.Views`).

### Dependency map between pieces of work

```
M1  generated scenes
M2  common effects (T10) ─▶ levels 6 to 20
M3  version in the build ─▶ update notice; GmPrompts in sections ─▶ prompt budget; IndexedDB, providers out of Rpg.AI ─▶ demo follow-up
M3b GmDialogue + IModelRouter ─▶ model per turn        (SQLite done) ─▶ M5 branches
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

Done: `DamageEffect`, `SaveEffect`, `ConditionEffect`, `HealEffect` and `TemporaryHitPointsEffect` (`Definitions/Effects.cs`); spell saves (`SpellSaveEffect.AsSave`), monster save actions and hit saves, save items, lingering areas and the GM's hazards expose their save (`Save`), healing items, healing spells (`SpellHealEffect.Healing`) and legendary actions their healing, and fights resolve them in one place (`Combat/FightEffects.cs`); the hazards outside fights share the save arithmetic, every Temporary Hit Points gain the non-stacking rule (`TemporaryHitPointsEffect.Keep`); every healing roll, in fights or not (spells, potions, the GM's `heal`), goes through `HealEffect.Roll` (Supreme Healing maxes it) and `HealEffect.Amount`. What remains, new code first, old code when touched:

- `Push` (Thunderwave's only) and `Recharge` (monster save actions' only) wait for a second user; Divine Spark keeps its own roll (one roll for healing or damage).
- The data side: content written with the primitives themselves (an item use or a monster action whose effect is just a `SaveEffect`) instead of a new `ItemUse` kind or new fields on `MonsterSaveAttackDefinition`. The hazard stays a `HazardSpec` (no save, Exhaustion, a damage type without dice are its own) that exposes its `SaveEffect`.

### Abilities and special spells: what remains

Every ability of the registry (`Features/ActivatedAbilities.cs`) has its rules written against `IRulesContext`; what only a fight has comes through `IRulesContext.Turn` (`IFightTurn`, implemented in `Combat/FightAbilities.cs`). Two leftovers:

- **`CompanionTactics`** still calls Second Wind and Lay on Hands through their `Fight` wrappers; to be plugged into `Tactic` when its rules change.
- **`special` spells**: the sheet's evaluator still reads a few ids of lasting effects (Mage Armor, Barkskin, Aid); to go through the handlers (`SpecialSpell`) when a new effect needs it.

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

## 4. Milestone 3bis — Complete application

### SQLite storage: what is left

Done (2026-12-04): `Rpg.Storage` (`SavesDatabase`, `SqliteDocumentStore`; tables `documents` and `entries`), a game = its state + its log as entries, game headers, undo points without the log. Still planned, when the features come:

| Table | Contents |
|---|---|
| `assets(space, game, id, kind, bytes)` | generated images and sounds (milestone 3bis) |
| `usage(space, game, day, role, prompt_tokens, completion_tokens)` | token and cost tracking (model per turn) |

- Branches (milestone 5): a new game created from an undo point; snapshots may become their own table then.
- An **exchange** format for games (`rpg saves export|import`): `GameRepository.Serialize` / `Deserialize` already give a whole game as one JSON text.

### MCP

- World tools through the bridge, for a game played in the page or in the local Soroto: the bridge runs `claude` at the player's and needs the game's world; with no account, the page or the local server hands it over through the bridge's local API (to design: the page holds the save in IndexedDB). The server case (milestone 7): the save is on the server, the bridge provides a **local MCP relay** (`soroto-bridge mcp-world`, stdio) that forwards requests to the server through the hub (`WorldQuery`); `BridgeCallDto` carries "world tools requested", the bridge substitutes its own command. Protocol version to increment.

### Player views: journal and map

Done (2026-12-16): `Rpg.Game.PlayerKnowledge` (journal, map, notes; `PlayerKnowledgeTests` checks no secret gets out) and `Rpg.Hosting.PlayerViews` (`JournalDto`, `WorldMapDto`), layout computed in the page. What remains:
- The world MCP tools, correctable memory (milestone 5) and the export of a game read the world themselves: move them onto `PlayerKnowledge` when they are touched. The "null context" of `GmPrompts.DescribeWorld` (the CLI's `/world`) still shows the player everything not secret, by another path.
- An optional `SettingLocation.MapPosition` in the content.
- `GameHost` (T13) was not split: `PlayerViews` is a static class beside `ContentViews`, and `GameHost` gained three one-line methods.

### Trade

Done (2026-12-16): `ITradeRules` (system: prices, money and item actions), `SettingNpc.Shop` / `Npc.Shop` (world), the engine's `buy_item` / `sell_item` (`GameEngine.Trade.cs`, generic: they call the system's own actions), `MerchantDto` for the web. **Deviation**: the actions are the engine's, not the system's as planned here — the engine knows the merchant and the scene (stock, haggling check), the system only the price and the purse. Then (2026-12-20) the actions offered only while a merchant is here, the haggle named by its check, the hand-purchase net (`ITradeRules.ItemGained` / `PaysMoney`, default implementations for systems without them); and services (`ITradeRules.FindService` / `ServiceEffect` → `TradeService`, the effect being one of the system's own actions, which the engine inserts after the purchase in the answer's actions so that the usual path applies, rolls and decision fields included); then shops written by adventures (`AdventureNpc.Shop` → `Npc.TakeShop`) and the hand-purchase net extended to services (`HandServices`: money taken + the effect of a service offered here); services counted by the unit (`TradeService.Per`, "detail" = the number: a hireling's days). What remains:
- Refactoring (T1): `GameEngine.Answer` becomes `AnswerApplier`; first split `GmStepAsync` into named steps. Not done: trade plugged in like `recruit_companion`, one more branch in `ValidateAll` and the apply switch.

### Image and sound

Done (2026-12-22, portraits in the browser page): `IImageProvider` in `Rpg.AI` (`Images.cs`), `GpuGate` + `SharedGpuImageProvider` (`SharedGpu.cs`), `Rpg.Game.Images.Portraits` / `PortraitStore`, `GameHost.Portraits.cs`. **Deviations**: no image `ModelRole`: `GameHost` takes an optional `IImageModels` (the page's `PageModels`) beside its `IModelSet`. No `assets` table: the pictures are documents of the collection `portraits` in `IPlayerSpace.Images(system)` (by default the saves' store; the browser has a store of its own, copied to IndexedDB apart from the saves), base64 in JSON. Portraits are drawn on demand, not after the turn. What remains:
- `ISpeechProvider`, `ITranscriptionProvider` in `Rpg.AI`.
- Bridge protocol: capabilities per module (`chat`, `image`, `tts`, `stt`), new calls; version incremented.
- Pictures are found by a fixed id (`game.<id>.npc.<npc id>`), not by `Npc.ImageId`. Places would use `game.<id>.place.<id>`. Move them to a binary `assets` table if the base64 weighs too much on the server.
- Generation **after** the turn, without blocking it: a task queue per game (`IBackgroundTasks`), hub event `AssetReady`. A failure never breaks a turn.
- The public server: an `IImageModels` from the bridge (an `image` module). The local Soroto has its own (`LocalImages`, `images.json`).

### Model per turn, budget (T7)

Done (2026-12-16) without the refactoring: `ModelRole.KeyMoments` (`ModelSet`, the server's and the page's roles "key-moments", CLI `--key-model`) and `GmTurnKind` (ordinary, scene start, fight, ending) computed in `GameEngine.Dialogue` (`NextCallKind`, `_nextKind` set where the engine knows: a fight's report, the conclusion, narration-only calls). **Deviation**: no `IModelRouter` — one more role of the existing `IModelSet` was enough, the choice of model being a role. `rpg play` now builds an `IModelSet` from its options. What remains:
- Refactoring (T1): `GameEngine.Dialogue` becomes `GmDialogue` (prompt, schema, correction loop, streaming).
- `LlmUsage` already exists in the answers: accumulate it in `usage`; budgets checked by `GameHost` with the existing quotas.
- The author of generated scenes as a role of its own in `rpg play`.

### Web

Accessibility, mobile and PWA only touch `Rpg.Web`: component conventions (ARIA roles, an `aria-live` region for the streaming narration), collapsible panels of `Play.razor`. The service worker only caches the shell, never `/api`; the CSP gets `worker-src 'self'`. `Play.razor` (≈ 600 lines) is to be split into components before adding journal, map and grid to it.

### Second rule system: what is left to share

Hitloaw is there; what both systems need is in the core (`docs/RULE_SYSTEMS.md`, "Shared building blocks"). Still only in the SRD, to move up when Hitloaw gets the feature, not before:

- `TravelEncounters` holds the encounter tables on the way and the fitting to the party's budget: move the "one draw per leg tranche" loop, leave only the interpretation of a line to the system.
- A consumable or a light the player announced and the GM forgot (`Srd521PlayerCharacter.MissedOwn`), with the split of the input between the members it names.
- Many behaviors of the engine are tested in the SRD's project only, because they need real rules: when one of those tests is touched, move it to `RuleSystemContract` if it says nothing of the SRD.

## 5. Milestone 4 — Tactical grid mode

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
- **Party control** (4.5): `Combatant.Control` (`Player`, `Tactics`) and the sheets per member (`PartySheetsPanel`); delegating a companion is a game option (`GameOptions`). Hitloaw's fights in formation already do both inside its `Fight` (`Commanded`, `Delegated`): compare before writing it for the SRD, and share what is the same.
- **Game engine** (4.6): `GameEngine.Encounters` becomes `EncounterRunner` (T1). The game's mode is a per-system option (`GameOptionDefinition.PerSystem`, `IGameRules.OwnOptions`).

## 6. Milestone 5 — Solo play tools

### Game options (T8)

`GameSession.Options` exists (`GameOptions`: toggles, choices and texts, each with a `GameOptionDefinition` — id, group, name, description, kind, choices, one-way, attestation — that the web, the API and the CLI list generically; all off by default; chosen at creation, changed by `GameEngine.SetOption`, logged as `OptionChanged`; session zero, X card, iron mode and the campaign options are there). Options still to add: tactical combat, delegation of companions, GM quality. `GameEngineOptions` only keeps what belongs to the application (tokens, temperatures, tools). The system reads its own settings through `IPartyRules.Configure(options)` (difficulty) and `IPartyRules.SpareHero` (lethality).

### Instructions imposed on the GM

The oracle, random events, threat steps, the "X card" and remaining intents have the same shape: **the engine decided something, the GM must narrate with it**. A single mechanism instead of touching up `GmPrompts` per feature:

- `GameSession.Directives`: a list of `Directive { Kind, Text, Until (next answer / end of scene), Check? }`, rendered in the reminder at the end of the prompt by `GmDialogue` (milestone 3bis), removed once served.
- Safety nets behind a public `IAnswerCheck` interface (T1: `GameEngine.Checks`, today private records; the bench already counts them by name, `GmAnswerRejected.AllNets`); put `MissedRewards` there, which has its own rule (once per input, at any attempt). An optional safety net per instruction. For what cannot be checked by rules (does the narration contradict the oracle? is a forbidden subject touched?), a short call to the `Judge` role, enabled by an option — never a word list as the only guard.

### Oracle, events, threats

- Oracle (done: `Story/Oracle.cs`, `GameEngine.Oracle.cs`): its instruction is an engine entry of the transcript for now; it moves to `Directives` with the GM's likelihood field and the Judge net.

- Threats: `GameEngine.Story` becomes `StoryKeeper` (T1; `PassTime` stays the single passage point of time). `WorldState.Threats` (`Threat`: faction, steps, progress, speed), advanced by `StoryKeeper.PassTime` and by failures; a step reached = fact + instruction. Reputation: `Faction.Reputation`, a bounded generic action `faction_reputation`, read for the starting attitude of the faction's NPCs. Content: `SettingFaction.Goals`.

### Going back and branches

Done: undo (`GameRepository.Undo`), another telling (`RewriteNarrationAsync`), iron mode, save points and branches (`GameRepository.MakeSavePoint`/`Branch`, `GameSession.ParentGame`/`ParentTurn`).

### Correctable memory

Done without `PlayerKnowledge` (`GameEngine.Memory.cs`: `Memory()` lists, `CorrectMemory(id, text)` writes, `MemoryCorrected` logged, corrections in the session zero section). Once `PlayerKnowledge` exists, the journal may offer the same corrections on what the player sees.

### Campaign options

- Refactoring (T1): `GameEngine.Adventure` (with `.Scenes` and `.Progress`) becomes `AdventureDirector`.
- Isekai: done (session zero instruction, opening, `CampaignDefinition.Options`/`Adventure.Options`).
- Adult content: done without an `AdultGate` class — the engine's `AdultContentActive` (option + `ILlmProvider.AllowsAdultContent`), `GameSession.Create` refusing adult content without the option. Still to place with milestone 7: the public server's setting and account flag, and filtering adult content out of lists and exports.

## 7. Milestone 6 — Structured exploration

Reuses `Rpg.Tactics` (milestone 4) and the existing world rather than adding a third model of space.

- Dungeon: each room is a **named region of the map** and a **child `Location`** of the place — visited, items, light, facts, NPCs already work. Refactoring: `LocationLink` gains a state (`open / closed / locked / stuck`, secret); `travel` and `Route` respect it.
- 10-minute exploration turn = `PassTime`; light sources through `TimedEffect`; wandering encounters through `RandomTable` and clocks (milestone 5).
- Region: hexagonal `IGridTopology` (4.1), terrain per cell → pace (`TravelPace`) and encounter terrain; a discovered place is a `create_location` done by the engine.

## 8. Milestone 7 — Public server with accounts

Moved to the end on 2026-12-06: nothing in milestones 3bis to 6 may require an account or a model provided by the server; the server keeps working as it is.

- Creation MCP server over HTTP: the tools of `Rpg.Mcp` are already transport-independent; `MapMcp` in `Rpg.Server` under a token policy (same mechanism as bridge tokens, kind "mcp"), `ContentTools` built on the account's `IDocumentStore`. Route to add on purpose to the `NoRoute_IsAnonymous_ButThePublicOnes` test.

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
| D4 | SQLite (done 2026-12-04) | JSON documents + headers, entries appended to a document (a game's log), database separate from accounts (`<saves>/saves.db`), unpooled connections; the world chronicle (2026-12-17) is one more collection of documents (a game's chronicle each), its links computed when read | Relational model of the world (tables of places, NPCs, scenes) |
| D5 | Local (milestone 3) | A mode of `Rpg.Server` + launcher | Complete desktop application (Blazor Hybrid) |
| D6 | Online demo (milestone 3, 2026-12-01; GM without a model dropped 2026-12-05) | Static page (on Soroto's site and on GitHub Pages): engine in the browser; no game without a model (the page's own or the bridge's) | Hosted demo server (cost, model to provide, abuse); video only; a GM without a model on a scripted adventure (tried, then dropped: it gave a false idea of the game) |
| D7 | Packages (milestone 3, 2026-12-01) | Portable zips attached to GitHub Releases (see D9); installer and signing later | Bridge shipped with the local server (two processes, token to exchange: locally, the server runs the models itself) |
| D8 | Soroto in the browser as the main way to play (2026-12-05) | The page (on Soroto's site and GitHub Pages) with the visitor's own model (called from the page; Claude Code / Codex through the bridge's local HTTP API with a key), the downloaded Soroto as the alternative | Hosted server with accounts (cost, abuse); local Soroto first (a download before the first game) |
| D9 | Releases on GitHub and on Soroto's site (2026-12-06) | The tag `v*` builds the packages into a GitHub Release (`release.yml`, the update notice reads it) and the page on GitHub Pages (`pages.yml`); `deploy/deploy-ovh.ps1` uploads the page alone over SFTP to https://www.ratzngodz.fr/soroto/, its "Download" link goes to GitHub | Everything on the site (tried the same day: the packages, 480 MB, do not fit in the 100 MB hosting); everything on GitHub (the site is the author's address) |
