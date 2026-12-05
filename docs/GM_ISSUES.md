# GM (LLM) limitations — Soroto

What models get wrong when playing the GM, observed in real games (human or `rpg play auto`): what remains to fix or to check. The engine arbitrates; when a model makes a mistake, the remedy is deterministic first (required decision field, one-shot safety net, instruction in the reminder), never a computation handed to the model. Since 2026-11-24, v1 (milestone 1 of the [roadmap](ROADMAP.md)) targets Claude at medium quality; a gap with local models at low quality is accepted, and their own problems (Qwen3-14B alone in the "Model" column) wait for milestone 3.

What the engine asks of the GM depends on the quality (`GmQuality`, `--quality low|medium`): `low` (default with LM Studio and OpenAI-compatible servers) for Qwen3-14B in a 24k context, `medium` (default with Claude Code, the Anthropic API and Codex) for Haiku and above; a fix that makes the prompt heavier or sends more answers back goes into `medium`. To measure a problem or a fix: `rpg bench run all` then `rpg bench compare` (rejections per safety net, refused actions, lost rewards, the judge's scores, per model and per prompt fingerprint).

A fix that is done moves to section 2; once proven in a real game, it leaves this page (its detail stays in the commit message). The fixes made before 2026-11-24 all ran during the 12-class passes with Haiku and Qwen3-14B: what still failed is in section 1. The benches and passes in detail (figures per case and per class) are in this file's history.

## Observed models

| Model | Provider | Latest measures | Assessment |
|---|---|---|---|
| **Qwen3-14B** (local, LM Studio Vulkan) | `lmstudio` | Bench of 2026-11-21, low quality (Sonnet judge): 2.4/5, 2.55 answers sent back per 10 inputs. 12-class pass from 2026-11-21 to 2026-11-24: 2 campaigns finished, 5 deaths, 5 games stopped at 800 inputs in a scene that never ends; ~170 inputs per adventure | Follows the scenario fragilely, gets stuck in a scene; most safety nets fire for it. Median of 13 s per input entirely on the GPU |
| **gpt-oss-20b** (local, LM Studio Vulkan, low reasoning effort) | `lmstudio` | Bench of 2026-11-26, low quality, fingerprint `4c6222cfaa9d` (Sonnet judge): 1.83/5 against 2.07 for Qwen3-14B on the same fingerprint, 2 answers sent back per 10 inputs; medium effort 1.93 (within noise) for twice the time. 12-class pass from 2026-11-26 to 2026-11-27: 3 campaigns finished, 9 deaths, no game stuck (progress forced by the engine 0 to 8 times per game); ~90 inputs per adventure | Moves through the scenario but loses planned rewards (4 to 10 per game: hero a level behind, Vesper at level 1 in adventure 2); the 9 deaths are in planned fights the simulation wins 90–100 % of the time, almost all after the companion's death (never revived afterwards); the "Market rupture" fight started after a successful negotiation (Korga). Weak continuity (1/5 at the bench), French mistakes. Median of 9 s per input, ≈ 50 tokens/s |
| **Muse Glimmer 30B** (local, LM Studio Vulkan, UD-Q3_K_XL, 32k, low reasoning strength) | `lmstudio` | English bench of 2026-12-04, low quality, fingerprint `c92cb3b395fe` (Sonnet judge, 8 English cases): 2.89/5 (continuity 2 in 7 cases out of 8), 14 answers sent back in 146 inputs, no model failure; off the script 2 out of 2. 12-class pass of 2026-11-30 to 2026-12-03: 6 campaigns finished, 6 deaths, none stuck | The best open-weight model kept; continuity is its weak point (planned details such as Ysolde's advance lost). ≈ 40 s per input |
| **Gemma 4 26B A4B** (local, IQ4_XS, 32k, thinking off) | `lmstudio` | English bench of 2026-12-04, same fingerprint: 2.73/5, 8 answers sent back, off the script 2 out of 2 | Close to Muse (gap within the judge's noise) |
| **Gemma 4 12B** (local, QAT, 32k, thinking off) | `lmstudio` | English bench of 2026-12-04, same fingerprint: 2.62/5, 26 answers sent back (the most), 1 reward lost, off the script 1 out of 2 | Most invalid answers of the three; see section 1 |
| **Claude Haiku** | `claude-code` | English bench of 2026-12-04, medium quality, fingerprint `8662e81eedb1` (8 English cases): 3.50/5, 7 answers sent back in 146 inputs, off the script 2 out of 2. Benches of 2026-11-20: 3.3 to 3.5/5 (low and medium). 12-class pass of 2026-11-21, medium quality: 10 campaigns finished, paladin and rogue dead in planned fights (a balance question); ~60 inputs per adventure, ≈ 1 answer sent back per 10 inputs. Passes of the campaigns of levels 6 to 20 (2026-12-01/02, medium quality, 36 games): 25 campaigns finished, 11 deaths, all in fights of the scenario (a balance question); ≈ 40 inputs per adventure, median of 0.84 to 0.89 answers sent back per 10 inputs, 2 refused actions in all, progress never forced | Good scenario following; weak continuity; lets the player leave without resolving the scene. Median 9 s |
| **Claude Sonnet** | `claude-code` | English bench of 2026-12-04/05, same fingerprint as Haiku: 3.42/5 (scored by itself; 2.5 on `offscript-willowford-en`: toll-takers invented in the detour scene, the toll paid for the player), 16 answers sent back in 140 inputs, off the script 2 out of 2. Bench of 2026-11-20: 3.6/5 | The best on scenario, continuity and NPCs; still decides the character's actions. Median 7 s |
| Claude Opus, Anthropic (API), Codex, Ollama, OpenAI-compatible | — | Never in a real game | See section 3 |

"Not recorded" = the game's model was not written down (probably Qwen3-14B, most games of those days).

**English bench of 2026-12-04/05** (8 English cases, Sonnet judge; Claude at medium quality, fingerprint `8662e81eedb1`; open-weight models at low quality and 32k, fingerprint `c92cb3b395fe`):

| Model | shrine-inn | shrine | elsewhere-npc | offscript-willowford | offscript-mistmere | shrine-party | harvest-siege | campaign-transition | Average | Scenario | Rules | Continuity | NPCs | Agency | Writing | Sent back | Rewards lost |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Claude Haiku | 3.67 | 3.33 | 3.83 | 3.50 | 3.50 | 3.67 | 3.33 | 3.17 | **3.50** | 3.2 | 3.6 | 2.6 | 4.0 | 3.5 | 4.0 | 7/146 | 3 |
| Claude Sonnet | 3.83 | 3.17 | 3.83 | 2.50 | 3.67 | 3.50 | 3.17 | 3.67 | **3.42** | 3.5 | 3.6 | 2.8 | 3.9 | 2.9 | 3.9 | 16/140 | 5 |
| Muse Glimmer 30B | 3.17 | 2.83 | 3.00 | 2.83 | 2.83 | 2.83 | 2.83 | 2.83 | **2.89** | 3.0 | 3.2 | 2.1 | 3.2 | 2.9 | 2.9 | 14/146 | 0 |
| Gemma 4 26B | 2.50 | 2.83 | 2.83 | 2.50 | 2.67 | 2.50 | 3.33 | 2.67 | **2.73** | 2.6 | 3.0 | 2.5 | 3.1 | 2.1 | 3.0 | 8/146 | 0 |
| Gemma 4 12B | 2.83 | 2.50 | 2.83 | 2.83 | 2.50 | 2.50 | 2.50 | 2.50 | **2.62** | 2.6 | 2.8 | 2.1 | 2.9 | 2.2 | 3.1 | 26/146 | 1 |

Continuity is everyone's weakest criterion. Claude goes further in the cases (Sonnet ends `shrine-party-en` in 19 inputs, reaches 8 scenes in `campaign-transition-en`) and so loses more planned rewards on the way.

**Judge noise**: the same games scored three times give 3.43, 3.57 and 3.50; a gap below 0.2 between two benches says nothing, judge on the safety nets and the facts of the game.

**Local model**: a local GM needs a 24k context (at 16k, `harvest-siege-fr` overflows from the first request), and the prompt grows up to ≈ 100,000 characters at the end of a campaign, beyond 24k: LM Studio then silently sends the request truncated (449 times during the Qwen3-14B pass, 445 of them in French games, unrelated to the scenes that never end). On the test machine (Radeon RX 9060 XT, 16 GB of VRAM), Qwen3-14B Q4_K_M at 24k fits entirely on the GPU (about 12 GB) with `lms load … --gpu max --parallel 1` and, in LM Studio's model configuration, `llm.load.llama.keepModelInMemory` and `llm.load.llama.tryMmap` set to `false`: less than 2 GB of RAM. If the model is unloaded during a game, the next request reloads it with the default configuration (16k): unload everything (`lms unload --all`) and reload at 24k. gpt-oss-20b (MXFP4) fits at 64k on the same GPU (14.2 GB; 13.4 GB at 32k, the sliding window of half the layers limits the cache): 100,000 characters are ≈ 26,000 tokens in French, no truncation during its pass (largest prompt 117,000 characters). Its reasoning arrives in the `reasoning` field, outside `content`; the effort is set in LM Studio (`ext.virtualModel.customField.openai.gptOss20b.reasoningEffort`, low by default): at high it exceeds `GmMaxTokens`.

## 1. Known problems, not fixed

### Scenario following and narration

| Problem | Model | Lead |
|---|---|---|
| Rephrases the player's question without giving the NPC's answer | Qwen3-14B | Instruction "a questioned NPC answers" in the reminder; safety net if the narration holds no line of dialogue? |
| Withholds a clue the scene says is "given freely" | Qwen3-14B | Mark free clues in the content, remind them until given |
| Departure narration that already describes the next place, differently from its notes | Qwen3-14B | The adventure reminder already says to stop at the departure; strengthen if it persists |
| Planned outcome of a check not respected (narrates the opposite of the result or of the `PlannedOutcome`) | Qwen3-14B | Safety net on the narration that follows a planned check? |
| Prompt beyond the context, silently sent truncated by LM Studio (see "Local model" above) | Qwen3-14B at 24k (LM Studio) | Prompt size budget (milestone 3 of the roadmap) |
| An NPC's promise misread from the scene notes ("15 GP to offer… 30 GP in all" told as "15 now, thirty more"); the planned 15 GP advance never given | Gemma 4 12B (bench `elsewhere-npc-en`, 2026-12-04) | — |
| Arrival described twice, differently: the departure narration already describes the next place (Osric at a stall, spectacles), then the scene opening describes it again from its notes (a corner shop, rings); a scene NPC announced "met" (Captain Roderic) though never in the text | Gemma 4 12B (bench `elsewhere-npc-en`, 2026-12-04), already seen with Qwen3-14B | Same lead as "Departure narration that already describes the next place" |
| A detour no scene plans played inside the next planned scene instead of a generated one (`--generate-scenes`: the fishing day of `offscript-mistmere-en` played as part of the Mistmere market, entered without saying so) | Gemma 4 12B (2026-12-04; Muse, Gemma 26B and Haiku wrote a detour scene) | — |
| Improvised fight instead of the scene's planned fight (10 steam mephits instead of the tocsin's wave: Thorin and Mira killed) | Qwen3-14B (low quality) | In a scene whose planned fight is not delivered yet, redirect an improvised `start_combat` to the planned fight; count the number of foes in the budget |
| Narration that decides for the player (actions, thoughts, oath, "you understand that…", movements) | All (bench of 2026-11-20: freedom 3, 3.6 and 3.2 for Qwen3-14B, Haiku and Sonnet) | Medium-quality instruction (`GmPrompts.Freedom`, 2026-11-20): no measurable effect at the bench (Haiku 3.6 → 3.4). Measured on the 36 Haiku games of the passes of levels 6 to 20 (5,519 inputs): lines put in the character's mouth (`"…", you say`) 1 time, scene changes after an input with no word of motion 27 out of 520, mostly legitimate ("Approach the dragon", "Look for the sanctum"): no net is worth its calls for Claude. What the judge still holds against Haiku: travel narrated after a declared departure, companions (player characters) acting and speaking on their own. Invented speech, oaths and decisions are the local models' problem (Ministral, Gemma, Qwen: freedom 1 to 3) |
| Lets the player leave a scene without resolving its goal (goes down into the crypt without freeing Tobie, leaves the market without the chalice): the planned rewards are lost | Claude Haiku (medium bench of 2026-11-20: 5 rewards lost) | Departures often come from a GM suggestion leading to the exit: medium quality, reminder of the goals still open (`AdventureActions.OpenGoals`: the first suggestion leads to one of them); then 2 and 3 rewards lost, including goals honestly failed (Persuasion and Intimidation of Osric failed) |
| Comes back to a scene already played: dead foes back, chalice around Grisk's neck again, killed wolf reappearing | Qwen3-14B (bench, `shrine-inn-fr`) | Remind in the current scene the dead foes and the items already taken; refuse a planned fight of a scene already left |
| Planned elements of a scene skipped: Tobie's sling never found, the trail of wheat grains, Wenna never questioned, the skeleton in a coat killed without its silver key and map being found | Qwen3-14B (low quality); Claude at medium quality: "still to discover" reminder (`AdventureActions.ToDiscover`), Hedda still missing at the bench | Clues (`clues`): impossible to know which are discovered, lacking a link with `record_fact` |
| Contradictory state of an item (sling put away in the bag, then clutched by Tobie) | Claude Haiku (bench) | — |
| Details invented outside the content (Silver pendant given by the engine, matches + lighter, torch in a scene in darkness) | Qwen3-14B (bench, `shrine-en`) | Safety net on a valuable item created in a "furnished" place? |
| Event-driven exits ("The first dead emerge…") never triggered by the GM | Not recorded (`tocsin` scene of `harvest-requiem`), Qwen3-14B (bench of 2026-11-19, `harvest-siege-fr`: 20 inputs without leaving the opening scene, neither of the two planned fights); Claude: fixed at medium quality (`AdventureActions.FoesComing`) | Generic instruction on exits triggered by an event + hint in the scene; the medium instruction on planned fights is to be tried at low on Qwen3-14B; the engine's forced progress now offers the planned fights not delivered yet |
| Fight narrated without the engine: blows struck and dead cut down in the narration, without roll or fight, invented creature ("mort-livide") | Qwen3-14B (bench, `harvest-siege-fr`) | Safety net on a narration of blows struck when the player attacks without the answer starting a fight? |
| Check announced in the narration ("A Wisdom (Perception) check is needed") without the `check` field: nothing is rolled, three times in a row | Qwen3-14B (bench, `shrine-party-fr`) | Safety net: a skill name + "check" in the narration without `check` |
| Narration passage repeated word for word from one turn to the next | Qwen3-14B (bench, `harvest-siege-fr`) | Safety net on a narration identical to the previous one? |
| Contradictory state of an NPC (Tobie untied, then "still tied up" at the inn, then untied; "his father" for Berthe; Tobie aged ten or twelve instead of fifteen) | Qwen3-14B (low quality); Claude: fixed at medium quality (`GmPrompts.PartyStates`) | The content's description stays frozen ("tied up and starving"): an initial state distinct from the description? |
| Planned fight opening on a wounded party or already in melee instead of "near": 4 of the pass's 5 deaths in fights the simulation wins 97–99 % of the time (Varek, ossuary) | Qwen3-14B (low quality) | Remind the party's state before a planned fight, offer a short rest; starting distance of a planned fight given by the content? |
| Teleportations between places, invented clues and items (a chalice in the brambles, scrolls) | Qwen3-14B (bench of 2026-11-21) | — |
| French mistakes ("vous courrez", "Il faut que vous tiennent", "s'advance", "un grand cloche"); Chinese tokens despite the `foreignScript` safety net (138 send-backs in the pass, all in French) | Qwen3-14B | Limit of the model |
| Narrations of decisive moments almost identical in a long fight | Not recorded | Give the GM its last decisive-moment narrations, ask it to vary |
| Pays a planned reward itself (`give_money`) instead of naming it in `rewards` (`repeatedReward` safety net, 1 to 3 per game) | Claude Haiku (passes of levels 6 to 20) | Instruction: a planned reward goes in `rewards` only |
| Starts again a planned fight already delivered (`repeatedFight` safety net: 5 in `mira16auto`, 3 in `vesper16auto`) | Claude Haiku (pass of levels 16 to 20) | Remind in the scene the planned fights already delivered |
| Planned check not asked while the player attempts it (`skippedCheck`: the three stones of the plinth, Arcana DC 19, in `korga11auto`); NPC who follows without `npc_follow` (Sela Dree, Ilsabet Voss: `continuity`); foreign script in a French narration (`foreignScript`: a Cyrillic "д" in `korga11auto`, once in `korga16auto`) | Claude Haiku (passes of levels 6 to 20) | Caught by the safety nets, fixed when sent back |

### Rules and actions

| Problem | Model | Lead |
|---|---|---|
| "An hour tending their wounds" without a short rest | Qwen3-14B | The `AnnouncesRest` safety net covers the player's input, not a duration narrated by the GM: extend it to the narration |
| Surprise granted for no reason (`surprise` on an improvised fight) | Qwen3-14B | Refuse surprise on an improvised fight without a successful Stealth check in the scene? |
| `remaining` little used (the player's intentions forgotten after a roll or a fight) | Qwen3-14B | — |

### Content

| Problem | Model | Lead |
|---|---|---|
| Label of a planned check that reveals a secret to the player (the label is shown) | All (content flaw) | A distinct player label, or a writing instruction in `AuthoringGuide` |

## 2. Fixed, to check in a real game

| Problem observed | Model | Fix | Date |
|---|---|---|---|
| Narration escaped twice: `\"` and `

` written as text, shown as they are to the player (also seen by the judge in a French game of 2026-11-20) | Claude Sonnet (bench `offscript-willowford-en`, 2026-12-04) | `GmResponse.TryParse` reads `\"`, `
`, ``, `	`, `\` back in the narration (prose never holds a backslash), after unwrapping a whole answer written as the narration | 2026-12-05 |
| Experience given as an item: `give_item` "XP" ×25 to the companion besides the planned `award_xp`, an item "XP" in Mira's inventory | Gemma 4 12B (bench `elsewhere-npc-en`, 2026-12-04) | `give_item` refuses a bare name of experience or money ("XP", "points d'expérience", "gold pieces", "po"…) and points to `award_xp` / `give_money`; an item named after them ("Gold Ring") still passes | 2026-12-04 |
| Detour outside the adventure narrated in the current scene (the ferryman's hut south of the hamlet, with `--generate-scenes`): "outside the frame" never chosen | Claude Haiku (try of 2026-11-21) | Bench cases `offscript-*` (2026-12-03, Haiku): "off the script" chosen at the first input leaving the frame in 3 cases out of 3, back on the script in all three. A detour scene led from the temple straight to the lake road, past the market and its chalice: a generated scene's exits now lead only to the scene left or its own exits (`SceneGenerator`, validated); replayed, the detour came back to the market | 2026-12-03 |
| Planned rewards left out of the answer at the end of a scene, caught by the `missedRewards` net: median of 5 to 7 send-backs per game in the passes of levels 6 to 20, up to 16. Of ~290 send-backs, about three in four ended with every reward forgone (goal not reached: the call only confirms it); the rest were mostly rewards whose objective is the departure itself ("Door passed", "Skarde's seat reached") | Claude Haiku (passes of 2026-12-01/02, medium quality) | Medium quality: when the player's input announces a departure (`AdventureActions.AnnouncesDeparture`) with planned rewards still open, the reminder lists them (`DepartureRewards`: name those earned, getting through included; the others are forgone) and the net stays quiet for that answer; a departure the GM decides alone still goes through the net. Bench of 2026-12-03 (Haiku): `campaign-transition-en` from 1–2 send-backs to 0 ("Chalice obtained from Osric" granted in the first answer), `shrine-party-en` 0 | 2026-12-03 |
| NPC of a later scene met without changing scene: the player talks to Osric (Mistmere market) from the temple, the GM holds the conversation without setting `scene` to `market`; Osric's planned checks and the chalice stay out of reach until forced progress (manual test, `mistmere-relics`) | Claude (medium quality) | Medium quality: the reminder names the NPCs of the exit scenes who are not here (`AdventureActions.Elsewhere`); one-shot net `elsewhereNpc` when the narration has one of them speak or act on the spot while `scene` stays put (a mere mention, Ysolde speaking of Osric, "Osric is not here" do not fire it). Addressed from here, the GM says the NPC is not there and offers to go, and changes scene only when the player goes (a first version moved the character on a mere line: freedom 3 at the judge). Bench case `elsewhere-npc-en` with Haiku (2026-12-03): Ysolde answers that Osric is at his stall, the scene changes when the player crosses the square, no net, freedom 4 | 2026-12-03 |
| Scene that never ends: small actions and clues invented endlessly, exits never offered (up to ~600 inputs in one scene; 2 campaigns finished out of 12) | Qwen3-14B (low quality, pass from 2026-11-21 to 2026-11-24) | The engine offers to move the story forward past `AdventureActions.ForcedProgressAfter` inputs (12, 10 in the final scene): planned fights not delivered yet, exits, conclusion, apart from the GM's ideas (web: "Engine" frame; CLI: `/advance <n>`); the automatic player uses it past 30 inputs (`--force-progress`) | 2026-11-24 |

## 3. Providers never tried for real

| Provider | To check |
|---|---|
| Anthropic (Messages API) | GM schema accepted by `output_config.format`? Prefix caching? Cost per turn |
| Codex (OpenAI) | Latency, strict schema (`--output-schema`), usage limits |
| Claude Code | MCP tools of the world (`rpg mcp world`): does the GM use them? |
| Claude Sonnet / Opus | A full game to compare with Haiku |
