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
/// Spells of level 4 that need rules of their own: Confusion, Phantasmal Killer's recurring damage, Death Ward, Fire Shield,
/// Conjure Minor Elementals, Conjure Woodland Beings, Giant Insect, Dimension Door (handlers registered in
/// <see cref="Fight.SpecialSpells"/> through <see cref="Level4Specials"/>).
/// </summary>
public sealed partial class Fight
{
    // ───────────── Confusion ─────────────

    /// <summary>End of a confused creature's turn: it repeats its Wisdom save, ending the spell on itself on a success.</summary>
    private void EndConfusion(Combatant c)
    {
        if (c.ConfusedDc <= 0 || c.Dead)
            return;
        var result = RollSave(c, Ability.Wisdom, c.ConfusedDc, null, magical: c.IsEnemy);
        Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(c, Ability.Wisdom))[l] + " (Confusion)"));
        if (result.Success == true)
        {
            c.ConfusedDc = 0;
            Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} n’est plus confus.", $"  {c.Name[l]} is no longer confused.")));
        }
    }

    /// <summary>
    /// The start of a confused enemy's turn: a 1d10 of 1 to 6 = it does nothing (the game reads 1 as no action too, and 7–8 as
    /// a normal turn); returns whether the turn is lost.
    /// </summary>
    private bool ConfusedLosesTurn(Combatant c)
    {
        var roll = new DiceRoller(_random).Roll(DiceExpression.Parse("1d10")).Total;
        bool loses = roll <= 6;
        Say(LocalizedText.Create(l => loses
            ? l.Pick($"  {c.Name[l]}, confus (1d10 = {roll}), ne fait rien.", $"  {c.Name[l]}, confused (1d10 = {roll}), does nothing.")
            : l.Pick($"  {c.Name[l]}, confus (1d10 = {roll}), agit à sa guise.", $"  {c.Name[l]}, confused (1d10 = {roll}), acts as it likes.")));
        return loses;
    }

    // ───────────── Phantasmal Killer ─────────────

    /// <summary>A failed repeated save: the damage of the spell again (Phantasmal Killer).</summary>
    private void RecurringDamage(Combatant c)
    {
        if (c.HoldDamage is not { } dice || c.HoldDamageType is not { } type || c.Dead || SpecialDamage(c.HoldSpell, type) is not { } source)
            return;
        var (value, text) = RollDamage(DiceExpression.Parse(dice), critical: false, greatWeapon: false);
        Damage(Player, source, c, value, type, critical: false, LocalizedText.Invariant(text));
    }

    // ───────────── Death Ward ─────────────

    /// <summary>Death Ward on <paramref name="target"/>: dropping to 0 Hit Points leaves 1 instead, and the spell ends.</summary>
    private bool DeathWardSaves(Combatant target)
    {
        if (!target.IsPlayer || !HasEffect(target, "death-ward"))
            return false;
        target.Sheet = Spellcasting.EndEffect(target.Sheet, "death-ward");
        target.HitPoints = 1;
        return true;
    }

    // ───────────── Fire Shield ─────────────

    /// <summary>Fire Shield (the chill shield, Resistance to Fire): a creature hitting the wearer with a melee attack takes 2d8 Cold damage.</summary>
    private void FireShield(Combatant attacker, Combatant target, AttackOption option, int damage)
    {
        if (damage <= 0 || attacker.IsPlayer || attacker.Dead || !option.Melee || !HasEffect(target, "fire-shield") || IsOver
            || SpecialDamage("fire-shield", DamageType.Cold) is not { } source)
            return;
        var (value, text) = RollDamage(DiceExpression.Parse("2d8"), critical: false, greatWeapon: false);
        Say(LocalizedText.Create(l => l.Pick($"  Bouclier de feu : le bouclier de givre se déchaîne sur {attacker.Name[l]}.", $"  Fire Shield: the chill shield erupts on {attacker.Name[l]}.")));
        Damage(target, source, attacker, value, DamageType.Cold, critical: false, LocalizedText.Invariant(text));
    }

    // ───────────── Conjure Minor Elementals ─────────────

    /// <summary>
    /// Conjure Minor Elementals: an attack of the caster hitting a creature in the Emanation (in melee) deals 2d8 more
    /// (1d8 more per slot level above 4) of the Acid, Cold, Fire or Lightning type the creature fears most.
    /// </summary>
    private void MinorElementalsDamage(Combatant pc, Combatant target, bool critical)
    {
        if (!HasEffect(pc, "conjure-minor-elementals") || target.Dead || !InEmanation(pc, target, 15)
            || !_catalog.Spells.TryGetValue("conjure-minor-elementals", out var spell))
            return;
        DamageType[] types = [DamageType.Fire, DamageType.Cold, DamageType.Lightning, DamageType.Acid];
        var type = types.OrderByDescending(t => DefenseFactor(target, t)).First();
        var dice = SpellUpcast.AddDice("2d8", spell.Upcast?.Dice, Spellcasting.ExtraLevels(pc.Sheet, spell));
        var (value, text) = RollDamage(DiceExpression.Parse(dice), critical, greatWeapon: false);
        Damage(pc, SpellSource(spell, type), target, value, type, critical, LocalizedText.Create(l => $"{spell.Name[l]} {text}"));
    }

    // ───────────── Conjure Woodland Beings ─────────────

    /// <summary>
    /// Conjure Woodland Beings: an enemy entering the Emanation (in melee with the caster), in it when the spell is cast or ending its
    /// turn there makes a Wisdom save (5d8 Force damage, half on a success), once per turn.
    /// </summary>
    private void WoodlandBeings(Combatant enemy)
    {
        foreach (var caster in Party.Where(p => HasEffect(p, "conjure-woodland-beings")).ToList())
            As(caster, () => WoodlandBeingsOf(caster, enemy));
    }

    /// <summary>The Emanation of Conjure Woodland Beings, in feet.</summary>
    private const int WoodlandBeingsFeet = 10;

    private void WoodlandBeingsOf(Combatant caster, Combatant enemy)
    {
        if (enemy.Dead || enemy.IsPlayer || enemy.GuardiansTurn == _turnCounter || IsOver || !InEmanation(caster, enemy, WoodlandBeingsFeet))
            return;
        // Cast from a prepared spell or from a scroll: the spell's own list gives the casting ability.
        if (!_catalog.Spells.TryGetValue("conjure-woodland-beings", out var spell)
            || spell.Lists.Where(Stats().SpellcastingAbilities.ContainsKey).Select(l => (Ability?)Stats().SpellcastingAbilities[l]).FirstOrDefault() is not { } casting)
            return;
        enemy.GuardiansTurn = _turnCounter;
        var dice = DiceExpression.Parse(SpellUpcast.AddDice("5d8", spell.Upcast?.Dice, Spellcasting.ExtraLevels(ActorSheet, spell)));
        var result = RollSave(enemy, Ability.Wisdom, Stats().SpellSaveDc(casting), null, magical: true);
        Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(enemy, Ability.Wisdom))[l] + $" ({spell.Name[l]})"));
        var (value, text) = RollDamage(dice, critical: false, greatWeapon: false);
        bool failed = result.Success != true;
        int amount = failed ? value : value / 2;
        if (amount > 0)
            Damage(caster, SpellSource(spell, DamageType.Force), enemy, amount, DamageType.Force, critical: false, LocalizedText.Invariant(text + (failed ? "" : " / 2")));
    }

    // ───────────── Giant Insect ─────────────

    private void SummonInsect(SpecialCast cast)
    {
        int level = Math.Max(cast.Plan.SlotLevel, cast.Spell.Level);
        if (_catalog.Monsters.GetValueOrDefault(Summons.InsectId(level)) is not { } insect)
            return;
        AddAlly(insect.Name, insect, cast.Caster, "giant-insect:" + cast.Caster.Id, concentrationSpell: cast.Spell.Id);
    }

    /// <summary>The handlers of the level 4 special spells.</summary>
    internal static IReadOnlyList<SpecialSpell> Level4Specials { get; } =
    [
        new("death-ward")
        {
            Cast = (fight, cast) => fight.Say(cast.Line("la première fois que la cible tomberait à 0 point de vie (dans un combat), elle reste à 1 point de vie et le sort prend fin (8 heures).",
                "the first time the target would drop to 0 Hit Points (in a fight) it drops to 1 instead and the spell ends (8 hours).")),
        },
        new("freedom-of-movement")
        {
            Cast = (fight, cast) => fight.Say(cast.Line("Terrain difficile sans effet, ni Vitesse réduite ni état Entravé ou Paralysé par la magie, Vitesse de nage égale à la Vitesse, prise quittée pour 1,50 m de déplacement (1 heure).",
                "unaffected by Difficult Terrain, no Speed reduction nor Paralyzed or Restrained from magic, Swim Speed equal to the Speed, escapes a grapple for 5 feet of movement (1 hour).")),
        },
        new("greater-invisibility")
        {
            Ended = (_, pc) => pc.Conditions = pc.Conditions.Without(Condition.Invisible),
            Cast = (fight, cast) =>
            {
                cast.Caster.Conditions = cast.Caster.Conditions.With(Condition.Invisible);
                fight.Say(cast.Line("Invisible, même en attaquant ou en lançant des sorts (Concentration).", "Invisible, even when attacking or casting spells (Concentration)."));
            },
        },
        new("stoneskin")
        {
            Cast = (fight, cast) => fight.Say(cast.Line("Résistance aux dégâts contondants, perforants et tranchants (Concentration).", "Resistance to Bludgeoning, Piercing and Slashing damage (Concentration).")),
        },
        new("fire-shield")
        {
            Cast = (fight, cast) => fight.Say(cast.Line("bouclier de givre (le jeu choisit toujours celui-ci) : Résistance au feu, un adversaire qui vous touche au corps à corps subit 2d8 dégâts de froid (10 minutes).",
                "chill shield (the game always picks it): Resistance to Fire, a creature hitting you in melee takes 2d8 Cold damage (10 minutes).")),
        },
        new("conjure-minor-elementals")
        {
            Cast = (fight, cast) => fight.Say(cast.Line("vos attaques infligent 2d8 dégâts d’acide, de froid, de feu ou de foudre de plus contre les créatures au contact (Concentration).",
                "your attacks deal 2d8 more Acid, Cold, Fire or Lightning damage against creatures in melee (Concentration).")),
        },
        new("conjure-woodland-beings")
        {
            Cast = (fight, cast) =>
            {
                fight.Say(cast.Line("des esprits de la nature entourent le personnage (Émanation de 3 m, Concentration) : un adversaire au contact effectue un JS de Sagesse quand il y entre ou y termine son tour (5d8 dégâts de force, la moitié en cas de réussite).",
                    "nature spirits surround the character (10-foot Emanation, Concentration): an enemy in melee makes a Wisdom saving throw when it enters or ends its turn there (5d8 Force damage, half on a success)."));
                foreach (var enemy in fight.Enemies.Where(e => !e.Dead && fight.InEmanation(fight.Actor, e, WoodlandBeingsFeet)).ToList())
                    fight.WoodlandBeings(enemy);
            },
        },
        new("giant-insect")
        {
            Cast = (fight, cast) => fight.SummonInsect(cast),
        },
        // A 500-foot teleport: every enemy as far as the battlefield goes, without Opportunity Attacks.
        new("dimension-door")
        {
            Check = (fight, _, _) => fight.Grid is null && fight.Enemies.Where(e => !e.Dead).All(e => fight.DistanceTo(e) >= Far)
                ? new LocalizedText("Tous les adversaires sont déjà loin.", "Every enemy is already far away.") : null,
            Cast = (fight, cast) =>
            {
                if (fight.Teleport(fight.Actor, 500))
                    return;
                foreach (var enemy in fight.Enemies.Where(e => !e.Dead))
                {
                    fight.Field.Push(fight.Actor, enemy);
                    fight.Field.Push(fight.Actor, enemy);
                }
                fight.Say(cast.Line("téléportation à 150 m, loin de chaque adversaire (sans attaque d’Opportunité).", "teleport up to 500 feet, away from every enemy (no Opportunity Attacks)."));
            },
        },
    ];
}
