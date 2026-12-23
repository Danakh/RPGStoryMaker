# Roadmap — Soroto

Solo roleplaying game, playable in the browser and testable from the command line. An LLM plays the GM; a **deterministic rules engine** arbitrates everything else. Several rule systems possible, two today: the **SRD 5.2.1** (CC-BY-4.0), complete, and **Hitloaw**, original, a first playable slice. **English, with French as an option**, using the official terms of each version of the SRD.

This page says where the project stands and what remains to do; finished items leave it. The detail of what is done is in the `CLAUDE.md` files (root and one per project) and in the git history. What must be restructured in the code before each milestone is in [ARCHITECTURE.md](ARCHITECTURE.md).

## Guiding principle: the engine arbitrates, the LLM narrates

| Role | Owner | Examples |
|---|---|---|
| Rules, state, randomness | C# engine | dice rolls, AC, HP, spell slots, conditions, initiative, XP |
| Intent and narration | LLM (GM) | describe the scene, play the NPCs, ask for a DC 15 Perception roll, start a fight |
| Validation | Engine | refuse an unknown spell, bound a DC, check that a monster exists |

The LLM computes nothing and never changes the state: it answers a JSON `{ narration, actions, … }` constrained by a schema, which the engine validates and resolves.

## Validated decisions

1. **SRD 5.2.1** (2024 rules): `systems/Srd521/docs/SRD_CC_v5.2.1.pdf` and `FR_SRD_CC_v5.2.1.pdf` are authoritative. Mandatory attribution, no "D&D" trademark, **no content outside the SRD**.
2. **Several rule systems**: generic core in `src/`, each system isolated in `systems/<Name>/` ([RULE_SYSTEMS.md](RULE_SYSTEMS.md)).
3. **Zone combat** (melee / near / far) by default; **tactical grid mode** as an option when a map exists (milestone 4), zones remaining the fallback.
4. **Models**: everything goes through `ILlmProvider`; the player always brings their own model (called from the page, through the Soroto bridge, or on their machine). **No account is needed to play**: the page, the downloaded Soroto and the CLI work without one. The public server with accounts and a model provided by the server (Server Test Model) is kept working but its development waits for milestone 7 ([SERVER.md](SERVER.md)).
5. **Fixed content, dynamic state**: world → campaign → adventure → scene, copied into the save when the game is created. The system's content is bilingual, players' content monolingual.
6. **Useful to small models**: the engine selects the context and sets deterministic safety nets; tools (MCP) are only a bonus for the models that can use them.
7. **Every solo tool is a game option, off by default** (`GameOptions`).

## State on 2026-12-22

| Area | State |
|---|---|
| SRD 5.2.1 | Levels 1 to 20 of the 12 classes, every species, spell, monster and magic item; a party of up to four with followers and mounts; hazards, travel, crafting, trade, resurrection. What is missing or simplified: [COVERAGE.md](../systems/Srd521/docs/COVERAGE.md) |
| Hitloaw | Rules v0.2 played by the engine, one country, five labyrinths, eight scenarios of levels 5 to 16. In the CLI, the server and the downloaded Soroto; not in the page yet |
| Content | One world of four regions, four campaigns (levels 1 to 20) and an open world (levels 1 to 5, a guild's quests, events that bring a hero alone a first companion); content written by a chatbot, an MCP client, an author model or a form, shared as packages |
| GM | Constrained JSON answer, planned checks, fights and rewards, safety nets, two qualities of instructions, a scene that drags moved forward, detour scenes by the author model, a model for the key moments, evaluation bench and judge |
| Memory | Structured world, scenes and chapters condensed, chronicle of each world across games, journal of the player, map of each world to travel from, world MCP server |
| Solo tools | Oracle and random events, written events, threats and reputation, session zero, X card, another telling, going back, save points and branches, iron mode, correctable memory, isekai |
| Applications | **The page** (https://www.ratzngodz.fr/soroto/ and GitHub Pages: engine in the browser, the visitor's own model, portraits), the main way to play; the downloaded `soroto` and `soroto-bridge`; `rpg` CLI (automatic player, simulation, bench); server with accounts and Soroto Server |

Real games: the automatic player with Claude Haiku (medium quality, hero and companion) finishes each campaign with 10 to 12 of the 12 classes, after rebalancing; an occasional death in a fight is expected. With Qwen4 35B A3B at low quality, the recommended local model: 7 to 10 out of 12 (levels 1 to 5). Figures per model: [GM_ISSUES.md](GM_ISSUES.md).

## Order of work

1. **Real tests**: much was finished without ever being played (list below). A feature counts once a model or a player has used it.
2. **Milestone 3bis**, what is left of the complete application, the page first.
3. **Milestone 4** (tactical grid), then **6** (structured exploration), which builds on its maps.
4. **Milestone 7** (public server with accounts), last.

What is left of milestones 1, 2 and 5 depends almost only on the core and moves forward in parallel.

### Finished, never tried for real

| With | To try |
|---|---|
| A game master | First of all, a whole game: the engine and the play page were restructured on 2026-12-23 and have played only scripted answers and a fake model since. Trade (a night at the inn, a haggle, a priest's care, a passage, a resurrection paid); oracle, random events and likelihood judged by the GM; the judge's check of the narrations; threats, their clocks and reputation; session zero, lethality, X card; memory corrected by the player; Hitloaw's fights in formation, the Labyrinth Lord's Domain, the powers of the advanced jobs; a journey of the map stopped on the way without a fight; the opening of a reincarnated, a transported and a summoned hero |
| Two models | The key moments model beside an everyday one |
| An author model | The story maker's prompt; the portraits' prompts (Qwen4), LM Studio's model being unloaded while drawing |
| An MCP client | The tools of the world chronicle (`chronicle_*`) |
| A browser | the origin questions of the character creation (default option highlighted, summoned warning); the content editor's reference lists; Firefox, Safari, Ollama's `OLLAMA_ORIGINS` and LM Studio's CORS (testers' reports) |
| A screen reader | The story read at the end of each turn |

## Plan towards the complete application

### Milestone 1 — Close v1 (levels 1 to 5)
`willow-vale-chronicles` is playable end to end with each of the 12 classes, with Claude at medium quality and the recommended party. Remaining:

- [ ] **GM limitations** with Claude: open problems of real games, fixes to check, providers never tried → [GM_ISSUES.md](GM_ISSUES.md)

### Milestone 2 — Content and levels 6 to 20
Every step is done. What is left is architecture, when a piece of content needs it: T10 and T11 in [ARCHITECTURE.md](ARCHITECTURE.md).

### Milestone 3bis — Complete application
Everything here must work without an account: in the page, in the downloaded Soroto and in the CLI.

- [ ] **Page on a phone**: collapsible panels, keyboard navigation through the fight buttons and the sheet, installable application (PWA)
- [ ] **Saves of the page kept for good**: ask the browser to keep them (`navigator.storage.persist`: otherwise they go when the disk is full, and Safari drops those of a site not visited for a week); tell the player when it refuses to write them (`DocumentMirror` knows it, nobody is told), with the export of the game as the way out
- [ ] **Stories told in play**: a slice-of-life scene of a game (the town of an open-world campaign) replaced by a story of the story maker, its summary going into the story memory and the chronicle; the brief version of a game's story as an option in the web
- [ ] **World chronicle**: read by the author models (a dossier of the place and its people in their prompt, within the context budget); a page or a CLI command to browse it; deleting a world's chronicle (the page keeps it with no way to remove it)
- [ ] **World tools (MCP) for Claude Code and Codex through the bridge**, for the page and the downloaded Soroto, chronicle included
- [ ] **Pictures**: portraits drawn on their own after a turn; companions, places and scenes; the pictures in a game's export and import; through the bridge and on the public server; a stray "1" or text with Z-Image (it ignores the negative prompt)
- [ ] **Sound**: narration read aloud (local or online text-to-speech, a voice per NPC), voice input
- [ ] **Models**: token budget per game and per day, cost of a game with a paid provider; the bench of a pair of models; the author model in `rpg play`
- [ ] **Local models (low quality)**: the problems of Qwen4 35B A3B in [GM_ISSUES.md](GM_ISSUES.md) (empty answers sent back, planned rewards forgone)
- [ ] **Models on another machine of the network**: the page is served over HTTPS, so it cannot call an `http://` server other than `localhost`; say so in the Tools, with the ways around it (the downloaded Soroto, a tunnel)
- [ ] **Content editor**: suggestions inside lists of plain ids (a campaign's `adventures`, a world's `known`, an NPC's `factions`), the catalog's items (shops, rewards), the recruits' classes; an unknown id said on the spot
- [ ] **Generated content**: dungeons, SRD random tables (encounters, loot, NPCs, names)
- [ ] **Hitloaw**: the playtests left and what they leave open ([OPEN_QUESTIONS.md](../systems/Hitloaw/docs/OPEN_QUESTIONS.md)), then the page; French version of the rules once they are stable
- [ ] Later: converting a world from one rule system to another

### Milestone 4 — Tactical grid mode
Fights played square by square, like a tactical RPG: map provided by the adventure (or generated by the author model), movements and actions **entirely arbitrated by the engine** following the SRD's "Playing on a Grid" / « Jeu sur quadrillage » rules (5 ft / 1.50 m square, Speed in squares, difficult terrain = 2 squares, diagonals without cutting a wall's corner, range counted along the shortest path). The GM neither places nor moves anything: it narrates, as today. Zone mode stays the fallback (no map, a model or player who does not want it), and a fight in progress does not change mode.

Architecture: a **generic tactical core** (`src/`, with no system rule) — grid, terrain, walls and doors, light per square, occupation, paths, line of sight, area templates — and **grid rules per system** (a dedicated contract, to be defined at step 4.1: cost of entering a square, space occupied depending on size, reach, moving through spaces, cover, Opportunity Attacks). The SRD's fights already ask one interface for every distance and move (`IBattlefield`): the grid is its second implementation.

- [ ] **4.1 — Generic tactical core**: `TacticalMap` (squares, terrain: normal / difficult / impassable / water…, walls on edges or solid, open / closed doors, optional height, light per square = `LightLevel`), occupation (creatures, items set down), distances and paths (A* with a cost provided by the system, diagonals, corners), line of sight and cover by ray casting (square corners), area templates (Cone, Cube, Cylinder, Emanation, Line, Sphere: squares hit from a point of origin); serialization in the save; architecture tests (no reference to a system) and unit tests of paths, sight and templates
- [ ] **4.2 — Maps in the content**: JSON format of a map (a character legend readable by author AIs and humans, or a list of rectangles), attached to a place of the world (`SettingLocation.Map`) or to a planned fight (`AdventureEncounter.Map`), with starting zones of the party and the foes, named features (altar, door, pit) and light; validation (bounded size, reachable starting zones, references); maps of the planned fights of the 5 adventures of `willow-vale-chronicles`; library (map preview with spoilers) and form editor
- [ ] **4.3 — SRD grid rules**: square-by-square movement (Speed, Dash, difficult terrain, standing up, crawling, swimming / climbing at half speed), size and space (Large = 2×2, Huge = 3×3…), reach (5 ft, 10 ft), moving through the space of an ally or of a creature two sizes apart (no stopping in it), Opportunity Attacks when leaving reach, Disengage, cover from walls and creatures (half, three-quarters, total), normal / long range and Disadvantage in melee for ranged attacks, light and Darkness per square, spell areas by template (Fireball, Burning Hands, Lightning Bolt, Spirit Guardians following the caster), Grapple and Shove with real pushing, falling squares (pits: `hazard`); zone combat and grid combat share the resolution of attacks, spells and conditions (only the geometry changes)
- [ ] **4.4 — Deterministic tactics on a grid**: monsters (path to the best target, going around, staying out of reach for shooters, fleeing, using cover, area templates placed at best), members whose turn the player delegates and followers (`CompanionTactics`: protect the hero, get into position to heal, not get in each other's way), automatic turn (`auto`) of a member; balance simulations of grid against zones on the planned fights
- [ ] **4.5 — Party control**: on the grid, **the player commands every member** (the hero and their companions: square-by-square movement, actions, spells, items, on their initiative turn), with an "automatic turn" button per member and a game option to delegate a companion to its tactic; **followers** (NPCs who follow, guards, summons without a sheet) **are always played automatically** by the deterministic tactic, never commanded; the sheet, resources and buttons shown are those of the member whose turn it is. Hitloaw's fights in formation already let the player command every member: to learn from
- [ ] **4.6 — Game engine**: `start_combat` on the map of the scene or the place (placement according to the starting zones, the distance and the surprise requested), fights resumed against the survivors where they stand, saving positions (`FightState`), log lines and decisive moments that say where ("Grisk steps back behind the altar") for the GM's narration; report to the GM with the final situation; "tactical combat" game option, for the systems that play it (`GameOptionDefinition.PerSystem`; CLI, web, automatic player)
- [ ] **4.7 — Web interface**: drawn map (Blazor, SVG or canvas), combatants' tokens (active member highlighted), reachable squares highlighted according to the movement left, planned path and Opportunity Attacks announced before confirming, targets in range and in sight, preview of spell templates, fog (squares out of sight), the existing encounter panel beside it; commands sent to the engine as today (`move <square>`, `attack <target>`…); CLI: map as text (ASCII) and movement commands by coordinates
- [ ] **4.8 — Generated maps**: the author model produces the map of a planned fight or of a place (prompt + schema, validation and corrections as for the rest of the content); for an improvised fight without a map, a map drawn from procedural templates depending on the kind of place (clearing, corridor, room, bridge, cave) and its description, otherwise fall back to zones
- [ ] **4.9 — Afterwards**: height and flight (simplified three-dimensional combat), creatures hiding behind obstacles, terrain changing during a fight (door broken down, spreading fire, Web, Fog Cloud), summons placed on the grid

### Milestone 5 — Solo play tools
What a table brings and a lone player facing an LLM lacks: surprise the GM does not choose, a world that moves without them, limits set in advance and the right to go back on a mistake. Everything is generic (core); the system only provides its settings (lethality, difficulty). The tools are there; what is left:

- [ ] **Threats**: reputation setting the starting attitude of the NPCs the GM creates (today the GM reads it beside each member of a faction); threats for the campaigns whose factions have none
- [ ] **Session zero**: a ready list of common limits beside the free text
- [ ] **Branches**: a branch's parent shown in the games list
- [ ] **Correctable memory**: tied to the player's journal (an entry corrected where it is read)
- [ ] **New game form**: the options a content asks for shown before creating
- [ ] **Isekai**: a campaign written for a summoned hero
- [ ] **Adult content (NSFW)**: written but **hidden until milestone 7** (`GameOptionDefinition.Hidden`). Remaining: the absolute prohibitions in the base prompt of every game (kept out so that games without options keep their prompt and bench fingerprint); adult content left out of exports and lists for players without the option

### Milestone 6 — Structured exploration
After milestone 4 (maps also serve outside fights); the marching order alone does not wait for it.

- [ ] **Room-by-room dungeon**: the place's map (milestone 4) walked outside fights — doors (closed, locked, stuck), searches and traps per room, light and sources running out, counted time (10-minute turns), wandering encounters; the GM describes the room, the engine keeps the map, what was seen and searched
- [ ] **Exploring a region**: map of the region in squares or hexes (content or generated), terrain and pace, navigation and the risk of getting lost, foraging, encounters per terrain (with the existing travel), places discovered on the way added to the world
- [ ] **Marching order**: the party's formation (who walks in front, in the middle, at the back; generic in the core, its meaning given by the system) kept in the save, shown to the player (play page sidebar, CLI) and changed by them at any time (web control, CLI command); given to the GM to describe scenes (who enters first, who sees or is seen first, who is hit by a trap or an ambush) and read by the engine when a fight starts (each member's starting position in zones, or starting squares on a grid after milestone 4; who is exposed to a surprise attack)

### Milestone 7 — Public server with accounts
Soroto is played without an account. The server with accounts by invitation, Soroto Server, `BridgeProvider` and Server Test Model (the model provided by the server) stay in the code and keep working, but get no new development before this milestone ([SERVER.md](SERVER.md)).

- [ ] Accounts: deletion by the player (confirmed by password), invitations by e-mail (SMTP set in Soroto Server)
- [ ] Soroto Server on macOS / Linux (the same system services as the local Soroto)
- [ ] Creation MCP server over HTTP on the server (`ModelContextProtocol.AspNetCore`, authentication per account); world MCP tools of a game saved on the server, through the bridge's relay
- [ ] Remove the `/admin` web page (replaced by the Activity tab of Soroto Server)
- [ ] **Docker image** of the server, published on GitHub Container Registry by the release workflow (`docker run -p … -v …`), for Linux and NAS; the host machine's models reached through `host.docker.internal`
- [ ] A game's story shared by a link
- [ ] Adult content on a public server: reserved to accounts whose age is verified (majority attested and verified according to the law of the server's country; Soroto Server turns it on for the whole server, then account by account)
- [ ] Model per turn and budgets per account; quotas of Server Test Model

## Test strategy

| Level | Tool | Model required? |
|---|---|---|
| Unit rules | xUnit, seeded dice or scripted `IRandomSource` | No |
| Scenarios (exploration, combat, adventure per class) | `ScriptedProvider` + seed → golden event log | No |
| What every system must do | `RuleSystemContract`, inherited by each system's tests | No |
| Balance | Simulation of planned fights (`rpg simulate`, N seeds × classes, companions and followers) | No |
| Long games | Automatic player + report | Yes |
| GM quality per model | Evaluation bench (`rpg bench`): reference games replayed, engine measures + judge model, per prompt fingerprint; kept in working order without a model (`--llm walkthrough`) | Yes |
| GM contract | Real games reviewed | Yes |

## Risks

| Risk | Mitigation |
|---|---|
| Small local model: invalid JSON, invented rules, scenario badly followed | JSON schema, required decision fields, correction loop, deterministic safety nets, the engine as the source of truth; tracked in [GM_ISSUES.md](GM_ISSUES.md), measured by the evaluation bench |
| Features finished faster than they are played | The list "Finished, never tried for real", emptied before a new milestone opens |
| GM too accommodating, a story without surprise or consequence | Oracle, random events and threats that advance on their own, hazards and deaths arbitrated by the engine |
| A GM mistake that spoils a game (wrong fact, unfair death) | Going back, regenerated narration, correctable memory |
| Explosion of the rules' scope (≈ 340 spells, ≈ 330 monsters, 20 levels) | Effects as data (`Grant`, `SpellEffect`), narrative effects accepted when the mechanics bring nothing in solo play |
| Solo play unbalances rules designed for a group | Party recommended by the adventure or campaign (`partySize`), the party's encounter budget, companions and allies in fights, balance simulations |
| Prompt growing with the content | Context selection by the engine, hierarchical memory, query tools |
| Latency and cost | Streaming, a model per role and per turn, budgets (milestone 3bis), GPU recommended |
| Saves kept in the browser only | Export of a game; a refusal of the browser told to the player (milestone 3bis) |
| License | CC-BY-4.0 attribution, no "D&D" trademark, no content outside the SRD |

## Rules going forward

- Every new visible text exists in both languages, with the terminology of both PDFs.
- Every generic feature defines its interface in the core and implements it in each system; never a reference to a system from `src/` outside the applications.
- Every rule added has its unit test; every rule that touches the GM has its scripted scenario.
- A finished item leaves this page (its detail goes into the concerned project's `CLAUDE.md` and the commit message); what remains of it is rephrased here. A feature that needs a model or a browser to be judged goes to "Finished, never tried for real" until it has been.
