# Hitloaw: rules, v0.1

Terms in **bold** are defined in the [glossary](GLOSSARY.md). Numbers are a first calibration (see [OPEN_QUESTIONS.md](OPEN_QUESTIONS.md)). Divisions round down unless stated otherwise.

- **Part I, The laws of the world**: applies to everyone, the hero included.
- **Part II, Isekai mode**: applies only to the hero, and only if the Isekai option was chosen when the game was created.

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
| **Spirit** (SPI) | MP, healing, willpower, dealing with people |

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

## 3. Creating a character

Every hero is an adult. A **native** starts at **level 5**, as a **Villager** or an **Explorer**, the player chooses: a level reached by living, without ever having fought. An isekai hero starts as a **level 1 Villager** (12).

1. **Species.** An isekai hero is human.

| Species | Attributes (base 3) | Trait |
|---|---|---|
| **Human** | +1 to one attribute | Versatile: changing job costs half the fee |
| **Elf** | +1 INT, +1 DEX, −1 VIT | Keen eyes: checks to notice are favorable |
| **Dwarf** | +1 STR, +1 VIT, −1 AGI | Forge blood: may become a Blacksmith |
| **Wolfkin** | +1 AGI, +1 STR, −1 INT | Scent: names the monsters ahead before they are seen; may become a Beast Warrior |
| **Catkin** | +1 AGI, +1 DEX, −1 SPI | Night eyes: darkness does not hinder; may become a Beast Warrior |
| **Dragonkin** | +2 VIT, −1 AGI | Scales: +1 Defense |

2. **Attributes.** Add 3 points, at most 2 in the same attribute.
3. **Origin** (native hero only): a home village, a family or a mentor, a trade, and one person who matters. The trade is a field of aptitude as long as the character stays a Villager.
4. **First job** (native hero only).

| Start | What it brings |
|---|---|
| **Villager 5** | The "Villager 5" part of the conditions of other jobs is already met; 8 **silver** instead of 3; a roof and people who know them in the home village |
| **Explorer 5** | A porter or guide's apprentice, who has followed parties without fighting: Form Party, Item Box, aptitude in labyrinths, party effect. Their Villager job stayed at level 3 |

5. **Equipment.** Club, ordinary clothes, 3 **silver**. A native also has a grey **mana stone** and three days of food.

## 4. Jobs

### 4.1 One job, one level

A person has **one active job**. **Each job has its own level**, from 1 to 99. A job that is set aside keeps its level but gives nothing until it is active again.

**Rank** measures the level by tens and is used everywhere:

| Level | 1–9 | 10–19 | 20–29 | 30–39 | 40–49 | 50–59 | 60–69 | 70–79 | 80–89 | 90–99 |
|---|---|---|---|---|---|---|---|---|---|---|
| Rank | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 |

**Combat Rank** is what the job is worth in a fight: it sets Accuracy, Evasion and the number of weapon dice. It equals the Rank, except for **civilian** jobs (Villager, Merchant, Herbalist, Cook, Blacksmith, Slave Merchant), where it is **half the Rank, rounded up**. A level 30 farmer is as sturdy as a level 30 Warrior, but does not fight like one.

A job gives:

- **Growth** (personal): the first attribute listed gains **+1 at each Rank after the first**, the second **+1 at Ranks 3, 5, 7 and 9**.
- A **party effect**: a bonus to one attribute for **every member of the party**. For each attribute, only the best effect in the party counts, so a mixed party is stronger.
- **Skills**, at levels 1, 10 and 30, and **fields** of aptitude.

### 4.2 What people know

| Category | What the inhabitants know |
|---|---|
| **Common** jobs | Everyone knows the name; the guild explains the condition |
| **Guarded** jobs | The name is known; a guild, a people or a noble house keeps the condition to itself |
| **Secret** jobs | Neither the name nor the existence. At most a legend, taken for a tale |

No inhabitant ever explains a secret job. The conditions are in [SECRETS.md](SECRETS.md), which is not for the player.

### 4.3 Unlocking and changing a job

A job is **unlocked** as soon as its condition is met, even if nobody notices. Changing requires a **job altar**, kept by a guild:

1. Someone must **name the job aloud**. The altar never lists what is available.
2. If the job is unlocked, it becomes active, at level 1 the first time. Otherwise nothing happens, and the fee is lost.
3. The fee is 5 silver for a common job. The keeper of a guarded job sets their own price: money, service, oath.

HP, MP, Rank and Accuracy follow the new level: a level 30 Warrior who becomes a Mage is a beginner again. This is why most people keep one job for life.

**Secret jobs for a native.** When a secret condition is met, the character has a strange dream: a clue, never the name. They must find the name in the world (a legend, a ruin, a forbidden book) and speak it at an altar. Doing so in front of witnesses has consequences.

### 4.4 Common jobs

| Job | Condition | Growth | Party effect | Fields |
|---|---|---|---|---|
| **Villager** | Everyone, from childhood | VIT, SPI | none | Everyday life, their trade |
| **Explorer** | Enter a labyrinth | AGI, VIT | AGI +1 | Orientation, traps, labyrinths |
| **Warrior** | Villager 5, defeat a monster in melee | STR, VIT | STR +1 | Melee weapons, forcing, intimidation |
| **Swordsman** | Villager 5, defeat a monster with a sword | DEX, AGI | DEX +1 | Swords, acrobatics, reading an opponent |
| **Archer** | Villager 5, defeat a monster at range | DEX, AGI | DEX +1 | Bows, tracking, noticing |
| **Merchant** | Villager 5, earn 10 silver by trading | SPI, INT | SPI +1 | Trade, appraising by eye, persuasion |
| **Herbalist** | Villager 5, gather 10 medicinal plants | INT, DEX | INT +1 | Plants, remedies, poisons |
| **Cook** | Villager 5, cook 10 meals from monster drops | DEX, VIT | VIT +1 | Cooking, supplies, hospitality |
| **Monk** | Villager 5, defeat a monster bare-handed | VIT, SPI | VIT +2 | Unarmed combat, meditation, endurance |

### 4.5 Guarded jobs

| Job | Condition | Kept by | Growth | Party effect | Fields |
|---|---|---|---|---|---|
| **Mage** | INT 4, and survive a magical attack that left you at 5 HP or less | Mages' tower | INT, SPI | INT +2 | Magic, scholarship |
| **Priest** | Monk 10, a night of prayer in a sanctuary | The temple | SPI, INT | SPI +2 | Healing, religion, comfort |
| **Blacksmith** | Dwarf, Explorer 10 | Dwarven clans | STR, DEX | STR +1 | Forge, metals, equipment |
| **Beast Warrior** | Wolfkin or Catkin, Warrior 10 | Beastfolk clans | AGI, STR | AGI +2 | Tracking, instinct, melee |
| **Thief** | Villager 5, steal three times unseen | The underworld | AGI, DEX | AGI +1 | Stealth, locks, pickpocketing |
| **Slave Merchant** | Merchant 10, sponsored by a slave merchant | Slave merchants | SPI, INT | SPI +1 | Contracts, law, judging people |
| **Knight** | Warrior 30, dubbed by a noble | The nobility | VIT, STR | VIT +3 | War, etiquette, command, riding |
| **Adventurer** | Explorer 50 | Explorers' guild | AGI, VIT | AGI +3 | As Explorer, plus wilderness |
| **Outlaw** | Automatic, see 9.2 | Nobody | AGI, STR | none | Ambush, intimidation |

### 4.6 Skills

A skill uses the Rank of its own job. The cost in MP is in brackets; "–" means always active.

| Job | Level 1 | Level 10 | Level 30 |
|---|---|---|---|
| Villager | none | **Common Sense** (–): once per day, reroll an everyday check | **Pillar of the Village** (–): checks with ordinary people are favorable |
| Explorer | **Form Party** (–): see 7.1. **Item Box** (–): magical space of 10 slots per Rank; a slot holds 1 item or 10 identical drops | **Labyrinth Walk** (5): takes the party to the entrance or to a visited calm room of the same labyrinth; not in a fight | **Sense Floor** (4): direction of the calm room and the boss room; the next exploration check is favorable |
| Warrior | **Power Strike** (2 + Rank): attack with half as many weapon dice again, rounded up | **Taunt** (3): one enemy must target you until your next turn | **Sweep** (4 + Rank): attack two enemies |
| Swordsman | **Precise Thrust** (2 + Rank): attack ignoring Defense | **Parry** (3): reaction, +4 Evasion against one attack | **Double Cut** (4 + Rank): two attacks |
| Archer | **Aimed Shot** (2 + Rank): favorable attack | **Pinning Shot** (3 + Rank): attack; on a hit, the target cannot move on its next turn | **Rain of Arrows** (4 + 2 × Rank): attack every enemy, damage halved |
| Merchant | **Reckoning** (–): knows the usual price of any ordinary item | **Haggle** (–): prices 10% better, buying and selling | **Trade Network** (–): once per week, find a buyer or a seller for a rare item |
| Herbalist | **Make Remedy** (2): 1 plant into 1 basic remedy | **Make Potion** (4): 3 plants into 1 potion or antidote | **Concentrate** (6): 5 plants into 1 elixir |
| Cook | **Hearty Meal** (2): the party recovers 5 extra HP per Rank at the next rest | **Festive Dish** (4): +1 to one attribute for the party until the next day, once per day | **Monster Cuisine** (–): 1 extra edible ordinary drop per fight |
| Monk | **Iron Fist** (–): bare hands count as a d6 weapon of the Tier usual at your Rank | **Inner Breath** (2 + Rank): recover (Rank)d6 + VIT HP | **Diamond Body** (6): Defense + Rank for the fight |
| Mage | **Bolt** (2 + Rank), in one element of your choice | **Storm** (4 + 2 × Rank); a second element | **Wall** (4 + Rank); a third element |
| Priest | **Heal** (2 + Rank) | **Purify** (4): removes a condition | **Group Heal** (4 + 2 × Rank) |
| Blacksmith | **Forge** (4): equipment, up to the Tier usual at your Rank | **Card Fusion** (6): see 8.3 | **Reforge** (10): raises an item by one Tier, up to the Tier you can forge |
| Beast Warrior | **Pounce** (3): change row and attack; favorable during the first round | **Frenzy** (6): for the fight, two attacks per turn, Evasion −3 | **Wild Howl** (8): enemies of a lower Rank are Frightened for one turn |
| Thief | **Steal** (3): opposed DEX check; takes its ordinary drop from a living monster | **Vanish** (5): leave an enemy's sight; your next attack is favorable | **Treasure Nose** (–): the range of rare drops is 2–9 instead of 2–5 |
| Slave Merchant | **Bond Writing** (4): writes, transfers or erases a slave bond on a Soul Card, with the lawful agreement of the owner and an official deed | **Judge of People** (3): estimates a person's level within 5, and their job if it is common | **Network of Houses** (–): once per week, find a slave with a given job or species for sale |
| Knight | **Guard** (2): reaction, take a blow meant for an ally | **Rally** (6): the party's attacks are favorable for one round | **Bulwark** (8): reaction, the party halves the damage of an attack on several targets |
| Adventurer | **Field Walk** (8): takes the party to a visited town, through a guild wall | **Greater Item Box** (–): Item Box of 20 slots per Rank | **Pathfinder** (–): the party is never surprised in a labyrinth |
| Outlaw | **Dirty Trick** (3): attack; on a hit, the target is Blinded for one turn | **Hideout** (–): a safe place in each region | To be written |

## 5. Experience

- A defeated monster gives **10 XP × (its level + 4)**; a boss ten times as much. The total is divided equally among the living members of the party.
- A monster 10 levels or more below the character gives them half; 20 or more, nothing.
- Going from level L to L + 1 costs **L × (50 + L²) XP**: 51 at level 1, 1,500 at level 10, 28,500 at level 30, 127,500 at level 50.
- The active job receives the XP. Quests and feats: 50 XP × the level of the task, for the party to share.
- **Living is enough to progress.** A full year of practicing one's active job, without a fight, is worth about **one level** for an adult, up to level 30 in a civilian job and level 10 in another. Beyond that, it takes fights or feats. During play, count one level per full year of downtime.

*What it means for the world: a young adult is level 5, a farmer of 40 is easily a level 30 Villager without having fought once. In a labyrinth, everything goes faster and people die: a full-time hunter in a party of four goes from level 5 to 10 in two weeks, reaches 30 in seven months, 50 in two and a half years and 99 in eighteen, without a wound or a day off. Real hunters take far longer.*

## 6. Combat

### 6.1 Turns and positions

Each side rolls initiative with its best AGI. The winning side acts first, in the order it likes; then the other. This makes one **round**. A surprised side loses its first turn.

Each side has a **front row** and a **back row**. Melee weapons strike from the front row at the enemy front row; ranged weapons and magic reach everything. If a front row is empty, its back row becomes the front row.

On your turn: **one action** and **one move** (change row, stand up, draw something). One **reaction** per round, if a skill gives one.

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
| **Storm** | Every enemy: the damage of a Bolt, halved |
| **Wall** | Until your next turn, an enemy who attacks in melee takes (Rank)d6 each time |
| **Heal** / **Group Heal** | One ally recovers (Rank)d6 + SPI + Tier of the staff / every ally recovers half of it |

**Elements**: Fire, Water, Wind, Earth. Light and Dark exist, but no known job teaches them. A **weakness** multiplies damage by 1.5, a **resistance** halves it, an **immunity** cancels it.

**Chanting**: every spell is chanted aloud. It is declared on your turn and takes effect **at the end of the round** (a Wall then lasts until the end of the next round). A caster who takes damage before then makes a SPI check, with aptitude, against 12 + Rank of the attacker; on a failure the spell and its MP are lost.

### 6.4 Conditions

| Condition | Effect | Ends |
|---|---|---|
| **Poisoned** | Loses 2 HP × Rank of the source at the end of each turn; outside a fight, each hour | Antidote, Purify, or a Normal VIT check each hour |
| **Paralyzed** | No action; attacks against it are favorable | Normal VIT check at the end of each turn |
| **Asleep** | As Paralyzed | Damage, or an ally's action |
| **Silenced** | No spells | End of the fight, Purify |
| **Blinded** | Attacks unfavorable | One turn, unless stated |
| **Frightened** | Attacks unfavorable, cannot move to the front row | One turn, unless stated |
| **Petrified** | Out of play, takes no damage | Purify by a Priest of Rank 3, or a rare remedy |

### 6.5 Fleeing, falling, dying

- **Fleeing** is the party's whole turn: 2d10 + AGI of its slowest member against 10 + the enemies' best Accuracy. On a failure, the turn is lost. Nobody flees a boss room.
- **0 HP**: the character is **down**. At the end of each of their turns, Normal VIT check. The second success stabilizes them; the third failure is death. Any healing puts them back up.
- The dead do not come back. A body left in a labyrinth is absorbed within the hour.

### 6.6 Rest

| Rest | Recovered |
|---|---|
| **Pause**: 1 hour in a calm place, twice per day at most | A quarter of the maximum HP and MP |
| **Night**: 8 hours in shelter, with a meal | All HP and MP |
| **Rough night**: outdoors, or without food | Half of the maximum HP and MP |

## 7. Parties and companions

### 7.1 The party

A **party** has at most **6 members**. It is a magical bond created by **Form Party**; only its members share XP and party effects. Once formed, it holds even if the Explorer changes job, until someone leaves it. Without this bond, people may fight side by side, but each earns XP only for the monsters they finish off.

### 7.2 Companions

A companion is a full character who follows the same rules, and always an adult. Most join by **contract**, registered at a guild: a share of the loot, a wage, or a common goal; they are free to leave. Others are slaves (7.3).

A companion has a goal, a limit they will not cross, and a **Trust** score from 0 to 5, starting at 1:

- +1 for a promise kept, a rescue, or progress toward their goal (each once per adventure);
- −1 for a danger hidden from them, an unfair share, or a limit crossed;
- at 3 they confide a secret; at 5 they stay without a contract; at 0 they leave.

### 7.3 Slaves

Slavery is legal and ordinary in this world. The rules describe the institution without judging it; the campaign decides what light it shows it in. Only adults can be enslaved or sold.

**Becoming a slave.** By debt (first of all an unpaid tax), by selling oneself to support one's family, by sentence, or by capture in war. A **Slave Merchant** writes the bond on the Soul Card, which from then on names the **owner**. Without this inscription, holding someone is a kidnapping, thus a crime (9.2).

**Buying.** A slave is a distant goal: hunting on the first floors brings in a few hundred copper a day, and 1 gold is 10,000 copper. Usual prices, before haggling; the seller announces the job but, like everyone, can only estimate the level:

| Slave | Price |
|---|---|
| Low-end: no useful job, wounded or troublesome | 5 gold |
| Useful trade, no combat | 8 to 15 gold |
| Able to fight in a labyrinth | 20 to 30 gold |
| Exceptional: a combat job already trained, along with looks, languages or training in service | 60 gold and more |

**What the law says.**

- The owner owes food, clothing, shelter and care, and answers for damage done on their orders.
- The owner has the right to the slave's work, loot and equipment. A slave may own what the owner lets them keep.
- A slave can refuse any order, and bears the consequences. The owner punishes as they see fit, **up to putting the slave to death**.
- A slave who commits a crime on orders becomes an Outlaw all the same, and so does the owner who gave the order.
- Killing or stealing someone else's slave is a crime against their owner.
- A slave who runs away is wanted: their card gives them away at the first reading. **A slave who kills their owner is sentenced to death**, and everyone knows it. An owner's death is no way out either: see the end of the bond.

**In the party.** A slave is a full character: they join through Form Party, receive their share of XP and party effects, and change job at an altar like anyone. They can be a companion as much as someone under contract can.

**How they behave: the GM decides.** Nothing forces obedience by magic, and no roll decides it. A slave is a person with a character, a past and goals, who knows what disobedience costs: they obey most of the time, and **revolt is very rare**, the last resort of someone with nothing left to lose. Between the two there is everything else: dragging one's feet, silence, a lie, zeal, affection. Trust is there to guide the GM:

| Trust | Usual attitude |
|---|---|
| 0 | Obeys to the letter, hides what they know; may think of escape |
| 1–2 | Does the work, without initiative; keeps an eye on their own safety |
| 3–4 | Gives advice, warns, takes risks for the party |
| 5 | Loyal: would stay even if freed |

It usually starts at 1, or 0 after bad treatment. It moves as in 7.2, and good treatment counts more here, because it is not expected: sharing the owner's table, good equipment, a say in decisions, a promise of freedom kept. Unlike a contract, Trust 0 does not end the bond.

**The end of the bond.** The owner may **free** a slave at any time, through a Slave Merchant, for 10 silver. When the owner dies, their **will**, kept on the Soul Card, decides: slaves are freed, bequeathed or put to death. **Without a will, they are put to death.** A slave therefore has every reason to keep their owner alive, and to ask whether a will exists: writing one that frees them is a strong mark of good treatment. The hero may write or change theirs with any Slave Merchant, for 1 silver.

**And the hero?** The same laws apply to them: a debt or a sentence may make them a slave.

## 8. Loot and equipment

### 8.1 What monsters leave

A defeated monster turns into smoke. It leaves:

- its **ordinary drop**, always: hide, meat, herb, ore… worth 5 + 2 × its level in copper;
- on a d100: on 1, its **monster card**; on 2–5, its **rare drop**, worth ten times as much;
- one charge in the party's **mana stone**.

**Mana stones** absorb the magic of defeated monsters; their color shows the charges. Tools, lamps and altars run on them, so guilds buy them:

| Color | Grey | Red | Orange | Yellow | Green | Blue | White |
|---|---|---|---|---|---|---|---|
| Charges | 0 | 10 | 50 | 200 | 1,000 | 5,000 | 20,000 |
| Price | 5 copper | 1 silver | 5 silver | 20 silver | 1 gold | 5 gold | 20 gold |

Only the color reached is paid. Two stones cannot be merged.

### 8.2 Equipment

Slots on the body: weapon, off hand, body, head, hands, feet, accessory.

| **Tier** | Material | Usual at Rank | Price of a weapon |
|---|---|---|---|
| 1 | Copper, leather | 1 | 3 silver |
| 2 | Iron, hardened leather | 2–3 | 15 silver |
| 3 | Steel, scales | 4–5 | 80 silver |
| 4 | Damascus steel, wyvern hide | 6–7 | 5 gold |
| 5 | Mithril | 8–9 | 40 gold |
| 6 | Orichalcum | 10 | Not for sale |

| Weapon | Die | Notes |
|---|---|---|
| Unarmed, club | d4 | Tier 0 |
| Dagger | d4 | +1 Accuracy |
| Staff | d4 | Adds its Tier to spells |
| Short sword | d6 | |
| Spear | d6 | Can strike from the back row |
| Long sword, mace, axe | d8 | |
| Two-handed sword or axe | d10 | Two hands, −1 Accuracy |
| Bow | d6 | Two hands, ranged |

| Armor | Defense | Notes | Price, compared with a weapon of the same Tier |
|---|---|---|---|
| Light body armor | Tier | | × 1 |
| Medium body armor | 2 × Tier | −1 Evasion | × 1.5 |
| Heavy body armor | 3 × Tier | −3 Evasion, stealth unfavorable; Warrior, Knight and Blacksmith only | × 3 |
| Helmet, gloves, boots | +1 in all, from the first one worn | | × 0.3 each |
| Shield | none | +1 Evasion | × 0.5 |

A shop buys at half price.

### 8.3 Item slots and monster cards

Some items have **card slots**, which hold **monster cards** and give the item their power. **Nobody can see these slots**: people only know that some items "take" a card and others break.

- When an item is made or found, the GM secretly rolls 1d10: 1–6 no slot, 7–8 one, 9 two, 10 three; never more than its Tier.
- **Card Fusion**: if the item has a free slot and the card has a power for this kind of item, it succeeds. **Otherwise the item and the card are destroyed.** Blind fusion therefore fails six times out of ten, and equipment with a power costs a fortune.

| Card | On a weapon | On armor or an accessory |
|---|---|---|
| Slime | Ignores 1 Defense per Rank | Weapon damage taken −1 per 2 Ranks, rounded up |
| Rabbit | +1 Accuracy | +1 Evasion |
| Goblin | Critical hit on 17 or more | +2 initiative |
| Bee | Poisons on a critical hit | Immunity to poison |
| Bat | Recovers 1 HP per Rank on a hit | Night vision |
| Kobold | Doubles the power of another card on the item | The same |
| Fire, water, wind, earth spirit | Damage of that element | Resistance to that element |
| Mandrake | Puts to sleep on a critical hit | Immunity to sleep |
| Tortoise | No power | +1 Defense per 2 Ranks, rounded up |
| Mind-eater | Recovers 1 MP per 2 Ranks on a hit, rounded up | +2 maximum MP per Rank |

Rank here is the wearer's. Two cards of the same name on one character do not add up.

### 8.4 Money

1 **gold** = 100 **silver**; 1 silver = 100 **copper**.

| Goods and services | Price |
|---|---|
| Day of unskilled work | 1 silver |
| Meal / night at an inn | 15 / 50 copper |
| Basic remedy (recovers 1d6 + 3 HP) | 40 copper |
| Potion (recovers 3d6 + 5 HP) | 3 silver |
| Antidote | 1 silver |
| Entry to a labyrinth, per person | 20 copper |
| Transport by an Adventurer, per person | 5 silver |
| Fusion by a Blacksmith, no refund | 10 silver |

## 9. Society

### 9.1 The Soul Card

An official draws the **Soul Card** out of a person's chest with a short formula; it goes back when released. It cannot be forged. It shows **name, species, age, active job, party and legal standing** (free, slave and the name of their owner, or Outlaw). It shows **neither level nor skills**: a level is guessed from equipment, reputation or the size of an Item Box, and asking is rude. A person feels their own level rise but could not give the number; only the player reads the sheet.

Cards are read at town gates, at guild counters, for contracts and by the watch.

### 9.2 Crime

Whoever kills or robs an inhabitant without lawful reason, with a witness or not, becomes an **Outlaw**: this job is forced on them, at level 1 or at the level they already had in it, and their card says so. A petty theft does not count. An Outlaw has no protection: anyone may kill them, and their card brings a bounty of at least 5 silver per Rank. Self-defense, war, a judged duel and killing an Outlaw are lawful. Only the pardon of a noble or of the temple cleanses an Outlaw.

### 9.3 Powers

- **Guilds**: Explorers (labyrinths, contracts, transport), Merchants, Craftsmen, Mages' tower. They keep the altars.
- **Nobility**: holds its land on one condition, keeping its labyrinths in check. Whoever destroys a labyrinth may be ennobled; whoever lets one overflow loses their title.
- **Temple**: healing, sanctuaries, pardon.

## 10. Labyrinths

### 10.1 What they are

A **labyrinth** is alive. It is born under the earth, opens a mouth, lures living beings with its treasures and feeds on them. It gains floors as years go by. Left alone, it **overflows**: its monsters come out. On its last floor beats its **heart**. When the **heart guardian**, the last boss, is defeated, the labyrinth dies, puts everyone outside and leaves a treasure.

A young labyrinth has about 10 floors, a mature one 30 to 50. The deepest is said to have 99.

### 10.2 Exploring a floor

**The monsters of floor N are level N.** Each floor has a dominant species (three encounters out of four); the others come from the floors above.

| Floor | 1–2 | 3–5 | 6–10 | 11–20 | 21–30 | 31+ |
|---|---|---|---|---|---|---|
| Monsters per encounter | 1 | 1–2 | 2–3 | 2–4 | 3–5 | 4–6 |

A floor has a **progress track** of 6 boxes. Exploring advances in **stretches** of about 30 minutes. For each one, a member makes an INT or AGI check (field: labyrinths) against 12 + Rank of the floor:

| Result | Effect |
|---|---|
| Critical success | 3 boxes and a find |
| Success by 5 or more | 2 boxes |
| Success | 1 box |
| Failure | No box, and an encounter |
| Critical failure | No box; trap, ambush or dead end |

After a success, roll 1d10: on 1–4, an encounter. At the 3rd box the party finds the **calm room**, which no monster enters; at the 6th, the **boss room**. A completed floor stays mapped.

### 10.3 Bosses

A boss guards the way to the next floor. It fights alone down to floor 10, then with one or two ordinary monsters. It returns an hour after its defeat. A party going down on foot must beat it again; Labyrinth Walk avoids it.

### 10.4 Hunting

On a mapped floor whose level is at least 5 below that of its weakest member, a party may **hunt** for half a day without playing each fight, twice per day at most. One check, as for exploring:

| Result | Monsters defeated | HP lost by each member |
|---|---|---|
| Success by 5 or more, critical success | 15 | A quarter of the maximum |
| Success | 10 | A quarter |
| Failure | 5 | Half |
| Critical failure | 5, then a real fight, by surprise | Half |

XP and loot as usual. A party can only start a hunt if every member has more HP than half their maximum.

## 11. Monsters

A monster of level N is worth about a person of level N + 4: on floor 1, a level 5 adult with a club wins one duel out of two. **A level 1 Villager does not survive a labyrinth.**

| Value | Ordinary monster of level N | Boss of floor N |
|---|---|---|
| HP | 24 + 2 × N | Six times as much |
| Accuracy | 4 + Rank | The same |
| Evasion | 10 + Rank | The same |
| Defense | Rank | Rank + 1 |
| Damage | (Rank)d6 + Rank + 3, minus Defense | The same |
| Attacks per turn | 1 | 2; 3 from floor 11 |
| Other checks | 2d10 + 3 + Rank | The same, favorable |

Then each species gets a weakness and a peculiarity. For the first floors:

| Species | Weakness | Peculiarity |
|---|---|---|
| **Moss Slime** | Fire | Halves the damage of d4 weapons |
| **Horned Rabbit** | Wind | +1 Evasion, −3 HP; its first attack is favorable |
| **Thicket Goblin** | Fire | Attacks the most wounded |
| **Cave Bat** | Wind | −3 HP; reaches the back row |
| **Green Caterpillar** | Fire | Once per fight, web: one target loses its next action |
| **Needle Bee** | Wind | Reaches the back row; its critical hits poison |
| **Kobold Digger** | Water | One more than the table says; damage −1 per Rank |
| **Mandrake** | Fire | Screams as it dies: Normal VIT check or Asleep, for everyone |
| **Stone Tortoise** | Water | Defense + 2 × Rank, Evasion −2 |
| **Mist Wolf** | Earth | Favorable attack if another wolf has the same target |

---

# Part II: Isekai mode

*Only for the hero, and only if the Isekai option is on. Without it this whole part does not exist: the hero is an inhabitant like any other.*

## 12. Arriving from another world

The hero comes from our world. They wake up as a **level 1 Villager**, human, with their clothes, a club, 3 silver and knowledge that no one here shares. They understand the common language. They too have a Soul Card: it gives their name and age, and nothing about their origin.

At level 1, a labyrinth kills. Their bonus points (13) are what makes the difference, and levels come fast: a single monster of floor 1 takes them almost to level 2.

Everything in part I applies to them: XP, death, crime, money, chanting. The exceptions are below, and only below.

**They see their own status** by thinking of it: level, attributes, skills, points. No inhabitant can.

## 13. Bonus points and Character Reset

The hero has **30 bonus points** on arrival, and **+1 each time their highest job level sets a new record**.

**Character Reset** costs 1 of these points and cannot be removed. It lets the hero take back all the others and distribute them again among the options below.

- Outside a fight: one minute of concentration, as often as they like.
- In a fight: it takes their **action**.

### 13.1 Bonus skills

When there are several costs, each one is the total for that level, not an addition.

| Option | Cost | Effect |
|---|---|---|
| **Job Setting** | 1 | See the list of your unlocked jobs, **secret ones included**, and change during a reset, without altar or fee |
| **Additional Jobs** | 2 / 6 / 14 / 30 | 2 / 3 / 4 / 5 active jobs; requires Job Setting |
| **Party Job Setting** | 3 | Job Setting for a consenting member of the party; requires Job Setting |
| **Appraisal** | 1 | See the name, species, job and level of a person or a monster; the name, Tier, powers and **card slots** of an item |
| **Accelerated Growth** | 3 / 7 / 15 / 31 | XP × 2 / 3 / 5 / 10, for the whole party |
| **Silent Casting** | 3 | Your spells take effect at once, without a chant |
| **Critical Edge** | 2 / 6 / 14 | Critical hit on 17 / 16 / 15 or more |
| **Mana Flow** | 3 / 9 | Recover 1 / 2 MP per Rank at the end of each of your turns in a fight |
| **Fortune** | 3 / 9 | On the loot d100: card on 1–2 / 1–4, rare drop on 3–12 / 5–24 |
| **Crystallization** | 2 / 6 / 14 | 2 / 5 / 10 charges per monster in the mana stone |
| **Good Bargain** | 3 / 9 | Prices 10% / 25% better, buying and selling; does not add to Haggle |
| **Attribute** | 2 per point | +1 to an attribute, up to +5 each |
| **Warp** | 8 | For 10 MP, a gate that takes the party to a visited town or calm room; not in a fight |

### 13.2 Bonus equipment

It appears on the hero and vanishes when the points are taken back. It cannot be sold, lent or fused.

| Tier of the bonus weapon | 2 | 3 | 4 | 5 | 6 |
|---|---|---|---|---|---|
| Cost | 3 | 7 | 15 | 31 | 63 |

The weapon takes the shape the hero wants. From Tier 5, a hit recovers 1 HP per Rank. A **bonus accessory** costs 5 and holds one power from the armor column of 8.3.

### 13.3 Bonus spells

| Spell | Cost | Effect |
|---|---|---|
| **Starfall** | 10 | Once per day, no chant: spend all your MP (at least 10); every enemy takes 1d6 per 2 MP spent, without element |
| **Last Refuge** | 6 | Once per day, no chant, half your maximum MP: the party leaves a fight, even a boss room, for the last calm room or the entrance |

### 13.4 Two safeguards

- **Growth has a price.** Accelerated Growth, Fortune and Crystallization count only if they were active **from the start to the end** of the fight or the hunt. The best weapon or the fastest growth: that is the choice before each fight.
- **Nothing for free.** A reset restores no HP, no MP and no daily use. If a maximum goes down, the current value is reduced to it.

### 13.5 Several active jobs

- **Character level** is that of the highest active job: it sets HP, MP and Rank. The **Combat Rank** is the best among the active jobs.
- A skill, and the aptitude in a field, use the Rank of their own job.
- For each attribute, only the best growth among the active jobs counts. Party effects follow the usual rule (4.1).
- Each active job receives the full XP; the levels of all active jobs therefore rise together, the lowest fastest.

*Four ways to spend the first 30 points, after Character Reset (1), Job Setting (1) and Appraisal (1):*

| Style | Points |
|---|---|
| Growth | Accelerated Growth × 5 (15), 2 jobs (2), Tier 3 weapon (7), 1 attribute (2); 1 left |
| Slayer | Tier 4 weapon (15), Critical Edge 16 (6), 2 jobs (2), 2 attributes (4) |
| Magic | Starfall (10), Silent Casting (3), Mana Flow (3), 2 jobs (2), INT or SPI + 4 (8); 1 left |
| Fortune | Good Bargain 25% (9), Fortune (3), Crystallization × 5 (6), Tier 3 weapon (7), 2 jobs (2) |

## 14. Living hidden

The hero's powers have no name here.

- The Soul Card shows **one active job**, chosen at each reset. Officials keep registers, and may notice that it has changed.
- A weapon that appears, a spell without a chant, a job changed without an altar: when witnesses understand what they saw, **Rumor** rises by 1, or by 3 in front of a crowd.
- Rumor does not go down by itself. At 3, a guild or a noble asks questions; at 6, someone wants the hero in their service, willing or not; at 10, the temple must decide: messenger or demon.
- A companion at Trust 3 or more can be told the truth. They keep the secret and no longer count as a witness.

## 15. Knowledge from elsewhere

An idea from our world never works by itself: it needs materials, a check, and often a craftsman to convince. It is a project, not an action.

---

# Appendix: a first fight

*Kael, native human, level 5 Villager: STR 4 (human), VIT 4, AGI 4, DEX 4 (three points), INT 3, SPI 3. HP 10 + 12 + 10 = 32, Accuracy +5, Evasion 13. His 8 silver bought a copper short sword (d6, Tier 1) and light armor (Defense 1).*

He enters floor 1. This unlocks the Explorer job; he feels nothing, but the guild had told him.

A Moss Slime: 26 HP, Accuracy +5, Evasion 11, Defense 1. Kael attacks: 12 on the dice + 5 = 17, a hit. Damage: 1d6 (4) + 4 + 2 − 1 = 9. The slime strikes back: 10 + 5 = 15 against 13, a hit; 1d6 (3) + 4 − 1 = 6. He needs three hits to finish it, and leaves about half his HP there. He gains 50 XP out of the 375 that lead to level 6, a jelly worth 7 copper, and one charge in the stone. He goes to rest: a second one would have killed him.
