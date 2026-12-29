# LIH99: rules, v0.2

Terms in **bold** are defined in the [glossary](GLOSSARY.md). Divisions round down unless stated otherwise.

The mechanics follow the reference work ([README](../README.md)): where the reference states a rule, it wins. It gives few numbers for fights, so those are a calibration of ours (see [OPEN_QUESTIONS.md](OPEN_QUESTIONS.md)).

- **Part I, The laws of the world**: applies to everyone, the hero included.
- **Part II, Isekai mode**: applies only to the hero, and only if they come from our world, which is chosen when the character is created.

---

# Part I: The laws of the world

## 1. Checks

When the outcome is uncertain and matters:

> **2d10 + attribute + aptitude ≥ Difficulty**

**Aptitude** is worth **Rank + 2** when the character's active job covers the task (each job lists its fields), otherwise 0.

| Difficulty | Easy | Normal | Hard | Very hard | Heroic | Legendary |
|---|---|---|---|---|---|---|
| Value | 10 | 13 | 16 | 20 | 25 | 30 |

- **Critical success**: both dice show 10. The check succeeds, with a bonus effect.
- **Critical failure**: both dice show 1. The check fails, with a complication.
- **Favorable / unfavorable**: roll 3d10 and keep the two best / the two worst. The two cancel out; neither stacks with itself.
- **Opposed check**: both sides roll, the higher total wins; the defender wins ties.
- **Group check**: everyone rolls; it succeeds if at least half succeed.

*Odds for a level 1 character with an attribute of 3: Normal 64% without aptitude, 85% with it; Hard 36% and 64%.*

## 2. Attributes

| Attribute | Used for |
|---|---|
| **Strength** (STR) | Weapon damage, lifting, forcing |
| **Vitality** (VIT) | HP, resisting poison, disease, fatigue |
| **Agility** (AGI) | Evasion, initiative, stealth, acrobatics |
| **Dexterity** (DEX) | Accuracy, crafting, locks and traps |
| **Intelligence** (INT) | Magic damage, knowledge, noticing, reasoning |
| **Spirit** (SPI) | MP, recovery, healing, willpower, dealing with people |

3 is an ordinary adult, 5 is remarkable, 10 and more is the stuff of legend.

**Derived values** (L = **character level**: the level of the active job; Rank and Combat Rank are defined in 4.1)

| Value | Formula | Level 1, all attributes at 3 |
|---|---|---|
| **HP** | 10 + 3 × VIT + 2 × L | 21 |
| **MP** | 5 + 2 × SPI + L | 12 |
| **Accuracy** | DEX + Combat Rank | +4 |
| **Evasion** | 8 + AGI + Combat Rank | 12 |
| **Defense** | Sum of the armor worn | 0 |
| **Initiative** | 2d10 + AGI | +3 |

The last column leaves out the party effects (4.1), which always count, even for someone alone.

## 3. Creating a character

Every hero is an adult. A **native** starts at **level 5**, as a **Villager** or an **Explorer**, the player chooses: a level reached by living, without ever having fought. So does a hero reincarnated from our world; one transported or summoned starts as a **level 1 Villager** (12).

1. **Species.** A transported or summoned hero is human (12).

| Species | Attributes (base 3) | Trait | Racial job |
|---|---|---|---|
| **Human** | +1 SPI | At home everywhere: the most numerous species, a human goes unnoticed in towns and villages | Epicurean |
| **Elf** | +1 INT, +1 DEX, −1 VIT | Keen eyes: checks to notice are favorable | Forest Ranger |
| **Dwarf** | +1 STR, +1 VIT, −1 AGI | Iron stomach: checks against alcohol and swallowed poison are favorable | Blacksmith |
| **Wolfkin** | +1 AGI, +1 STR, −1 INT | Scent: names the monsters ahead before they are seen | Beast Warrior |
| **Catkin** | +1 AGI, +1 DEX, −1 SPI | Night eyes: darkness does not hinder | Fisher |
| **Dragonkin** | +2 STR, +1 VIT, −1 AGI | The strongest in a fight. Lights a fire with a breath (useless as a weapon). Cold blood: checks are unfavorable late at night and at dawn. Must eat **shell-monster meat** (floors 12 to 22) every ten days, or suffers −2 STR and −2 VIT until they do | Dragon Knight |
| **Wayfolk** | +1 SPI, +1 AGI, −1 STR | Half sleep: one half at a time, so never surprised at rest. They dislike settling down | Innkeeper |

Two different species have no children together.

2. **Attributes.** Add 3 points, at most 2 in the same attribute.
3. **Origin**: native of this world, or from ours (part II, 12). A native has a family, whose **trade** is a field of aptitude as long as the character is a Villager.
4. **Languages.** Commoners speak the language of their region or people. The **High Tongue** is the language of nobles, business and **skills** (4.6): most villagers do not speak it. A player character always does.
5. **First job** (native or reincarnated hero).

| Start | What it brings |
|---|---|
| **Villager 5** | The "Villager 5" part of the conditions of other jobs is already met; 10 **silver** instead of 5; a roof and people who know them in the home village |
| **Explorer 5** | A porter or guide's apprentice, who has followed parties without fighting: Form Party, Item Box, Labyrinth Walk, aptitude in labyrinths. Their Villager job stayed at level 3 |

6. **Equipment.** Club, worn clothes (20 copper at a shop), 5 **silver**. A native or reincarnated hero also has a black **mana stone** and three days of food.

## 4. Jobs

### 4.1 One job, one level

A person has **one active job**, and a native never has more. **Each job has its own level**, from 1 to 99. A new job starts at level 1; nothing carries over from one job to another. A job that is set aside keeps its level but gives nothing until it is active again.

A job is not a trade: the village smith may well be a Villager, and most clerks and servants are.

**Rank** measures the level by tens and is used everywhere:

| Level | 1–9 | 10–19 | 20–29 | 30–39 | 40–49 | 50–59 | 60–69 | 70–79 | 80–89 | 90–99 |
|---|---|---|---|---|---|---|---|---|---|---|
| Rank | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 |

**Combat Rank** is what the job is worth in a fight: it sets Accuracy, Evasion and the number of weapon dice. It equals the Rank, except for **civilian** jobs, marked (c) below, where it is **half the Rank, rounded up**. A level 30 farmer is as sturdy as a level 30 Warrior, but does not fight like one.

A job gives:

- **Growth** (personal): the first attribute listed gains **+1 at each Rank after the first**, the second **+1 at Ranks 3, 5, 7 and 9**.
- **Party effects**: bonuses for **every member of the party**, oneself included, which grow with the Rank. For each attribute, only the best effect in the party counts, so a mixed party is stronger.
- **Skills**, all available from level 1, and **fields** of aptitude.

| Party effect | Rank 1–3 | Rank 4–6 | Rank 7–10 |
|---|---|---|---|
| **Slight** | +1 | +1 | +2 |
| **Small** | +1 | +2 | +3 |
| **Medium** | +2 | +3 | +4 |
| **Large** | +3 | +4 | +5 |

An effect on maximum HP or MP is worth **five times** these numbers.

### 4.2 What people know

| Category | What the inhabitants know |
|---|---|
| **Common** jobs | Everyone knows the name, and has an idea of the condition |
| **Guarded** jobs | The name is known; the condition is known badly, or belongs to a guild, a people or a noble house |
| **Secret** jobs | A legend at most, taken for a tale |

**Nobody knows the exact conditions**, only what is said about them, sometimes wrongly. Dwarves, for example, believe that one becomes a Blacksmith by reaching Explorer 10, and give up when nothing comes. Likewise, **only Explorers and Adventurers are known to have levels**, because their Item Box shows it; for the other jobs, people speak of experience.

The conditions of secret jobs are in [SECRETS.md](SECRETS.md), and in the player's glossary, marked as unknown to the inhabitants.

### 4.3 Unlocking and changing a job

A job is **unlocked** as soon as its condition is met, even if nobody notices: a native is never told (a hero from another world is, see 12). There are two ways to change:

- **A guild altar** gives **the job of its guild and no other**. If the condition is met, the job becomes active; otherwise nothing happens and the fee is lost. One need not join the guild. Fee: **50 silver**, more than most families can spare once the tax is paid, which is why most people keep one job for life. The keeper of a guarded job may ask for something else: service, oath, sponsor.
- **The Oracle**, a single and distant temple, gives any unlocked job, those without a guild included. But **one does not choose**: the Oracle gives the job the person is most suited to (the GM decides from their deeds, a secret job first). The offering is 5 gold.

HP, MP, Rank and Accuracy follow the new level: a level 30 Warrior who becomes a Knight is a beginner again. Everyone knows it, and an altar's keeper says it before taking the fee.

**Secret jobs for a native.** They have no guild, thus no altar: only the Oracle gives them. When the condition is met, the character has a strange dream, a clue and never the name. It is up to them to understand that the Oracle is waiting for them. Coming out of it with a job that nobody has ever seen has consequences.

### 4.4 Common jobs

| Job | Condition | Growth | Party effects | Skills | Fields |
|---|---|---|---|---|---|
| **Villager** (c) | Everyone, from birth | VIT, SPI | VIT slight | none | Everyday life, their trade |
| **Farmer** (c) | Work the land, harvest | STR, VIT | STR slight | none | Farming, animals, weather |
| **Explorer** | Enter a labyrinth | AGI, VIT | VIT small | Item Box, Form Party, Labyrinth Walk | Orientation, traps, labyrinths |
| **Warrior** | Villager 5, have fought | STR, VIT | VIT small, HP slight | Power Strike | Melee weapons, forcing, intimidation |
| **Swordsman** | Villager 5, have fought with a sword | STR, DEX | STR small, HP slight | Slash | Swords, acrobatics, reading an opponent |
| **Merchant** (c) | Villager 5, sell something | SPI, INT | INT small, SPI slight | Reckoning | Trade, appraising by eye, persuasion |
| **Herbalist** (c) | Gather a plant used in remedies, or prepare one | INT, DEX | INT small, DEX slight | Make Remedy | Plants, remedies, poisons |
| **Alchemist** (c) | Villager 5, combine substances (soap is enough) | INT, DEX | INT small, DEX slight | Plating | Substances, crafting |
| **Monk** | Villager 5, finish a monster bare-handed | SPI, VIT | SPI small, MP slight | Heal | Unarmed combat, care, endurance |

### 4.5 Guarded jobs

| Job | Condition | Growth | Party effects | Skills | Fields |
|---|---|---|---|---|---|
| **Mage** | Villager 5, have used attack magic once | INT, SPI | INT small, MP slight | Bolt, Storm, Wall in Fire, Water, Wind and Earth | Magic, scholarship |
| **Priest** | Villager 5, reach enlightenment under a waterfall (Hard SPI check, one try per day, thinking of nothing else) | SPI, INT | MP small, INT slight | Group Heal | Healing, religion, comfort |
| **Thief** (c) | Wear or wield a stolen item, or be a runaway slave | AGI, DEX | AGI slight | none | Stealth, locks, pickpocketing |
| **Cook** (c) | Explorer 30 | DEX, VIT | DEX small, STR slight, AGI slight | Fine Butchery, Item Box (30) | Cooking, supplies, hospitality |
| **Weapon Merchant** (c), **Armor Merchant** (c) | Explorer 30 and Merchant 30 | SPI, INT | STR small, INT slight, SPI slight | Weapon Appraisal or Armor Appraisal, Item Box (30), Reckoning | Trade, equipment |
| **Slave Merchant** (c) | Merchant 30 | SPI, INT | SPI small | Card Reading, Bond Writing, Reckoning | Contracts, law, judging people |
| **Village Chief** (c) | Appointed by a Knight | SPI, VIT | SPI slight | Card Reading, Bond Writing | Local affairs, customs |
| **Knight** | Warrior 30 | VIT, STR | VIT small, INT slight, SPI slight | Bulwark, Appointment, Card Reading | War, etiquette, command, riding |
| **Bounty Hunter** | Warrior 30, kill a criminal and be paid the bounty for their card | DEX, STR | DEX small, STR slight, MP slight | Dead or Alive | Tracking, investigation |
| **Assassin** | Warrior 30, kill a monster with poison | DEX, AGI | INT small, SPI small | Baneful Hand, Hardened | Stealth, poisons, anatomy |
| **Adventurer** | Explorer 50 | AGI, VIT | VIT medium, SPI small, DEX slight | Item Box (50), Form Party, Field Walk | As Explorer, plus wilderness |
| **Grand Mage** | Mage 50 | INT, SPI | INT medium, MP small, SPI slight, VIT slight | Greater Bolt, Storm and Wall; Bolt, Storm and Wall in Thunder and Ice | As Mage |
| **Outlaw** | Automatic, see 9.3 | AGI, STR | none | none | Ambush, intimidation |

**Attack magic without being a Mage** is the whole difficulty of that job. Rich families give a **ruin orb** (8.5) to a very young child, who usually survives it; nearly all Mages come from there. An adult would die of it, unless a **sacrifice charm** (8.3) breaks in their place: hardly anyone has thought of it.

**Racial jobs** belong to one species, without exception.

| Job | Species and condition | Growth | Party effects | Skills | Fields |
|---|---|---|---|---|---|
| **Blacksmith** (c) | Dwarf, Villager 5, hit two monsters with one swing of a hammer or club | STR, DEX | STR medium, VIT small, DEX small | Forge, Card Fusion, Item Box (10) | Forge, metals, equipment |
| **Beast Warrior** | Wolfkin, Villager 5, kill a monster in a labyrinth | AGI, STR | AGI medium, VIT small, DEX small | Savage Strike | Tracking, instinct, melee |
| **Fisher** | Catkin, Villager 5, kill an aquatic monster | VIT, STR | VIT medium, HP small, STR slight | Sea Hunter | Swimming, fishing, boats |
| **Dragon Knight** | Dragonkin, Villager 5, kill a monster alone | VIT, STR | VIT large | Double Grip, Killer Instinct, Dragon Hide | War, protection |
| **Forest Ranger** | Elf, Villager 5, kill a plant or an insect monster | DEX, AGI | DEX small, AGI slight | Forest Hunter | Bows, tracking, noticing |
| **Innkeeper** (c) | Wayfolk, Villager 5, run an inn for a season | SPI, VIT | SPI slight | Card Reading, Reckoning | Hospitality, rumors |
| **Epicurean** | Human, give oneself up to the pleasures of life (the GM decides) | SPI, INT | SPI medium, INT small, MP small | Vigor, Pent-up Strike | Pleasures, good company, celebrations |

The Epicurean is frowned upon, by humans first: those who bear this job keep it quiet, and their guild is a discreet one. **The GM decides when it is unlocked**, after a slice-of-life scene in which the character truly let themselves go: a feast, drunkenness, a celebration until dawn, a night in amorous company. How much of the scene is told depends on the game's settings and on the model that plays the GM; what is left unsaid counts just as much.

**Sweep**: to hit two monsters with one swing, declare it before attacking: −4 Accuracy, one roll compared with the Evasion of two monsters of the front row, damage halved. Anyone may try it with a hammer or a club.

**Advanced jobs.** People also speak of **Paladin** (Knight 50), **Beast King** (Beast Warrior 50), **Master Blacksmith** (Blacksmith 50), **High Priest** (Priest 50), **Hermit** (Monk 50) and **Wealthy Merchant** (Merchant 50). They keep the growth, skills and fields of the job before them, each of its party effects goes up one size, and they gain skills of their own (4.6):

| Job | Skills it adds |
|---|---|
| **Paladin** | Sacred Bulwark, Interposition |
| **Beast King** | Royal Strike |
| **Master Blacksmith** (c) | Sure Hand; its Item Box follows the level, as an Explorer's, never below 10 |
| **High Priest** | Greater Group Heal, Purification |
| **Hermit** | Empty Hand, Serenity |
| **Wealthy Merchant** (c) | Renown |

People say that only a Master Blacksmith can fuse the cards of the strongest monsters: it is a rumor, and it is false.

### 4.6 Skills

**Passive** skills (–) are always active. **Active** skills have a cost in MP and are **chanted aloud in the High Tongue**: the words come to mind by themselves, but someone who does not speak that language **cannot use any active skill**. For a spell, the chant takes time (6.3); for the others, it is part of the action.

A skill uses the Rank of its own job.

| Skill | Cost | Effect |
|---|---|---|
| **Item Box** | 0, chanted | Magical space. An **Explorer of level N** has **N boxes of N identical items**; the other jobs have a fixed size (10, 30 or 50 boxes of as many items). It comes on top of the bag everyone has (5 kinds of item, 10 of each). Food does not spoil there. It is the only thing that shows a level: people judge an Explorer by it |
| **Form Party** | 2 | See 7.1 |
| **Labyrinth Walk** | 2 per person | A black gate in a wall: takes the party to the entrance or to a place already visited in **the same** labyrinth. Not in a fight, not into a boss room, nor where monsters stand. In a dead labyrinth, it only leads out |
| **Field Walk** | 3 per person for a neighboring town, 6 beyond | The same gate, to a place already visited outdoors or in town. Never into or out of a labyrinth |
| **Power Strike** | 2 + Rank | Attack with half as many weapon dice again, rounded up |
| **Slash** | 2 + Rank | The same, with a sword, and +1 Accuracy |
| **Savage Strike** | 3 + 2 × Rank | Attack with twice the weapon dice |
| **Royal Strike** | 5 + 3 × Rank | Attack with three times the weapon dice |
| **Heal** | 2 + Rank | One ally, see 6.3. Closes light wounds, does not grow back a limb |
| **Group Heal** | 4 + 2 × Rank | The whole party, see 6.3 |
| **Bolt**, **Storm**, **Wall** | 2 + Rank, 4 + 2 × Rank, 4 + Rank | See 6.3 |
| **Greater Group Heal** | One and a half times the cost of Group Heal | Group Heal with half as many dice again, rounded up |
| **Purification** | 4 + Rank | A spell (6.3): one ally loses all their conditions, petrification included |
| **Greater** spells | One and a half times the cost | Bolt, Storm and Wall in the first four elements, with half as many dice again, rounded up |
| **Reckoning** | – | Any sum is known at once |
| **Make Remedy** | 2 | Turns a plant into the matching medicine (8.5) |
| **Plating** | 2 + Rank | An invisible coat on one target: the damage of the next attack against it is halved |
| **Fine Butchery** | – | Rare drops that are food fall twice as often for the party |
| **Weapon / Armor Appraisal** | 2 | Name of an item and the powers it already has. **Never its empty slots** |
| **Card Reading** | 2 | Brings out a Soul Card and shows it (9.1) |
| **Bond Writing** | 4 | Writes, transfers or erases a slave bond (7.3). The agreement of the current owner is needed, if there is one |
| **Appointment** | 4 | Makes a consenting person a Village Chief; the job replaces theirs |
| **Bulwark** | 4 + Rank | For 3 rounds, Defense + Rank for the whole party |
| **Sacred Bulwark** | 6 + 2 × Rank | The same, and each spell or circle deals Rank less damage to them (1 at least). Two bulwarks do not add up |
| **Interposition** | – | Once per round, when a blow that hits would leave an ally below half their HP, you take it in their place, with your own Defense, if you have more HP left than they do. Not a sweep, a spell or a circle |
| **Dead or Alive** | 4 + Rank | Roll 1d100: on 1–3, the target dies. No effect on a boss |
| **Baneful Hand** | – | The conditions your weapon inflicts happen on two more results of the die (6.4) |
| **Hardened** | – | Checks against conditions are favorable; a condition that allows none gives you a Normal VIT check |
| **Forge** | 4 | Turns materials into equipment, up to the Tier usual at your Rank |
| **Card Fusion** | 6 | See 8.3 |
| **Sure Hand** | – | When your fusion fails, the item is lost but the cards are saved. Nobody learns more about the reason |
| **Empty Hand** | – | Bare-handed, your weapon die is a d8, with a Tier equal to half your Rank, rounded up |
| **Serenity** | – | No black despair at 0 MP (6.3) |
| **Renown** | – | The party resells a fifth dearer, at auction too, and no broker charges it a fee. It does not add to the Selling Bonus (13.1): only the better counts |
| **Sea Hunter** / **Forest Hunter** | – | Half as many weapon dice again, rounded up, against aquatic monsters / plants and insects |
| **Double Grip** | – | A two-handed weapon in each hand (two attacks per turn, −2 Accuracy), or one with a tower shield, or two tower shields |
| **Killer Instinct** | – | Critical hit on 17 or more |
| **Dragon Hide** | – | All damage taken, magic included, is reduced by your Rank |
| **Vigor** | – | A third pause per day, which does nothing for the others; a rough night counts as a night |
| **Pent-up Strike** | 2 + Rank | Attack with + Rank to damage per full day of abstinence from all pleasures (feasts, drink, company…), up to 5 days, one at least. The count then goes back to zero, hit or miss |

**Resonance.** Chants disturb each other, and so do circles: when several allies (or several monsters) chant a spell in the same round, each of them must pass a Normal SPI check (with aptitude) or lose the spell and its MP.

## 5. Experience

- A defeated monster gives **10 XP × (its level + 4)**; a boss ten times as much. The total is divided equally among the living members of the party.
- A monster 10 levels or more below the character gives them half; 20 or more, nothing.
- Going from level L to L + 1 costs **L × (50 + L²) XP**: 51 at level 1, 1,500 at level 10, 28,500 at level 30, 127,500 at level 50.
- The active job receives the XP. Quests and feats: 50 XP × the level of the task, for the party to share.
- **Living is enough to progress.** Two full years of practicing one's active job, without a fight, are worth about **one level** for an adult, up to level 30 in a civilian job and level 10 in another. Beyond that, it takes fights or feats. During play, count one level per two full years of downtime.

*What it means for the world: a young adult is level 5, a farmer who never fought is about level 13 at 30, 17 at 40 and 27 at 60. The high civilian levels belong to those who also go down into labyrinths. In a labyrinth, everything goes faster and people die: a full-time hunter in a party of four goes from level 5 to 10 in two weeks, reaches 30 in seven months, 50 in two and a half years and 99 in eighteen, without a wound or a day off. Real hunters take far longer.*

## 6. Combat

### 6.1 Turns and positions

Each side rolls initiative with its best AGI. The winning side acts first, in the order it likes; then the other. This makes one **round**. A surprised side loses its first turn.

Each side has a **front row** and a **back row**. Melee weapons strike from the front row at the enemy front row; ranged weapons and magic reach everything. If a front row is empty, its back row becomes the front row.

On your turn: **one action** and **one move** (change row, stand up, draw something). Drawing something is taking another weapon, a shield or an accessory in hand, or putting one away; the rest of the equipment is not changed in a fight.

Actions: attack, skill, spell, use an item, **defend** (+3 Evasion until your next turn), help (an ally's next check is favorable), flee.

### 6.2 Attacking

> **2d10 + Accuracy ≥ the target's Evasion**: hit

A natural total of 2 always misses. A natural total of **18 or more is a critical hit**: it always hits and doubles the number of dice.

> **Damage = (Combat Rank) weapon dice + STR + 2 × Tier of the weapon − the target's Defense**, at least 1

Bows use DEX instead of STR.

*Example: a level 12 Warrior (Rank 2, STR 5) with a Tier 2 long sword (d8) deals 2d8 + 5 + 4, minus the Defense.*

### 6.3 Magic

A spell needs no attack roll, and **ignores Defense**.

| Spell | Effect |
|---|---|
| **Bolt** | One target: (Rank)d6 + INT + Tier of the staff |
| **Storm** | Every enemy: the damage of a Bolt, halved. Only works on monsters |
| **Wall** | Before the party, for about ten seconds. An enemy who attacks any of you in melee takes (Rank)d6 each time, before their blow; a shot, a bolt or an area attack is not stopped |
| **Heal** / **Group Heal** | One ally recovers (Rank)d6 + SPI + Tier of the staff / every ally recovers half of it |

**Elements**: Fire, Water, Wind, Earth; then **Thunder** and **Ice**, for the Grand Mage. A **weakness** multiplies damage by 1.5, a **resistance** halves it, an **immunity** cancels it.

- **Thunder**: no known monster resists it; roll 1d10 per target, on 10 it is Paralyzed.
- **Ice**: a target weak to Water **or** Earth is weak to it; only a target that resists **both**, or Ice itself, resists it.

**Chanting**: a spell, Heal included, is declared on your turn and takes effect **at the end of the round** (a Wall then lasts until the end of the next round). A caster who takes damage before then makes a SPI check, with aptitude, against 12 + Rank of the attacker; on a failure the spell and its MP are lost.

**Monsters do not speak**: when they prepare a skill, a **circle** of light appears, whose color gives away the element (red, blue, yellow, green; orange without element). It follows the same rules as a chant.

**Out of MP.** At exactly 0 MP, black despair falls on the character: all their attacks and checks are unfavorable until they have MP again. A Hermit's Serenity spares them that.

### 6.4 Conditions

| Condition | Effect | Ends |
|---|---|---|
| **Poisoned** | Loses 2 HP × Rank of the source at the end of each turn; outside a fight, each hour | Antidote, or a Normal VIT check each hour |
| **Paralyzed** | No action; attacks against it are favorable | Normal VIT check at the end of each turn |
| **Asleep** | As Paralyzed | Damage, or an ally's action |
| **Silenced** | No chant, thus no active skill (except with Silent Casting) | End of the fight |
| **Blinded** | Attacks unfavorable | One turn, unless stated |
| **Frightened** | Attacks unfavorable, cannot move to the front row | One turn, unless stated |
| **Petrified** | Out of play. A petrified ordinary monster can be finished off without a roll; hits against a petrified boss always land, with double dice, for three rounds | For a person: elixir, Purification, or all-purpose pill |

**Weapons that inflict a condition** (8.3) roll 1d10 on each hit: on 10, the target suffers it. A monster's skill says how it inflicts its own.

### 6.5 Fleeing, falling, dying

- **Fleeing** is the party's whole turn: 2d10 + AGI of its slowest member against 10 + the enemies' best Accuracy. On a failure, the turn is lost. Nobody flees a boss room.
- **0 HP**: the character is **down**. At the end of each of their turns, Normal VIT check. The second success stabilizes them; the third failure is death, unless the game's lethality option spares the hero, who then survives with 1 HP. Any healing puts them back up.
- The dead do not come back. A body left in a labyrinth is absorbed within the hour.

### 6.6 Rest

| Rest | Recovered |
|---|---|
| **Pause**: 1 hour in a calm place, twice per day at most | A quarter of the maximum, + SPI, for HP and for MP |
| **Night**: 8 hours in shelter, with a meal | All HP and MP |
| **Rough night**: outdoors, or without food | Half of the maximum HP and MP |

### 6.7 Fights in formation (option)

A game option, off by default ("Fights in formation (JRPG)"). Attacks, magic, conditions and death are those above; what changes:

- **Places**: each row has **three places**. Whoever finds their row full takes a place in the other; when both are full, they wait **in reserve**: they do nothing and nothing reaches them. As soon as someone of their side falls or leaves, one from the reserve takes the place, and acts from the next round. Someone down leaves their place, and takes one again when they get back up.
- **Monsters keep rows too**: those with a skill that works from afar stand behind, the others in front, bosses first. Behind others, a monster uses that skill every time; without one, it steps forward if there is room, or waits (+3 Evasion). A Cave Bat still flies over the front row.
- **Turns**: everyone rolls their own initiative (2d10 + AGI) once, at the start of the fight, and acts in that order each round, the two sides mixed; on a tie, the party first. Chants and circles still take effect at the end of the round. A surprised side loses its first round.
- **The player commands every member** of the party on their turn. A companion may be left to their tactics for one turn or for the rest of the fight. Those going along without a sheet always play by themselves.
- **Moving**: one move a turn: a change of row, or of weapon, shield or accessory (6.1). When the other row is full, one swaps places with an ally standing there.
- **Fleeing**: one attempt a round, by whoever acts; on a failure, those of the party who have not acted yet lose their turn.

The number of monsters does not change, and with everyone automatic large fights cost about as much in both modes.

## 7. Parties and companions

### 7.1 The party

A **party** has **2 to 6 members**. It is a magical bond created by **Form Party**; only its members share XP and party effects, and go through the gates of a Walk. Once formed, it holds even if the Explorer changes job, until someone leaves it. Without this bond, people may fight side by side, but each earns XP only for the monsters they finish off.

**Nobody is hired.** Betrayals are common in labyrinths, where there is neither witness nor body, and no one believes in a mercenary's loyalty: nobody goes down for a wage, a price or a promised share, and whoever says they would is a fool or a traitor. Only a slave is bought (7.3).

**Those who go along.** People with a reason of their own to be there (villagers defending their homes, a father looking for his son) join the bond for that time: they fight at the party's side, within its six places, and take their share of the XP; the loot stays with the party. They have no sheet, are never commanded, and a duel is fought without them.

### 7.2 Companions

A companion is a full character who follows the same rules, and always an adult. Most are **slaves** (7.3), whose bond answers for them. A few are **free**: they have already proven themselves beside the hero, owe them their life or share their cause; never for money, and they are free to leave.

A companion has a goal, a limit they will not cross, and a **Trust** score from 0 to 5, starting at 1:

- +1 for a promise kept, a rescue, or progress toward their goal (each once per adventure);
- −1 for a danger hidden from them, an unfair share, or a limit crossed;
- at 3 they confide a secret; at 5 they stay whatever happens; at 0 they leave, unless they are slaves.

### 7.3 Slaves

Slavery is legal and ordinary in this world. The rules describe the institution without judging it; the campaign decides what light it shows it in. Only adults can sell themselves or be sold.

**Becoming a slave.** By selling oneself, most often to pay a family's tax or debts, and always by consent; by sentence, for theft or worse; or by birth, to two enslaved parents, without being sold before adulthood. The bond is written on the Soul Card (**Bond Writing**), which from then on names the **owner**. Without this inscription, holding someone is a kidnapping, thus a crime (9.3).

**Buying.** A slave is a distant goal: for a native, several years of labyrinth once the tax is paid (8.4). Usual prices, before haggling:

| Slave | Price |
|---|---|
| No useful job, wounded or troublesome | 3 to 5 gold |
| Labor, useful trade | 5 to 12 gold |
| Able to fight in a labyrinth | 15 to 30 gold |
| Fighter of a sought-after species (wolfkin, dragonkin…), well trained, or in demand for their looks | 30 to 60 gold |
| Exceptional, such as a dragonkin warrior at auction | up to 80 gold |
| **Mage** | about 100 gold, at auction only |

Species, training, age, health and knowledge of the High Tongue make the price: a slave who does not speak it cannot use their skills, and merchants teach it for that reason. A merchant who does not have what the customer wants recommends a colleague.

**What the law says.**

- The owner owes food, clothing, shelter and care, pays the **tax** (9.2), and answers for damage done on their orders. An owner who abandons these duties, or treats a slave with remarkable cruelty, **loses them: the bond is annulled**.
- The owner has the right to the slave's work, loot and equipment. A slave owns next to nothing, except what the owner lets them keep. Buying one's own freedom is possible, and rare.
- A slave can refuse any order, and bears the consequences. The owner punishes serious faults, **up to putting the slave to death**. Intimacy is not an order: the law requires the slave's consent.
- A slave cannot be challenged to a duel, but may fight one for their owner (9.4).
- A slave who commits a crime on orders becomes an Outlaw all the same, and so does the owner who gave the order.
- Killing or stealing someone else's slave is a crime against their owner.
- A slave who runs away is wanted, and unlocks the Thief job: their card gives them away at the first reading. **A slave who kills their owner dies too**, and everyone knows it: see the end of the bond.

**In the party.** A slave is a full character: they join through Form Party, receive their share of XP and party effects, and change job at an altar like anyone. They can be a companion as much as a free person can. Custom gives them leftovers, old clothes and the floor to sleep on, and many are sent to the front to die; a good fighter is treated better, or looks for another buyer.

**How they behave: the GM decides.** Nothing forces obedience by magic, and no roll decides it. A slave is a person with a character, a past and goals, who knows what disobedience costs: they obey most of the time, and **revolt is very rare**, the last resort of someone with nothing left to lose. Between the two there is everything else: dragging one's feet, silence, a lie, zeal, affection. Trust is there to guide the GM:

| Trust | Usual attitude |
|---|---|
| 0 | Obeys to the letter, hides what they know; may think of escape |
| 1–2 | Does the work, without initiative; keeps an eye on their own safety |
| 3–4 | Gives advice, warns, takes risks for the party |
| 5 | Loyal: would stay even if freed |

It usually starts at 1, or 0 after bad treatment. It moves as in 7.2, and good treatment counts more here, because it is not expected: sharing the owner's table, good equipment, a say in decisions, a promise of freedom kept. Unlike a free companion, a slave does not leave at Trust 0.

**The end of the bond.** The owner may **free** a slave at any time, through a Slave Merchant, for 10 silver. When the owner dies, their **will**, kept on the Soul Card, decides: slaves are freed or bequeathed. **Without a will, they die with their owner.** A slave therefore has every reason to keep their owner alive, and to ask whether a will exists: writing one that frees them is a strong mark of good treatment, and a risk if the affection was feigned. The hero may write or change theirs with any Slave Merchant, for 3 silver.

**And the hero?** The same laws apply to them: a debt or a sentence may make them a slave.

## 8. Loot and equipment

### 8.1 What monsters leave

A defeated monster turns into smoke. It leaves:

- its **ordinary drop**, always: wood, hide, salt, herb, ore… worth 8 + 2 × its level in copper;
- on a d100: on 2–11, its **rare drop**, worth five times as much; on 1, roll 1d10, and on 1 again it leaves its **monster card** (one monster in a thousand: a stroke of luck that may be worth months of work);
- charges in the party's **mana stone**: **half the square of its level**, one at least (1 on floor 1, 12 on floor 5, 50 on floor 10, 200 on floor 20, 450 on floor 30); ten times as many for a boss.

**Mana stones** absorb the magic of defeated monsters; their color shows the charges. Altars, tools and lamps run on them. An empty one costs 10 copper at the Explorers' guild, which buys the others **1 copper per charge**:

| Color | Black | Red | Purple | Blue | Green | Yellow | White |
|---|---|---|---|---|---|---|---|
| Charges reached | 0 | 10 | 100 | 1,000 | 10,000 | 100,000 | 1,000,000 |

Only the color reached is paid. A stone must be carried on the body, not in an Item Box; with several, the charges are divided among them. **Two stones pressed together merge**, charges included.

### 8.2 Equipment

Slots on the body: weapon, off hand, body, head, hands, feet, accessory.

| **Tier** | Material | Usual at Rank | Card slots at most | Price of a weapon |
|---|---|---|---|---|
| 1 | Copper, leather | 1 | 1 | 5 silver |
| 2 | Iron, hard leather, chainmail | 2–3 | 2 | 25 silver |
| 3 | Steel | 4–5 | 3 | 80 silver |
| 4 | Damascus steel, dragon leather | 6–7 | 4 | 5 gold |
| 5 | Mithril | 8–9 | 5 | 40 gold |
| 6 | Orichalcum | 10 | 5 | Not for sale |

These are prices without a power. What costs a fortune is a filled slot (8.3).

| Weapon | Die | Notes |
|---|---|---|
| Unarmed, club | d4 | Tier 0; a club costs 2 silver |
| Dagger | d4 | +1 Accuracy |
| Staff | d4 | Adds its Tier to spells and healing |
| Short sword | d6 | |
| Spear | d6 | Can strike from the back row |
| Long sword, hammer, axe | d8 | |
| Two-handed sword or axe | d10 | Two hands, −1 Accuracy |
| Bow | d6 | Two hands, ranged |

| Armor | Defense | Notes | Price, compared with a weapon of the same Tier |
|---|---|---|---|
| Light body armor | Tier | | × 1 |
| Medium body armor | 2 × Tier | −1 Evasion | × 1.5 |
| Heavy body armor | 3 × Tier | −3 Evasion, stealth unfavorable; Warrior, Knight, Dragon Knight and Blacksmith only | × 3 |
| Helmet, gloves, boots | +1 in all, from the first one worn | | × 0.3 each |
| Shield | none | +1 Evasion | × 0.5 |
| Tower shield | Tier | +1 Evasion; Dragon Knight only | × 2 |

A shop buys equipment at half price, and other goods at a quarter. The drops of 8.1 are given at the price paid to the seller.

### 8.3 Card slots and monster cards

Some items have **card slots**, which hold **monster cards** and give the item their power. **Nobody can see an empty slot**, not even a Blacksmith: people believe that fusion is a matter of luck.

- When an item is made or found, the GM secretly rolls 1d10: 1–6 no slot, 7–8 one, 9 two, 10 three (the maximum of the Tier, from Tier 4 on). Never more than the Tier allows.
- **Card Fusion**: if the item has a free slot and the card has a power for this kind of item, it **always** succeeds. **Otherwise the item falls back into raw materials and the card is lost** (a Master Blacksmith saves it: Sure Hand). Blind fusion therefore fails six times out of ten; Blacksmiths ruin themselves at it, and pass for swindlers.
- A monster card is blank: only a guild altar can say what it is (10 copper). Cards are sold at **auction**, through a broker (5 silver per order).
- The **Kobold** card does nothing alone. Fused **with** another one, in the same slot, it gives the stronger effect.
- An altar reads a card for 10 copper; a Blacksmith takes 10 silver for a fusion, 6 MP when they are of the party.
- An item with a power takes a new name, which everyone recognizes. The same power twice on one character does not add up.

| Card | Weapon | Armor, or accessory when stated | With a Kobold card |
|---|---|---|---|
| **Caterpillar** | – | Accessory only: **Sacrifice**, the item breaks instead of its wearer when a blow would bring them to 0 HP; that blow does nothing. Two worn at once both break | None |
| **Rabbit** | A hit **delays** a chant or a circle: it takes effect one round later, once per chant | – | A hit **interrupts** it: spell and MP lost |
| **Goat** | +2 INT | Accessory only: +2 INT | +4 |
| **Cyclops** | + Rank to damage | Accessory only: + Rank to damage | Twice as much |
| **Bat** | – | Armor or accessory: +1 Evasion | +2 |
| **Slime** | – | Armor or accessory: weapon damage taken −1 per 2 Ranks, rounded up | Twice as much |
| **Bee** | Each hit in a row on the same target: +1 damage, up to + Rank | Each blow in a row from the same enemy: −1, up to − Rank | Steps of 2, up to twice the Rank |
| **Ant** | Poisoned on 10 (6.4) | Checks against Poisoned favorable | On 9–10 / immunity |
| **Sheep** | Asleep on 10 | Checks against Asleep favorable | On 9–10 / immunity |
| **Shrub** | Paralyzed on 10 | Checks against Paralyzed favorable | On 9–10 / immunity |
| **Coral** | Petrified on 10 | Checks against Petrified favorable | On 9–10 / immunity |
| **Pitcher Plant** | A hit recovers 1 HP per 2 Ranks, rounded up | – | 2 HP per Rank |
| **Snaptrap** | A hit recovers 1 MP per 2 Ranks, rounded up | – | 1 MP per Rank |
| **Lizard**, **Siren**, **Butterfly**, **Boar** | For 2 MP and a chant, an attack of Fire, Water, Wind, Earth, with + Rank to damage | Damage of that element −2 per Rank | Twice as much |
| **Ox** | – | Two moves per turn; +2 initiative | +4 initiative, +1 Evasion |

Rank here is the wearer's. The powers of the other species' cards are unknown.

| Item with a power | Usual price |
|---|---|
| **Sacrifice charm** (thread bracelet) | 1 gold in a shop, when there are any; 2 to 3 at auction. Nobles always wear one |
| Copper sword that delays chants | 1.5 gold; 10 for a set of six |
| Weapon with an element | 1.8 gold |
| Staff or weapon that absorbs MP | 15 gold and more |

### 8.4 Money

1 **gold** = 100 **silver**; 1 silver = 100 **copper**. For great sums there is **white gold**, worth 100 gold.

| Goods and services | Price |
|---|---|
| Day of unskilled work | 2 silver |
| Loaf of bread / portion of meat / inn dinner | 8 / 15 / 60 copper |
| Night at an inn, breakfast included: one person / two | 2.6 / 3.8 silver |
| Rent for a year: room / house | 1 to 3 gold / 5 gold |
| New clothes / cloak | 7 / 40 silver |
| Entry to a great labyrinth, per person | 1 silver |
| Being taken by a guild Explorer to a floor already mapped | 1 silver × the floor |
| Transport by an Adventurer, per person | 2 silver, 5 for a long journey |
| Having a notice read aloud | 10 copper |
| Entry to a great library | 1 silver, and a deposit of 1 gold |
| Fusion by a Blacksmith, no refund | 10 silver |

**The world is harsh for those born in it.** A laborer earns some 7 gold a year, less than a Free person's tax. The first floors do not even pay for the entry; a labyrinth feeds its hunters from about floor 15 on, after years of practice. A careful party of four who never suffer a wound put aside the price of a slave able to fight (15 gold) in about three years; real ones take longer, and many die first. There are only three ways to go fast:

- **danger**: bandits (9.3), floors too deep for oneself;
- **luck**: a monster card, or a campaign that offers a first companion without paying;
- **another world**: the bonus points of part II. Money and fights are balanced for the fast progress of an isekai hero, not for a native's.

### 8.5 Medicines

An Herbalist prepares the first four from the drop in brackets, one plant per dose.

| Medicine | Effect | Price |
|---|---|---|
| **Antidote** (bramble leaf) | Ends Poisoned. The raw leaf does the same | 1 silver |
| **Healing pill** (pitcher plant root) | 1d6 + 3 HP | 60 copper |
| **Mana pill** (snaptrap root) | 1d6 + 3 MP | 60 copper |
| **All-purpose pill** (walking herb) | 3d6 + 5 HP and MP, cures disease; on 6 or more on 1d10, ends a condition | 5 silver |
| **Elixir** | All HP, all wounds, fatigue and conditions, at once | 5 gold, rarely for sale |
| **Growth drug** | +1 level in the active job, up to 99. The level brings its skills, party effects and Combat Rank, but **neither HP, MP nor growth**. No more effect after 50 doses | 1 gold, frowned upon |
| **Ruin orb** | Counts as attack magic: one target takes 10 damage per level of the user, who dies of it | 3 to 10 gold |

## 9. Society

### 9.1 The Soul Card

The **Soul Card** comes out of a person's body through the **Card Reading** skill, and goes back when released. It cannot be forged. It shows **name, age, active job, legal standing, slaves owned or the name of the owner**. It shows **neither level nor skills**, nor that someone has several jobs. Whoever reads it sees letters they know. Only the player reads the character sheet.

Cards are read at town gates, by Knights, at inns, and for contracts.

After a death, the card comes out by itself, blank; an altar can tell whose it was, but not when they died. That is how a bounty is claimed.

### 9.2 Standing and taxes

The tax is due every winter to the lord of the place.

| Legal standing | Yearly tax | Rights |
|---|---|---|
| **Free** | 10 gold | Goes where they please, may appeal to the sovereign, may duel |
| **Resident**: bound to a territory, or member of a Free person's household | 3 gold | Protected by the lord; bound to stay |
| **Slave** | 3 gold the first year, 1 gold after; paid by the owner | See 7.3 |
| **Outlaw** | – | None |

Whoever travels and explores labyrinths is Free, the hero included: they have until the next winter to earn their first 10 gold. **An unpaid tax leads to slavery**: it is the first cause of it.

### 9.3 Crime

Whoever kills or robs an inhabitant with violence and without lawful reason, with a witness or not, becomes an **Outlaw**: this job is forced on them, at level 1 or at the level they already had in it, and their card says so. A theft without violence only unlocks the Thief job; if it is discovered, it is punished by slavery. An Outlaw has no protection: anyone may kill them, and take their card and equipment. The Knights pay for the card: at least 50 silver per Rank, much more for a famous one. It is a lot of money because bandits are dangerous: at equal strength and number, a fight can go either way. Self-defense, war, a duel and killing an Outlaw are lawful. Only the pardon of a noble or of the temple cleanses an Outlaw.

### 9.4 Duels

- Only Free people and nobles challenge or are challenged. Refusing is allowed, but makes one a laughingstock.
- It takes place under the eyes of the local Knights, in public or not, always one against one. Each side may send someone in their place, slave included.
- It ends when one of the two dies or yields. If the winner spares the loser, it counts as a **draw**.
- The winner may keep the loser's equipment. They need not accept a new challenge from that side, except after a draw.

### 9.5 Powers

- **Guilds**: one per job (Explorers, Adventurers, Merchants, Mages, Priests, Knights…), around its altar. The Explorers' guild maps the labyrinths. Some are discreet.
- **Nobility**: holds its land on one condition, keeping its labyrinths in check. Whoever fails loses their title; whoever destroys a labyrinth may be ennobled, unless the place is too close to another noble's land.
- **Knights**: police, cards, bounties, duels. They reward the first party to reach a new floor.
- **Temple**: healing, sanctuaries, pardon.
- **Sealed walls**: a coating that stops Field Walk and Labyrinth Walk. Palaces, vaults and cautious people's houses have it; robbers use it in labyrinths, to cut off a retreat.

## 10. Labyrinths

### 10.1 What they are

A **labyrinth** is alive. It appears anywhere, lures living beings with its treasures and digests them. It gains floors as years go by: **at least 50 once grown**, fewer when young. The deepest floor ever reached is the 91st; people assume that there are 99. Nowadays, a party that reaches the 80th is among the best, and going from the 49th to the 50th may take years.

Bodies disappear within the hour. What the dead carried stays where they fell for the next to come, then ends up in a **chest**.

The more people enter, the fewer monsters come out. Neglected, a labyrinth **overflows**. **Outside, a monster is always level 1**, and does not attack first, except when a labyrinth overflows, and except the **Stone Golem**.

On its last floor waits the **heart guardian**. When it is defeated, the labyrinth dies, and may leave an **altar orb**: it founds a guild altar, for a job its owner chooses. This is how all altars were born, and a land without altars has neither Knights nor Mages: nobles fight over orbs.

### 10.2 Exploring a floor

**The monsters of floor N are level N.** Each floor adds one species to those of the three floors before it. For each monster, roll 1d10: 1–6 the species of floor N, 7–8 of floor N − 1, 9 of N − 2, 10 of N − 3; a group may thus mix several species. The game's difficulty option changes nothing in a labyrinth: it only adjusts the fights of the world outside.

| Floor | 1 | 2–3 | 4–7 | 8–15 | 16–31 | 32–63 | 64+ |
|---|---|---|---|---|---|---|---|
| Monsters in a fight | 1 | 1–2 | 1–3 | 1–4 | 1–5 | 1–6 | 1–7 |

The largest number is 1 + log₂ of the floor, rounded down. **It is absolute**: it counts every monster of the fight, all species and bosses together, and nothing goes beyond it (reinforcements, monster room, difficulty option).

**Bands of eleven floors.** Floors 1–11, 12–22 and 23–33 each have their eleven species (11), the same everywhere, in an order that changes from one labyrinth to another. **From floor 34 on, the bosses of floors 1, 2, 3… come back as ordinary monsters**, in the same order. From one band to the next, monsters are one and a half to two times as strong, and their habits change:

| Band | Attacks |
|---|---|
| 1–11 | Melee; a few species have a skill |
| 12–22 | Many attack one target from a distance, or by magic |
| 23 and more | They also attack the whole party |

A floor has a **progress track** of 6 boxes. Exploring advances in **stretches** of about 30 minutes. For each one, a member makes an INT or AGI check (field: labyrinths) against 12 + Rank of the floor:

| Result | Effect |
|---|---|
| Critical success | 3 boxes and a chest: what the dead carried, up to 5 silver × the floor (on 1 on 1d10, it is a monster) |
| Success by 5 or more | 2 boxes |
| Success | 1 box |
| Failure | No box, and an encounter |
| Critical failure | No box; roll 1d3: trap ((1 + Rank of the floor)d6, Normal AGI check for half), ambush, or **monster room**: the largest number of monsters of the floor, all at once |

After a success, roll 1d10: on 1–4, an encounter. At the 3rd box the party finds the **calm room**, which no monster enters; at the 6th, the **boss room**. A completed floor stays mapped; the guild sells the maps of the floors already explored.

**Labyrinths are never fitted to a party.** How many monsters a fight holds depends on the floor only. Whoever goes down must find out first and pick their labyrinth: in an old labyrinth, the Explorers sell maps of the first floors cheaply (**10 copper × the floor**, for each floor), with the species that live there; a party holding the map of a floor explores it with a **favorable** check. Maps are sold down to **nine tenths of the deepest floor ever reached** (the guild's board); the deepest tenth is known only to the few who went there. A young labyrinth has few maps, or none.

### 10.3 Bosses

A **boss** is the evolved form of the floor's species, and guards the way to the next floor.

| Floor | In the boss room |
|---|---|
| 1–11 | The boss alone |
| 12–22 | The boss and 1 monster of the floor |
| 23–33 | The boss and 2 monsters of the floor |
| 34 and more | **2 bosses** |

**First-defeat bounties.** To push exploration deeper, the lord of the land pays the first party to defeat the boss of a floor nobody had reached: **1 gold × the floor × its Rank** (6 gold for floor 6, 24 for floor 12, 205 for floor 41), claimed from the lord's people, and the party's name goes up on the guild's board. For the people of this world it almost never happens: a floor nobody reached is one where the best parties die. It is there for a player's party, in a campaign that has such a floor within reach.

Only one party enters at a time; the others wait at the door. The boss returns an hour after its defeat. A party going down on foot must beat it again; Labyrinth Walk avoids it. The **heart guardian** has the numbers of a boss with half as many HP again, and **each of its critical hits destroys an item** worn by its target.

### 10.4 Hunting

On a mapped floor whose level is at least 5 below that of its weakest member, a party may **hunt** for half a day without playing each fight, twice per day at most. One check, as for exploring:

| Result | Monsters defeated | HP lost by each member |
|---|---|---|
| Success by 5 or more, critical success | 15 | A quarter of the maximum |
| Success | 10 | A quarter |
| Failure | 5 | Half |
| Critical failure | 5, then a real fight, by surprise | Half |

XP and loot as usual. A party can only start a hunt if every member has more HP than half their maximum.

### 10.5 People met in a labyrinth

Other people go down too, but floors are large: **a floor searched in full holds a meeting about one time in twenty**. For each box gained, 1 chance in 120; the meeting takes the place of the stretch's monsters. Nobody is met on a floor nobody ever reached. Roll 1d3; those met have the level of the floor + 4 (5 at least):

| 1d3 | Meeting |
|---|---|
| 1 | **Another party**, 2 to 5 people, not hostile. But nobody trusts anyone down there: no witness, and the labyrinth takes the bodies within the hour. Weapons stay in hand, wounds and finds are hidden. Well approached, they trade news, such as what lives on the next floor |
| 2 | **A wounded person, alone**, who can neither walk nor fight. Killing or stripping them is easy, and a crime (9.3), witness or not. They can be **tended**: a medicine that gives back HP, a healing spell (Heal or Group Heal, at its cost), or first aid (Normal SPI check, field: care, one try only). Then they stand, and can be led out, without fighting: out alive, the feat is worth 50 XP × the floor, shared by the party. Untended, they do not last the night |
| 3 | **Killers of lone people**: 2 to 4 Outlaws. Each member makes an INT check (field: noticing) against 12 + Rank of the floor; one success is enough. Noticed, the party chooses: slip away (group AGI check, Normal, field: stealth) or face them, and they are surprised. Unnoticed, they strike by surprise. They only attack a party smaller than their band; otherwise they follow it for a while and give up |

## 11. Monsters

A monster of level N is worth about a person of level N + 4: on floor 1, a level 5 adult with a club wins two duels out of three, and comes out of them nearly dead. **A level 1 Villager does not survive a labyrinth.** Even a level 1 monster in the woods is a matter for several villagers.

| Value | Ordinary monster of level N | Boss of floor N |
|---|---|---|
| HP | 24 + 2 × N | Six times as much |
| Accuracy | 4 + Rank | The same |
| Evasion | 10 + Rank | The same |
| Defense | Rank | Rank + 1 |
| Damage | (Rank)d6 + Rank + 3, minus Defense | The same |
| Attacks per turn | 1 | 2; 3 from floor 12 |
| Other checks | 2d10 + 3 + Rank | The same, favorable |

**Skills.** At the start of its turn, a monster whose species has a skill rolls 1d10: on 1–2 (1–4 from floor 12), it uses it instead of attacking.

- A **bolt** hits one target for (Rank)d6 + Rank, without an attack roll, ignores Defense, and needs a circle (6.3).
- A **shot** is an ordinary attack that reaches the back row.
- An **area attack** hits every enemy for half the damage of a bolt, with a circle. From floor 23, every monster does it on a 5.

"–" means that nothing is known. The boss of a species has the same weakness, resistance and peculiarity unless stated.

**Floors 1 to 11**

| Species | Weakness | Resistance | Peculiarity | Ordinary / rare drop | Its boss |
|---|---|---|---|---|---|
| **Walking Bramble** (plant) | Fire | Water | Water bolt | Firewood / antidote leaf | Water bolt on 1–4; drops leaves |
| **Green Caterpillar** (insect) | Fire | – | Web: one target loses its next action | Thread / – | Drops silk |
| **Kobold Digger** (humanoid) | The four elements | – | Slow: Evasion −2, Defense 0 | Salt / knife (on 2–34) | The weakest of the bosses; drops flour |
| **Shaggy Ox** | – | Fire | Charges without caring about blows: +8 HP, +2 damage, Evasion −2 | Hide / – | – |
| **Cave Ram** | – | – | None | Wool / – | Skill: Normal VIT check or Asleep, for one target |
| **Oil Tree** (plant) | – | – | None | Lamp oil / – | – |
| **Runaway Goat** | – | – | Flees below a third of its HP, with its loot | Goat hair / – | Half human, does not flee; bolt without element on 1–4; critical hits against it (the head) triple the dice; drops meat |
| **Hopping Coral** (mineral) | – | – | Defense + 2 | Glue / – | – |
| **Horned Rabbit** | – | Ice | −3 HP | Fur / meat | Evasion +3; dodges a spell on 6 or more on 1d10; drops meat |
| **Venom Ant** (insect) | Water | – | Skill: an ordinary attack that poisons on a hit; its other attacks poison on a critical hit | Sting / – | Its other attacks poison on a natural 15 or more |
| **Cave Spider** (insect) | – | – | Skill: Normal VIT check or Poisoned, for one target | – / – | Drops pepper |

**Floors 12 to 22**

| Species | Weakness | Resistance | Peculiarity | Ordinary / rare drop |
|---|---|---|---|---|
| **Pitcher Plant** (plant) | Fire | – | Strikes with its leaves | Healing pill root / – |
| **Snaptrap** (plant) | Fire | Water | Water bolt; poisons on a critical hit | Mana pill root / – |
| **Cave Bat** | Water, Wind, Earth | – | Small and dark: Evasion +1, −3 HP; attacks the back row | – / – |
| **Needle Bee** (insect) | Wind | – | Shot that poisons on a critical hit | Wax / – |
| **Dusk Butterfly** (insect) | Wind | Fire | None | – / – |
| **Walking Carp** (aquatic) | Earth | Water | Water bolt | White fish / whole fish |
| **Tusked Boar** | Water | Earth | Earth bolt | Meat / – |
| **Iron Troll** (humanoid) | – | – | +2 damage | – / –; its boss drops iron |
| **Creeping Shrub** (plant) | Fire | – | Shot (its branches) | Planks / –; its boss drops shavings that cure paralysis |
| **Grimacing Siren** (aquatic) | Earth | Water | Swims in the air; water bolt; poisons on a critical hit | – / – |
| **Giant Clam** (aquatic) | Earth | Fire | Shot (a jet of water, which is not magic) | Shell powder / clam; its boss drops shell-monster meat |

**Floors 23 to 33**

| Species | Weakness | Resistance | Peculiarity | Ordinary / rare drop |
|---|---|---|---|---|
| **Moss Slime** (mineral) | – | – | Soft body: weapon damage halved | Starch / – |
| **Stone Tortoise** | – | – | Defense + Rank, Evasion −2 | – / – |
| **Mire Frog** (aquatic) | – | – | Shot (its tongue) | – / – |
| **Armored Carp** (aquatic) | – | – | Defense + 2 | Liver / – |
| **Shear Lizard** | Earth | – | Area attack on 1–5 | Leather / – |
| **Cyclops** (humanoid) | Wind | Fire | Fire bolt; +2 damage | Copper / – |
| **Minotaur** (humanoid) | – | – | +10 HP | – / –; its boss drops prime meat |
| **Walking Herb** (plant) | – | – | None | Herb for all-purpose pills / – |
| **Stone Golem** (mineral) | None | Earth | Slow: Evasion −3; Defense + Rank, dice of damage doubled; earth bolt. Flee, or poison and petrify it | – / –; its boss drops Damascus steel |
| **Stone Bird** | – | – | Flies: melee attacks against it are unfavorable | Feathers / – |
| **Drake** | None | The four elements | Flies, as above | Dragon leather / –; its boss does not fly, has Evasion +2 and an earth bolt, and drops dragon meat |

---

# Part II: Isekai mode

*Only for the hero, and only if they come from our world. Otherwise this whole part does not exist: the hero is an inhabitant like any other.*

## 12. Arriving from another world

The hero comes from our world, in one of three ways chosen at creation:

| Origin | What it means |
|---|---|
| **Transported** (default) | Arrived as they were, human, in a place the player chooses. They know nothing of this world and nobody in it |
| **Reincarnated** | Dead in our world, born again in this one. Any species, a family here and their parents' **trade** as a field of aptitude (3); they know the world and its languages as a native does |
| **Summoned** | As a transported hero, but someone called them: the player says who and why. Meant for a dedicated campaign, playable anywhere |

All three have knowledge that no one here shares, and what follows in this part. The **reincarnated** start as a native does: Villager or Explorer, level 5, with the same money and equipment (3).

The **transported** and the **summoned** start as a **level 1 Villager** with their clothes, a club and 3 silver, and no **mana stone**: until they buy one at the Explorers' guild (10 copper), the charges of what they defeat are lost. They speak and understand the **High Tongue** as if it were their own, but **can neither read nor write it**, and understand no other language. They too have a Soul Card: it gives their name and age, and nothing about their origin.

At level 1, a labyrinth kills. Their bonus points (13) are what makes the difference, and levels come fast: a single monster of floor 1 takes them almost to level 2.

Everything in part I applies to them: death, crime, taxes, chanting, racial jobs. The exceptions are below, and only below.

**They see their own status** by thinking of it: level, attributes, skills, points. No inhabitant can.

**They are told when they unlock a job**, by its name and secret ones included, but not which condition was met. Changing to it still takes an altar, the Oracle or Job Setting (13).

## 13. Bonus points and Character Reset

The hero has **40 bonus points**, from their arrival on and **at every level**: neither levels nor a change of job adds or takes any.

**Character Reset** costs none of these points and cannot be removed. It lets the hero take them all back and distribute them again among the options below.

- Outside a fight: one minute of concentration, as often as they like.
- In a fight: it takes their **action**.

**One scale for every option in levels**: the first level costs 1 point, and each next one twice as much as the one before.

| Level | 1 | 2 | 3 | 4 | 5 | 6 |
|---|---|---|---|---|---|---|
| **Total cost** | **1** | **3** | **7** | **15** | **31** | **63** |

### 13.1 Options in levels

| Option | 1 | 2 | 3 | 4 | 5 | 6 |
|---|---|---|---|---|---|---|
| **Additional Jobs**: active jobs in all (requires Job Setting) | 2 | 3 | 4 | 5 | 6 | 7 |
| **Greater Gain**: XP received | × 2 | × 3 | × 5 | × 10 | × 20 | × 40 |
| **Lower Need**: XP needed for a level | ÷ 2 | ÷ 3 | ÷ 5 | ÷ 10 | ÷ 20 | ÷ 40 |
| **Mana Flow**: MP recovered during a pause | × 2 | × 3 | × 5 | × 10 | × 20 | × 40 |
| – and at the end of each of your turns in a fight | 1 | 2 | 3 | 5 | 10 | 20 |
| **Critical Edge**: critical hit on | 17+ | 16+ | 15+ | 14+ | 13+ | – |
| **Buying Discount** | 10% | 15% | 20% | 25% | 30% | 35% |
| **Selling Bonus** | 10% | 15% | 20% | 25% | 30% | 35% |
| **Crystallization**: charges of each monster | × 2 | × 4 | × 8 | × 16 | × 32 | × 64 |

- Gain and Need multiply each other. The companions benefit from Greater Gain only with Party Sharing, and never from Lower Need.
- Discount and Bonus act on the **Reckoning** skill: only on a seller or buyer who uses it. Someone who counts by themselves is not affected, and a witness who can count sees that the sum is wrong.
- Crystallization only counts monsters that the hero finishes off; in a hunt, their share of them. The deeper, the more it brings: it is an isekai hero's surest way to money.

### 13.2 Options at a fixed cost

| Option | Cost | Effect |
|---|---|---|
| **Appraisal** | 1 | See the name, age, species, job, level and equipment of a person; the species and level of a monster; the name, powers and **card slots** of an item, empty ones included |
| **Job Setting** | 1 | See the list of your unlocked jobs, **secret ones included**, and change them during a reset, without altar or fee |
| **Party Sharing** | 1 | Greater Gain also applies to the party |
| **Party Job Setting** | 2 | See the unlocked jobs of a member of the party and change them. Requires Party Sharing. They do not notice by themselves; if they learn that it was done without telling them, they lose a point of Trust |
| **Short Chant** | 1 | Your skills need only their name: your spells take effect on your turn, but are heard |
| **Silent Casting** | 2 | Thinking of it is enough. Requires Short Chant (3 in all) |
| **Attribute** | 1 per point | +1 to an attribute, up to +5 each |
| **Reserve** | 1 per point | +5 maximum HP or +5 maximum MP |
| **Warp** | 1 | 1 MP per person (2 for a long journey): a gate from any wall to any place already seen, labyrinth, town or house. Sealed walls do not stop it. Not in a fight |

### 13.3 Bonus spells

1 point each. No job is needed; they are chanted like any spell, unless Short Chant or Silent Casting is taken. They are attack magic: once the hero is Villager 5, using one unlocks the Mage job.

| Spell | MP | Effect |
|---|---|---|
| **Starfall** | 20 + 5 × Rank | Every enemy: (3 × Rank + 3)d6 of Fire and Earth; the more favorable of the two counts. Even underground |
| **Stellar Burst** | 40 + 10 × Rank | Every enemy: (5 × Rank + 5)d6 without element, in a blinding flash |
| **Total Release** | All of it | One target loses 2 HP per MP spent. If it still stands, you and it lose HP one for one until one of you falls: there is no way to stop |
| **Law of 99** | 10 | Kills a person of level 99, and nobody else. A sacrifice charm absorbs it once |

A spell whose MP you do not have simply does not happen.

### 13.4 Bonus equipment

Each slot is a separate option, on the scale of 13. The item appears on the hero, of a **Tier equal to its level**, and vanishes when the points are taken back. The hero must be **holding it** to take the points back: lent, lost or stolen, the item keeps them. It is **never sold**, in a shop or at auction. A card fused into it goes with it, and a failed fusion leaves no materials.

| Slot | What it adds |
|---|---|
| **Weapon**, levels 1 to 4 | A weapon of the shape the hero wants |
| **Weapon**, level 5 | **Five times the weapon dice**; ignores Defense and the level gap (every Evasion is counted at Rank 1); each hit recovers 1 HP per Rank and interrupts chants |
| **Weapon**, level 6 | The same with **nine times the dice**, and each hit recovers 1 MP per Rank |
| **Accessory**, level 2 | A ring: + Rank to damage, +1 STR |
| **Boots**, level 3 | +2 Evasion and two moves per turn, in a fight only |
| The other slots and levels | Ordinary equipment of that Tier |

### 13.5 Two safeguards

- **Growth has a price.** Greater Gain, Lower Need and Crystallization count only if they were active **from the start to the end** of the fight or the hunt. The best weapon or the fastest growth: that is the choice before each fight.
- **Nothing for free.** A reset restores no HP, no MP and no daily use. If a maximum goes down, the current value is reduced to it.

### 13.6 Several active jobs

- **Character level** is that of the highest active job: it sets HP, MP and Rank. The **Combat Rank** is the best among the active jobs.
- A skill, and the aptitude in a field, use the Rank of their own job.
- For each attribute, only the best growth among the active jobs counts. Party effects follow the usual rule (4.1): each job brings its own.
- Each active job receives the full XP; the levels of all active jobs therefore rise together, the lowest fastest.
- A job whose Item Box is not empty cannot be set aside.

*Four ways to spend the 40 points, after Job Setting and Appraisal (2 in all, 38 left):*

| Style | Points |
|---|---|
| Growth | Greater Gain × 10 (15), Lower Need ÷ 5 (7), 3 jobs (3), Tier 3 weapon (7), Party Sharing (1), 5 attributes (5) |
| Slayer | Tier 4 weapon (15), Critical Edge 15+ (7), 3 jobs (3), 13 attributes (13) |
| Magic | Mana Flow × 10 (15), 3 jobs (3), Silent Casting (3), Starfall and Total Release (2), INT + 5 (5), + 50 MP (10) |
| Fortune | Selling Bonus 20% (7), Buying Discount 20% (7), Crystallization × 16 (15), Tier 2 weapon (3), 2 jobs (1), 5 attributes (5) |

*The level 5 weapon can be taken from arrival: 31 points, 9 left. Level 6 of any option (63) is out of reach.*

## 14. Living hidden

The hero's powers have no name here. Legend says that people with several jobs once existed.

- The Soul Card shows **the first job only**, chosen at each reset. Officials keep registers, and may notice that it has changed.
- Warp passes for a Field Walk, as long as nobody sees it used in a labyrinth or through a sealed wall.
- A weapon that appears, a spell without a chant, a job changed without an altar: when witnesses understand what they saw, **Rumor** rises by 1, or by 3 in front of a crowd.
- Rumor does not go down by itself. At 3, a guild or a noble asks questions; at 6, someone wants the hero in their service, willing or not; at 10, the temple must decide: messenger or demon.
- A companion at Trust 3 or more can be told the truth. They keep the secret and no longer count as a witness.

## 15. Knowledge from elsewhere

An idea from our world never works by itself: it needs materials, a check, and often a craftsman to convince. It is a project, not an action.

---

# Appendix: a first fight

*Kael, native human, level 5 Villager: STR 4, VIT 4, DEX 4 (three points), AGI 3, INT 3, SPI 4 (human); his job gives him +1 VIT. HP 10 + 15 + 10 = 35, Accuracy +5, Evasion 12. His 10 silver bought a copper short sword (d6, Tier 1) and light armor (Defense 1).*

He enters floor 1. This unlocks the Explorer job; he feels nothing, but he had heard about it at the guild.

A Walking Bramble: 26 HP, Accuracy +5, Evasion 11, Defense 1. Kael attacks: 12 on the dice + 5 = 17, a hit. Damage: 1d6 (4) + 4 + 2 − 1 = 9. The bramble strikes back: 10 + 5 = 15 against 12, a hit; 1d6 (3) + 4 − 1 = 6. He needs three hits to finish it, and leaves about half his HP there. He gains 50 XP out of the 375 that lead to level 6, firewood worth 10 copper, and one charge in the stone. He goes to rest: a second one would have killed him.
