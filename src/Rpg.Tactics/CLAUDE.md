# Rpg.Tactics — fights on a grid, without any rule

Loaded with the root `CLAUDE.md` when working in this folder. A generic project (`Rpg.Core` only): squares, terrain, paths, sight, areas. It never knows a creature, a Speed or an attack: the rule system answers through `IGridMover`.

- `TacticalMap`: rows of characters (`Legend`: `.` open, `,` difficult, `~` water, `o` obstacle, `#` wall, `+` / `/` / `=` closed / open / locked door, `v` pit of `PitFeet`; `CeilingFeet`, 0 = open sky, by theme in `MapThemes.Ceiling`), at most 30×30, never changed once made (`With(cells, terrain)` gives another one: a door opened); saved as it is. An obstacle and a pit stop steps but not sight; a wall and a door not open stop both.
- `Cell`: written "e5" (`Cell.TryParse`), everywhere a player or a save reads it. A creature's position is its **anchor**, the top left square of its `Footprint` (its side in squares).
- `CellRange`: squares written by hand, "c3:e5, g2". `TacticalMap.PartyZone`, `FoeZone`, `Features` (what the place is known by, the name with its article) are only filled by a map someone drew.
- `GridPaths.Flood`: one flood gives every square within a budget, its cost and the way to it (`ReachMap.PathTo`): the squares shown to the player and the tactics read the same one. A step takes the dearest square of the space it enters; a diagonal never cuts a corner `IGridMover.CanPassCorner` refuses.
- `GridSight`: lines from corner to corner, taken 0.1 inside the squares (otherwise a line runs between two walls side by side). `Visible` is the same both ways; `Cover` is the game's own reading (the SRD gives none for squares).
- `GridAreas`: a square is in an area when its center is, and when the origin sees it (`Template`: the geometry, then sight; `AreaShape.Wall` is a line laid across the aim). `GridAims`: the squares an area can be aimed at from a creature's space and a range; the rules and the web page read the same two.
- `MapGenerator`: a theme (`MapThemes`) and the game's dice give the map. A lane as wide as the largest creature always crosses it; closed pockets are filled. Tested on many seeds per theme: keep it so when adding one.
- `IGridTopology`: squares today, hexes for milestone 6.
