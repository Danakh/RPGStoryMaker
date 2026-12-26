using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Monsters that cast spells (<see cref="MonsterDefinition.Spells"/>), with the stat block's DC and attack bonus and a daily
/// limit counted on the combatant (per spell, or per pool: Divine Aid): a spell attack (Guiding Bolt's Advantage on the next
/// attack against its target), rays (Scorching Ray), a saving throw (damage and/or a condition, on one creature or an area —
/// played as a monster action, <see cref="MonsterSaveAttackDefinition"/>; an area that lingers, Wall of Fire or Insect
/// Plague, stays at its distance from the monster while it concentrates: <see cref="LingeringArea.CasterId"/>), Magic
/// Missile's darts, Command, Sleep, Invisibility on itself (ended by its attack roll, damage or spell), Spirit Guardians,
/// Dispel Magic on an Incapacitated ally held by a party character's spell, and the special spells whose handler is written
/// for any caster (<see cref="SpecialSpell.ForMonsters"/>: Harm, Power Word Stun); as a Bonus Action, healing on a Bloodied
/// ally (Divine Aid's Healing Word, Unicorn’s Blessing), Spiritual Weapon, which strikes again as a Bonus Action on later
/// turns, Bless before its action (<see cref="Combatant.BlessedBy"/>), Sanctuary on a Bloodied ally
/// (<see cref="Combatant.SanctuaryDc"/>) and Misty Step out of melee once Bloodied. A monster keeps one Concentration spell
/// (<see cref="Combatant.Concentration"/>): the conditions it inflicted end when the monster is out of the fight, fails a
/// Constitution save after taking damage, or casts another Concentration spell. A party character who has Counterspell
/// prepared, a spell slot of level 3 or more, their Reaction and the caster in sight answers it automatically (SRD
/// "Counterspell": the caster's Constitution save, a failure wastes the spell without using its daily cast).
/// </summary>
public sealed partial class Fight
{
    private const string CounterspellId = "counterspell";
    private const string MonsterInvisibilityId = "invisibility";
    private const string SleepId = "sleep";
    private const string BlessId = "bless";
    private const string SanctuaryId = "sanctuary";
    private const string LesserRestorationId = "lesser-restoration";
    private const string DispelMagicId = "dispel-magic";
    private const string MistyStepId = "misty-step";
    private const string HarmId = "harm";
    private const string PowerWordStunId = "power-word-stun";

    /// <summary>
    /// Whether a monster can cast <paramref name="definition"/> (with its action, or as a Bonus Action): the effects the monster
    /// path plays. The content validator refuses any other spell in a stat block's <see cref="MonsterDefinition.Spells"/>.
    /// </summary>
    internal static bool MonsterCastable(SpellDefinition definition, bool bonusAction) => bonusAction
        ? definition.Effect is SpellHealEffect or SpellAttackEffect { Rider: "spiritualWeapon" }
            or SpellSpecialEffect { Id: BlessId or SanctuaryId or LesserRestorationId or DispelMagicId or MistyStepId }
        : definition.Effect is SpellAttackEffect { Rider: null or "advantageNextAttack" } or SpellRaysEffect { Beams: false } or SpellMissilesEffect
            or SpellSaveEffect { Sap: false, Outline: false, Lingers: false }
            // An area that stays: only one that hurts (a monster lays no Grease).
            or SpellSaveEffect { Sap: false, Outline: false, Lingers: true, Damage: not null }
            or SpellSpecialEffect { Id: "command" or SleepId or MonsterInvisibilityId or SpiritGuardiansId or DispelMagicId }
            || definition.Effect is SpellSpecialEffect { Id: var id } && SpecialSpells.TryGetValue(id, out var handler) && handler.ForMonsters;

    /// <summary>The key of a spell's daily casts in <see cref="Combatant.SpellsCast"/>: its pool, or the spell itself.</summary>
    private static string CastKey(MonsterSpellDefinition spell) => spell.Pool is { } pool ? "pool:" + pool : spell.Spell;

    /// <summary>The casts of <paramref name="spell"/> left today for <paramref name="monster"/>; null: at will.</summary>
    private static int? CastsLeft(Combatant monster, MonsterSpellDefinition spell) =>
        spell.PerDay is { } perDay ? perDay - monster.SpellsCast.GetValueOrDefault(CastKey(spell)) : null;

    /// <summary>The modifier of the monster's spellcasting ability.</summary>
    private static int SpellcastingModifier(Combatant monster, MonsterSpellDefinition spell) => monster.Monster!.Abilities.Modifier(spell.Ability);

    /// <summary>The monster's spell save DC for <paramref name="spell"/> (<see cref="ICreatureStats.SpellSaveDc"/>).</summary>
    private int SpellDc(Combatant monster, MonsterSpellDefinition spell) => CreatureOf(monster).SpellSaveDc(spell.Ability);

    /// <summary>
    /// The spell the monster casts now with its action, if any: a limited spell that hinders one creature (a condition,
    /// Command) at the preferred standing party character not yet hindered, on its first chance; else the spell whose
    /// expected damage beats <paramref name="planScore"/> (its best attack). A Concentration spell waits while the monster
    /// keeps one up.
    /// </summary>
    public (MonsterSpellDefinition Spell, Combatant Target)? BestMonsterSpell(Combatant monster, IReadOnlyList<Combatant> standing, Combatant preferred, double planScore)
    {
        if (monster.Monster is not { Spells.Count: > 0 } stats || monster.Incapacitated)
            return null;
        (MonsterSpellDefinition, Combatant, double)? best = null;
        void Consider(MonsterSpellDefinition spell, Combatant target, double score)
        {
            if (score > planScore && (best is null || score > best.Value.Item3))
                best = (spell, target, score);
        }
        foreach (var spell in stats.Spells.Where(s => !s.BonusAction && CastsLeft(monster, s) is not 0))
        {
            var definition = _catalog.Spells[spell.Spell];
            if (definition.Concentration && monster.Concentration is not null)
                continue;
            switch (definition.Effect)
            {
                // Invisibility on itself when nothing is within reach of its attacks: it closes in unseen, its next attack has Advantage.
                case SpellSpecialEffect { Id: MonsterInvisibilityId }:
                    if (planScore <= 0 && !monster.Conditions.Has(Condition.Invisible))
                        return (spell, monster);
                    continue;
                // Spirit Guardians: the expected damage of three rounds on those in melee with it.
                case SpellSpecialEffect { Id: SpiritGuardiansId }:
                    Consider(spell, monster, 3 * Party.Where(p => !p.IsDown && InEmanation(monster, p, SpiritGuardiansFeet)).Sum(p => ExpectedGuardians(monster, spell, definition, p)));
                    continue;
                // Dispel Magic with its action: only to free an ally a party character's spell leaves Incapacitated (Hold Monster, Banishment…).
                case SpellSpecialEffect { Id: DispelMagicId }:
                    if (SpellTargets(monster, definition, Enemies.Where(e => !e.Dead && e.Incapacitated && DispellableCaster(e) is not null)).FirstOrDefault() is { } freed)
                        return (spell, freed);
                    continue;
            }
            var targets = SpellTargets(monster, definition, standing);
            if (targets.Count == 0)
                continue;
            switch (definition.Effect)
            {
                // A spell that only hinders one creature: a limited one on its first chance; an at-will one when it holds the
                // condition by Concentration (Hold Monster), so that it is not cast again while it lasts.
                case SpellSaveEffect { Condition: { } condition, Damage: null, Area: SpellArea.Single } when spell.PerDay is not null || condition == Condition.Charmed || definition.Concentration:
                    if ((targets.Contains(preferred) ? preferred : targets.FirstOrDefault(t => !t.Conditions.Has(condition))) is { } held && !held.Conditions.Has(condition))
                        return (spell, held);
                    break;
                // Sleep: the 5-foot Sphere on the point that puts the most party characters to sleep (the preferred one first).
                case SpellSpecialEffect { Id: SleepId }:
                    if (targets.OrderByDescending(t => SleepArea(monster, t).Count(CanFallAsleep) * 2 + (t == preferred ? 1 : 0)).FirstOrDefault() is { } aimed
                        && SleepArea(monster, aimed).Any(CanFallAsleep))
                        return (spell, aimed);
                    break;
                case SpellSpecialEffect { Id: "command" } when spell.PerDay is not null:
                    if ((targets.Contains(preferred) ? preferred : targets[0]) is { SkipTurn: false } commanded)
                        return (spell, commanded);
                    break;
                case SpellSaveEffect save:
                {
                    var action = SaveActionOf(monster, spell, definition);
                    // An area that stays hurts again: about one more round of it.
                    double rounds = save.Lingers ? 2 : 1;
                    foreach (var target in SaveAttackTargets(monster, action).Where(standing.Contains))
                        Consider(spell, target, rounds * ExpectedSaveAttack(monster, action, target));
                    break;
                }
                case SpellMissilesEffect missiles:
                    foreach (var target in targets.Where(t => !t.IsPlayer || !StatsOf(t).SpellDamageImmunities.Contains(spell.Spell)))
                        Consider(spell, target, MissileCount(spell, definition, missiles) * AttackOption.Average(DiceExpression.Parse(missiles.Damage)) * DefenseFactor(target, missiles.DamageType));
                    break;
                case SpellAttackEffect { Rider: not "spiritualWeapon" }:
                    foreach (var target in targets)
                        Consider(spell, target, ExpectedDamage(monster, SpellAttackOf(monster, spell, definition), target, Distance(monster, target)));
                    break;
                case SpellRaysEffect rays:
                {
                    var option = RayOf(monster, spell, definition, rays);
                    foreach (var target in targets)
                        Consider(spell, target, RayCount(spell, definition, rays) * ExpectedDamage(monster, option, target, Distance(monster, target)));
                    break;
                }
                // Harm: 14d6 Necrotic, half on a success; the Hit Point maximum lost on a failure counts a quarter more.
                case SpellSpecialEffect { Id: HarmId }:
                    foreach (var target in targets)
                    {
                        double fails = Math.Clamp((SpellDc(monster, spell) - 1 - CreatureOf(target).SavingThrowModifier(Ability.Constitution)) / 20.0, 0.05, 0.95);
                        double damage = AttackOption.Average(DiceExpression.Parse(HarmDice)) * DefenseFactor(target, DamageType.Necrotic);
                        Consider(spell, target, fails * damage * 1.25 + (1 - fails) * damage / 2);
                    }
                    break;
                // Power Word Stun: no save to resist it, on the preferred character with 150 Hit Points or fewer not yet Stunned.
                case SpellSpecialEffect { Id: PowerWordStunId }:
                    if ((targets.Contains(preferred) ? preferred : targets[0]) is { } stunned && stunned.HitPoints <= PowerWordStunMaximum && !stunned.Conditions.Has(Condition.Stunned))
                        return (spell, stunned);
                    break;
            }
        }
        return best is { } chosen ? (chosen.Item1, chosen.Item2) : null;
    }

    /// <summary>A charmed party character can't attack, nor target with a harmful spell, the monster that charmed it.</summary>
    internal bool CharmedAgainst(Combatant attacker, Combatant target) =>
        attacker.IsPlayer && attacker.CharmedBy == target.Id && attacker.Conditions.Has(Condition.Charmed);

    /// <summary>The creatures among <paramref name="candidates"/> within the spell's range that the monster can see.</summary>
    private List<Combatant> SpellTargets(Combatant monster, SpellDefinition definition, IEnumerable<Combatant> candidates)
    {
        int range = Math.Max((definition.Effect as SpellSaveEffect)?.ReachFeet ?? definition.RangeFeet ?? 5, 5);
        return [.. candidates.Where(t => !t.Dead && Distance(monster, t) <= range && CanSee(monster, t))];
    }

    /// <summary>Magic Missile's darts at the level it is cast at.</summary>
    private static int MissileCount(MonsterSpellDefinition spell, SpellDefinition definition, SpellMissilesEffect missiles) =>
        missiles.Count + (definition.Upcast?.Count ?? 0) * (spell.Level - definition.Level);

    /// <summary>
    /// A spell with a saving throw as a monster's action: its area seen from the monster (a Cube or Cone from it → those in
    /// melee, a Sphere on a point → those at one distance), its damage at the level it is cast at, a magical effect.
    /// </summary>
    private MonsterSaveAttackDefinition SaveActionOf(Combatant monster, MonsterSpellDefinition spell, SpellDefinition definition)
    {
        var save = (SpellSaveEffect)definition.Effect!;
        return new MonsterSaveAttackDefinition
        {
            Id = "spell:" + spell.Spell,
            Name = definition.Name,
            Ability = save.Ability,
            Dc = SpellDc(monster, spell),
            Damage = save.Damage is { } damage ? SpellUpcast.AddDice(damage, definition.Upcast?.Dice, spell.Level - definition.Level) : null,
            DamageType = save.DamageType,
            HalfOnSuccess = save.HalfOnSuccess,
            Condition = save.Condition,
            RepeatSave = save.RepeatSave,
            Area = save.Area switch
            {
                SpellArea.Melee => MonsterArea.Melee,
                SpellArea.Group => MonsterArea.Group,
                SpellArea.Near => save.ReachFeet >= 60 ? MonsterArea.Far : MonsterArea.Near,
                _ => MonsterArea.Single,
            },
            Shape = save.Shape?.Upcast(spell.Level - definition.Level),
            RangeFeet = Math.Max(save.ReachFeet ?? definition.RangeFeet ?? 5, 5),
            Magical = true,
            SpellLevel = spell.Level,
            ExtraDamage = save.ExtraDamage,
            ExtraDamageType = save.ExtraDamageType,
            ExtraLater = save.ExtraLater,
            Confuses = save.Confuse,
            Dominates = spell.Spell.StartsWith("dominate-", StringComparison.Ordinal),
            TargetAdvantage = save.FightAdvantage,
            // Phantasmal Killer: the damage again each turn of the frightened target (played at the start of its turns).
            ConditionDamage = save.RecurringDamage ? save.Damage : null,
            ConditionDamageType = save.RecurringDamage ? save.DamageType : null,
        };
    }

    /// <summary>A monster's attack spell as an attack option (its bonus, the damage of the level it is cast at).</summary>
    private AttackOption SpellAttackOf(Combatant monster, MonsterSpellDefinition spell, SpellDefinition definition)
    {
        var attack = (SpellAttackEffect)definition.Effect!;
        var dice = attack.Burst is null ? SpellUpcast.AddDice(attack.Damage, definition.Upcast?.Dice, spell.Level - definition.Level) : attack.Damage;
        return SpellAttackOption(monster, spell, definition, attack.Melee, dice, attack.DamageType, attack.AddModifier);
    }

    /// <summary>One ray of a monster's rays spell (Scorching Ray): a ranged spell attack with the ray's damage.</summary>
    private AttackOption RayOf(Combatant monster, MonsterSpellDefinition spell, SpellDefinition definition, SpellRaysEffect rays) =>
        SpellAttackOption(monster, spell, definition, melee: false, rays.Damage, rays.DamageType, addModifier: false);

    /// <summary>The rays at the level the spell is cast at ("one additional ray for each spell slot level above 2").</summary>
    private static int RayCount(MonsterSpellDefinition spell, SpellDefinition definition, SpellRaysEffect rays) =>
        rays.Count + (definition.Upcast?.Count ?? 0) * (spell.Level - definition.Level);

    private AttackOption SpellAttackOption(Combatant monster, MonsterSpellDefinition spell, SpellDefinition definition, bool melee, string dice, DamageType type, bool addModifier)
    {
        return new AttackOption
        {
            Id = "spell:" + spell.Spell,
            Name = definition.Name,
            Melee = melee,
            RangeNormal = melee ? null : definition.RangeFeet,
            BuildTest = () =>
            {
                return CreatureOf(monster).SpellAttack(spell.Ability);
            },
            DamageDice = DiceExpression.Parse(dice),
            DamageBonus = addModifier ? SpellcastingModifier(monster, spell) : 0,
            DamageType = type,
        };
    }

    /// <summary>The monster casts <paramref name="spell"/> at <paramref name="target"/> (its action or Bonus Action), unless a party character counters it.</summary>
    public void MonsterCastSpell(Combatant monster, MonsterSpellDefinition spell, Combatant target)
    {
        var definition = _catalog.Spells[spell.Spell];
        if (spell.BonusAction)
        {
            monster.BonusActionUsed = true;
        }
        else
        {
            monster.ActionUsed = true;
            monster.AttacksLeft = 0;
        }
        EndHiding(monster, new("sort", "spell"));
        MonsterActed(monster, new("sort lancé", "casts a spell"));
        Say(LocalizedText.Create(l => (target == monster
                ? l.Pick($"{monster.Name[l]} lance {definition.Name[l]}", $"{monster.Name[l]} casts {definition.Name[l]}")
                : l.Pick($"{monster.Name[l]} lance {definition.Name[l]} sur {target.Name[l]}", $"{monster.Name[l]} casts {definition.Name[l]} at {target.Name[l]}"))
            + (spell.BonusAction ? l.Pick(" (action Bonus).", " (Bonus Action).") : ".")));
        if (Counterspell(monster, definition))
            return;
        if (spell.PerDay is not null)
            monster.SpellsCast = new Dictionary<string, int>(monster.SpellsCast) { [CastKey(spell)] = monster.SpellsCast.GetValueOrDefault(CastKey(spell)) + 1 };
        if (definition.Concentration)
            EndMonsterConcentration(monster, LocalizedText.Create(l => l.Pick($"nouveau sort : {definition.Name[l]}", $"new spell: {definition.Name[l]}")));
        switch (definition.Effect)
        {
            case SpellAttackEffect attack:
            {
                var spellAttack = SpellAttackOf(monster, spell, definition);
                bool hit = ResolveAttack(monster, spellAttack, target, AttackKind.Normal);
                AfterSpellAttack(monster, spellAttack, attack, target, hit, SpellDc(monster, spell),
                    dice => SpellUpcast.AddDice(dice, definition.Upcast?.Dice, spell.Level - definition.Level));
                if (attack.Rider == "spiritualWeapon" && !monster.Dead)
                {
                    monster.Concentration = spell.Spell;
                    Say(LocalizedText.Create(l => l.Pick($"  {definition.Name[l]} : par une action Bonus aux tours suivants, l’arme attaque de nouveau (Concentration).",
                        $"  {definition.Name[l]}: as a Bonus Action on later turns, the weapon attacks again (Concentration).")));
                }
                // Guiding Bolt: until the end of the caster's next turn (every other combatant plays once before it).
                if (attack.Rider == "advantageNextAttack" && hit && !target.Dead)
                {
                    target.GuidedUntilTurn = _turnCounter + _order.Count;
                    Say(LocalizedText.Create(l => l.Pick($"  {definition.Name[l]} : la prochaine attaque contre {target.Name[l]} a l’Avantage.",
                        $"  {definition.Name[l]}: the next attack against {target.Name[l]} has Advantage.")));
                }
                break;
            }
            case SpellRaysEffect rays:
            {
                var option = RayOf(monster, spell, definition, rays);
                int range = definition.RangeFeet ?? 0;
                for (int i = RayCount(spell, definition, rays); i > 0 && !IsOver && !monster.IsDown; i--)
                {
                    // Once the target is down, the next rays go to the nearest standing creature of the party's side in range.
                    if (target.IsDown)
                    {
                        if (PartySide.Where(p => !p.IsDown && !Hidden(p) && p.SwallowedBy is null && Distance(monster, p) <= range && CanSee(monster, p))
                                .OrderBy(p => Distance(monster, p)).FirstOrDefault() is not { } next)
                            break;
                        target = next;
                    }
                    ResolveAttack(monster, option, target, AttackKind.Normal);
                }
                break;
            }
            case SpellSaveEffect save:
                var asAction = SaveActionOf(monster, spell, definition);
                // Where it falls, before anyone is moved by it.
                var ground = OnMap(asAction) && PlaceAction(monster, asAction, target) is { } laid ? Written(AreaSquares(monster, laid.Shape, laid.Aim)) : SquaresAround(target, 2);
                ResolveSaveAction(monster, asAction, target, definition.Concentration ? spell.Spell : null);
                if (definition.Concentration && _order.Any(p => p.ConcentrationBy == monster.Id))
                    monster.Concentration = spell.Spell;
                // Wall of Fire, Insect Plague: the area stays at its distance from the monster while it concentrates.
                if (save.Lingers && save.Damage is { } lingering && !IsOver && !monster.Dead)
                {
                    monster.Concentration = spell.Spell;
                    AddLingering(new LingeringArea(CombatRanges.Of(Distance(monster, target)), save.Ability, SpellDc(monster, spell), save.Condition, definition.Name,
                        SpellUpcast.AddDice(lingering, definition.Upcast?.Dice, spell.Level - definition.Level), save.DamageType, save.HalfOnSuccess,
                        spell.Spell, Concentration: true, CasterId: monster.Id) { Squares = ground, Obscures = save.Obscures && ground is not null });
                }
                break;
            case SpellMissilesEffect missiles:
            {
                // Brooch of Shielding: Immunity to Magic Missile's damage.
                if (target.IsPlayer && StatsOf(target).SpellDamageImmunities.Contains(spell.Spell))
                {
                    Say(LocalizedText.Create(l => l.Pick($"  {definition.Name[l]} : {target.Name[l]} est immunisé contre ses dégâts.", $"  {definition.Name[l]}: {target.Name[l]} is immune to its damage.")));
                    break;
                }
                var dice = DiceExpression.Parse(missiles.Damage);
                var rolls = Enumerable.Range(0, MissileCount(spell, definition, missiles)).Select(_ => new DiceRoller(_random).Roll(dice)).ToList();
                var detail = LocalizedText.Invariant(string.Join(" + ", rolls.Select(r => $"{dice}[{string.Join(", ", r.Terms.SelectMany(t => t.Dice).Select(d => d.Value))}]")));
                Damage(monster, MonsterActionSource("spell:" + spell.Spell, definition.Name, missiles.DamageType, null), target, rolls.Sum(r => r.Total), missiles.DamageType, critical: false, detail);
                break;
            }
            case SpellHealEffect heal:
            {
                int modifier = heal.AddModifier ? SpellcastingModifier(monster, spell) : 0;
                var (healed, roll) = RegainHitPoints(target, new HealEffect(SpellUpcast.AddDice(heal.Dice, definition.Upcast?.Dice, spell.Level - definition.Level)), modifier);
                SayRegained(target, healed, roll, modifier);
                break;
            }
            case SpellSpecialEffect { Id: SleepId }:
                MonsterSleep(monster, spell, definition, target);
                break;
            case SpellSpecialEffect { Id: MonsterInvisibilityId }:
                monster.Concentration = spell.Spell;
                monster.Conditions = monster.Conditions.With(Condition.Invisible);
                Say(LocalizedText.Create(l => l.Pick($"  {monster.Name[l]} devient Invisible (Concentration) ; le sort prend fin quand il effectue un jet d’attaque, inflige des dégâts ou lance un sort.",
                    $"  {monster.Name[l]} turns Invisible (Concentration); the spell ends when it makes an attack roll, deals damage or casts a spell.")));
                break;
            case SpellSpecialEffect { Id: SpiritGuardiansId }:
                monster.Concentration = spell.Spell;
                Say(LocalizedText.Create(l => l.Pick($"  Des esprits protecteurs entourent {monster.Name[l]} (Émanation de {RulesText.Distance(15, l)}, Concentration) : qui est à son contact effectue un jet de sauvegarde de Sagesse quand il y entre ou y termine son tour, et sa Vitesse y est réduite de moitié.",
                    $"  Protective spirits surround {monster.Name[l]} ({RulesText.Distance(15, l)} Emanation, Concentration): whoever is in melee with it makes a Wisdom saving throw on entering or ending its turn there, and its Speed is halved there.")));
                foreach (var p in PartySide.Where(p => !p.Dead && InEmanation(monster, p, SpiritGuardiansFeet)).ToList())
                    MonsterSpiritGuardians(monster, p);
                break;
            case SpellSpecialEffect { Id: BlessId }:
            {
                monster.Concentration = spell.Spell;
                var blessed = BlessTargets(monster, definition);
                foreach (var b in blessed)
                    b.BlessedBy = monster.Id;
                Say(LocalizedText.Create(l => "  " + string.Join(", ", blessed.Select(b => b.Name[l]))
                    + l.Pick(" : +1d4 aux jets d’attaque et de sauvegarde (Concentration).", ": +1d4 to attack rolls and saving throws (Concentration).")));
                break;
            }
            case SpellSpecialEffect { Id: LesserRestorationId }:
                if (Restorable(target) is { } restored)
                {
                    target.Conditions = target.Conditions.Without(restored);
                    target.SpellConditions = [.. target.SpellConditions.Where(c => c != restored.ToString())];
                    if (target.HoldCondition == restored)
                    {
                        target.HoldDc = 0;
                        target.HoldCondition = null;
                    }
                    Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} n’a plus l’état {RulesText.Name(restored)[l]}.", $"  {target.Name[l]} no longer has the {RulesText.Name(restored)[l]} condition.")));
                }
                break;
            case SpellSpecialEffect { Id: DispelMagicId }:
                if (DispellableCaster(target) is { } caster)
                {
                    var dispelled = definition.Name;
                    As(caster, () => EndConcentration(LocalizedText.Create(l => l.Pick($"{dispelled[l]} de {monster.Name[l]}", $"{monster.Name[l]}’s {dispelled[l]}"))));
                }
                break;
            case SpellSpecialEffect { Id: SanctuaryId }:
                int sanctuaryDc = SpellDc(monster, spell);
                target.SanctuaryDc = sanctuaryDc;
                Say(LocalizedText.Create(l => l.Pick($"  Pour attaquer {target.Name[l]} ou le viser d’un sort, il faut réussir un jet de sauvegarde de Sagesse (DD {sanctuaryDc}) ; le sort prend fin si {target.Name[l]} attaque, lance un sort ou inflige des dégâts.",
                    $"  To attack {target.Name[l]} or target it with a spell, a creature must succeed on a Wisdom saving throw (DC {sanctuaryDc}); the spell ends if {target.Name[l]} attacks, casts a spell or deals damage.")));
                break;
            case SpellSpecialEffect { Id: "command" }:
            {
                var result = RollSave(target, Ability.Wisdom, SpellDc(monster, spell), null, magical: true);
                Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(target, Ability.Wisdom))[l]));
                if (result.Success != true)
                {
                    target.SkipTurn = true;
                    Say(LocalizedText.Create(l => l.Pick($"  « Halte ! » : {target.Name[l]} ne fera rien à son prochain tour.", $"  \"Halt!\": {target.Name[l]} will do nothing on its next turn.")));
                }
                break;
            }
            // Misty Step: a 30-foot teleport out of melee, farther from the party (no Opportunity Attacks).
            case SpellSpecialEffect { Id: MistyStepId }:
                if (!Teleport(monster, 30) && PartySide.FirstOrDefault(p => !p.Dead && InMelee(monster, p)) is { } close)
                    Field.Push(close, monster);
                var distance = Field.Describe(Player, monster);
                Say(LocalizedText.Create(l => l.Pick($"  {monster.Name[l]} se téléporte ({RulesText.Distance(30, l)}) : {distance[l]}.",
                    $"  {monster.Name[l]} teleports ({RulesText.Distance(30, l)}): {distance[l]}.")));
                break;
            // The special spells whose handler serves any caster: the same code as a character's cast (Harm, Power Word Stun).
            case SpellSpecialEffect { Id: var id } when SpecialSpells.TryGetValue(id, out var handler) && handler.ForMonsters:
                handler.Cast(this, new SpecialCast(monster, new CastPlan(new CharacterSpell(definition, spell.Ability, monster.Name, AtWill: true), CastCost.AtWill, spell.Level),
                    SpellDc(monster, spell), target));
                break;
        }
        CheckOutcome();
        if (!IsOver)
            TriggerReadied(monster);
    }

    /// <summary>
    /// The monster's Bonus Action spell, if it has one to use now: its Spiritual Weapon strikes again (the best target within
    /// the spell's range); a healing spell on the Bloodied ally (or itself) missing the most Hit Points; Spiritual Weapon cast
    /// when it keeps no other Concentration spell. Whether it used its Bonus Action.
    /// </summary>
    internal bool MonsterBonusSpell(Combatant monster, IReadOnlyList<Combatant> standing)
    {
        if (IsOver || monster.IsDown || monster.Incapacitated || monster.BonusActionUsed || monster.Monster is not { Spells.Count: > 0 } stats)
            return false;
        if (monster.Concentration is { } kept && stats.Spells.FirstOrDefault(s => s.Spell == kept) is { } weapon
            && _catalog.Spells[kept] is { Effect: SpellAttackEffect { Rider: "spiritualWeapon" } } weaponSpell
            && BestWeaponTarget(monster, weapon, weaponSpell, standing) is { } struck)
        {
            monster.BonusActionUsed = true;
            Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} : {weaponSpell.Name[l]} attaque de nouveau (action Bonus).", $"{monster.Name[l]}: {weaponSpell.Name[l]} attacks again (Bonus Action).")));
            ResolveAttack(monster, SpellAttackOf(monster, weapon, weaponSpell), struck, AttackKind.Normal);
            CheckOutcome();
            return true;
        }
        foreach (var spell in stats.Spells.Where(s => s.BonusAction && CastsLeft(monster, s) is not 0))
        {
            var definition = _catalog.Spells[spell.Spell];
            switch (definition.Effect)
            {
                case SpellHealEffect:
                    var wounded = SpellTargets(monster, definition, Enemies.Where(e => e.Bloodied && e.HitPoints > 0 && (!spell.OthersOnly || e != monster)))
                        .OrderByDescending(e => e.MaxHitPoints - e.HitPoints).FirstOrDefault();
                    if (wounded is null)
                        continue;
                    MonsterCastSpell(monster, spell, wounded);
                    return true;
                case SpellAttackEffect { Rider: "spiritualWeapon" } when monster.Concentration is null:
                    if (BestWeaponTarget(monster, spell, definition, standing) is not { } target)
                        continue;
                    MonsterCastSpell(monster, spell, target);
                    return true;
                // Lesser Restoration on an ally (or itself) with a condition it ends, the Paralyzed first.
                case SpellSpecialEffect { Id: LesserRestorationId }:
                    var afflicted = SpellTargets(monster, definition, Enemies.Where(e => !e.IsDown && Restorable(e) is not null && (!spell.OthersOnly || e != monster)))
                        .OrderBy(e => Spellcasting.RestorableConditions.ToList().IndexOf(Restorable(e)!.Value)).FirstOrDefault();
                    if (afflicted is null)
                        continue;
                    MonsterCastSpell(monster, spell, afflicted);
                    return true;
                // Dispel Magic on an ally held by a party character's Concentration spell (Hold Person, Hunter's Mark…).
                case SpellSpecialEffect { Id: DispelMagicId }:
                    var spellbound = SpellTargets(monster, definition, Enemies.Where(e => !e.IsDown && DispellableCaster(e) is not null))
                        .OrderByDescending(e => e.Incapacitated).ThenByDescending(e => e.SpellConditions.Count).FirstOrDefault();
                    if (spellbound is null)
                        continue;
                    MonsterCastSpell(monster, spell, spellbound);
                    return true;
                // Sanctuary on the Bloodied ally (or itself) missing the most Hit Points, when no healing was cast.
                case SpellSpecialEffect { Id: SanctuaryId }:
                    var warded = SpellTargets(monster, definition, Enemies.Where(e => e.Bloodied && e.HitPoints > 0 && e.SanctuaryDc == 0))
                        .OrderByDescending(e => e.MaxHitPoints - e.HitPoints).FirstOrDefault();
                    if (warded is null)
                        continue;
                    MonsterCastSpell(monster, spell, warded);
                    return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Misty Step as a Bonus Action before its action (the game's tactic): a Bloodied monster in melee with a standing creature
    /// of the party's side, neither holding nor held in a grapple, teleports out of melee. Whether it used its Bonus Action.
    /// </summary>
    private bool MonsterMistyStep(Combatant monster)
    {
        if (IsOver || monster.IsDown || monster.Incapacitated || monster.BonusActionUsed || !monster.Bloodied || monster.Conditions.Has(Condition.Grappled)
            || monster.Monster?.Spells.FirstOrDefault(s => s.BonusAction && s.Spell == MistyStepId && CastsLeft(monster, s) is not 0) is not { } spell
            || !PartySide.Any(p => !p.IsDown && InMelee(monster, p)) || PartySide.Any(p => p.GrappledBy == monster.Id))
            return false;
        MonsterCastSpell(monster, spell, monster);
        return true;
    }

    /// <summary>
    /// The monster's Bonus Action spell before its action, if it has one to use now: Bless (itself and two allies within 30
    /// feet) when it keeps no Concentration spell and has none left to cast with its action, and, when it shares its uses
    /// with a healing spell, only with two uses left or two allies to bless. Whether it used its Bonus Action.
    /// </summary>
    internal bool MonsterOpeningSpell(Combatant monster)
    {
        if (MonsterMistyStep(monster))
            return true;
        if (IsOver || monster.IsDown || monster.Incapacitated || monster.BonusActionUsed || monster.Concentration is not null
            || monster.Monster is not { Spells.Count: > 0 } stats || !Party.Any(p => !p.IsDown))
            return false;
        if (stats.Spells.Any(s => !s.BonusAction && CastsLeft(monster, s) is not 0 && _catalog.Spells[s.Spell].Concentration))
            return false;
        foreach (var spell in stats.Spells.Where(s => s.BonusAction && CastsLeft(monster, s) is not 0))
        {
            var definition = _catalog.Spells[spell.Spell];
            if (definition.Effect is not SpellSpecialEffect { Id: BlessId })
                continue;
            bool sharesWithHealing = spell.Pool is { } pool && stats.Spells.Any(s => s.Pool == pool && _catalog.Spells[s.Spell].Effect is SpellHealEffect);
            if (sharesWithHealing && CastsLeft(monster, spell) < 2 && BlessTargets(monster, definition).Count < 3)
                continue;
            MonsterCastSpell(monster, spell, monster);
            return true;
        }
        return false;
    }

    /// <summary>A party character's Dispel Magic on a monster: its Concentration spell, its Sanctuary and the Bless it received end.</summary>
    internal void DispelOn(Combatant target, LocalizedText dispel)
    {
        EndMonsterConcentration(target, dispel, lost: false);
        if (target.SanctuaryDc > 0)
        {
            target.SanctuaryDc = 0;
            var sanctuary = _catalog.Spells[SanctuaryId].Name;
            Say(LocalizedText.Create(l => l.Pick($"  {sanctuary[l]} de {target.Name[l]} prend fin.", $"  {target.Name[l]}’s {sanctuary[l]} ends.")));
        }
        if (target.BlessedBy is not null)
        {
            target.BlessedBy = null;
            var bless = _catalog.Spells[BlessId].Name;
            Say(LocalizedText.Create(l => l.Pick($"  {bless[l]} prend fin sur {target.Name[l]}.", $"  {bless[l]} ends on {target.Name[l]}.")));
        }
    }

    /// <summary>The condition Lesser Restoration would end on <paramref name="c"/> (Paralyzed, Poisoned, Blinded, Deafened), or null.</summary>
    private static Condition? Restorable(Combatant c) =>
        Spellcasting.RestorableConditions.Where(c.Conditions.Has).Select(x => (Condition?)x).FirstOrDefault();

    /// <summary>The party character whose Concentration spell holds <paramref name="c"/> (a monster), or null: what Dispel Magic ends.</summary>
    private Combatant? DispellableCaster(Combatant c) =>
        c.ConcentrationBy is { } id && Party.FirstOrDefault(p => p.Id == id && !p.Dead) is { } caster && As(caster, () => ConcentrationSpell()) is not null ? caster : null;

    /// <summary>Bless: the monster and the two standing allies within the spell's range nearest to the party.</summary>
    private List<Combatant> BlessTargets(Combatant monster, SpellDefinition definition) =>
        [monster, .. Enemies.Where(e => e != monster && !e.IsDown && e.BlessedBy is null && Distance(monster, e) <= (definition.RangeFeet ?? 30))
            .OrderBy(e => Distance(Player, e)).Take(2)];

    /// <summary>The monster made an attack roll, dealt damage or cast a spell: its Invisibility ends, and the Sanctuary warding it.</summary>
    internal void MonsterActed(Combatant monster, LocalizedText why)
    {
        if (monster.IsPlayer)
            return;
        if (monster.Concentration == MonsterInvisibilityId)
            EndMonsterConcentration(monster, why, lost: false);
        if (monster.ItemInvisible)
        {
            monster.ItemInvisible = false;
            if (monster.HideDc == 0 && monster.Concentration != MonsterInvisibilityId)
                monster.Conditions = monster.Conditions.Without(Condition.Invisible);
            Say(LocalizedText.Create(l => l.Pick($"  {monster.Name[l]} n’est plus Invisible ({why[l]}).", $"  {monster.Name[l]} is no longer Invisible ({why[l]}).")));
        }
        if (monster.SanctuaryDc > 0)
        {
            monster.SanctuaryDc = 0;
            var name = _catalog.Spells[SanctuaryId].Name;
            Say(LocalizedText.Create(l => l.Pick($"  {name[l]} de {monster.Name[l]} prend fin ({why[l]}).", $"  {monster.Name[l]}’s {name[l]} ends ({why[l]}).")));
        }
    }

    /// <summary>
    /// A creature of the party's side attacks a monster warded by Sanctuary, or targets it with a harmful spell: a Wisdom save,
    /// or the attack or spell is lost. Whether it is stopped.
    /// </summary>
    internal bool StoppedByMonsterSanctuary(Combatant attacker, Combatant target)
    {
        if (target.SanctuaryDc <= 0 || !target.IsEnemy || !attacker.OnPartySide)
            return false;
        var name = _catalog.Spells[SanctuaryId].Name;
        var result = RollSave(attacker, Ability.Wisdom, target.SanctuaryDc, null, magical: true);
        Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(attacker, Ability.Wisdom))[l] + $" ({name[l]})"));
        if (result.Success == true)
            return false;
        Say(LocalizedText.Create(l => l.Pick($"  {attacker.Name[l]} ne peut se résoudre à s’en prendre à {target.Name[l]} : l’attaque ou le sort est perdu.",
            $"  {attacker.Name[l]} can’t bring themselves to harm {target.Name[l]}: the attack or spell is lost.")));
        return true;
    }

    // ───────────── Sleep ─────────────

    /// <summary>Sleep's 5-foot Sphere on a point: the party characters at the distance of the one aimed at.</summary>
    private List<Combatant> SleepArea(Combatant monster, Combatant aimed) =>
        Grid is not null && _catalog.Spells[SleepId] is { Effect.Shape: { } shape } sleep ? [.. (Place(monster, shape, sleep.RangeFeet ?? 0, aimed)?.Caught ?? []).Where(c => c.IsPlayer)]
        : [.. Party.Where(p => !p.Dead && p.SwallowedBy is null && Field.Together(monster, p, aimed))];

    /// <summary>A creature Sleep can affect now: awake, not Incapacitated, and one that sleeps.</summary>
    private bool CanFallAsleep(Combatant c) => !c.IsDown && c.SleepStage == 0 && !c.Incapacitated && !NeverSleeps(c);

    /// <summary>"Creatures that don't sleep, such as elves (Trance: magic can't put you to sleep), or that have Immunity to Exhaustion automatically succeed."</summary>
    private bool NeverSleeps(Combatant c) =>
        c.IsPlayer ? StatsOf(c).Species.Traits.Any(t => t.Id == "trance") : c.Monster?.ExhaustionImmunity == true;

    /// <summary>
    /// A monster's Sleep: a Wisdom save for each party character in the Sphere — on a failure Incapacitated, then a second
    /// save at the start of its next turn (Unconscious on a failure); damage wakes it, and the monster's Concentration ends it.
    /// </summary>
    private void MonsterSleep(Combatant monster, MonsterSpellDefinition spell, SpellDefinition definition, Combatant aimed)
    {
        var targets = SleepArea(monster, aimed);
        Say(LocalizedText.Create(l => $"  {definition.Name[l]}{l.Pick(" : ", ": ")}" + string.Join(", ", targets.Select(t => t.Name[l])) + "."));
        foreach (var t in targets.Where(t => !t.IsDown && t.SleepStage == 0))
        {
            if (NeverSleeps(t))
            {
                Say(LocalizedText.Create(l => l.Pick($"  {t.Name[l]} ne peut pas être endormi par la magie.", $"  {t.Name[l]} can’t be put to sleep by magic.")));
                continue;
            }
            var result = RollSave(t, Ability.Wisdom, SpellDc(monster, spell), null, magical: true);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(t, Ability.Wisdom))[l]));
            if (result.Success == true)
                continue;
            Inflict(t, Condition.Incapacitated, definition.Name);
            if (!t.Conditions.Has(Condition.Incapacitated))
                continue;
            t.SleepStage = 1;
            t.SleepDc = SpellDc(monster, spell);
            t.ConcentrationBy = monster.Id;
        }
        if (Party.Any(p => p.ConcentrationBy == monster.Id && p.SleepStage > 0))
            monster.Concentration = spell.Spell;
    }

    // ───────────── Spirit Guardians ─────────────

    /// <summary>Whether a creature of the party's side stands in a monster's Spirit Guardians (in melee with it).</summary>
    public bool InMonsterSpiritGuardians(Combatant c) =>
        Enemies.Any(e => !e.Dead && e.Concentration == SpiritGuardiansId && InEmanation(e, c, SpiritGuardiansFeet));

    /// <summary>The damage of the spell's Wisdom save on <paramref name="target"/> (half on a success), weighed by its chance.</summary>
    private double ExpectedGuardians(Combatant monster, MonsterSpellDefinition spell, SpellDefinition definition, Combatant target)
    {
        double fails = Math.Clamp((SpellDc(monster, spell) - 1 - CreatureOf(target).SavingThrowModifier(Ability.Wisdom)) / 20.0, 0.05, 0.95);
        double damage = AttackOption.Average(GuardiansDice(spell, definition)) * DefenseFactor(target, DamageType.Radiant);
        return fails * damage + (1 - fails) * damage / 2;
    }

    private static DiceExpression GuardiansDice(MonsterSpellDefinition spell, SpellDefinition definition) =>
        DiceExpression.Parse(SpellUpcast.AddDice("3d8", definition.Upcast?.Dice, spell.Level - definition.Level));

    /// <summary>
    /// A monster's Spirit Guardians reach a creature of the party's side in melee with it (cast, entering, ending its turn
    /// there): a Wisdom save, 3d8 Radiant damage, half on a success — once per turn.
    /// </summary>
    private void MonsterSpiritGuardians(Combatant caster, Combatant target)
    {
        if (IsOver || caster.Dead || caster.Concentration != SpiritGuardiansId || !target.OnPartySide || target.Dead
            || target.GuardiansTurn == _turnCounter || !InEmanation(caster, target, SpiritGuardiansFeet)
            || caster.Monster?.Spells.FirstOrDefault(s => s.Spell == SpiritGuardiansId) is not { } spell)
            return;
        target.GuardiansTurn = _turnCounter;
        var definition = _catalog.Spells[SpiritGuardiansId];
        var result = RollSave(target, Ability.Wisdom, SpellDc(caster, spell), null, magical: true);
        Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(target, Ability.Wisdom))[l] + $" ({definition.Name[l]})"));
        var (value, text) = RollDamage(GuardiansDice(spell, definition), critical: false, greatWeapon: false);
        bool failed = result.Success != true;
        int amount = failed ? value : value / 2;
        if (amount > 0)
            Damage(caster, MonsterActionSource("spell:" + SpiritGuardiansId, definition.Name, DamageType.Radiant, null), target, amount, DamageType.Radiant, critical: false,
                LocalizedText.Invariant(text + (failed ? "" : " / 2")));
        CheckOutcome();
    }

    /// <summary>The standing party character within the spell's range the Spiritual Weapon does the most damage to (it appears next to its target).</summary>
    private Combatant? BestWeaponTarget(Combatant monster, MonsterSpellDefinition spell, SpellDefinition definition, IReadOnlyList<Combatant> standing)
    {
        var option = SpellAttackOf(monster, spell, definition);
        return SpellTargets(monster, definition, standing).OrderByDescending(t => ExpectedDamage(monster, option, t, Reach)).FirstOrDefault();
    }

    /// <summary>
    /// A monster's Concentration spell ends (<paramref name="why"/>): the conditions it inflicted on party characters end
    /// with it, Spiritual Weapon vanishes.
    /// </summary>
    /// <param name="lost">Concentration is lost (damage, out of the fight, another spell); else the spell itself ends (Invisibility after an attack).</param>
    private void EndMonsterConcentration(Combatant monster, LocalizedText why, bool lost = true)
    {
        if (monster.Concentration is not { } spellId)
            return;
        monster.Concentration = null;
        EndMonsterAreas(monster);
        var name = _catalog.Spells.GetValueOrDefault(spellId)?.Name ?? LocalizedText.Invariant(spellId);
        Say(lost
            ? LocalizedText.Create(l => l.Pick($"  {monster.Name[l]} perd sa concentration ({why[l]}) : {name[l]} prend fin.", $"  {monster.Name[l]} loses concentration ({why[l]}): {name[l]} ends."))
            : LocalizedText.Create(l => l.Pick($"  {name[l]} de {monster.Name[l]} prend fin ({why[l]}).", $"  {monster.Name[l]}’s {name[l]} ends ({why[l]}).")));
        if (spellId == MonsterInvisibilityId && monster.HideDc == 0 && !monster.ItemInvisible)
            monster.Conditions = monster.Conditions.Without(Condition.Invisible);
        foreach (var blessed in _order.Where(c => c.BlessedBy == monster.Id))
            blessed.BlessedBy = null;
        // On a map, its own side may have been caught too.
        foreach (var held in Party.Concat(_order.Distinct().Where(c => !c.IsPlayer)).Where(p => p.ConcentrationBy == monster.Id).ToList())
        {
            if (held.SleepStage > 0)
                WakeUp(held);
            foreach (var condition in held.SpellConditions)
                held.Conditions = held.Conditions.Without(Enum.Parse<Condition>(condition));
            held.SpellConditions = [];
            held.ConcentrationBy = null;
            held.ConfusedDc = 0;
            held.Dominated = false;
            held.CharmedBy = null;
            held.HoldDc = 0;
            held.HoldCondition = null;
            held.HoldAbility = null;
            held.HoldWorsens = null;
        }
    }

    /// <summary>A monster keeping a Concentration spell takes damage: a Constitution save (DC 10 or half the damage, up to 30) or the spell ends.</summary>
    private void MonsterConcentrationCheck(Combatant monster, int damage)
    {
        if (damage <= 0 || monster.Concentration is null)
            return;
        if (monster.Dead)
        {
            EndMonsterConcentration(monster, new("hors de combat", "out of the fight"));
            return;
        }
        int dc = Math.Min(30, Math.Max(10, damage / 2));
        var save = RollSave(monster, Ability.Constitution, dc, null);
        Say(LocalizedText.Create(l => "  " + D20TestText.Describe(save, SaveLabel(monster, Ability.Constitution))[l] + " (Concentration)"));
        if (save.Success != true)
            EndMonsterConcentration(monster, new("dégâts", "damage"));
    }

    /// <summary>Monsters out of the fight lose their Concentration spells.</summary>
    private void CheckMonsterConcentration()
    {
        foreach (var monster in _order.Where(c => c.Dead && c.Concentration is not null).ToList())
            EndMonsterConcentration(monster, new("hors de combat", "out of the fight"));
    }

    /// <summary>
    /// The first party character able to Counterspell <paramref name="spell"/> does (their Reaction and a spell slot of level 3
    /// or more): the caster's Constitution save against their spell save DC; whether the spell is countered.
    /// </summary>
    private bool Counterspell(Combatant caster, SpellDefinition spell)
    {
        if (spell.IsCantrip)
            return false;
        foreach (var member in Party.Where(p => !p.IsDown && !p.Incapacitated && !p.ReactionUsed && CanSee(p, caster)))
        {
            var stats = StatsOf(member);
            if (stats.Spells.FirstOrDefault(s => s.Spell.Id == CounterspellId) is not { } known)
                continue;
            CastPlan plan;
            try
            {
                plan = Spellcasting.Plan(stats, known.Spell, ritual: false);
            }
            catch (LocalizedException)
            {
                continue;
            }
            if (!Reacts(member, ReactionSettings.Counterspell, spell.Level))
                continue;
            member.ReactionUsed = true;
            As(member, () => ActorSheet = Spellcasting.Cast(ActorSheet, plan, stats, _random));
            int dc = stats.SpellSaveDc(known.Ability);
            Say(LocalizedText.Create(l => l.Pick($"  {member.Name[l]} lance {known.Spell.Name[l]} (Réaction, {plan.CostText[l]}).",
                $"  {member.Name[l]} casts {known.Spell.Name[l]} (Reaction, {plan.CostText[l]}).")));
            var save = RollSave(caster, Ability.Constitution, dc, null);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(save, SaveLabel(caster, Ability.Constitution))[l]));
            if (save.Success == true)
                return false;
            Say(LocalizedText.Create(l => l.Pick($"  {spell.Name[l]} se dissipe sans effet.", $"  {spell.Name[l]} dissipates with no effect.")));
            return true;
        }
        return false;
    }
}
