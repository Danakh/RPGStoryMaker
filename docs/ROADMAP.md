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
3. **Zone combat** (melee / near / far) by default; **tactical combat on a map** as a game option of the SRD (milestone 4), the map drawn for the place when nobody made one.
4. **Models**: everything goes through `ILlmProvider`; the player always brings their own model (called from the page, through the Soroto bridge, or on their machine). **No account is needed to play**: the page, the downloaded Soroto and the CLI work without one. The public server with accounts and a model provided by the server (Server Test Model) is kept working but its development waits for milestone 7 ([SERVER.md](SERVER.md)).
5. **Fixed content, dynamic state**: world → campaign → adventure → scene, copied into the save when the game is created. The system's content is bilingual, players' content monolingual.
6. **Useful to small models**: the engine selects the context and sets deterministic safety nets; tools (MCP) are only a bonus for the models that can use them.
7. **Every solo tool is a game option, off by default** (`GameOptions`).
8. **When there is a story, it is coherent**: an objective and things to do written in advance, by the content or by the author model; the GM improvises around them, and what leaves the story leads back to it (detour scenes). A longer wait is accepted for it.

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
2. **Milestone 5bis** (great open campaigns), under way.
3. **Milestone 3bis**, what is left of the complete application, the page first.
4. **Milestone 6** (structured exploration), which builds on the maps of tactical combat.
5. **Milestone 7** (public server with accounts), last.

What is left of milestones 1, 2 and 5 depends almost only on the core and moves forward in parallel.

### Finished, never tried for real

| With | To try |
|---|---|
| A game master | First of all, a whole game: the engine and the play page were restructured on 2026-12-23 and have played only scripted answers and a fake model since. A roll announced and never asked for, sent back once (`unaskedRoll`): does the action then go through? An NPC introduced without being shown, sent back once (`unseenNpc`): are they then in the narration? A scene left while the player still acts there (`earlySceneChange`) and a spirit that fades without its action (`vanishedNpc`), sent back once: does the model stay, and record it? Trade (a night at the inn, a haggle, a priest's care, a passage, a resurrection paid); oracle, random events and likelihood judged by the GM; the judge's check of the narrations; threats, their clocks and reputation; standings and the events they set off, quests failed, late, given up, refused or imposed, generic quests on an open world's board (no shipped content uses any of this yet): does the GM name a failure when there is one, and never refuse a quest for the player; session zero, lethality, X card; memory corrected by the player; Hitloaw's fights in formation, the Labyrinth Lord's Domain, the powers of the advanced jobs; a journey of the map stopped on the way without a fight; the family or the summoner written at the start (their records, good with Haiku on 2026-12-23) still played by the GM many scenes later, and with a small local model; **tactical combat on a map** (its first version has only been played against a fake model: does the GM tell the fight as it went, are the maps right for the places, is it fun; the monsters' tactics: do goblins that strike and go out of sight, archers that keep away and foes that single out the wizard make a good fight or an annoying one; do the companions left to their tactics place themselves well) |
| Two models | The key moments model beside an everyday one |
| An author model | The story maker's prompt; a story's illustrations (are the moments and places well chosen, do people look like their portraits, and the same from one picture to the next); the portraits' prompts (Qwen4), LM Studio's model being unloaded while drawing. The battlefields it draws for the place of a fight (tactical combat on a map): are they like the description, pleasant to play, worth the wait? |
| An MCP client | The tools of the world chronicle (`chronicle_*`) |
| A browser | The practice fight (Tools page) on a phone, and with the followers of a real game; areas on a map aimed with a finger (first tap shows, second confirms) and in a long real fight: does the automatic turn of a companion spare its friends enough? The maps drawn for the fights of `willow-vale-chronicles`: whether they are pleasant to play, whether the GM uses "behind the altar" from the report, the map shown in the library and in the editor. The "Reactions in fights" buttons of the sheets (the hero's and a companion's), during a fight too. The solo option "Roll the dice automatically" in a real game, and the arrows that show an option's description; the "Pictures" section of the Soroto window (folder of stable-diffusion.cpp chosen, server started and stopped with Soroto); the origin questions of the character creation (default option highlighted, summoned warning); the content editor's reference lists; Firefox, Safari, Ollama's `OLLAMA_ORIGINS` and LM Studio's CORS (testers' reports) Doors, pits, webs that burn and fog on a map; a flier's height under its token; the two buttons of a Reaction to be asked. |
| A screen reader | The story read at the end of each turn |

## Plan towards the complete application

### Milestone 1 — Close v1 (levels 1 to 5)
`willow-vale-chronicles` is playable end to end with each of the 12 classes, with Claude at medium quality and the recommended party. Remaining:

- [ ] **GM limitations** with Claude: open problems of real games, fixes to check, providers never tried → [GM_ISSUES.md](GM_ISSUES.md)

### Milestone 2 — Content and levels 6 to 20
Every step is done. What is left is architecture, when a piece of content needs it: T10 and T11 in [ARCHITECTURE.md](ARCHITECTURE.md).

### Milestone 3bis — Complete application
Everything here must work without an account: in the page, in the downloaded Soroto and in the CLI.

- [ ] **Quests written in advance in a free game** (important: what sets Soroto apart). Principle: **the quest exists before the GM speaks of it**, so that what the player accepts is what they play. Done: in a free game set in a world, the engine offers up to 3 **generic quests** (ten frames) in the settlement where the character is; the player takes one, the author model fits its texts to the game, they play it as an adventure and goes back to free play (`src/Rpg.Game/CLAUDE.md`, "Generic quests"). What remains:
  - **The shipped quests in the pool**: the 22 quests of `highcairn-guild` (the floors of the Undercairn left out), never those of an ordered campaign (`willowford-shrine`: too great a risk of incoherence). To check: that they play well outside their campaign
  - **Where there is none yet**: a free game without a world, a settlement the GM invented, free play after a standalone adventure (its completed adventure stays in `Session.Adventure`); Aerindor has no escort (its roads are too long)
  - **When no frame suits**, the author model writes a brief first, from what was already said and the world, and the GM offers the quest from it; the whole adventure is written only once accepted, the engine checking that it keeps the brief. The long wait is accepted, told to the player, and only for accepted quests
  - **Safety net**: a quest the GM creates outside the pool is refused and asked again from the briefs; small improvised moments stay free, without a quest
  - **A goal the player sets themselves** ("find my brother"): written by the author model too, only after the player confirms
  - To settle: a quest left halfway, or several at once
- [ ] **Page on a phone**: collapsible panels, keyboard navigation through the fight buttons and the sheet, installable application (PWA)
- [ ] **Saves of the page kept for good**: ask the browser to keep them (`navigator.storage.persist`: otherwise they go when the disk is full, and Safari drops those of a site not visited for a week); tell the player when it refuses to write them (`DocumentMirror` knows it, nobody is told), with the export of the game as the way out
- [ ] **Stories told in play**: a slice-of-life scene of a game (the town of an open-world campaign) replaced by a story of the story maker, its summary going into the story memory and the chronicle; the brief version of a game's story as an option in the web
- [ ] **World chronicle**: read by the author models (a dossier of the place and its people in their prompt, within the context budget); a page or a CLI command to browse it; deleting a world's chronicle (the page keeps it with no way to remove it)
- [ ] **World tools (MCP) for Claude Code and Codex through the bridge**, for the page and the downloaded Soroto, chronicle included
- [ ] **Pictures**: the portraits given as reference pictures to a story's illustrations (needs an editing model, to be tried by hand first: Qwen Image Edit, FLUX.1 Kontext, FLUX.2 klein; sd-server's `ref_images`); portraits drawn on their own after a turn; companions, places and scenes; the pictures in a game's export and import; through the bridge and on the public server; a stray "1" or text with Z-Image (it ignores the negative prompt)
- [ ] **Sound**: narration read aloud (local or online text-to-speech, a voice per NPC), voice input
- [ ] **Models**: token budget per game and per day, cost of a game with a paid provider; the bench of a pair of models; the author model in `rpg play`
- [ ] **Local models (low quality)**: the problems of Qwen4 35B A3B in [GM_ISSUES.md](GM_ISSUES.md) (empty answers sent back, planned rewards forgone)
- [ ] **Models on another machine of the network**: the page is served over HTTPS, so it cannot call an `http://` server other than `localhost`; say so on the LLM page, with the ways around it (the downloaded Soroto, a tunnel)
- [ ] **Content editor**: suggestions inside lists of plain ids (a campaign's `adventures`, a world's `known`, an NPC's `factions`), the catalog's items (shops, rewards), the recruits' classes; an unknown id said on the spot
- [ ] **Generated content**: dungeons, SRD random tables (encounters, loot, NPCs, names)
- [ ] **Hitloaw**: the playtests left and what they leave open ([OPEN_QUESTIONS.md](../systems/Hitloaw/docs/OPEN_QUESTIONS.md)), then the page; French version of the rules once they are stable
- [ ] Later: converting a world from one rule system to another

### Milestone 4 — Tactical combat on a map
Fights played square by square, like a miniatures game (SRD "Playing on a Grid" / « Jeu sur quadrillage »). **Every step is done**, as a game option of the SRD ("Tactical combat on a map", off by default; `rpg combat --map`): generic core (`src/Rpg.Tactics`), maps drawn from the kind of place, by the author of the content (every planned fight of `willow-vale-chronicles`) or by the author model from the place's description, square-by-square movement with sizes, reach, cover, light and Opportunity Attacks, the player commanding every member and their summons, the map on the play page, areas with their exact shape aimed at a square and previewed (friends caught included), monsters that fight according to their role and their Intelligence, companions left to their tactics that keep away, guard the hero and walk to heal. Zones stay the default, and a fight in progress does not change mode. What the player finds when playing it comes first.

### Milestone 5 — Solo play tools
What a table brings and a lone player facing an LLM lacks: surprise the GM does not choose, a world that moves without them, limits set in advance and the right to go back on a mistake. Everything is generic (core); the system only provides its settings (lethality, difficulty). The tools are there; what is left:

- [ ] **Threats**: reputation setting the starting attitude of the NPCs the GM creates (today the GM reads it beside each member of a faction); threats for the campaigns whose factions have none
- [ ] **Session zero**: a ready list of common limits beside the free text
- [ ] **Branches**: a branch's parent shown in the games list
- [ ] **Correctable memory**: tied to the player's journal (an entry corrected where it is read)
- [ ] **New game form**: the options a content asks for shown before creating
- [ ] **Isekai**: a campaign written for a summoned hero
- [ ] **Adult content (NSFW)**: written but **hidden until milestone 7** (`GameOptionDefinition.Hidden`). Remaining: the absolute prohibitions in the base prompt of every game (kept out so that games without options keep their prompt and bench fingerprint); adult content left out of exports and lists for players without the option

### Milestone 5bis — Great open campaigns
An open world whose random quests, written events, threats and reputations answer one another, toward a distant goal (a pirate's fame brings recruits **and** the navy's hunters). Everything reads and changes one **state of the world** kept by the engine, through two vocabularies of the content: conditions and effects. The state itself is done (standings, conditions, effects, threats that repeat or are driven by a standing: `src/Rpg.Game/CLAUDE.md`, "State of the world"), and so are the **quests** (failure, deadlines, quests imposed by an event, conditions on the board, generic quests posted there: "Fate of the quests"). A campaign without any of this plays as before.

Decided on 2026-12-26:
- **Imposed quests** come in both kinds, as the content says: refused or ignored at a price, or unavoidable (an ambush that starts at once).
- **The final goal reached** ends the campaign with an epilogue; the character may then go on in open play, without a classic campaign.
- **A threat that reaches its end** makes the goal harder or makes it impossible: a setting of the campaign.
- **The existing open campaigns are updated** (`highcairn-guild`, then `arvance-hunters`) rather than a new world written.

Steps left, in order:
- [ ] **Quests**, what is left: an event that imposes a generic quest (today it imposes a written one, which happens once: a pursuit that comes back needs one quest each time)
- [ ] **Campaign**: goals (the distant one with its finale, milestones on the way, quests that advance them), the epilogue and what follows, what a threat's end does to the goal; the first companions decided by the campaign (as today, its own events within so many adventures, someone from the start, nobody) while the system keeps its forms (adventurer, slave or free person never hired); a hub that may change (a ship, new headquarters); the "World" panel: goals, standings, reputations, deadline, the threats the character heard of
- [ ] **Content**: `highcairn-guild` updated; a simulation without a model (pace, dead ends)
- [ ] **Creation**: an assistant in short steps (concept, powers, standings, goals, first companions, events and imposed quests), each one chosen, written or left to the author model, checked on its own; quests written as briefs, in full only once taken or imposed; every standing has a source and a consequence; the secrets hidden from a player who let the model write
- [ ] **Hitloaw**: `arvance-hunters` updated, generic quests (it has none), the Outlaw job tied to a standing ("Renown" is already a trait there: another word)

### Milestone 6 — Structured exploration
It builds on the maps of milestone 4, which then also serve outside fights.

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
