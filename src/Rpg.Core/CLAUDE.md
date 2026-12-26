# Rpg.Core — dice, random tables, rule systems

Loaded with the root `CLAUDE.md` when working in this folder. Keep it to what is not obvious from the code.

### Dice (`Rpg.Core/Dice`)
- `DiceExpression`: parses `1d20+5`, `d20`, `4d6kh3`, `2d20kl1`, `1d8+1d6-2`. Whitespace allowed around operators only (`1d20 5` is an error). Limits: 100 dice, 1000 sides, 20 terms.
- `RewindableDice`: dice that can be taken back (`Begin`, `Rewind`, `End`), to stop in the middle of something, ask the player and play it again with the answer.
- `DiceRoller(IRandomSource)`: `RollMode.Advantage/Disadvantage` applies to the first plain `1d20` term only (error otherwise). `DiceRollResult.NaturalD20`, `Describe(language)` (dropped dice in parentheses).
- `SeededRandomSource`: xoshiro256** seeded via SplitMix64; `GetState()` / `FromState()` for save/restore. Not thread-safe — one per session. `ScriptedRandomSource`: fixed values, for tests and scripted runs.
- `DiceExpression.Minimum` / `Maximum`: lowest and highest totals.

### Random tables (`Rpg.Core/Tables`)
- `RandomTable<T>` (id, optional `Dice`, `Entries`) and `TableEntry<T>` (`Weight` in a weighted table, `From`..`To` in a table rolled with dice, `Value`, bilingual `Text`, `Table` = id of a sub-table drawn in its place); `RandomTableSet<T>` checks the tables once (unique ids, every die result given exactly once, weights ≥ 1, known sub-tables, no loop → `InvalidDataException` listing every problem) and `Draw(id, IRandomSource)` → `TableResult<T>` (value, text, every `TableRoll`). One format for travel encounters (SRD, below), later loot, random events and wandering monsters.

### Rule systems (`Rpg.Core/Systems`)
- `IRuleSystem`: `Id`, `Name`, `Description`, `Attribution` (license text, empty for content under Soroto's own license, shown by `rpg systems` and the web footer), `Documents`, `Initialize()` (load + validate content at startup). `RuleSystemRegistry`: registration order defines the default system.

