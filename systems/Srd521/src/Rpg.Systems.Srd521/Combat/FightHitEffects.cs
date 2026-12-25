using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Damage a creature takes at the end of its next turn (Acid Arrow, Vitriolic Sphere): rolled when the spell was cast, on
/// turn <paramref name="Since"/>, by combatant <paramref name="Source"/>.
/// </summary>
public sealed record DelayedDamage(int Amount, string Text, DamageType Type, LocalizedText Name, string Source, int Since);

/// <summary>
/// What a hit does besides its damage, written as data: the effects of magic weapons and ammunition (<see cref="HitEffect"/>),
/// what follows a spell's attack roll (Acid Arrow's miss and later damage, Ice Knife's burst), and the damage that comes later.
/// </summary>
public sealed partial class Fight
{
    // ───────────── Magic weapons and ammunition ─────────────

    /// <summary>The effects of the item behind an attack: the piece of ammunition shot, then the weapon.</summary>
    private IEnumerable<(ItemDefinition Item, HitEffect Effect)> HitEffectsOf(AttackOption option)
    {
        if (option.SpellId is not null || option.ItemId is null)
            yield break;
        foreach (var id in new[] { option.AmmunitionId, option.ItemId }.OfType<string>())
            if (_catalog.Items.GetValueOrDefault(id) is { } item)
                foreach (var effect in item.OnHit)
                    yield return (item, effect);
    }

    private static bool Affects(HitEffect effect, Combatant target) =>
        (effect.CreatureTypes.Count == 0 || effect.CreatureTypes.Any(type => target.Monster?.IsOfType(type) == true))
        && !effect.ExceptTypes.Any(type => target.Monster?.IsOfType(type) == true);

    /// <summary>The effects of a hit that dealt <paramref name="dealt"/> damage, while the target stands.</summary>
    private void HitEffects(Combatant attacker, AttackOption option, Combatant target, bool critical, bool natural20, int dealt)
    {
        if (!attacker.IsPlayer)
            return;
        foreach (var (item, effect) in HitEffectsOf(option).ToList())
        {
            if (target.Dead || IsOver)
                return;
            // A piece of ammunition acts on a creature it damaged, and is ordinary afterwards: it is not picked up.
            bool shot = item.Id == option.AmmunitionId;
            if (effect.Natural20 && !natural20 || !Affects(effect, target) || shot && dealt <= 0)
                continue;
            if (effect.ChargePerKill && MagicItems.ChargesLeft(attacker.Sheet, item) == 0)
                continue;
            int times = 1;
            if (effect.Readied && (times = SpendReadied(attacker, item, effect)) == 0)
                continue;
            if (shot)
                attacker.Sheet = Ammunition.Destroy(attacker.Sheet, item.Id);
            HitEffect(attacker, option, target, item, effect, times, critical);
        }
    }

    private void HitEffect(Combatant attacker, AttackOption option, Combatant target, ItemDefinition item, HitEffect effect, int times, bool critical)
    {
        if (effect.Damage is { } damage)
        {
            int total = 0;
            var texts = new List<string>();
            for (int i = 0; i < times; i++)
            {
                var (value, text) = RollDamage(damage.Expression, critical, greatWeapon: false);
                total += value;
                texts.Add(text);
            }
            int taken = Damage(attacker, option, target, total, damage.Type, critical, LocalizedText.Create(l => $"{item.Name[l]} {string.Join(" + ", texts)}"));
            if (effect.DrainsLife && taken > 0)
            {
                GiveTemporaryHitPoints(attacker, taken);
                Say(LocalizedText.Create(l => l.Pick($"  {attacker.Name[l]} a {attacker.TemporaryHitPoints} points de vie temporaires.", $"  {attacker.Name[l]} has {attacker.TemporaryHitPoints} Temporary Hit Points.")));
            }
        }
        if (target.Dead || target.HitPoints > effect.AtMostHitPoints)
            return;
        if (effect.Save is { } save)
        {
            var result = RollSave(target, save.Ability, save.Dc, save.Condition?.Condition, magical: true);
            Say(LocalizedText.Create(l => $"  {item.Name[l]}{l.Pick(" : ", ": ")}{D20TestText.Describe(result, SaveLabel(target, save.Ability))[l]}"));
            bool failed = result.Success != true;
            if (save.Damage is { } hurt)
                SaveDamage(attacker, ItemSource(item.Id, item.Name, hurt.Type), target, save, RollDamage(hurt.Expression, critical: false, greatWeapon: false), hurt.Type, failed);
            if (!failed)
            {
                if (effect.OnSuccess is { } instead)
                    ApplyCondition(target, save with { Condition = instead }, item.Name, attacker);
                return;
            }
            ApplyCondition(target, save, item.Name, attacker);
        }
        if (target.Dead)
            return;
        if (effect.Destroys)
        {
            DropToZero(attacker, target, item.Name);
            if (effect.ChargePerKill)
                attacker.Sheet = MagicItems.SpendCharge(attacker.Sheet, item.Id);
            return;
        }
        if (effect.Exhaustion > 0)
            Exhaust(attacker, target, effect.Exhaustion, item.Name);
        switch (effect.Aftermath)
        {
            case HitAftermath.Wounded when target.WoundDc == 0:
                target.WoundDc = effect.Save!.Dc;
                Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} ne peut plus récupérer de points de vie, jusqu’à un JS de Constitution réussi à la fin d’un de ses tours.",
                    $"  {target.Name[l]} can’t regain Hit Points until a successful Constitution save at the end of one of its turns.")));
                break;
            case HitAftermath.Withered when !target.Withered:
                target.Withered = true;
                Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} a le Désavantage aux tests et aux JS de Force et de Constitution.",
                    $"  {target.Name[l]} has Disadvantage on Strength and Constitution checks and saving throws.")));
                break;
        }
    }

    /// <summary>Exhaustion levels gained by a creature a hit exhausts; the sixth kills it.</summary>
    private void Exhaust(Combatant attacker, Combatant target, int levels, LocalizedText source)
    {
        if (target.Monster?.ExhaustionImmunity == true)
            return;
        target.Conditions = target.Conditions.WithExhaustion(target.Conditions.ExhaustionLevel + levels);
        Say(LocalizedText.Create(l => $"  {target.Name[l]}{l.Pick(" : Épuisement ", ": Exhaustion ")}{target.Conditions.ExhaustionLevel} ({source[l]})."));
        if (target.Conditions.ExhaustionLevel >= ConditionState.MaxExhaustion)
            DropToZero(attacker, target, source);
    }

    /// <summary>End of a wounded creature's turn (Sword of Wounding): the save that lets it regain Hit Points again.</summary>
    private void WoundAtTurnEnd(Combatant c)
    {
        if (c.WoundDc == 0 || c.Dead || IsOver)
            return;
        var save = RollSave(c, Ability.Constitution, c.WoundDc, null, magical: true);
        Say(LocalizedText.Create(l => "  " + D20TestText.Describe(save, SaveLabel(c, Ability.Constitution))[l] + l.Pick(" (plaie magique)", " (magic wound)")));
        if (save.Success != true)
            return;
        c.WoundDc = 0;
        Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} peut de nouveau récupérer des points de vie.", $"  {c.Name[l]} can regain Hit Points again.")));
    }

    /// <summary>What a save against damage forced by the ammunition shot is worth to the tactics: little on a creature it would waste itself on.</summary>
    private double ExpectedHitSaveDamage(AttackOption option, Combatant target)
    {
        double damage = HitEffectsOf(option).Where(e => !e.Effect.Natural20 && !e.Effect.Readied && Affects(e.Effect, target))
            .Sum(e => e.Effect.Save?.Damage is { } save ? 0.75 * AttackOption.Average(save.Expression) * DefenseFactor(target, save.Type) : 0);
        // A piece of slaying ammunition is kept for a creature that takes more than one hit: worth less than an ordinary arrow.
        return damage > 0 && target.HitPoints < damage ? -1 : damage;
    }

    // ───────────── Charges and daily properties, readied before the attack ─────────────

    /// <summary>
    /// What the character can ready for the next hit with the magic weapons in hand ("staff-of-striking:2",
    /// "staff-of-thunder-and-lightning:thunder"): the numbers of charges left to spend, the properties not used since dawn.
    /// </summary>
    internal static IReadOnlyList<string> ReadiedHits(CharacterSheet sheet)
    {
        var catalog = ContentLoader.LoadSrd();
        return [.. Equipment.WeaponsInHand(sheet, catalog).DistinctBy(w => w.Id).SelectMany(w => w.OnHit.Where(e => e.Readied).SelectMany(e =>
            e.Daily is { } daily
                ? sheet.ItemUsesSpent.ContainsKey(MagicItems.DailyKey(w.Id, daily)) ? [] : new[] { MagicItems.DailyKey(w.Id, daily) }
                : Enumerable.Range(1, Math.Min(e.MaxCharges, MagicItems.ChargesLeft(sheet, w))).Select(n => MagicItems.DailyKey(w.Id, n.ToString(System.Globalization.CultureInfo.InvariantCulture)))))];
    }

    /// <summary>"Bâton percussif : 2 charge(s)", "Staff of Thunder and Lightning: Thunder".</summary>
    internal static LocalizedText HitOptionName(string readied)
    {
        int at = readied.IndexOf(':', StringComparison.Ordinal);
        var item = ContentLoader.LoadSrd().Items[readied[..at]];
        var option = readied[(at + 1)..];
        return LocalizedText.Create(l => item.Name[l] + l.Pick(" : ", ": ") + option switch
        {
            "lightning" => l.Pick("foudre", "Lightning"),
            "thunder" => l.Pick("tonnerre", "Thunder"),
            "both" => l.Pick("tonnerre et foudre", "Thunder and Lightning"),
            _ => l.Pick($"{option} charge(s)", $"{option} charge(s)"),
        });
    }

    /// <summary>What a readied effect does, for its button.</summary>
    internal static LocalizedText HitOptionHint(string readied)
    {
        int at = readied.IndexOf(':', StringComparison.Ordinal);
        var option = readied[(at + 1)..];
        var effect = ContentLoader.LoadSrd().Items[readied[..at]].OnHit.First(e => e.Daily is null ? int.TryParse(option, out _) && e.MaxCharges > 0 : e.Daily == option);
        return LocalizedText.Create(l => l.Pick("Au prochain coup au corps à corps qui touche ce tour : ", "On the next melee hit this turn: ") + HitEffectText.Describe(effect)[l]);
    }

    /// <summary>
    /// Spends what the attacker readied for this effect of <paramref name="item"/>: how many times its damage is rolled (the
    /// charges spent), 0 when something else, or nothing, was readied.
    /// </summary>
    private int SpendReadied(Combatant attacker, ItemDefinition item, HitEffect effect)
    {
        if (attacker.ReadiedHit is not { } readied || !readied.StartsWith(item.Id + ":", StringComparison.Ordinal) || !ReadiedHits(attacker.Sheet).Contains(readied))
            return 0;
        var option = readied[(item.Id.Length + 1)..];
        int charges = 0;
        if (effect.Daily is { } daily ? daily != option : !int.TryParse(option, out charges))
            return 0;
        if (effect.BonusAction && attacker.BonusActionUsed)
            return 0;
        attacker.ReadiedHit = null;
        if (effect.BonusAction)
            attacker.BonusActionUsed = true;
        for (int i = 0; i < Math.Max(1, charges); i++)
            attacker.Sheet = MagicItems.SpendCharge(attacker.Sheet, effect.Daily is null ? item.Id : readied);
        Say(LocalizedText.Create(l => $"  {HitOptionName(readied)[l]}"
            + (effect.Daily is null ? l.Pick($" ({MagicItems.ChargesLeft(attacker.Sheet, item)} restante(s))", $" ({MagicItems.ChargesLeft(attacker.Sheet, item)} left)") : "") + "."));
        return Math.Max(1, charges);
    }

    // ───────────── After a spell's attack roll ─────────────

    /// <summary>
    /// What a spell's attack does besides its hit, whoever casts it: half the damage on a miss and the damage that comes later
    /// (Acid Arrow), the burst around the target (Ice Knife). <paramref name="upcast"/> gives the dice of the slot used.
    /// </summary>
    private void AfterSpellAttack(Combatant caster, AttackOption option, SpellAttackEffect attack, Combatant target, bool hit, int dc, Func<string, string> upcast)
    {
        if (!hit && attack.HalfOnMiss && !target.Dead && option.DamageDice is { } dice)
        {
            var (value, text) = RollDamage(dice, critical: false, greatWeapon: false);
            Damage(caster, option, target, (value + option.DamageBonus) / 2, option.DamageType, critical: false,
                LocalizedText.Create(l => $"{text}{(option.DamageBonus == 0 ? "" : " " + RulesText.Signed(option.DamageBonus))} / 2 ({l.Pick("raté", "miss")})"));
        }
        if (hit && !target.Dead && attack.LaterDamage is { } later)
            DealLater(caster, target, RollDamage(Rpg.Core.Dice.DiceExpression.Parse(upcast(later)), critical: false, greatWeapon: false), option.DamageType, option.Name);
        if (attack.Burst is not { } burst || IsOver)
            return;
        var save = new SaveEffect(burst.Ability, dc) { Damage = new(upcast(burst.Damage), burst.DamageType), Magical = true };
        var rolled = RollDamage(save.Damage.Expression, critical: false, greatWeapon: false);
        // Within 5 feet: the game's reading on bands, the target and at most one other creature of its side at the same distance.
        int feet = Distance(caster, target);
        var caught = Grid is not null ? _order.Distinct().Where(o => o != target && !o.Dead && !Absent(o) && o.SwallowedBy is null && InEmanation(target, o, Reach)).Prepend(target).ToList()
            : _order.Where(o => o != target && o != caster && o.OnPartySide == target.OnPartySide && !o.Dead && !Absent(o) && Distance(caster, o) == feet).Take(1).Prepend(target).ToList();
        foreach (var creature in caught.Where(c => !c.Dead))
        {
            var result = RollSave(creature, burst.Ability, dc, null, magical: true);
            Say(LocalizedText.Create(l => $"  {option.Name[l]}{l.Pick(" : ", ": ")}{D20TestText.Describe(result, SaveLabel(creature, burst.Ability))[l]}"));
            SaveDamage(caster, option with { DamageType = burst.DamageType }, creature, save, rolled, burst.DamageType, failed: result.Success != true);
        }
    }

    // ───────────── Damage that comes later ─────────────

    /// <summary><paramref name="target"/> will take the damage <paramref name="rolled"/> at the end of its next turn.</summary>
    private void DealLater(Combatant source, Combatant target, (int Value, string Text) rolled, DamageType type, LocalizedText name)
    {
        if (target.Dead || rolled.Value <= 0)
            return;
        target.DelayedDamage = [.. target.DelayedDamage, new DelayedDamage(rolled.Value, rolled.Text, type, name, source.Id, _turnCounter)];
        Say(LocalizedText.Create(l => l.Pick($"  {name[l]} : {target.Name[l]} subira d’autres dégâts à la fin de son prochain tour.",
            $"  {name[l]}: {target.Name[l]} will take more damage at the end of its next turn.")));
    }

    /// <summary>End of <paramref name="c"/>'s turn: the damage a spell left for it.</summary>
    private void DelayedDamageAtTurnEnd(Combatant c)
    {
        var due = c.DelayedDamage.Where(d => d.Since < _turnCounter).ToList();
        if (due.Count == 0)
            return;
        c.DelayedDamage = [.. c.DelayedDamage.Except(due)];
        foreach (var later in due)
        {
            if (c.Dead || IsOver)
                return;
            Damage(_order.FirstOrDefault(o => o.Id == later.Source) ?? Player, ItemSource("later", later.Name, later.Type), c, later.Amount, later.Type, critical: false,
                LocalizedText.Create(l => $"{later.Name[l]} {later.Text}"));
            CheckOutcome();
        }
    }
}
