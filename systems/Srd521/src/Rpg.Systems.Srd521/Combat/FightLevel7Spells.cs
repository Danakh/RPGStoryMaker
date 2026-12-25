using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Spells of level 7 that need rules of their own: Conjure Celestial's choice of healing or Searing Light, Divine Word's
/// Hit-Point-tiered save, Etherealness as an escape (like Dimension Door), Forcecage's automatic Restrained, Prismatic Spray's
/// eight rays (handlers registered in <see cref="Fight.SpecialSpells"/> through <see cref="Level7Specials"/>). Resurrection is
/// never used in a fight (<see cref="Magic.Resurrection"/>, <c>Game/Srd521Party.Resurrection.cs</c>), like Raise Dead and
/// Reincarnate.
/// </summary>
public sealed partial class Fight
{
    // ───────────── Prismatic Spray ─────────────

    private static readonly (DamageType Type, string Fr, string En)[] PrismaticColors =
    [
        (DamageType.Fire, "Rouge", "Red"),
        (DamageType.Acid, "Orange", "Orange"),
        (DamageType.Lightning, "Jaune", "Yellow"),
        (DamageType.Poison, "Vert", "Green"),
        (DamageType.Cold, "Bleu", "Blue"),
    ];

    /// <summary>
    /// One of Prismatic Spray's eight rays on <paramref name="target"/> (a 1d8 picks the color; an 8 rerolls as two more rays,
    /// <paramref name="depth"/> bounding the recursion). Simplified: Indigo (6, Restrained) and Violet (7, Blinded) end on a
    /// single repeated save (<see cref="Hold"/>) instead of the SRD's three-success/three-failure race into Petrified, and
    /// Violet's failed save does not teleport the target away.
    /// </summary>
    private void PrismaticRay(SpecialCast cast, Combatant target, int depth)
    {
        if (target.Dead || depth > 3)
            return;
        int color = _random.NextInt(1, 8);
        if (color == 8)
        {
            PrismaticRay(cast, target, depth + 1);
            PrismaticRay(cast, target, depth + 1);
            return;
        }
        if (color <= 5)
        {
            var (type, fr, en) = PrismaticColors[color - 1];
            var result = RollSave(target, Ability.Dexterity, cast.Dc, null, magical: true);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(target, Ability.Dexterity))[l] + $" ({l.Pick(fr, en)})"));
            var (value, text) = RollDamage(DiceExpression.Parse("12d6"), critical: false, greatWeapon: false);
            bool failed = result.Success != true;
            int amount = failed ? value : value / 2;
            if (amount > 0)
                Damage(cast.Caster, SpellSource(cast.Spell, type), target, amount, type, critical: false, LocalizedText.Invariant(text + (failed ? "" : " / 2")));
        }
        else if (color == 6)
        {
            var result = RollSave(target, Ability.Dexterity, cast.Dc, Condition.Restrained, magical: true);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(target, Ability.Dexterity))[l] + " (Indigo)"));
            if (result.Success != true)
            {
                Inflict(target, Condition.Restrained, cast.Spell.Name);
                Hold(target, cast.Dc, Condition.Restrained, Ability.Constitution);
            }
        }
        else
        {
            var result = RollSave(target, Ability.Dexterity, cast.Dc, Condition.Blinded, magical: true);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(target, Ability.Dexterity))[l] + " (Violet)"));
            if (result.Success != true)
            {
                Inflict(target, Condition.Blinded, cast.Spell.Name);
                Hold(target, cast.Dc, Condition.Blinded, Ability.Wisdom);
            }
        }
    }

    /// <summary>The handlers of the level 7 special spells.</summary>
    internal static IReadOnlyList<SpecialSpell> Level7Specials { get; } =
    [
        // Conjure Celestial: each turn you choose, per creature in the Cylinder, Healing Light or Searing Light. Simplified to
        // one choice per cast (the moving Cylinder and its per-creature choices each turn are not modeled): the most wounded
        // party member if any is hurt, else the nearest enemy.
        new("conjure-celestial")
        {
            Cast = (fight, cast) =>
            {
                int ability = fight.Stats().AbilityModifier(cast.Plan.Spell.Ability);
                var wounded = fight.Party.Where(p => !p.Dead && p.HitPoints < p.MaxHitPoints)
                    .OrderBy(p => (double)p.HitPoints / p.MaxHitPoints).FirstOrDefault();
                if (wounded is not null)
                {
                    string healDiceText = cast.Plan.Dice("4d12");
                    var roll = new DiceRoller(fight._random).Roll(DiceExpression.Parse(healDiceText));
                    int amount = Math.Max(0, roll.Total + ability);
                    int healed = fight.Heal(wounded, amount);
                    fight.Say(cast.Line(l => l.Pick(
                        $"lumière guérisseuse : {healDiceText} = {amount} → {wounded.Name[l]} +{healed} PV ({wounded.HitPoints}/{wounded.MaxHitPoints}).",
                        $"healing light: {healDiceText} = {amount} → {wounded.Name[l]} +{healed} HP ({wounded.HitPoints}/{wounded.MaxHitPoints}).")));
                    return;
                }
                var enemy = fight.Enemies.Where(e => !e.Dead).OrderBy(e => fight.DistanceTo(e)).FirstOrDefault();
                if (enemy is null)
                {
                    fight.Say(cast.Line("aucune cible à portée.", "no target in range."));
                    return;
                }
                var result = fight.RollSave(enemy, Ability.Dexterity, cast.Dc, null, magical: true);
                fight.Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(enemy, Ability.Dexterity))[l]));
                var (value, text) = fight.RollDamage(DiceExpression.Parse(cast.Plan.Dice("6d12")), critical: false, greatWeapon: false);
                bool failed = result.Success != true;
                int harmed = failed ? value : value / 2;
                if (harmed > 0)
                    fight.Damage(cast.Caster, SpellSource(cast.Spell, DamageType.Radiant), enemy, harmed, DamageType.Radiant, critical: false,
                        LocalizedText.Invariant(text + (failed ? "" : " / 2")));
            },
        },
        // Divine Word: a Charisma save; on a failure, the Divine Word Effects table reads the target's current Hit Points (the
        // banishment of a Celestial/Elemental/Fey/Fiend is told by the GM). Simplified to one chosen target (the SRD lets the
        // caster choose several); the timed conditions are not counted down (approximated as lasting the rest of the fight).
        new("divine-word")
        {
            NeedsEnemy = true,
            Cast = (fight, cast) =>
            {
                var target = cast.Target!;
                var result = fight.RollSave(target, Ability.Charisma, cast.Dc, null, magical: true);
                fight.Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(target, Ability.Charisma))[l]));
                if (result.Success == true)
                {
                    fight.Say(cast.Line(l => l.Pick($"{target.Name[l]} résiste.", $"{target.Name[l]} resists.")));
                    return;
                }
                if (target.HitPoints <= 20)
                {
                    target.HitPoints = 0;
                    target.Dead = true;
                    fight.Say(cast.Line(l => l.Pick($"{target.Name[l]} meurt (0 à 20 PV).", $"{target.Name[l]} dies (0 to 20 HP).")));
                }
                else if (target.HitPoints <= 30)
                {
                    fight.Inflict(target, Condition.Blinded, cast.Spell.Name);
                    fight.Inflict(target, Condition.Deafened, cast.Spell.Name);
                    fight.Inflict(target, Condition.Stunned, cast.Spell.Name);
                    fight.Say(cast.Line("Aveuglé, Assourdi et Étourdi (1 heure, 21 à 30 PV).", "Blinded, Deafened and Stunned (1 hour, 21 to 30 HP)."));
                }
                else if (target.HitPoints <= 40)
                {
                    fight.Inflict(target, Condition.Blinded, cast.Spell.Name);
                    fight.Inflict(target, Condition.Deafened, cast.Spell.Name);
                    fight.Say(cast.Line("Aveuglé et Assourdi (10 minutes, 31 à 40 PV).", "Blinded and Deafened (10 minutes, 31 to 40 HP)."));
                }
                else if (target.HitPoints <= 50)
                {
                    fight.Inflict(target, Condition.Deafened, cast.Spell.Name);
                    fight.Say(cast.Line("Assourdi (1 minute, 41 à 50 PV).", "Deafened (1 minute, 41 to 50 HP)."));
                }
                else
                {
                    fight.Say(cast.Line(l => l.Pick($"{target.Name[l]} a plus de 50 points de vie : aucun effet.", $"{target.Name[l]} has more than 50 Hit Points: no effect.")));
                }
            },
        },
        // Etherealness: stepping into the Border Ethereal makes material-plane creatures unable to perceive or reach you — the
        // game's rule plays it like Dimension Door (far away from every enemy, no Opportunity Attacks); unlike Dimension
        // Door it is not a teleport, so it is never refused for lack of a far enemy.
        new("etherealness")
        {
            Cast = (fight, cast) =>
            {
                if (fight.Teleport(fight.Actor, 500))
                    return;
                foreach (var enemy in fight.Enemies.Where(e => !e.Dead).ToList())
                {
                    fight.Field.Push(fight.Actor, enemy);
                    fight.Field.Push(fight.Actor, enemy);
                }
                fight.Say(cast.Line("passage dans la Frontière éthérée : hors de portée et de vue des créatures qui n’y sont pas (jusqu’à 8 heures).",
                    "steps into the Border Ethereal: out of the reach and sight of creatures not there too (up to 8 hours)."));
            },
        },
        // Forcecage: no saving throw traps the target (the SRD's escape is a Charisma save against teleportation or interplanar
        // travel, told by the GM, not modeled); it ends with the caster's Concentration like a repeated-save condition.
        new("forcecage")
        {
            NeedsEnemy = true,
            Cast = (fight, cast) =>
            {
                var target = cast.Target!;
                fight.Inflict(target, Condition.Restrained, cast.Spell.Name);
                target.ConcentrationBy = cast.Caster.Id;
                target.SpellConditions = [.. target.SpellConditions, Condition.Restrained.ToString()];
                fight.Say(cast.Line(
                    "aucune façon non magique d’en sortir ; la téléportation ou le voyage interplanaire y réussit avec un JS de Charisme (raconté par le MJ) (Concentration, jusqu’à 1 heure).",
                    "no nonmagical way out; teleportation or interplanar travel needs a Charisma save (told by the GM) (Concentration, up to 1 hour)."));
            },
        },
        // Prismatic Spray: every enemy the Cone reaches takes its own ray (Fight.PrismaticRay).
        new("prismatic-spray")
        {
            Cast = (fight, cast) =>
            {
                foreach (var target in cast.Caught ?? fight.Enemies.Where(e => !e.Dead).ToList())
                {
                    fight.PrismaticRay(cast, target, 0);
                    // A friend caught: the condition ends with the fight at the latest.
                    if (target is { IsPlayer: true, HoldDc: > 0, HoldCondition: { } held } && !target.SpellConditions.Contains(held.ToString()))
                        target.SpellConditions = [.. target.SpellConditions, held.ToString()];
                }
            },
        },
        // Resurrection (Magic.Resurrection, Game.Srd521Party.Resurrection): a 1-hour cast on a dead party member, never during a
        // fight, like Raise Dead and Reincarnate.
        new(Resurrection.ResurrectionEffect) { NoUseInFights = true, Cast = (_, _) => { } },
    ];
}
