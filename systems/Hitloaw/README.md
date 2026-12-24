# Rule system: Hitloaw

Id: `hitloaw` (stored in saves, never renamed).

A classic isekai rule system: everybody has a job and levels, labyrinths grow under the kingdoms, monsters turn into smoke and leave loot. A native hero starts at **level 5** (Villager or Explorer), as does one reincarnated from our world; a hero transported or summoned from it starts as a **level 1 Villager**. Some jobs are secret: the people of the world do not know they exist.

**Status: rules v0.2, first playable slice.** The engine plays a native hero, who starts alone and may gain companions during the game, on floors 1 to 99 (fights against monsters and people, Outlaws, duels and bounties, checks, exploration, hunting, rests, trade, monster cards and forging, common, racial, guarded and advanced jobs), in a first country (Arvance: Threewells, Corvelle, the city of Aubrel, Whitestrand, five labyrinths and the road to the Oracle) with eight scenarios: *The Well of Threewells*, four in labyrinths (*The Thousand Steps*, *The Lamps of the Old Gullet*, *The Tide of the Saltgrave*, *The Charcoal Burner's Son*) and three quests (*The Outlaw of the North Road*, *The Winter Ledger*, *The Pilgrims' Road*). What is implemented and what is not: [CLAUDE.md](CLAUDE.md). The CLI, the server and `soroto` offer the system; the public page in the browser does not yet (to be played with a model first).

```powershell
dotnet run --project src/Rpg.Cli -- character list --system hitloaw          # four ready-made characters: Maren, Sive, Dorrik, Ilwen
dotnet run --project src/Rpg.Cli -- character create --system hitloaw --lang fr
dotnet run --project src/Rpg.Cli -- play new Maren --system hitloaw --adventure the-well-of-threewells --preset lmstudio
dotnet run --project src/Rpg.Cli -- combat Maren,Sive --monsters "2 kobold-digger-2" --system hitloaw --seed 1
dotnet run --project src/Rpg.Cli -- combat Maren,Sive --monsters "2 kobold-digger-2" --system hitloaw --formation   # JRPG formation, every member played; in a game: --options formation-fights
dotnet run --project src/Rpg.Cli -- simulate all --system hitloaw             # balance, no model
dotnet run --project src/Rpg.Cli -- play auto Maren --system hitloaw --adventure the-well-of-threewells --llm walkthrough   # no model
```

| Document | Role | Who reads it |
|---|---|---|
| [docs/RULES.md](docs/RULES.md) | The rules: part I applies to everyone, part II only to a hero from our world | Players, GM |
| [docs/SECRETS.md](docs/SECRETS.md) | Secret jobs, their conditions and skills | Engine, and players who accept **spoilers** (the glossary page tells them too) |
| [docs/GLOSSARY.md](docs/GLOSSARY.md) | Official terms in English and French, with their definition | Everyone; authoritative for wording |
| [docs/OPEN_QUESTIONS.md](docs/OPEN_QUESTIONS.md) | Decisions to make, known holes, playtest protocol and log | Designers |

## Origin and license

The world is original; the **mechanics follow *Harem in the Labyrinth of Another World***, which is authoritative for the rules (jobs and their conditions, bonus points, labyrinths, cards, money, slavery). They were taken from its fan wiki, exported in `docs/wiki_reference.jsonl`: a working document kept out of git, since its text belongs to others (Fandom wikis are CC-BY-SA).

What may be used here: rules, numbers, generic words. **No character, place, text or invented name of that work**: monsters, languages, the currency and legendary weapons have their own names in Hitloaw. The numbers of fights are original, as the reference gives almost none. Hitloaw is under the same license as Soroto ([PolyForm Noncommercial 1.0.0](../../LICENSE)), without a statement of its own (`IRuleSystem.Attribution` is empty).
