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
/// </summary>
public sealed record LingeringArea(CombatRange Band, Ability Ability, int Dc, Condition Condition, LocalizedText Source);

public sealed partial class Fight
{
    private readonly List<LingeringArea> _lingering = [];

    /// <summary>The areas left on the ground in this fight.</summary>
    public IReadOnlyList<LingeringArea> LingeringAreas => _lingering;

    /// <summary>An area stays on the ground (a new one at the same distance with the same condition replaces it).</summary>
    internal void AddLingering(LingeringArea area)
    {
        _lingering.RemoveAll(a => a.Band == area.Band && a.Condition == area.Condition);
        _lingering.Add(area);
        Say(LocalizedText.Create(l => l.Pick(
            $"  {area.Source[l]} couvre le sol ({area.Band.Name()[l]}, Terrain difficile) : un adversaire qui y finit son tour fait un JS de {RulesText.Name(area.Ability)[l]} DD {area.Dc} ou subit l’état {RulesText.Name(area.Condition)[l]}.",
            $"  {area.Source[l]} covers the ground ({area.Band.Name()[l]}, Difficult Terrain): an enemy ending its turn there makes a DC {area.Dc} {RulesText.Name(area.Ability)[l]} save or has the {RulesText.Name(area.Condition)[l]} condition.")));
    }

    /// <summary>Whether <paramref name="c"/> stands on the ground (no Fly Speed), so that an area on the ground reaches it.</summary>
    private bool OnTheGround(Combatant c) => c.IsPlayer ? StatsOf(c).FlySpeed == 0 : c.Monster?.FlySpeed is null or 0;

    /// <summary>The end of an enemy's turn in a lingering area: the save again, or the condition.</summary>
    private void LingeringAtTurnEnd(Combatant c)
    {
        if (!c.IsEnemy || c.Dead || c.HitPoints <= 0 || Absent(c) || !OnTheGround(c))
            return;
        foreach (var area in _lingering.Where(a => a.Band == c.Range).ToList())
        {
            if (c.Conditions.Has(area.Condition) || c.Monster?.ConditionImmunities.Contains(area.Condition) == true)
                continue;
            var result = RollSave(c, area.Ability, area.Dc, area.Condition, magical: true);
            Say(LocalizedText.Create(l => $"  {area.Source[l]}{l.Pick(" : ", ": ")}{D20TestText.Describe(result, SaveLabel(c, area.Ability))[l]}"));
            if (result.Success != true)
                Inflict(c, area.Condition, area.Source);
        }
    }

    /// <summary>
    /// The save of an area as it appears (Grease, an oil poured): each enemy on the ground at <paramref name="band"/> saves or has
    /// the condition; then the area stays (<see cref="AddLingering"/>).
    /// </summary>
    private void LayArea(LingeringArea area)
    {
        foreach (var enemy in Enemies.Where(e => !e.Dead && e.HitPoints > 0 && !Absent(e) && e.Range == area.Band && OnTheGround(e)).ToList())
        {
            if (enemy.Conditions.Has(area.Condition) || enemy.Monster?.ConditionImmunities.Contains(area.Condition) == true)
                continue;
            var result = RollSave(enemy, area.Ability, area.Dc, area.Condition, magical: true);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(enemy, area.Ability))[l]));
            if (result.Success != true)
                Inflict(enemy, area.Condition, area.Source);
        }
        AddLingering(area);
    }

    /// <summary>
    /// An oil poured on the ground (<see cref="LastingItemUse.Poured"/>, Oil of Slipperiness; the Magic action and the oil are
    /// spent): the effect of its spell (Grease) on a 10-foot square before the user, the enemies in melee. The oil has no
    /// save DC of its own: the game's rule takes that of a thrown consumable (8 + Dexterity modifier + Proficiency Bonus).
    /// </summary>
    private void Pour(GearDefinition gear, LastingItemUse use)
    {
        var c = Current;
        var spell = _catalog.Spells[use.Poured!];
        var save = (SpellSaveEffect)spell.Effect!;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} verse {gear.Name[l]} au sol (action Magie) : l’effet de {spell.Name[l].ToLowerInvariant()}.",
            $"{c.Name[l]} pours {gear.Name[l]} on the ground (Magic action): the effect of {spell.Name[l]}.")));
        LayArea(new LingeringArea(CombatRange.Melee, save.Ability, Consumables.ThrowDc(Stats()), save.Condition!.Value, gear.Name));
    }
}
