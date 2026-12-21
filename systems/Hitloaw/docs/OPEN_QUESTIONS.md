# Hitloaw: open questions and playtests

Remove an item once it is settled, and carry the decision into [RULES.md](RULES.md) and [GLOSSARY.md](GLOSSARY.md).

## Decisions to make

| # | Question | In v0.1 | Alternatives |
|---|---|---|---|
| 4 | Can a native ever have two jobs? | No | A very rare artifact |
| 5 | Does Accelerated Growth help the companions? | Yes, the whole party, so that nobody lags behind | The hero alone |
| 6 | Death | Final, after three failed checks | Handled by the game's lethality option, like the SRD system |
| 7 | How the player learns that an ordinary job is unlocked, in native mode | They are not told: they must try at the altar | A discreet mention, since common conditions are known |
| 9 | How well does a high-level civilian fight? | Combat Rank halved: a level 30 farmer with a club beats a floor 10 monster 9 times out of 10 | A quarter of the Rank; always 1 |
| 10 | How far does life alone lead? | Level 30 in a civilian job, 10 in another | One limit for all; no limit but slower and slower |
| 8 | License of the text and attribution statement | Undecided | |

## Decided on 2026-12-21

- **Slavery exists**, written in RULES.md 7.3. The rules are amoral about it: making it an evil to fight is up to the campaign. No absolute rule on obedience: the GM decides, Trust guides them, good treatment pays, revolts are very rare. Every companion is an adult. A slave may refuse any order and bears the consequences, up to death. Without a will, slaves are put to death with their owner. The hero can become a slave.
- **A slave is a distant goal**: 5 gold for a low-end one, 20 to 30 for a fighter, 60 and more for an exceptional one, against a few hundred copper a day at level 1.
- **Isekai bonus points**: 30, fixed.
- **Levels also come from ordinary life** (a farmer of 40 is easily Villager 30). Natives start at level 5, Villager or Explorer; that is worth a monster of floor 1. A level 1 Villager does not survive a labyrinth.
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

A throwaway simulation of the numbers (1,000 fights per case; basic attacks only, no skill, item or row) gave:

| Case | Wins | Rounds | HP lost |
|---|---|---|---|
| Level 1 Villager, club, against one monster of floor 1 | 23% | 4.3 | 95% |
| **Level 5 native, club, against one monster of floor 1** | 54% | 5.1 | 85% |
| Level 5, short sword and light armor (6 silver), against one | 95% | 3.8 | 54% |
| The same, against two | 5% | 3.9 | 99% |
| The same, against one monster of floor 3 / floor 10 | 89% / 2% | 4.3 / 3.8 | 64% / 100% |
| Two level 5, the same equipment, against one monster of floor 1 | 100% | 2.2 | 14% |
| Isekai level 1, Tier 4 bonus weapon, against one monster of floor 1 / two | 95% / 19% | 2.2 / 2.9 | 45% / 96% |
| The same, against a monster of floor 10 / the boss of floor 1 | 20% / 0% | 2.7 / 2.5 | 94% / 100% |
| Level 30 farmer, club, against a monster of floor 1 / floor 10 | 100% / 88% | 3.9 / 7.1 | 21% / 72% |
| Four level 5 natives against the boss of floor 1 | 100% | 6.2 | 47% |
| Four Warriors against four monsters of their level, levels 5 to 99 | 100% | 3.6 to 4.7 | 28 to 38% |
| The same, against the boss of their floor | 96 to 100% | 4.7 to 6.5 | 33 to 66% |
| Two Warriors against the boss of their floor, levels 5 to 35 | 0 to 3% | 5 to 8 | 100% |

What this says: floor 1 is a duel at even odds without equipment, and two monsters kill a lone beginner; a second person changes everything; every boss calls for a real party. **Not simulated**: magic with these numbers, skills, conditions, other bonus skills, exploration, hunting, the economy.

## Playtests to run

1. **First day**: native of level 5, as a Villager then as an Explorer, floor 1. Can they equip themselves and reach level 6? Is one start clearly better?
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
