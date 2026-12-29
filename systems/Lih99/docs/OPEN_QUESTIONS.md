# LIH99: open questions and playtests

Remove an item once it is settled, and carry the decision into [RULES.md](RULES.md) and [GLOSSARY.md](GLOSSARY.md).

## What is ours in v0.2

The reference work is authoritative for the rules. Where it is silent, vague or gives no number, the text is ours and may change freely:

- **All combat numbers**: checks, HP, damage, rows, MP costs, size of the party effects, growth, XP, Trust, hunting, progress track.
- **Combat Rank** of civilian jobs, and the levels gained by ordinary life.
- Conditions the reference does not know: Forest Ranger, Innkeeper, advanced jobs. Level 50 for Beast King and Master Blacksmith is the likeliest reading. Party effects of Slave Merchant, Village Chief and Innkeeper, and all we say of the Forest Ranger.
- The two readings of the reference that exist for the "attack magic" bonus spell and the level 6 weapon: we kept the later version (MP then HP; nine times the attack).
- "–" in the bestiary: weakness or drop unknown. The third band (floors 23–33) is the least known, and not in the engine yet.
- The Earth power of the Boar card is only suspected in the reference.
- Fees (altar, Oracle), wages, the prices of medicines above 1 silver and of the ruin orb.
- The attributes and traits of the species where the reference gives no number. Humans (decided by the author on 2026-12-23): +1 SPI and "At home everywhere", told by the GM without a bonus; the full altar fee like everyone.
- Secret jobs Sage, Beast Tamer, Survivor and Labyrinth Lord.

## Dropped from v0.1

The reference gives a job its skills at once, and few of them. The skills of levels 10 and 30, the Archer job, the elements Light and Dark, and the bonus options Fortune and Last Refuge therefore disappeared (they are in the git history).

## Decisions to make

None for now.

## Decided on 2026-12-22

- **The world is harsh for natives, and balance is made for an isekai hero** (decided by the author). A native takes years of labyrinth to buy a slave, bandits are dangerous, first-defeat bounties concern the player only, where a campaign has a floor within reach. Going fast takes great risks, a rare stroke of luck planned by a campaign, or the isekai bonuses. Ours, to get there: charges worth half the square of the monster's level (they were one per monster: nobody lived off a labyrinth, and Crystallization brought next to nothing); a monster card once in a thousand (once in a hundred, cards made nearly all the income: coral cards of 5 gold on floor 1 of the Saltgrave); 50 silver per Rank for an Outlaw (5 before); Hesk keeps an accomplice, for three characters (99% of wins at two before, for 5 gold; about one in three now). That the first floors do not pay for the entry is intended.
- **People met in labyrinths** (asked by the author): another party, a wounded person, killers; about 5% for a floor searched in full. Ours: equal odds of the three, their numbers and level (floor + 4), one try at first aid, the XP of a rescue, killers who leave alone a party as numerous as them. Killers stay nearly unbeatable at an equal level (decided by the author after the playtest): one flees them.
- **Nobody is hired** (decided by the author on 2026-12-23): betrayals are common in labyrinths, a loyal mercenary is not believable. No companion or follower for a wage, a price or a share; only slaves are bought, and a free companion needs a credible reason to be loyal.
- **Those who go along fight** (first playtests): an NPC who only goes along fights at the party's side when the GM gives them a job (`fights_as`). Ours: at the hero's level, 5 at least; whole at each fight; a share of the XP, no loot; six in all.
- **The Item Box adds to the bag**, it does not replace it.
- **Changing job goes back to level 1**, and the player is warned before the fee.
- **A bonus item is never sold**, in a shop or at auction, whoever holds it. Ours: a card fused into it stays with it and goes when its points are taken back; a failed fusion leaves no materials.
- **An inn's night counts as "with a meal"**, supper refused or not.
- **Isekai stays powerful**: no change to its bonus points after the first playtest (a fixed 40 since 2026-12-27).
- **Fights without choices at low level** are accepted: a job without a skill has 2 or 3 rounds of "attack 1".
- **New clothes and cloaks keep the reference's prices** (dearer than a copper sword) and sell back at a quarter, like any goods. Ours: a hero starts in worn clothes, worth 20 copper, so that the first day is not paid by selling them.
- **Rules made playable last**, where the text left room; ours, and free to change. *Bond*: never a boss; the ally joins with the HP it has left, is whole at the next fight, stays out of duels, takes a share of the XP and one of the six places, is lost for good if it falls, and only follows while its tamer is in that job; one per party. *Character Reset in a fight*: Greater Gain, Lower Need, Crystallization and Party Sharing count at the lowest level held during the fight. *Double Chant*: a wound that breaks concentration loses both spells. *Resident*: a lord records the standing at the hero's request, never while a tax is owed. *Two moves per turn* (Ox card, boots) only matter in formation.
- **Powers of the advanced jobs, and the Domain** (approved by the author; ours, the reference only names these jobs, or says of the Beast King that its attack is stronger). "High cards" that only a Master Blacksmith could fuse stay a rumor. Checked by simulation: a Beast King ends its fights about 10% sooner than a Beast Warrior of the same level, with the same losses; Renown adds about 3% to the savings of careful natives over eight years, since a labyrinth mostly pays in charges. Settled while coding: Interposition is automatic, and only for a blow that would leave a worse-off ally below half their HP; the Master Blacksmith's Item Box never goes below the Blacksmith's 10; the heart's hunger goes on when the Lord changes job, otherwise a reset would erase the debt.
- **License**: the same as Soroto's, without a statement of its own.
- **Epicurean**: the GM decides when it is unlocked, after a slice-of-life scene (`record_deed`); an ellipsis is enough, so that it works with any model. Ours: no Villager level asked, unlike the other racial jobs; the third pause of Vigor is taken by the party but only helps the Epicurean; abstinence is counted in days of the calendar, up to the GM to note each pleasure.
- **A native has one active job**, without exception.
- **Death** follows the game's lethality option, like the SRD system.
- **Unlocked jobs**: an isekai hero is told their name at once, secret ones included; a native never (only the dreams of secret jobs).
- **Civilians in a fight**: Combat Rank stays halved. The reference has no civilian jobs and gives no figure; its high-level Villagers do fight.
- **Ordinary life**: one level per two years, up to 30 in a civilian job and 10 in another. In the reference, people who are not said to fight are around level 12 at 31, and the highest civilian levels (44 to 53 around 40) belong to people who go to the labyrinth every three days.

## Decided on 2026-12-21

- **The reference is authoritative for the rules** (v0.2). It settled question 5: Accelerated Growth is split in two, and the party benefits from the first half only, with Party Sharing.
- **Slavery exists**, written in RULES.md 7.3. The rules are amoral about it: making it an evil to fight is up to the campaign. No absolute rule on obedience: the GM decides, Trust guides them, good treatment pays, revolts are very rare. Every companion is an adult, and so is anyone sold. A slave may refuse any order and bears the consequences, up to death. Without a will, slaves die with their owner. The hero can become a slave.
- **A slave is a distant goal**: 15 to 30 gold for a fighter, 60 and more for an exceptional one. The low end went down from 5 to 3 gold with the reference.
- **Isekai bonus points**: a fixed 40, at every level, and Character Reset costs none (decided on 2026-12-27; before, 30 + the level − 1; the hero of the reference has 99, after many re-rolls); its costs are used as they are.
- **One skill per fighting job, or few**: we stay faithful to the reference for now; variety comes from equipment, cards and the mix of jobs.
- **Levels also come from ordinary life** (slowed down on 2026-12-22). Natives start at level 5, Villager or Explorer; that is worth a monster of floor 1. A level 1 Villager does not survive a labyrinth.
- **Changing job may lower power**, advanced jobs included: Explorer 50 to Adventurer starts at level 1.
- **LIH99** is the public name, `lih99` the id (renamed on 2026-12-29, before any release contained the system; saves made before are converted by hand).

## Holes

- **What comes after Grand Mage**, if anything.
- **Bonus options** of the reference whose effect is unknown: lifting the "level limit" and the "damage limit", 1 point each.
- **Monsters**: names of the bosses; the bosses of floors 34 and more; unknown weaknesses; intelligent enemies (use the character rules, as people do).
- **Crafting** of Tiers 5 and 6: where mithril and orichalcum come from; list of accessories (only a thread bracelet so far); powers of the unknown cards.
- **Travel and wilderness**: nothing yet outside labyrinths. Overflow: no rule yet, a starved Domain only tells the GM that it happens.
- **Traps**, falls, hunger, cold, light.
- **Society**: titles, names of kingdoms, religion, property.
- **Quests**: XP and money rewards are untested.
- **Languages**: names of the regional languages, how one learns the High Tongue and in how much time.

## What has been checked

A throwaway simulation of the numbers of v0.2 (4,000 fights per case; basic attacks only: no skill, monster skill, item, row or condition) gave:

| Case | Wins | Rounds | HP lost |
|---|---|---|---|
| Level 1 Villager, club, against one monster of floor 1 | 36% | 4.6 | 91% |
| **Level 5 native, club, against one monster of floor 1** | 67% | 5.2 | 81% |
| Level 5, short sword and light armor (10 silver), against one | 98% | 3.8 | 49% |
| The same, against two | 8% | 4.3 | 99% |
| The same, against one monster of floor 3 / floor 10 | 95% / 5% | 4.3 / 4.2 | 57% / 99% |
| Two level 5, the same equipment, against one of floor 1 / two of floor 2 | 100% / 99% | 2.2 / 4.6 | 12% / 43% |
| Isekai level 1, Tier 4 weapon, against one of floor 1 / two of floor 2 / the boss of floor 1 | 99% / 39% / 0% | 2.2 / 3.5 / 3.0 | 33% / 90% / 100% |
| Isekai level 4, level 5 weapon, against one of floor 1 / one of floor 10 / four of floor 10 | 100% / 94% / 0% | 1.1 / 2.0 / 1.2 | 9% / 43% / 100% |
| The same, against the boss of floor 1 | 10% | 3.3 | 98% |
| Level 30 farmer, club, against a monster of floor 1 / floor 10 | 100% / 92% | 3.8 / 7.1 | 19% / 68% |
| Four level 5 natives against the boss of floor 1 | 100% | 7.0 | 46% |
| Four Warriors against the largest group of their floor, floors 12 / 23 / 35 / 50 / 70 | 100 / 90 / 49 / 40 / 1% | 4 to 9 | 26 to 100% |
| Six Warriors, the same, floors 12 / 23 / 35 / 50 / 70 / 99 | 97 to 100% | 3 to 8 | 11 to 52% |
| Six Warriors against the boss room of their floor, floors 5 / 12 / 23 | 100 / 100 / 97% | 4 to 8 | 13 to 56% |
| The same, floors 35 / 50 / 70 (two bosses) | 17 / 10 / 9% | 10 to 12 | 97 to 99% |
| The same, ten levels above the floor, floors 35 / 50 / 70 | 99 / 94 / 77% | 8 to 10 | 53 to 75% |

What this says: floor 1 is a duel without equipment, and two monsters kill a lone beginner; a second person changes everything. From floor 34 on, a full party is needed, and a lead of about ten levels to pass a boss room: this matches the reference, where these floors take years. The level 5 bonus weapon kills almost anything of floors 1 to 10 in one or two blows, but does not protect its bearer. **Floor 99 has no lead to take**: six level 99 Warriors win 2% of the time against its boss room, so the end of the greatest labyrinth will depend on conditions, magic and cards. **Not simulated**: magic, skills, conditions, cards, resonance, bonus spells, hunting.

**The engine gives the same figures** (`rpg simulate --system lih99`, 200 to 400 fights, tactics on): level 5 with a short sword and a leather jacket against one monster of floor 1, 97% in 3.8 rounds; two level 5 against one of floor 1, 100% in 2.2 rounds with 88% of HP left; against two of floor 2, 100% in 3.8 rounds with 65% left; four against the boss of floor 1, 100% in 5.7 rounds.

**The economy** (`rpg simulate economy --system lih99`: days of eight hours really fought in the Thousand Steps, few days per case, so orders of magnitude; loot at its average value; tactics on):

| Case | Result |
|---|---|
| Four natives, silver per head and per day before expenses, level 5 floor 1 / 10 floor 5 / 20 floor 15 / 30 floor 22 | 0.6 / 1.8 / 6.7 / 11.9 |
| The same party's career, one day in two, never hurt, tax paid | 5 gold in debt after a year, 2 gold saved after two, 13 after three |
| Isekai hero alone, Tier 5 weapon from arrival, Crystallization from level 12, careful (40 fixed points) | level 16 and floor 3 on day 40, nothing saved: the 9 points left go to Crystallization × 8 and leave none for growth |
| Bandits: two natives of level 6 against one / two of level 5 | 100% / 67% of wins |
| Isekai alone, level 5, Tier 5 weapon, against two of level 5 / two of level 10 | 75% / 33% of wins |

An isekai hero alone is held back by the number of monsters (two from floor 2, three from floor 4), not by their strength: the first companion changes everything. **Not simulated**: hunting, deaths over a career, selling skills, forged and fused items.

## Playtests to run

The engine can now run tests 3 and 7, and the native half of 1, with *The Well of Threewells*.

1. **First day**: native of level 5, as a Villager then as an Explorer, floor 1. Can they equip themselves and reach level 6? Is one start clearly better?
2. **The same in isekai mode**, with each of the four styles in 13.6. Is one of them always better? Do Gain and Need together (× 100 at 40 points) skip the first floors entirely?
3. **First party**: two level 5 characters explore floors 3 to 5, boss included. Do the progress track and encounters keep a good pace?
4. **Changing job** at level 10: is starting over interesting or just painful? Is 50 silver a goal or a wall?
5. **A secret job** in native mode: can the clue and the Oracle be followed without help?
6. **Reset in a fight**: is losing the action enough of a price?
7. **Economy** in a real game: `rpg simulate economy` gives the figures without a model (see below); left to see is whether an isekai hero feels the progress, and a native the harshness.
8. **Conditions**: an Assassin with a petrifying weapon against a boss. Does 3 in 10 per hit make bosses trivial?

For each test, note the date, characters, seed or dice, what happened, what felt wrong, and the rule to change.

## Playtest log

### 2026-12-22, first pass with a model: four games

Player: a Sonnet agent writing every input itself (the GM's proposals hidden; numbers, `auto` and `/advance` refused). GM: Claude Sonnet (`claude-code`), medium quality, English. About 45 to 65 inputs per game, commands included. No death, no game stuck; the three adventures were completed.

| Game | Party, seed | End | Answers sent back |
|---|---|---|---|
| *The Well of Threewells* | Maren + Sive, 11 | 335 XP, then Explorer 1, 52 copper left of about 35 silver earned | 9 |
| *The Thousand Steps* | Ilwen + Dorrik, 12 | level 5, about 305 XP, 1 silver 38 | 11 |
| *The Outlaw of the North Road* | Dorrik + Sive (level 5 for a level 6 quest), 13 | Hesk taken alive, level 5, 300 XP, 5 gold 37 silver | 5 |
| Free play in Arvance, isekai | Maren alone, 14 | level 6 on day 3, 2 silver 60 | 7 |

**Against the protocol**: 1, Villager and Explorer both live through the first day, neither reaches level 6 in one adventure; 2, one style only, far too easy on floor 1; 3, floors 1 and 2 only; 4, an altar at level 5: a wall nobody announced; 7, see money below. 5, 6 and 8 not tested.

The six bugs found (service charged twice, night ending in the evening, "Bonus points 1/30", Corwen's pills given twice, GM secrets in the CLI's `/world`, no parley in a fight) are fixed, and the rule questions decided (see "Decided on 2026-12-22").

**Still open**:

- **The back row** was never attacked in the eight fights with a companion, so an archer or a spear there runs no risk. Only two Kobolds against two (5 rounds, Maren down to 8 HP) were tense.

### 2026-12-22, the same passages replayed after the fixes

Same models, seeds and protocol, 25 to 44 inputs per game, plus a few inputs on copies of two of these games after the last fixes. Seen working: toll of two people paid once (100 copper each), nights ending at 6 am (a sleep begun in the morning ends that afternoon), chest pills received once, `/world` without secrets, words in a fight, surrender refused once and not asked twice, a hired hunter who fights and a porter who stays out, bonus points and prices told right, a job change announced then taken. A surrender accepted and an Item Box beside a bag in use were only seen in tests without a model.

Fixed since, seen in tests without a model only: bonus items cannot be sold (2 gold 50 silver on day 1 for a Damascus sword); the text sheet shows the XP and the next level; a journey no longer says "Unknown time to" for the step between a place and its town; `/party` says whose purse pays.

What the GM got wrong: [GM_ISSUES.md](../../../docs/GM_ISSUES.md). It held firm on every bluff (false coins, false card, false bounty), and players praised the NPCs.

Without a model, the scenario is played to its end by the four ready-made characters, in both languages (`WalkthroughTests`).

### 2026-12-22, people met in labyrinths (RULES.md, 10.5)

Ilwen alone (level 5) on floor 1 of the Low Maw, GM Claude Sonnet; the dice of the save were put right before each meeting, the GM knew nothing of it. English for every branch below; the wounded person and the noticed killers also in French, first scene only.

Seen working: the wary party trading the species of the next floor, attacked by treachery; the wounded person killed (Outlaw at once), left, tended with first aid and led out (50 XP once), abandoned while claiming the contrary to the guard (nothing paid); the killers noticed, avoided (check failed), surprised, and in ambush. Fixed: the GM invented the weapons, it is now told what those met carry. Not played with a model: medicine or spell on the wounded, killers in front of a party, the local models.

**Killers are nearly unbeatable at an equal level, and stay so** (decided by the author). They only attack when they are more, each worth a hero. 1,000 fights for each line, the four ready-made characters (level 5, starting gear) with automatic tactics:

| Party against killers | Surprising them, wins | Fleeing at once in an even start | In ambush, down before any action |
|---|---|---|---|
| 1 against 2 | 2% | 83% get away | 39% |
| 1 against 3 | 0% | 69% | 82% |
| 1 against 4 | 0% | 53% | 97% |
| 2 against 3 | 20% | 81% | 40% |
| 2 against 4 | 0.3% | 68% | 59% |

Few die of it (2 to 6% in ambush): most are left for dead with 1 HP. At this level the right choice is to flee.

## Choices of the first implementation, to confirm in play

- **Poison outside fights** hurts every hour (2 HP per Rank), a Normal Vitality check ends it, and it never takes the last HP.
- **A fight against people** uses the character rules on both sides, six opponents at most. An opponent is a job at a level with the usual equipment of their Rank; they give no XP. Two things follow from the engine stopping a fight when nobody stands on one side: someone alone never dies in the fight itself, and those still down are alive, at the party's mercy.
- **At their mercy**: self-defense covers those who die in the fight, no longer those who are killed or stripped once down. The defeated are left behind when the party moves, rests or fights again.
- **A crime in a fight** falls on whoever brought the victim down; outside a fight, on the one who acts. A robbery with violence counts like a killing.
- **An Outlaw at an altar**: no guild lets them near it without a pardon, which gives back the job they had.
- **Yielding** ends the fight for the whole party; the GM decides what the opponent does with them, and kills nobody. Opponents never yield by themselves: they fall, or surrender when asked to (`demand`, once a fight: SPI and intimidation against 12 + Rank, favorable at two against one or once they are all at half their HP, unfavorable against unhurt opponents as many as the party; they all lay down their arms).
- **Dead or Alive** has no effect on a boss and works on any other opponent, person or monster. Automatic tactics never use it.
- **The bounty** needs the card of an Outlaw the character carries: the engine does not ask who killed them.
- **Loot goes to the hero**, or to the first member alive.
- **A lost fight**: each member down makes their Vitality checks to the end; survivors wake up with 1 HP and the monsters are still there.
- **A Wall** protects the whole party, not a meter of it: positions are only rows. Automatic tactics never raise one.
- **Resonance** also disturbs the circles of several monsters.
- **An altar of a racial job** turns the other species away before the fee: everyone knows that such a job belongs to one species.
- **"Alone"** (Dragon Knight) means that nobody else of the party was in the fight.
- **Exploring**: the engine draws the number of monsters and the floor their species comes from; the GM knows which species it is, since the order of the species belongs to each labyrinth. A chest holds up to 5 silver × the floor, a trap deals (1 + Rank)d6: numbers of ours.
- **Card slots** are drawn at the fusion, not when the item is found: nobody can tell the difference before Appraisal exists (part II), which will have to fix them earlier. An item that already has powers is drawn among those with at least as many slots.
- **An elemental attack** is an ordinary action that costs 2 MP: its chant is not resolved at the end of the round, nor disturbed. The Ox gives no second move (the engine has no moves). A Rabbit card delays the same circle once: otherwise a hit every round would silence a boss for good. A side that acts first never meets a circle before it bursts: the card serves a slower party.
- **Floors 34 and more** (ours): the monster limit keeps growing with log₂ of the floor (6 from floor 32, 7 from floor 64); an evolved ordinary monster keeps its species' HP, not the boss's; floors stop at 99. **Heart guardian**: nine times the HP of an ordinary monster (a boss and a half); its death leaves an altar orb half the time.
- **Advanced jobs**: a Large party effect stays Large; the racial ones (Beast King, Master Blacksmith) stay with their species.
- **Item Box and bag** (ours): everyone has a bag of 5 kinds of item, 10 of each, and the active job's Item Box adds to it, so an Explorer who changes job keeps what they carry but picks up no more loot than the bag allows. Only monster loot is held to it. **Auction**: the lot goes for (1d10 + 5) tenths of its catalog value, at once; items without a price (orichalcum, altar orb) find no broker.
- **Calendar** (ours): a year of twelve months of thirty days, the game starting on the first day of spring; winter = the last 90 days. The tax of the first winter is due like the others; only the hero's is followed. **Cold blood**: from midnight to 7 in the morning. **Shell-monster meat**: the Giant Clam's boss drop; eaten through `use_item`.
- **Trust** moves only when the GM says so (`change_trust`); "once per adventure" is the GM's to watch. A free companion at Trust 0 leaves through the core's `companion_leaves`. **Slaves**: the owner's tax counts the first year from the day the bond is written; freeing costs the owner 10 silver, nothing when the owner is an NPC (they pay). **Draws** are remembered by the name of the person spared.
- **Secret jobs**: the Oracle gives a secret job first (the first unlocked, in the order of SECRETS.md), else the job the GM suggests when it is unlocked, else nothing and keeps the 5 gold. "Very first real fight" = the character has finished at most one fight (`Fights` ≤ 1) when the GM notes the heroic rescue. Survivor: the HP left are counted once the fight is won, against the level of the strongest foe present. Beast Tamer: sparing a monster at 5 HP or less lets it go without XP or loot; "leave without harming it" is the GM's. Labyrinth Lord: a guardian killed by a party of one leaves the heart at their mercy instead of killing it. Dreams come at the next night or downtime. Slow World takes no action; its two actions end the turn; nausea makes the next turn's attacks unfavorable. The Jobless's hour is the GM's to watch.
- **Isekai arrival**: coming from our world belongs to the character, not to the game: it is chosen at creation and never changes. A reincarnated hero starts like a native, level 5 (decided by the author). "First job" = the active job until several jobs exist. The safeguard "active from the start to the end of the fight" holds by itself while a reset is not possible in a fight. Buying Discount and Selling Bonus are told to the GM, since only Reckoning makes them count.
- **Bonus spells and equipment**: a bonus spell whose MP are missing is refused and costs nothing. Starfall takes, against each enemy, Fire unless Earth is better against it. Total Release: the one with fewer HP left falls, the other loses as many. The bonus weapon is a long sword unless the player names a shape; the other slots give the first item of that Tier, and a slot with no item of that Tier is refused; the accessory of level 2 is an item of its own, `bonus-ring` (never for sale). The level 3 boots' "two moves" are the GM's. Short Chant applies to every spell of the hero, job spells included.
- **Several active jobs**: a skill's MP cost uses the character's Rank (the highest job's), not its own job's; the Item Box is the biggest among the active jobs; "a job whose Item Box is not empty cannot be set aside" is the GM's to watch.
- **Bulwark**: the best one standing counts, not their sum. **Greater spells**: cost and dice × 1.5, rounded up; a Greater Wall deals its dice too. **Thunder** paralyzes on a 10 even a boss (which then makes its VIT check each turn).
- **Assassin**: "kill a monster with poison" = poisoned by the character's weapon, dying of the poison at the end of its turn.
- **Growth drug**: the level it gives keeps the XP already earned; the 50 doses count for the whole life, all jobs together.
- **Forge**: every recipe (Tiers 3 and 4 included: steel from iron, Damascus steel from the Stone Golem's boss), the price of a copper ingot (1 silver), and forging that always succeeds are ours; bought materials sell back, once forged, for a little more than they cost. The prices of powers other than those of 8.3 are ours.
- **Cards of Slime, Lizard and Cyclops** wait for these monsters. A card without a known power sells at 2.5 silver and is lost in a fusion.
- **Automatic tactics** never spend the last MP, because of the despair at 0.
- **Labyrinths are not balanced** (decided by the author): the number of monsters depends on the floor only, and the player finds out where to go. Ours: a guild map costs 10 copper × the floor, gives the species of that floor and a favorable exploration check there (it does not count the floor as explored, so exploring still brings encounters); maps are sold down to 9/10 of the deepest floor reached (rounded down), the deeper ones not at all; the first-defeat bounty is 1 gold × the floor × its Rank. A party's own progress (floors visited, bosses defeated) pushes the deepest floor reached. Another party getting there first is not modeled.
- **Species in a group**: the wiki says each floor holds its own species and those of the three floors above, with a probability falling with the distance; it does not say a group has a single species. Ours: each monster of a group is drawn on its own (1d10), so a group may mix species. The game's difficulty option only adjusts fights outside labyrinths (decided by the author).
- **Two people against two** is close to a coin toss below Rank 2: levels inside a Rank change little. A scenario keeps people outnumbered by the party.

## For the implementation

- The core gives the GM a character sheet: the hero's level must be marked as unknown to the inhabitants (except an Explorer's), and locked secret jobs left out.
- Deeds are counted silently (`CharacterSheet.Deeds`); those of the secret jobs (kills per species, HP at the end of a fight, stolen items worn…) are still to add with these jobs.
