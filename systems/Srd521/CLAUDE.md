# SRD 5.2.1 system (`systems/Srd521`)

Loaded with the root `CLAUDE.md` when working in this folder. Keep it to what is not obvious from the code: principles, invariants, where things live. Paths below are under `src/Rpg.Systems.Srd521/`.

## Content (`Content/`, `Definitions/`)

- Embedded JSON (camelCase, enums camelCase): `Data/*.json` and folders `Data/classes/<class>.json`, `Data/spells/level-<n>.json`, `Data/monsters/cr-<n>.json`, merged by `ContentLoader.ReadFolder`. `ContentLoader.LoadSrd()` (cached, also `Srd521System.Instance.Catalog`) runs `ContentValidator` (cross-references, unique choice ids): invalid content throws at load.
- **Edit content JSON textually** (keep the compact hand-written layout; never re-serialize whole files).
- **Terminology test** (`Content/TerminologyTests`): every name of the catalog is found in the text of its document (`docs/SRD_CC_v5.2.1.txt` / `FR_SRD_CC_v5.2.1.txt`, `pdftotext -raw -enc UTF-8`); game-made terms go in `GameTerms`.
- Coverage: the 9 species, 4 backgrounds, the 12 classes with their SRD subclass (levels 1–5, `Advancement.MaxLevel`), the 183 spells of levels 0–3, the 242 monsters of CR 0–5, the common and uncommon magic items (validated: XP matches CR, HP = average of hit dice; unmodeled actions stay `text` traits). Rules the SRD does not give are "the game's rule" and say so in comments.
- **`Grant`** (`Definitions/Grants.cs`): polymorphic (`"kind"`) data-driven effects of species, classes, feats, backgrounds. New rules = a new grant kind handled in `CharacterEvaluator.GrantWalker`, not per-feature code. `ChoiceGrant`s carry a globally unique `ChoiceId`; scoped feat choices rewrite their ids `<choice id>/<feat choice id>` (repeatable feats).
- Adventures, worlds, campaigns: `Content/Adventures`, `Content/Worlds`, `Content/Campaigns` (`AdventureLoader`, sorted by level then id: the first is the authoring example). Shipped adventures of a campaign use the world's places by id, fit a lone character's High budget, and no planned check reads as an attack (`AdventureContentTests`). A placed item becomes a rules item by its name (`Consumables.FindInCatalog`): magic treasure uses the exact catalog names in both languages (tested), and a story item must not collide with a catalog name or id in either language. Authoring guide for chatbots: `Game/Srd521Authoring.cs`.
- Travel encounter tables: `Content/Data/encounters.json` (the game's own; SRD terrain line per terrain in `TravelEncounters.TerrainTable`).

## Characters (`Characters/`, `Abilities/`, `Checks/`, `Conditions/`)

- `CharacterSheet` = persisted player decisions + mutable state only; `CharacterEvaluator.Evaluate(sheet, catalog)` → `CharacterEvaluation { Stats, PendingChoices, Errors }`. **Never store derived values.** Older sheets are upgraded on load (`SheetVersion`, `CharacterSheet.Upgraded()`).
- `CharacterStats.BuildTest(spec)` gathers every modifier of a d20 test (`D20TestSpec` → `D20TestSetup` → `D20TestResolver`); any advantage + any disadvantage = normal; natural 20/1 only matter for attacks.
- **One clock of effects**: `CharacterSheet.Effects` = `TimedEffect`s (ids `spell:`, `item:`, `condition:`, `light:`, `ability:`), ending with a rest, a cure, dawn or a timer; `ActiveSpells`, `ItemEffects`, `ActiveConditions` stay the lists of what is active.
- Creation (`CharacterCreation`, `AbilityScoreGeneration`, `Srd521CharacterCreator` replaying answers), advancement (`Advancement`: a level as soon as XP reach it, pending choices for new options), **multiclassing** (`CharacterSheet.Multiclassing`, class choice per level among qualified classes, `ClassLevel(id)`, multiclass slot table). Tests: `MulticlassTests`, `SpeciesTests`.
- **Equipment** (`Equipment.cs`): only equipped items work; hands are counted (`FreeHands`); out of fights through character commands, in fights through manipulations (`Combat/FightEquipment.cs`). Ammunition by the piece (`Ammunition.cs`: spent per attack, half recovered after a victory).
- **Light and sight** (`Vision.cs`, `LightSources.cs`): light sources held, set down or put away, burning time on the clock, Hooded Lantern; sight measured with the whole party's lights and Darkvision → Disadvantage on Perception/Investigation, unseen attackers/targets in fights.
- Consumables (`Consumables.cs`: `ItemUse` heal/thrown/antitoxin/weaponPoison/stabilize, catalog aliases), crafting (`Crafting.cs`: tools' `Crafts`, Spell Scrolls as generated items), Heroic Inspiration (`Inspiration.cs`: keep / spend / ask case by case — a held roll pauses the engine), Pact weapon (`PactWeapon.cs`).
- **Magic items** (`MagicItems.cs`, `Data/magic-items/<rarity>.json`: the common and uncommon items of the SRD + Ring of Protection, Amulet of Health): `Rarity`, `Attunement` (equipping attunes, 3 at most), `Worn`, `Grants` applied while equipped (and attuned), `Charges` regained at dawn (`IPartyRules.Dawn`); +1/+2/+3 weapons, armor and shields generated (`MagicItems.Variants`, excluded from the terminology test); wands read like scrolls (`SpellItemUse`, `CastCost.Charge`); Potions of Resistance (`ResistanceItemUse`, item effect `resistance:<type>`). Tests: `MagicItemTests`.
- Pregenerated characters (`Pregenerated.cs`: Thorin Fighter, Elora Wizard, Pip Rogue, Mira Cleric, ids `pregen-*`) are the test sheets; `Pregenerated.CompanionFor(hero)`.
- `Text/RulesText`: official FR/EN terms, lenient parsing (either language, accents ignored), units per language.

## Game (`Game/`)

- `Srd521GameRules` (actions offered to the GM, decision field `rest`, terrains, travel paces, light sources, recruit classes, companion tactics, validation of foes/rewards/rolls/consequences) and `Srd521PlayerCharacter` (partials `.Light`, `.Time`, `.Hazards`, `.Consumables`, `.Crafting`, `.Abilities`, `.Companions`): validates, applies (`GmActionApplied`), requests rolls, runs character commands, builds `CharacterView`.
- `Srd521Party` (`IPartyRules`; partials `.Time` = clock, journeys, meals, travel events, mounts; `.Members` = shared XP, rests together, fight companions and allies, party budget, companion sheets for the GM). Each member's `Group` is its party.
- Hazards outside fights (`hazard` action: damage, save, condition, until, one or all members), 0 HP and death outside fights, `heal` for NPC care. Planned rolls and failed-check consequences reuse them.
- Journeys: Long Rest per night, forced march, foraging and rations, finding the way (Survival vs Navigation DC), travel encounters (`TravelEncounters`: tables per 4 hours, fit to the Moderate budget, who notices whom → ambush / avoided / halt / attack).
- Light and time of the sky: `AmbientLight` (Bright 6–20 h, Dim at dawn/dusk, Darkness at night).
- `Srd521Encounter` wraps a `Fight`, keeps sheets in sync, adds victory XP, builds `EncounterView` buttons from `FightCommands` syntax (keep them valid: `ViewsTests` checks every button; colors by cost through `ColorOf`).

## Fights (`Combat/`)

- `Fight` (partial files by topic: `FightSpells`, `FightManeuvers`, `FightActions`, `FightAbilities`, `FightConsumables`, `FightEquipment`, `FightLight`, `FightPositions`, `FightMounted`, `FightSummons`, `FightMorale`, `FightMonsterActions`, `FightMonsterTraits`, `FightSpecies`, per-class files…). Saved through `FightState` / `CombatantState`: any new combatant state must be saved there.
- **Positions**: a line of zones seen from the hero (melee 5 / near 30 / far 60 ft); enemies at their `Range`, companions/allies at their `Advance`; `RangeBetween(a, b)` is what attacks, spells, areas, sight and light read. The hero's moves carry the party (`GatherParty`); others step on their own.
- **Sides**: party characters (with a sheet), allies (stat block, `CombatSide.Ally`), bystanders; rules read `OnPartySide`/`IsEnemy`, not `IsPlayer`. **The rules read the `Actor`'s sheet** (`Stats()`, `As(c, …)`), never the hero's by default.
- Commands (`FightCommands`, FR/EN) shared by `rpg combat` and `rpg play`; log entries carry an optional `Highlight` for the GM.
- `CombatTactics`: deterministic expected-damage heuristics for monsters, allies and the automatic player turn; `CompanionTactics`: ordered rules (heal, attack, dodge, help, grapple) and presets.
- Monsters: attacks (a save on a hit: `MonsterHitSave`), save attacks with areas/recharge/per-day/bonus action/immunity on a success/conditions that end by themselves (`ConditionEnd` → `Combatant.TimedConditions`) or worsen on a failed repeat, Multiattack `with`/`replace` save actions, spells (`MonsterSpellDefinition`), grapple/swallow, hiding; Counterspell by the party is automatic. Traits played by the engine are `MonsterTrait` kinds (`Combat/FightMonsterTraits.cs`: Magic Resistance — pass `magical: true` to `RollSave` for spells and magical features —, Legendary Resistance, Parry, Regeneration — a monster at 0 HP stays alive until its turn —, damage absorption, damage/turn-start auras, Death Burst, Blood Frenzy, Aura of Authority…); a new combat trait = a new kind there, `text` stays for narrative ones. A drained Hit Point maximum is `CharacterSheet.HitPointMaximumReduction` (back to 0 on a Long Rest). A party left with only Petrified characters loses. Morale (the game's rule): Bloodied enemies of a side that lost half test Wisdom DC 10 or flee. An enemy out of the fight has `Dead` = true; `Killed` = dead for good.
- **Activated abilities** (`Features/ActivatedAbilities.cs`): registry of `AbilityDefinition` written once against `IRulesContext`, run in fights (`Fight.AbilityContext`) and outside (`FieldContext`, GM action `use_ability`); the command, buttons and automatic tactic derive from the definition. **New abilities go to the registry**; an older one moves there when touched.
- **Special spells**: one `SpecialSpell` handler per `SpellSpecialEffect` id (`Combat/FightSpecialSpells.cs`; a test checks every special id has one). Magic (`Magic/Spellcasting.cs`): `Plan` → `CastPlan` (slot, upcast, free cast, at will, scroll, ritual), lasting effects on the sheet's clock; spells on allies put the effect on **their** sheet while the caster keeps Concentration (`ReceivedSpells`, `DropOrphanedSpells`).
- Summons (`FightSummons`: allies added during the fight, vanish with Concentration, become followers after; `Magic/Summons.cs` generated stat blocks like the Otherworldly Steed).
- Scripted-dice tests with Thorin (Soldier) must provide Savage Attacker's second damage roll.

## Balance

`Combat/FightSimulation.cs` (CLI `rpg simulate`, `Rpg.Systems.Srd521.Cli/Commands/SimulateCommands.cs`): each planned fight of an adventure resolved by `CombatTactics.AutoResolve` over N seeds per class (`Builds.AtLevel`), with companions, allies, scene light. Tests: `FightSimulationTests`.

## Demo scenarios

`systems/Srd521/scenarios/`: `cave-fr.json`, `embuscade-fr.json` (fight), `sanctuaire-fr.json` (adventure), `sanctuaire-{guerrier,roublard,clerc,magicien}-fr.json` played end to end by `ClassScenarioTests` with a fixed seed (fight commands depend on seed and sheet). To write one: `RPG_SCENARIO_DUMP=<dir> RPG_SCENARIO_SEEDS=<file>:1-40 dotnet test … --filter ClassScenarioTests.Explore`.
