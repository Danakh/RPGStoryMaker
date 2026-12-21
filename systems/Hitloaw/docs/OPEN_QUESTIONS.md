# Hitloaw: open questions and playtests

Remove an item once it is settled, and carry the decision into [RULES.md](RULES.md) and [GLOSSARY.md](GLOSSARY.md).

## Decisions to make

| # | Question | In v0.1 | Alternatives |
|---|---|---|---|
| 4 | Can a native ever have two jobs? | No | A very rare artifact |
| 5 | Does Accelerated Growth help the companions? | Yes, the whole party, so that nobody lags behind | The hero alone |
| 6 | Death | Final, after three failed checks | Handled by the game's lethality option, like the SRD system |
| 7 | How the player learns that an ordinary job is unlocked, in native mode | They are not told: they must try at the altar | A discreet mention, since common conditions are known |
| 8 | License of the text and attribution statement | Undecided | |

## Decided on 2026-12-21

- **Slavery exists**, written in RULES.md 7.3. The rules are amoral about it: making it an evil to fight is up to the campaign. No absolute rule on obedience: the GM decides, Trust guides them, good treatment pays, revolts are very rare. Every companion is an adult. A slave may refuse any order and bears the consequences, up to death. Without a will, slaves are put to death with their owner. The hero can become a slave.
- **A slave is a distant goal**: 5 gold for a low-end one, 20 to 30 for a fighter, 60 and more for an exceptional one, against a few hundred copper a day at level 1.
- **Isekai bonus points**: 30, fixed.
- **Changing job may lower power**, advanced jobs included: Explorer 50 to Adventurer starts at level 1.
- **Hitloaw** is the public name, `hitloaw` the id.

## Holes

- **Skills** beyond level 30 (50, 70, 90); level 30 of the Outlaw; Domain of the Labyrinth Lord.
- **Jobs** still missing: advanced versions of Mage, Priest, Swordsman, Thief, Merchant; noble; bard; ranger.
- **Monsters** from floor 11 on; one peculiarity per boss; intelligent enemies and people as opponents (use the character rules).
- **Drops** named per species, and what crafting does with them; list of accessories; effect of an elixir.
- **Travel and wilderness**: nothing yet outside labyrinths. Overflow: no rule yet.
- **Traps**, falls, hunger, cold, light.
- **Society**: amount of the taxes (an unpaid tax leads to slavery), titles, names of kingdoms, religion, prices of property.
- **Quests**: XP and money rewards are untested.
- **Languages**: they add to the price of a slave, but no rule says who speaks what. The isekai hero understands the common language only (RULES.md 12).

## What has been checked

A throwaway simulation of the v0.1 numbers (2,000 fights per case; basic attacks, and Bolts for the Mage; no other skill, item or row) gave:

| Case | Wins | Rounds | HP lost |
|---|---|---|---|
| Level 1 Villager with the starting club against one level 1 monster | 99% | 2.9 | 37% |
| The same, against two | 34% | 4.3 | 91% |
| With a short sword and light armor (6 silver), against one | 100% | 2.2 | 20% |
| The same equipment, against a level 10 monster | 27% | 3.6 | 93% |
| Isekai level 1, Tier 4 bonus weapon, no armor, against a level 10 monster | 67% | 2.7 | 72% |
| The same, against the boss of floor 1 | 3% | 3.8 | 100% |
| Four Warriors against four monsters of their level, levels 5 to 99 | 100% | 2.8 to 4.6 | 9 to 31% |
| Three Warriors and a Mage, the same | 100% | 2.7 to 4.5 | 10 to 32% |
| Two Warriors of level 5 / 10 against the boss of their floor | 100% / 98% | 7.3 / 6.7 | 40% / 57% |
| Two Warriors of level 20 and more, the same (3 attacks) | 0 to 2% | 6 to 7 | 100% |
| Four Warriors, the same, levels 5 to 99 | 100% | 3.5 to 6.1 | 10 to 52% |

What this says: one monster at a time is fair for a beginner, two are not; the first purchase changes everything; even the best starting bonus weapon does not beat a boss alone; a real party is needed for bosses below floor 10. The characters were human with 5 in STR, the usual Tier for their Rank, medium armor and a helmet. **Not simulated**: other jobs and skills, conditions, bonus skills other than the weapon, exploration, hunting, the economy.

## Playtests to run

1. **First day**: native Villager, 3 silver, floor 1. Can they afford a sword and survive to level 2?
2. **The same in isekai mode**, with each of the four styles in 13.5. Is one of them always better?
3. **First party**: two level 5 characters explore floors 3 to 5, boss included. Do the progress track and encounters keep a good pace?
4. **Changing job** at level 10: is starting over interesting or just painful?
5. **A secret job** in native mode: can the clue, the name and the altar be followed without help?
6. **Reset in a fight**: is losing the action enough of a price?
7. **Economy**: one week of hunting at levels 1, 10 and 30; income against equipment prices.

For each test, note the date, characters, seed or dice, what happened, what felt wrong, and the rule to change.

## Playtest log

Empty.

## For the implementation

- The `isekai` game option already exists in the core (`GameOptions.Isekai`): part II plugs into it. The system will have to read it when it creates the hero.
- The core gives the GM a character sheet: the hero's level must be marked as unknown to the inhabitants, and locked secret jobs left out.
- The engine must count the unlocking conditions silently (kills per species, critical chains, HP at the end of a fight…): a log of deeds in the character's save.
- Rows, chants and side initiative differ from the SRD fights: the encounter is this system's own (`IEncounter`).
