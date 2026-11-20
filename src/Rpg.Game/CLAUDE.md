# Rpg.Game — game master loop

Loaded with the root `CLAUDE.md` when working in this folder. Keep it to what is not obvious from the code: principles, invariants, where things live. Contracts toward rule systems are in `Rules/` (one file per contract).

## Engine

- **The GM answers one JSON object** `{ "narration", "actions": [{ "type", …params }] }` constrained by a JSON schema (`GmResponse.Schema`: one strict `anyOf` variant per action, every parameter required, enums for system terms) so local servers enforce it with a grammar. No native tool calling. The schema is rebuilt per call (`GameEngine.CurrentSchema`).
- **Required decision fields** before/after the actions, because small models forget optional actions: `intents` (first), `scene`, `check`, `fight`, `rest`-like system decisions (`IGameRules.Decisions` → `GmDecision`), `remaining`, `rewards`, `suggestions` (unless `GameEngineOptions.SuggestActions` is off). The engine applies the chosen value's action itself unless the answer already has one of that type.
- `GameEngine(session, rules, IModelSet models, options?)` is one class in partial files: `GameEngine.cs` (façade, turn order), `.Dialogue` (prompt, schema, correction loop), `.Checks` (nets), `.Answer` (`GmStepAsync`), `.Adventure`, `.Story`, `.Encounters`, `.Party`, `.Scenes`. Entry points `StartAsync`, `PlayAsync(text)`, `RollAsync()`, `ActAsync(command)` (encounters), `Choose(answers)`, `CharacterCommand` → `TurnOutcome`. Turning the partials into real classes is planned in `docs/ARCHITECTURE.md`.
- Rolls requested by the GM wait for the player's confirmation, then their results go back to the GM to narrate. When an answer requests a roll or starts an encounter, its narration is dropped (models narrate the outcome before the dice) and, during an adventure, its other system actions wait for the result — except `GmActionDefinition.Declared` ones (done by the character as declared, e.g. `cast_spell`).
- **Correction loop**: invalid JSON or actions are sent back with the errors (`MaxCorrections` = 2), then fallback (keep narration + valid actions, or raw text). World actions of one answer are validated in order on a cloned world.
- **One-shot nets** (`GameEngine.FirstAnswerChecks`, ordered list of `AnswerCheck(Net, Check)`; the first that finds something sends the answer back once, resent unchanged = accepted): `foreignScript`, `missedIntent` (`IPartyRules.MissedIntent`), `continuity` (`ContinuityChecks`: items and followers changed without an action), `missedSceneChange`, `repeatedReward`, `repeatedFight`, `peacefulNearFoe` (a `GmActionDefinition.Peaceful` action — the SRD rest — with a hostile NPC that has a creature here or a planned fight of the scene not fought), plus `missedRewards` when leaving a scene. A new net is added to that list; `GmAnswerRejected.Nets` reports which one fired.
- **Catalog by context** (`Rules/GmContext.cs`): levels of the living members + creatures named by the content in play → `IGameRules.Actions(language, context)` / `Guidelines(context)`; actions and schema rebuilt when it changes. `GmContext.None` = everything.
- `GmActionApplied.NeedsFollowUp` makes the GM answer again at once; an empty `Note` means "nothing changed" (not shown).

## Prompt (`GmPrompts`, in the game's language)

- Order: rules, action catalog, `IGameRules.GmGuidelines`, character sheet + `IPartyRules.Describe`, setting, world, story; then the current scene's transcript as alternating messages (`[Moteur]`/`[Engine]` tags) and a short reminder appended to the last message (small models follow recent instructions better: hour, system reminder, decisions, adventure state, party).
- `GmPrompts.StablePrefixLength` = everything before the character sheet (cached by Anthropic). `GmPrompts.Fingerprint` = hash of the fixed texts: any prompt change gives another bench fingerprint.
- `DescribeWorld(world, l, chapter, context)`: the GM's view selects (current place, ancestors, nearby, NPCs/places/quests named in the scene via `Mentioned`, capped older facts/notes); a null context is the player's view (everything, nothing secret).

## World (`World/`, `WorldActions`)

- Generic actions: places (`change_location`, `create_location`, `link_locations`, `update_location`, `travel`), NPCs (`create_npc`, `update_npc`, `npc_told`, `npc_learns`, `npc_relation`, `npc_follow`, `npc_light`), quests, facts (`record_fact` with subjects), items left in places (`leave_item`, `pick_up_item`, `pass_item`), scenes (`end_scene`, `end_chapter` with a duration).
- `create_npc` on a known NPC is a meeting or an update (small models "create" each scene's NPCs again); dead NPCs never come back, tell or learn nothing. `WorldState.FindNpc` accepts a shortened name.
- Items placed by content (`SettingItem`: spot, hidden, `holder` NPC) are furnished once per scene; hidden ones are shown to the GM only as "something <spot>" and found by searching or by a planned check's `Reveals`; carried ones pass to the character only through the NPC.
- **Light** (`World/Light.cs`): Bright/Dim/Darkness on places and adventure scenes; outdoors never brighter than `IGameRules.AmbientLight(time)`; the engine tells the system where the party is (`IPartyRules.Perceive`).
- **Time** (`World/GameTime.cs`): `StoryState.Time` = minutes since midnight of day 1; scenes last their stated duration (default 60), rests and journeys move the clock at once; `IPartyRules.TimePasses(minutes, uncertain)`.
- **Opening conditions** (`GameMaster/OpeningConditions.cs`): the conditions an opening starts in come from its text (hook, first scene), which only the GM reads. The opening answer (`StartAsync`, and `ContinueCampaignAsync` for the next adventure, through `OpeningStepAsync`) carries one required field per condition right after `intents`, before the narration (`GmResponse.Opening`; reserved names); the time reminder is replaced by `OpeningConditions.Instruction` for that call only. `start_time` = "not stated" or a moment of the day: `ApplyOpening` sets the clock on a new game (same day, even before 8 am), else moves it on to the next such hour (`PassTime`); logged as `ActionApplied` `opening`. Another condition (weather…) = another field in `OpeningConditions.Fields` + its application in `ApplyOpening`.
- **Journeys** (`Rules/Travel.cs`): `travel` follows the shortest known way (`WorldState.Route`); `Journey.Plan(route, pace)` reads each link's travel text, terrains (`IGameRules.Terrains`: max pace, aboard, guidance) cap the pace; `IPartyRules.TravelEvents` can describe, delay or halt the journey (encounter at a stage). `change_location` with `travel` to a place with no known way = a one-stage journey (`PlanLeap`).

## Story and saves

- A scene ends on `end_scene`/`end_chapter` or past `MaxSceneEntries` and is summarized by a separate call; a cut scene carries its last exchange over (`SceneCarryOver`).
- **Hierarchical memory** (`Story/StoryMemory.cs`): scenes folded into `Chapter.Digest` past `MaxSceneSummaries`, chapters into `StoryState.Chronicle` past `MaxChapterSummaries`; up to `MaxRecalled` past scenes naming the current subjects are recalled. Tests: `StoryMemoryTests`.
- `GameSession` holds everything persisted (language, seed + `RandomState`, party `MemberState`s, world, story, event log, pending rolls, frozen content copy `Setting`). Games copy characters: playing never changes the character store.
- **Save format**: `GameSession.Format` = `SaveMigrations.Current`; any change in the shape of a save adds a step to `SaveMigrations.Steps` and an old save to `StorageTests`.
- Storage only through `IDocumentStore` (`GameRepository`, `SettingLibrary`, character stores).
- `GameHistory.Replay(session)` rebuilds what the player saw from the event log; `GameHistory.Recap` = "Précédemment…".

## Content (`Adventures/`, `Settings/`)

- **Adventures** (`Adventure.Parse`, `Validate(rules[, setting])`): scenes with exits (final scene = no exits, all reachable), planned checks (`AdventureCheck`: roll, outcome, `Reveals`, `Distance`, `Surprise`, `OnFailure` consequences), planned fights (foes via `IGameRules.ValidateFoe`/`FoeAction`), planned rewards (`AdventureReward`: grants via `IGameRules.ValidateReward`, optional `item`, `avoids`), items, light. Each planned check/fight/reward is used once (`AdventureProgress.Used`). The GM follows them through the `check`/`fight`/`scene`/`rewards` fields; a scene change asked with rolls waits for their result (`PendingScene`). `GmActionDefinition.PlannedOnly` actions (SRD `award_xp`) are refused when the adventure plans rewards; repeated rewards are refused (`SameReason`).
- **Worlds and campaigns** (`WorldDefinition`, `CampaignDefinition`, `ResolvedSetting`): frozen per system; a campaign may replace world entities by id; adventures written for a world refer to its places and NPCs by id (`Adventure.Bind`). `GameSession.Create` copies world, campaign and adventures into the save. Campaign chaining: once an adventure is completed, `ContinueCampaignAsync` opens the next in a new chapter after downtime (`IPartyRules.Downtime`).
- System content is bilingual; **player content is monolingual** (`"language"`, plain strings), stored in `<saves>/<system>/worlds|campaigns|adventures/`. `SettingLibrary` = system then player content (invalid files listed in `Errors`).
- **Authoring** (`Settings/ContentAuthoring.cs`): `Prompt` = complete instructions for a chatbot (system guide, schema, example, optional revision of an existing content), `Import` = extract + validate + correction message, `ContentDiff` for revisions, `ContentGenerator` = the same with a model, `ContentAuthoring.Schema` for the web form editor. Packages (`ContentPackage.cs`): export/import all-or-nothing.
- **Generated scenes** (`GameEngineOptions.GenerateScenes`, off by default): the `scene` enum adds an off-script value; `SceneGenerator` writes a detour scene with the author model, validated with the whole adventure and `IGameRules.ValidateGeneratedScene`. Tests: `GeneratedSceneTests`.
- `ScenarioScript` (JSON with comments: player inputs + GM answers in call order) drives `--llm mock` and golden tests.

## Party (`Rules/Party.cs`)

- `Party` = **members** (the hero `Party.HeroId` "hero" first, companions = other player characters, `GameSession.MaxCompanions` 3) and **followers** (world NPCs following the hero; one with a creature fights at the party's side). Rebuilt on load and every `Sync`.
- The system answers about the party through `IPartyRules` (`IGameRules.Party(party)`, default `SoloPartyRules`); `IPlayerCharacter` speaks of one sheet only.
- Companions are world NPCs with `Npc.Companion` (cannot be sent away or killed by the GM). Actions with `CompanionsMayAct` get a `by` parameter in games with companions (`Party.ActorOf`); `GroupMayAct` adds "the party". `recruit_companion` turns a met NPC into a member (`IGameRules.CreateCompanion`). Summoned followers come from `GmActionApplied.Summons` or `IEncounter.Summoned`.
- Tests: `PartyTests`, `PartyGameTests`, `CompanionGameTests`.

## Encounters

- An action returning `GmEncounterRequired` makes the engine call `IPartyRules.StartEncounter`; while `GameEngine.Encounter` is set, inputs go to `ActAsync` (no GM call). Decisive lines (`EncounterLine.Highlight`) are narrated by the GM right away unless `NarrateEncounterHighlights` is off; the final `Report` goes to the GM. Named NPC foes killed → marked dead (`IEncounter.Defeated`); fallen followers too.
- Improvised fights against a hostile NPC who is here name a foe after it (`NameFoes`). After a lost fight the survivors are kept (`GameSession.LostEncounter`) and come back wounded if the fight starts again in the same scene and place.
- **Death of the PC** (`IPlayerCharacter.IsDead`): the GM narrates an epilogue, then the game is over (`IsOver`).

## Automatic player, walkthrough, bench

- **`AutoPlayer`** (`AutoPlay/`): drives the engine like a player (rolls, `IEncounter.AutoCommand`, `AutoChoices`, `SuggestionPolicy` for inputs), saves after every step, replays a turn after an `LlmException`, stops on completion, death, limits, stuck or failures. `AutoPlayRecorder` + `AutoPlayReportWriter` = JSON + Markdown report. Tests: `AutoPlayerTests`, `AutoPlayerScenarioTests`.
- **`WalkthroughGameMaster`** (`--llm walkthrough`): a provider without a model that walks any written adventure through (checks, fights, rewards, exits). Used by `CampaignWalkthroughTests`, the bench tests and smoke runs.
- **Bench** (`Evaluation/`): `BenchCase` (`systems/<Name>/bench/*.json`) replayed in memory by `BenchRunner` with `ReplayPolicy`, measured by `BenchMetrics` (text-free), graded by `GmJudge` (`ModelRole.Judge`, rubric `JudgeRubric`, sees the adventures and the transcript with the engine's clock — `GameEvent.Time` —, never the GM prompt); a case may start a later adventure of a campaign (`campaign` + `adventure`) after `setup` actions applied by `GameEngine.Prepare` (XP for the level); `BenchComparison` per model × prompt fingerprint. Tests: `BenchTests`.
