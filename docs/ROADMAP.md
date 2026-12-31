# Roadmap — Soroto

Solo roleplaying game, playable in the browser and testable from the command line. An LLM plays the GM; a **deterministic rules engine** arbitrates everything else. Several rule systems possible, two today: the **SRD 5.2.1** (CC-BY-4.0), complete, and **LIH99**, original, a first playable slice. **English, with French as an option**, using the official terms of each version of the SRD.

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

## State on 2026-12-26

| Area | State |
|---|---|
| SRD 5.2.1 | Levels 1 to 20 of the 12 classes, every species, spell, monster and magic item; a party of up to four with followers and mounts; hazards, travel, crafting, trade, resurrection. What is missing or simplified: [COVERAGE.md](../systems/Srd521/docs/COVERAGE.md) |
| LIH99 | Rules v0.2 played by the engine, one country, five labyrinths, scenarios of levels 5 to 16, an open campaign with an end, seven generic quests. In every application, the page included from the next release |
| Content | One world of four regions, four campaigns (levels 1 to 20) and an open world (levels 1 to 5, a guild's quests, events that bring a hero alone a first companion); content written by a chatbot, an MCP client, an author model or a form, shared as packages |
| GM | Constrained JSON answer, planned checks, fights and rewards, safety nets, two qualities of instructions, a scene that drags moved forward, detour scenes by the author model, a model for the key moments, evaluation bench and judge |
| Memory | Structured world, scenes and chapters condensed, chronicle of each world across games, journal of the player, map of each world to travel from, world MCP server |
| Solo tools | Oracle and random events, written events, threats and reputation, session zero, X card, another telling, going back, save points and branches, iron mode, correctable memory, isekai |
| Applications | **The page** (https://www.ratzngodz.fr/soroto/ and GitHub Pages: engine in the browser, the visitor's own model, portraits), the main way to play; the downloaded `soroto` and `soroto-bridge`; `rpg` CLI (automatic player, simulation, bench); server with accounts and Soroto Server |

Real games: the automatic player with Claude Haiku (medium quality, hero and companion) finishes each campaign with 10 to 12 of the 12 classes, after rebalancing; an occasional death in a fight is expected. With Qwen4 35B A3B at low quality, the recommended local model: 7 to 10 out of 12 (levels 1 to 5). Figures per model: [GM_ISSUES.md](GM_ISSUES.md).

## Order of work

1. **Real tests**: much was finished without ever being played (list below). A feature counts once a model or a player has used it.
2. **Milestone 3bis**, what is left of the complete application, the page first.
3. **Milestone 6** (structured exploration), which builds on the maps of tactical combat.
4. **Milestone 7** (public server with accounts), last.

What is left of milestones 1, 2 and 5 depends almost only on the core and moves forward in parallel.

### Finished, never tried for real

| With | To try |
|---|---|
| A game master | First of all, a whole game: the engine and the play page were restructured on 2026-12-23 and have played only scripted answers and a fake model since. The quests of Highcairn's guild offered in a free game: does the GM offer them as written, do they play well outside their campaign? **Quests with tasks**: good with Haiku, in English, on 2026-12-30 (`keys`, `captive` and `favors` played to their end, the order left to the player, a task left and taken up again, no exit sent back; a written quest of three things in any order, and one of two ways). Good with Qwen4 too, the same day: `keys`, LIH99 `signatures` and two written quests of three things in any order (one in English, one in French), all played to their end in the order the player chose, paid once, the final choice put to them. Left to see: `captive` and `favors` with Qwen4, `play` with a human, and a wish for "whatever way I choose", for which both models wrote an inquiry in order (Haiku 3 times out of 3, Qwen4 once). A free game without a world: good with Qwen4 on 2026-12-29 (`settlement` right in 8 openings out of 8 once "outside" was a word, a generic quest played to its end in an invented village, quests offered after `willowford-shrine`); left to see is a long game with several quests, and going from one invented village to another. A roll announced and never asked for, sent back once (`unaskedRoll`): does the action then go through? An NPC introduced without being shown, sent back once (`unseenNpc`): are they then in the narration? A scene left while the player still acts there (`earlySceneChange`) and a spirit that fades without its action (`vanishedNpc`), sent back once: does the model stay, and record it? Trade (a night at the inn, a haggle, a priest's care, a passage, a resurrection paid); oracle, random events and likelihood judged by the GM; the judge's check of the narrations; threats, their clocks and reputation; standings and the events they set off, quests failed, late, given up, refused or imposed, generic quests on an open world's board, goals, their finale and the campaign's epilogue, a base that moves (most of it is in `highcairn-guild`; not a base that moves, nor a quest that starts at once): does the GM name a failure when there is one, and never refuse a quest for the player; session zero, lethality, X card; memory corrected by the player; LIH99's fights in formation, the Labyrinth Lord's Domain, the powers of the advanced jobs; a journey of the map stopped on the way without a fight; the family or the summoner written at the start (their records, good with Haiku on 2026-12-23) still played by the GM many scenes later, and with a small local model; **tactical combat on a map** (its first version has only been played against a fake model: does the GM tell the fight as it went, are the maps right for the places, is it fun; the monsters' tactics: do goblins that strike and go out of sight, archers that keep away and foes that single out the wizard make a good fight or an annoying one; do the companions left to their tactics place themselves well); **`arvance-hunters`** (LIH99), played to its epilogue with Haiku on 2026-12-26 (the pardon too); the bounty hunters, forced quests refused or late and the finale lost played on 2026-12-27 from edited saves: left to see are bounty hunters beaten (the hero lost all 6 fights against the two of them, 3 of them with a companion: too hard?), what a hero handed over to the Knights becomes (the engine knows of no captivity, the GM improvises), and a small local model |
| Two models | The key moments model beside an everyday one |
| An author model | **A quest written for the game** (free play, "Something else: write a quest for me"): with Qwen4 on 2026-12-29/30 the briefs were good and offered well, and three whole quests (a lighthouse and a ship in English, a fair in French) held together and were played to their end by the automatic player, the final choice put to the player in the last two (once thanks to the net). The wait is about 4 minutes per attempt; each quest took 2 or 3, for slips the engine now sets right itself: three of the last four were written at the first attempt, the other was refused for figures in its notes, which the engine now writes in words. Left to see: people as foes when a quest has a fight (the ship and the fair had none planned), the character's past, which the fair made up (a father the player had only said they were looking for news of), and a real player rather than the automatic one. **A goal the player sets themselves** (2026-12-30): Qwen4 wrote good briefs in both languages, a family goal and one too large, typed or said in play, and a whole quest in English that held together; Claude Haiku played it to its end, then wrote one in French and played it to its end too; Qwen4 wrote and played one to its end (55 inputs), a correction to the brief taken in. Left to see: a goal said to the GM rather than typed gave Qwen4 a rather weak brief, and its final choice was not put to the player (the plan let the objective settle it; the instructions were made precise since). Does the GM ask for a quest by itself, and only when it should? A quest's reward staying a promise once its texts are fitted to the game, and the GM not offering it at the start; the first scene of a quest taken from its giver going on from the conversation; an advance told as such (`advance_on`), neither forgotten nor claimed for a gift; a reward haggled over (`negotiate_reward` with its check in the same answer); `haggle_percent` above 10 only for a real reputation; The story maker's prompt; a story's illustrations (are the moments and places well chosen, do people look like their portraits, and the same from one picture to the next); the portraits' prompts (Qwen4), LM Studio's model being unloaded while drawing. The battlefields it draws for the place of a fight (tactical combat on a map): are they like the description, pleasant to play, worth the wait? The open campaign written step by step (`rpg author steps`, library): does a model get each step right within three attempts, are the ideas different and free of spoilers, is the finished campaign coherent and pleasant to play? Tried with Qwen4 in English on 2026-12-31, all seven steps: a coherent campaign (an inspector whose false lights and vanished caravans pay for a dragon's awakening), 1 to 5 minutes per attempt; several steps were first refused for slips the engine now explains or sets right. Its eight own quests answer one another, their truths lead to the campaign's; the first one, written in full at the first attempt (4 min 30) and kept to its brief, was played to its end by the automatic player (about 35 inputs), and the next was then posted. Left to see: the seven steps in one go since those fixes, the campaign further than its first quest, in French, and with a real player. Its goals, read by the player, still name a culprit now and then, whatever the instructions say; two of its people may bear the same first name; its events were many (eight asked three to six) and none of them imposed a quest. An event that imposes one: does the GM tell what is announced and nothing more? |
| An MCP client | The tools of the world chronicle (`chronicle_*`) |
| A browser | The play page on a real phone, the keyboard open included (tabs, input held at the bottom, a fight that comes on screen by itself; tried in headless Edge at 390 × 844 on 2026-12-31, with a fake model). The saves of the page (tried in headless Edge on 2026-12-31: storage full, unreadable, asked to keep them): the question Firefox puts to the player at their first change, and Safari on an iPhone, which closes the storage of a page left in the background. The portraits of a player's content drawn all at once right after a creation with an author model (from the editor, with the image model alone, it was tried); an NPC's shipped portrait in the journal and in a fight of a real game. A fight in formation inside a real game of LIH99 (portraits of the companions and of an NPC fought, a reserve; tried in the practice fight only); the practice fight (Tools page) on a phone, and with the followers of a real game; areas on a map aimed with a finger (first tap shows, second confirms) and in a long real fight: does the automatic turn of a companion spare its friends enough? The maps drawn for the fights of `willow-vale-chronicles`: whether they are pleasant to play, whether the GM uses "behind the altar" from the report, the map shown in the library and in the editor. The "Reactions in fights" buttons of the sheets (the hero's and a companion's), during a fight too. The solo option "Roll the dice automatically" in a real game, and the arrows that show an option's description; the "Pictures" section of the Soroto window (folder of stable-diffusion.cpp chosen, server started and stopped with Soroto); the origin questions of the character creation (default option highlighted, summoned warning); the content editor's reference lists; Firefox, Safari, Ollama's `OLLAMA_ORIGINS` and LM Studio's CORS (testers' reports) The journal's "World" tab (goals, standings, rumors), in a game of `highcairn-guild`. Doors, pits, webs that burn and fog on a map; a flier's height under its token; the two buttons of a Reaction to be asked. The page of the open campaign written step by step: the three ways of writing a step, the form of a long step, a step gone over again. |
| A screen reader | The story read at the end of each turn |

## Plan towards the complete application

### Milestone 1 — Close v1 (levels 1 to 5)
`willow-vale-chronicles` is playable end to end with each of the 12 classes, with Claude at medium quality and the recommended party. Remaining:

- [ ] **GM limitations** with Claude: open problems of real games, fixes to check, providers never tried → [GM_ISSUES.md](GM_ISSUES.md)

### Milestone 2 — Content and levels 6 to 20
Every step is done. What is left is architecture, when a piece of content needs it: T10 and T11 in [ARCHITECTURE.md](ARCHITECTURE.md).

### Milestone 3bis — Complete application
Everything here must work without an account: in the page, in the downloaded Soroto and in the CLI.

- [ ] **Quests written in advance in a free game** (important: what sets Soroto apart). Principle: **the quest exists before the GM speaks of it**, so that what the player accepts is what they play. Done: in a free game, with or without a world, and once a written adventure is over, the engine offers up to 3 **generic quests** (thirteen frames, three of them with tasks done in the player's order or by one way among several) in the settlement where the character is, those the GM invented included; the player takes one, the author model fits its texts to the game, they play it as an adventure and go back to free play; up to two of the three are shipped quests of the open worlds, where they begin; when none suits, or away from any settlement, the author model writes one for this game, a brief first, the whole once accepted; a goal the player sets themselves ("find my brother") is written the same way, without a giver nor a bounty, once they have read and confirmed what it assumes about their character; the campaigns of the creation assistant have quests of their own, written as briefs with them, the whole once accepted; the journal takes no other quest, one the GM makes up is dropped or written by the author model (`src/Rpg.Game/CLAUDE.md`, "Generic quests"). What remains:
  - **Where there is none yet**: Aerindor has no escort (its roads are too long)
  - To settle: a quest left halfway, or several at once; a goal of the player's own followed over several quests (today, one too large is cut to a first step)
- [ ] **Page on a phone**: the play page has its tabs and a compact header; left: buttons large enough for a finger (most are under 44 px), larger squares on the map of a fight (23 px) and its commands closer to it, keyboard navigation through the fight buttons and the sheet, installable application (PWA)
- [ ] **Stories told in play**: a slice-of-life scene of a game (the town of an open-world campaign) replaced by a story of the story maker, its summary going into the story memory and the chronicle; the brief version of a game's story as an option in the web
- [ ] **World chronicle**: read by the author models (a dossier of the place and its people in their prompt, within the context budget); a page or a CLI command to browse it; deleting a world's chronicle (the page keeps it with no way to remove it)
- [ ] **World tools (MCP) for Claude Code and Codex through the bridge**, for the page and the downloaded Soroto, chronicle included
- [ ] **Pictures**: the portraits given as reference pictures to a story's illustrations (needs an editing model, to be tried by hand first: Qwen Image Edit, FLUX.1 Kontext, FLUX.2 klein; sd-server's `ref_images`); portraits drawn on their own after a turn; companions, places and scenes; pictures for the people LIH99 fights by their job alone (an initial stands for them); the pictures in the export and import of a game and of a content; through the bridge and on the public server; a stray "1" or text with Z-Image (it ignores the negative prompt)
- [ ] **Sound**: narration read aloud (local or online text-to-speech, a voice per NPC), voice input
- [ ] **Models**: token budget per game and per day, cost of a game with a paid provider; the bench of a pair of models; the author model in `rpg play`
- [ ] **Local models (low quality)**: the problems of Qwen4 35B A3B in [GM_ISSUES.md](GM_ISSUES.md) (empty answers sent back, planned rewards forgone)
- [ ] **Nets without word lists** (they are wrong too often and tie the engine to two languages; measured in [GM_ISSUES.md](GM_ISSUES.md), "Nets that read words"). The nets that compare actions with the state of the game stay. In order, the English bench before and after each step, a word list being deleted only once its replacement does better:
  - the player's input sorted by **kind** in a call of its own (`IntentReader`, on by default; never inside the GM's answer, which it spoils): done for rests, items given or taken, spells, consumables, lights and departures, companions included, and their word lists deleted (2026-12-28). Left: what is read before the GM answers (hidden things searched for, `ContinuityChecks.Searched`; rewards still open at a departure, `AnnouncesDeparture`), which still reads verbs and would need the call to come first; the planned check not asked for; kinds of the rule system's own
  - **who is with the character, and who is here**, declared after the narration and compared with what the engine knows: brings back the NPC who joins or leaves without `npc_follow`, replaces `unseenNpc`, `vanishedNpc`, `elsewhereNpc`. Not tried yet
  - a remark **asks**, it never asserts ("Ned was with you and is not named any more: does he stay here?"): models obey a wrong remark two times in three
  - not the GM's own model reading its answer again: built, no gain over 13 pairs of games, taken out on 2026-12-29 ([GM_ISSUES.md](GM_ISSUES.md)). Left without an answer: what a failed check should have kept secret and the narration gives away; contradictions with the story, which a small model does not find when asked at large
- [ ] **Models on another machine of the network**: the page is served over HTTPS, so it cannot call an `http://` server other than `localhost`; say so on the LLM page, with the ways around it (the downloaded Soroto, a tunnel)
- [ ] **Content editor**: suggestions inside lists of plain ids (a campaign's `adventures`, a world's `known`, an NPC's `factions`), the catalog's items (shops, rewards), the recruits' classes; an unknown id said on the spot
- [ ] **Generated content**: dungeons, SRD random tables (encounters, loot, NPCs, names)
- [ ] **LIH99**: the playtests left and what they leave open ([OPEN_QUESTIONS.md](../systems/Lih99/docs/OPEN_QUESTIONS.md)), first of all a whole game with the recommended local model, fights in formation included, before the next release; French version of the rules once they are stable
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
An open world whose random quests, written events, threats and reputations answer one another, toward a distant goal (a pirate's fame brings recruits **and** the navy's hunters). **Every step is done**: the state of the world, the fate of the quests, the goals and the epilogue, the creation assistant (`src/Rpg.Game/CLAUDE.md`), and an open campaign in each system (`highcairn-guild`; `arvance-hunters`, where a crime puts a price on the hero's head). `arvance-hunters` was played to its epilogue with Haiku on 2026-12-26 (what is left to see: list above).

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
