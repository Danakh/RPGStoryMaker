using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// An area that stays on the ground for the rest of the fight (the Grease spell, an Oil of Slipperiness poured): an enemy
/// ending its turn in <see cref="Band"/> makes the save again or has the condition. The game's reading on bands: the area
/// stays at its distance from the party, and a creature that flies (a Fly Speed) does not touch the ground.
/// An area that deals <paramref name="Damage"/> instead of a condition (Cloudkill, Insect Plague) is held by the Concentration of
/// <paramref name="CasterId"/> on <paramref name="SpellId"/>: it ends with it.
/// </summary>
/// <param name="Condition">The condition of a failed save; null for an area that only hurts (Wall of Fire).</param>
/// <param name="Damage">Damage dice dealt at the end of an enemy's turn there (Wall of Fire, Black Tentacles), half on a success when <paramref name="HalfOnSuccess"/>.</param>
/// <param name="SpellId">The spell that laid it (damage areas); <paramref name="Concentration"/>: it ends with the Concentration.</param>
/// <param name="CasterId">
/// A monster's area (Wall of Fire, Insect Plague cast by a monster), aimed at the party's side: <paramref name="Band"/> is then its
/// distance from that monster, and a creature of the party's side ending its turn at that distance from it is in the area (the
/// game's reading on bands). It ends with the monster's Concentration. Null: an area of the party, aimed at enemies.
/// </param>
public sealed record LingeringArea(CombatRange Band, Ability Ability, int Dc, Condition? Condition, LocalizedText Source,
    string? Damage = null, DamageType? DamageType = null, bool HalfOnSuccess = false, string? SpellId = null, bool Concentration = false,
    string? CasterId = null)
{
    /// <summary>On a map, the squares it covers ("e5"); null on zones, where it is a <see cref="Band"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Squares { get; init; }

    /// <summary>On a map, the party character whose area it is: it ends with their Concentration, not a companion's.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? OwnerId { get; init; }

    /// <summary>On a map, it is Heavily Obscured: nobody sees into it, out of it or through it (<see cref="Fight.CanSee"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Obscures { get; init; }

    /// <summary>It only hides (Fog Cloud): nobody saves against it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Harmless => Damage is null && Condition is null;

    /// <summary>The area's save as the common primitive.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public SaveEffect Save => new(Ability, Dc)
    {
        Damage = Damage is { } damage && DamageType is { } type ? new(damage, type) : null,
        HalfOnSuccess = HalfOnSuccess,
        Condition = Condition is { } condition ? new(condition) : null,
        Magical = true,
    };
}

public sealed partial class Fight
{
    private readonly List<LingeringArea> _lingering = [];

    /// <summary>The areas left on the ground in this fight.</summary>
    public IReadOnlyList<LingeringArea> LingeringAreas => _lingering;

    /// <summary>An area stays on the ground (a new one at the same distance with the same condition replaces it).</summary>
    internal void AddLingering(LingeringArea area)
    {
        _lingering.RemoveAll(a => a.Squares is null && a.Band == area.Band && a.Condition == area.Condition && a.SpellId == area.SpellId && a.CasterId == area.CasterId);
        _lingering.Add(area);
        if (area is { Harmless: true, Squares: { } hidden })
        {
            Say(LocalizedText.Create(l => l.Pick($"  {area.Source[l]} : Visibilité nulle sur {hidden.Count} cases, personne n’y voit ni n’y est vu.", $"  {area.Source[l]}: Heavily Obscured over {hidden.Count} squares, nobody sees into it or out of it.")));
            return;
        }
        if (area.Squares is { } squares)
        {
            Say(LocalizedText.Create(l => l.Pick(
                $"  {area.Source[l]} reste en place ({squares.Count} cases{(area.Damage is null ? ", Terrain difficile" : "")}) : quiconque y finit son tour fait un JS de {RulesText.Name(area.Ability)[l]} DD {area.Dc} ou subit ",
                $"  {area.Source[l]} stays ({squares.Count} squares{(area.Damage is null ? ", Difficult Terrain" : "")}): whoever ends their turn there makes a DC {area.Dc} {RulesText.Name(area.Ability)[l]} save or has ")
                + string.Join(l.Pick(" et ", " and "), new[]
                {
                    area.Damage is null ? null : l.Pick($"{area.Damage} dégâts", $"{area.Damage} damage"),
                    area.Condition is { } given ? l.Pick($"l’état {RulesText.Name(given)[l]}", $"the {RulesText.Name(given)[l]} condition") : null,
                }.OfType<string>()) + "."));
            return;
        }
        if (area.CasterId is not null && CasterOf(area) is { } caster)
        {
            Say(LocalizedText.Create(l => l.Pick(
                $"  {area.Source[l]} reste en place ({area.Band.Name()[l]} de {caster.Name[l]}) : qui y finit son tour fait un JS de {RulesText.Name(area.Ability)[l]} DD {area.Dc} ou subit {area.Damage} dégâts.",
                $"  {area.Source[l]} stays ({area.Band.Name()[l]} from {caster.Name[l]}): whoever ends their turn there makes a DC {area.Dc} {RulesText.Name(area.Ability)[l]} save or takes {area.Damage} damage.")));
            return;
        }
        if (area.Damage is not null)
        {
            Say(LocalizedText.Create(l => l.Pick(
                $"  {area.Source[l]} reste en place ({area.Band.Name()[l]}) : un adversaire qui y finit son tour fait un JS de {RulesText.Name(area.Ability)[l]} DD {area.Dc} ou subit {area.Damage} dégâts{(area.Condition is { } c ? $" et l’état {RulesText.Name(c)[l]}" : "")}.",
                $"  {area.Source[l]} stays ({area.Band.Name()[l]}): an enemy ending its turn there makes a DC {area.Dc} {RulesText.Name(area.Ability)[l]} save or takes {area.Damage} damage{(area.Condition is { } c2 ? $" and has the {RulesText.Name(c2)[l]} condition" : "")}.")));
            return;
        }
        Say(LocalizedText.Create(l => l.Pick(
            $"  {area.Source[l]} couvre le sol ({area.Band.Name()[l]}, Terrain difficile) : un adversaire qui y finit son tour fait un JS de {RulesText.Name(area.Ability)[l]} DD {area.Dc} ou subit l’état {RulesText.Name(area.Condition!.Value)[l]}.",
            $"  {area.Source[l]} covers the ground ({area.Band.Name()[l]}, Difficult Terrain): an enemy ending its turn there makes a DC {area.Dc} {RulesText.Name(area.Ability)[l]} save or has the {RulesText.Name(area.Condition!.Value)[l]} condition.")));
    }

    /// <summary>The areas of the Concentration that ended vanish (Wall of Fire, Black Tentacles).</summary>
    private void EndConcentrationAreas() => _lingering.RemoveAll(a => a.Concentration && a.CasterId is null && (a.OwnerId is null || a.OwnerId == Actor.Id));

    /// <summary>The areas of a monster's Concentration vanish with it.</summary>
    private void EndMonsterAreas(Combatant monster) => _lingering.RemoveAll(a => a.CasterId == monster.Id);

    /// <summary>The monster that laid an area, while it is still in the fight; null for an area of the party.</summary>
    private Combatant? CasterOf(LingeringArea area) => area.CasterId is { } id ? _order.FirstOrDefault(c => c.Id == id && !c.Dead) : null;

    /// <summary>Whether <paramref name="c"/> stands where an area hurts or hinders whoever ends their turn there.</summary>
    internal bool InHarmsWay(Combatant c) => _lingering.Any(a => !a.Harmless && InArea(a, c) && (a.Condition is null || OnTheGround(c)));

    /// <summary>Whether <paramref name="c"/> stands in <paramref name="area"/>: on a map, whoever has a square in it; on zones, an enemy at its distance from the player character, or a creature of the party's side at its distance from the monster that laid it.</summary>
    private bool InArea(LingeringArea area, Combatant c) => area.Squares is { } squares
        ? Grid!.Height(c) < WallSquares && Grid.Space(c).Cells().Any(cell => squares.Contains(cell.ToString()))
        : area.CasterId is null
        ? c.IsEnemy && Distance(Player, c) == area.Band.Feet()
        : c.OnPartySide && CasterOf(area) is { } caster && Distance(caster, c) == area.Band.Feet();

    /// <summary>Whether <paramref name="c"/> stands on the ground (no Fly Speed), so that an area on the ground reaches it.</summary>
    private bool OnTheGround(Combatant c) => CreatureOf(c).FlySpeed == 0 && !c.DragonWingsActive;

    internal bool Airborne(Combatant c) => !OnTheGround(c);

    /// <summary>The end of a turn in a lingering area (an enemy in the party's, a creature of the party's side in a monster's): the save again, or the condition.</summary>
    private void LingeringAtTurnEnd(Combatant c)
    {
        if (c.Dead || c.HitPoints <= 0 || Absent(c))
            return;
        foreach (var area in _lingering.Where(a => !a.Harmless && InArea(a, c)).ToList())
        {
            if (c.Dead || c.HitPoints <= 0)
                break;
            // A condition area lies on the ground; a damage area with no condition (Wall of Fire) reaches fliers too.
            if (area.Condition is not null && !OnTheGround(c))
                continue;
            bool hasCondition = area.Condition is { } cond && (c.Conditions.Has(cond) || ImmuneTo(c, cond));
            if (area.Damage is null && hasCondition)
                continue;
            var result = RollSave(c, area.Ability, area.Dc, area.Condition, magical: true);
            Say(LocalizedText.Create(l => $"  {area.Source[l]}{l.Pick(" : ", ": ")}{D20TestText.Describe(result, SaveLabel(c, area.Ability))[l]}"));
            bool failed = result.Success != true;
            var caster = CasterOf(area) ?? Party.FirstOrDefault(p => p.Id == area.OwnerId) ?? Player;
            if (area.Damage is { } dice && area.DamageType is { } type && SpecialDamage(area.SpellId, type) is { } source)
                SaveDamage(caster, source, c, area.Save, RollDamage(Rpg.Core.Dice.DiceExpression.Parse(dice), critical: false, greatWeapon: false), type, failed);
            if (failed && area.Condition is { } toInflict && !hasCondition && ApplyCondition(c, area.Save, area.Source, caster) && area.Concentration)
            {
                c.SpellConditions = [.. c.SpellConditions, toInflict.ToString()];
                // On a map, a friend caught in the party's own area: freed with its caster's Concentration.
                if (c.OnPartySide && area.CasterId is null)
                    c.ConcentrationBy ??= area.OwnerId;
            }
        }
    }

    /// <summary>The damage source standing for a lingering spell in logs (null when the spell is unknown).</summary>
    private AttackOption? SpecialDamage(string? spellId, DamageType type) =>
        spellId is not null && _catalog.Spells.GetValueOrDefault(spellId) is { } spell ? SpellSource(spell, type) : null;

    /// <summary>
    /// The save of an area as it appears (Grease, an oil poured): each enemy on the ground there saves or has the condition; then
    /// the area stays (<see cref="AddLingering"/>).
    /// </summary>
    private void LayArea(LingeringArea area)
    {
        var areaCondition = area.Condition!.Value;
        foreach (var enemy in (area.Squares is null ? Enemies : _order.Distinct()).Where(e => !e.Dead && e.HitPoints > 0 && !Absent(e) && InArea(area, e) && OnTheGround(e)).ToList())
        {
            if (enemy.Conditions.Has(areaCondition) || ImmuneTo(enemy, areaCondition))
                continue;
            var result = RollSave(enemy, area.Ability, area.Dc, areaCondition, magical: true);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(enemy, area.Ability))[l]));
            if (result.Success != true)
                ApplyCondition(enemy, area.Save, area.Source, Actor);
        }
        AddLingering(area);
    }

    /// <summary>
    /// An oil poured on the ground (<see cref="LastingItemUse.Poured"/>, Oil of Slipperiness; the Magic action and the oil are
    /// spent): the effect of its spell (Grease) on a 10-foot square before the user, the enemies in melee. The oil has no
    /// save DC of its own: the game's rule takes that of a thrown consumable (8 + Dexterity modifier + Proficiency Bonus).
    /// </summary>
    private void Pour(ItemDefinition gear, LastingItemUse use)
    {
        var c = Current;
        var spell = _catalog.Spells[use.Poured!];
        var save = (SpellSaveEffect)spell.Effect!;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} verse {gear.Name[l]} au sol (action Magie) : l’effet de {spell.Name[l].ToLowerInvariant()}.",
            $"{c.Name[l]} pours {gear.Name[l]} on the ground (Magic action): the effect of {spell.Name[l]}.")));
        LayArea(new LingeringArea(CombatRange.Melee, save.Ability, Consumables.ThrowDc(Stats()), save.Condition!.Value, gear.Name) { Squares = Grid is null ? null : Poured(c, save.Shape!) });
    }

    /// <summary>How far the middle of a poured puddle may be: "a 10-foot square" beside the user.</summary>
    private const int PourFeet = 2 * Reach;

    /// <summary>On a map, the square poured beside the user: where it catches the most enemies, or anywhere next to them out of their friends' way.</summary>
    private IReadOnlyList<string> Poured(Combatant c, AreaOfEffect shape)
    {
        if (Aimed is { } chosen)
            CheckAim(c, shape, PourFeet, chosen, _catalog.Spells["grease"].Name);
        var aim = Aimed ?? Place(c, shape, PourFeet)?.Aim
            ?? Rpg.Tactics.GridAims.Squares(Grid!.Map, shape.OnGrid, Grid.Space(c), 1).OrderBy(cell => Laid(c, shape, cell).Caught.Count).Select(cell => (Rpg.Tactics.Cell?)cell).FirstOrDefault()
            ?? Grid.At(c);
        return Written(AreaSquares(c, shape, aim));
    }
}
