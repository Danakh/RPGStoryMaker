using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Curses laid by monsters' attacks (<see cref="MonsterAttackDefinition.Curse"/>): the mummy's Rotting Fist, and the
/// lycanthropes' bites — "If the target is a Humanoid, it is subjected to the following effect. Constitution Saving Throw.
/// Failure: The target is cursed. If the cursed target drops to 0 Hit Points, it instead becomes a Werewolf under the GM's
/// control and has 10 Hit Points. Success: The target is immune to this werewolf's curse for 24 hours."
/// </summary>
public sealed partial class Fight
{
    private const string CurseImmunity = "curse";

    /// <summary>A hit by a cursing attack on a party character (every species of the SRD is Humanoid; a Wild Shape beast is not).</summary>
    private void Curse(Combatant attacker, AttackOption option, Combatant target)
    {
        if (option.Curse is not { } curse || !target.IsPlayer || target.Dead)
            return;
        if (curse == MonsterCurse.MummyRot)
        {
            if (Curses.Has(target.Sheet, curse))
                return;
            target.Sheet = Curses.Lay(target.Sheet, curse);
            Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} est maudit ({option.Name[l]}) : plus aucun point de vie récupéré, et son maximum de points de vie diminue de {Curses.MummyRotDecrease} toutes les 24 heures, jusqu’à ce que la malédiction soit levée.",
                $"  {target.Name[l]} is cursed ({option.Name[l]}): no Hit Points can be regained, and their Hit Point maximum decreases by {Curses.MummyRotDecrease} every 24 hours, until the curse is lifted.")),
                LocalizedText.Create(l => l.Pick($"La malédiction de la momie ronge {target.Name[l]}.", $"The mummy’s curse eats into {target.Name[l]}.")));
            return;
        }

        var monster = attacker.Monster!;
        // The immunity of a success lasts 24 hours; the game keeps it for the fight (ImmuneTo), which never lasts that long.
        if (target.WildShapeForm is not null || Curses.Has(target.Sheet, curse, monster.Id) || ImmuneTo(target, attacker, CurseImmunity))
            return;
        var save = RollSave(target, Ability.Constitution, option.CurseDc ?? 10, null);
        var name = Curses.Name(Curses.IdOf(curse, monster.Id));
        Say(LocalizedText.Create(l => $"  {option.Name[l]}{l.Pick(" : ", ": ")}{D20TestText.Describe(save, SaveLabel(target, Ability.Constitution))[l]}"));
        if (save.Success == true)
        {
            MakeImmune(target, attacker, CurseImmunity);
            Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} résiste à la malédiction de {attacker.Name[l]}, et y est immunisé pour 24 heures.",
                $"  {target.Name[l]} resists {attacker.Name[l]}’s curse, and is immune to it for 24 hours.")));
            return;
        }
        target.Sheet = Curses.Lay(target.Sheet, curse, monster.Id);
        Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} est maudit ({name[l]}) : s’il tombe à 0 point de vie, il deviendra {monster.Name[l]} sous le contrôle du MJ, à moins que la malédiction ne soit levée.",
                $"  {target.Name[l]} is cursed ({name[l]}): if they drop to 0 Hit Points, they will become a {monster.Name[l]} under the GM’s control, unless the curse is lifted.")),
            LocalizedText.Create(l => l.Pick($"La morsure de {attacker.Name[l]} transmet sa malédiction à {target.Name[l]}.", $"{attacker.Name[l]}’s bite passes its curse on to {target.Name[l]}.")));
    }

    /// <summary>What the GM narrates when a party character turns into a lycanthrope.</summary>
    private static LocalizedText TurnedHighlight(Combatant target) => LocalizedText.Create(l =>
    {
        var monster = Curses.Lycanthrope(Curses.LycanthropyPrefix + target.BecameMonster)!;
        return l.Pick($"Au lieu de tomber, {target.Name[l]} se transforme en {monster.Name[l]} et se retourne contre le groupe !",
            $"Instead of falling, {target.Name[l]} turns into a {monster.Name[l]} and turns on the party!");
    });

    /// <summary>
    /// A party character cursed with lycanthropy who drops to 0 Hit Points becomes a lycanthrope with 10 Hit Points: out of the
    /// party for good (<see cref="Combatant.Dead"/>, <see cref="Combatant.BecameMonster"/>), and a new enemy where they stood,
    /// acting right after them. Returns the consequence for the log, or null when the character is not cursed.
    /// </summary>
    private LocalizedText? BecomeLycanthrope(Combatant target)
    {
        if (!target.IsPlayer || target.WildShapeForm is not null || Curses.LycanthropyOf(target.Sheet) is not { } monster)
            return null;
        target.HitPoints = 0;
        target.TemporaryHitPoints = 0;
        target.Dead = true;
        target.BecameMonster = monster.Id;
        target.Sheet = target.Sheet with { BecameMonster = monster.Id };
        As(target, () => EndConcentration(new("transformé", "transformed")));

        int number = 1;
        while (_order.Any(c => c.Id == $"{monster.Id}-{number}"))
            number++;
        var turned = new Combatant($"{monster.Id}-{number}", LocalizedText.Create(l => $"{target.Name[l]} ({monster.Name[l]})"), CombatSide.Enemy, monster)
        {
            HitPoints = Curses.LycanthropeHitPoints,
            MaxHitPoints = monster.HitPoints,
            ArmorClass = monster.ArmorClass,
            InitiativeModifier = target.InitiativeModifier,
            Initiative = target.Initiative,
            Range = (CombatRange)Math.Min((int)CombatRange.Far, target.Advance),
            // The game's rule: a former member of the party is worth no XP.
            SplitFrom = target.Id,
        };
        _monsterOptions[turned.Id] = AttackOptions.ForMonster(monster, () => turned.Conditions);
        int at = _order.IndexOf(target) + 1;
        _order.Insert(at, turned);
        if (at <= _turnIndex)
            _turnIndex++;
        Enemies = [.. Enemies, turned];
        return LocalizedText.Create(l => l.Pick($"lycanthropie : au lieu de tomber à 0 point de vie, devient {monster.Name[l]} sous le contrôle du MJ, avec {Curses.LycanthropeHitPoints} PV",
            $"lycanthropy: instead of dropping to 0 Hit Points, becomes a {monster.Name[l]} under the GM’s control, with {Curses.LycanthropeHitPoints} HP"));
    }
}
