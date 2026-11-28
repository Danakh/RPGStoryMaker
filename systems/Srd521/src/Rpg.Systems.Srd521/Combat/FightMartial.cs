using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Martial features of levels 6 to 10 in fights: the Barbarian's Instinctive Pounce, Brutal Strike, and the Path of the
/// Berserker's Mindless Rage and Retaliation; the Fighter's Tactical Master; the Monk's Empowered Strikes. (The Rage itself and
/// Reckless Attack are in <c>Fight.cs</c>; Feral Instinct is read by the Initiative roll.)
/// </summary>
public sealed partial class Fight
{
    /// <summary>
    /// Brutal Strike effects: Forceful Blow (the target is pushed 15 feet, the character follows: positions are unchanged on
    /// bands) and Hamstring Blow (Speed reduced by 15 feet until the start of the character's next turn).
    /// </summary>
    public static IReadOnlyList<(string Id, LocalizedText Name)> BrutalStrikeEffects { get; } =
        [("forceful", new("Coup appuyé", "Forceful Blow")), ("hamstring", new("Coup au jarret", "Hamstring Blow"))];

    /// <summary>Null when the player character can plan <paramref name="effect"/> for a Strength attack roll of this turn.</summary>
    public LocalizedText? CanBrutalStrike(string effect) => Try(() => PrepareBrutalStrike(effect));

    private (string Id, LocalizedText Name) PrepareBrutalStrike(string effect)
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer || Stats().BrutalStrikeSource is null)
            throw new LocalizedException("Aptitude Coup brutal absente.", "No Brutal Strike feature.");
        IReadOnlyList<(string Id, LocalizedText Name)> options = Stats().ImprovedBrutalStrikeSource is null ? BrutalStrikeEffects : [.. BrutalStrikeEffects, .. ImprovedBrutalStrikeEffects];
        var chosen = options.FirstOrDefault(e => e.Id == effect);
        if (chosen.Id is null)
            throw new LocalizedException($"Effet de Coup brutal inconnu : « {effect} » (appuyé, jarret, stupéfiant, déchirant).",
                $"Unknown Brutal Strike effect: \"{effect}\" (forceful, hamstring, staggering, sundering).");
        if (!c.Reckless)
            throw new LocalizedException("Coup brutal exige d’avoir recouru à Témérité à ce tour.", "Brutal Strike requires Reckless Attack this turn.");
        if (c.BrutalStrikeTurn == _turnCounter)
            throw new LocalizedException("Coup brutal est déjà utilisé à ce tour.", "Brutal Strike is already used this turn.");
        if (c.BrutalStrike == effect || c.BrutalStrike2 == effect)
            throw new LocalizedException("Cet effet est déjà prévu.", "This effect is already planned.");
        if (c.BrutalStrike is not null && (Stats().GreaterBrutalStrikeSource is null || c.BrutalStrike2 is not null))
            throw new LocalizedException("Un seul Coup brutal peut être prévu (Coup brutal amélioré de niveau 17 requis pour un second).",
                "Only one Brutal Strike effect can be planned (level 17's Improved Brutal Strike is needed for a second).");
        return chosen;
    }

    /// <summary>Brutal Strike: <paramref name="effect"/> will be added to the next Strength attack roll of this turn, which forgoes its Advantage.</summary>
    public void BrutalStrike(string effect)
    {
        var (id, name) = PrepareBrutalStrike(effect);
        var c = Current;
        if (c.BrutalStrike is null)
            c.BrutalStrike = id;
        else
            c.BrutalStrike2 = id;
        var source = Stats().BrutalStrikeSource!;
        int dice = Stats().BrutalStrikeDice;
        Say(LocalizedText.Create(l => l.Pick(
            $"{c.Name[l]} — {source[l]} : {name[l]} sur la prochaine attaque de Force de ce tour, sans Avantage (+{dice}d10 dégâts si elle touche).",
            $"{c.Name[l]} — {source[l]}: {name[l]} on this turn’s next Strength attack, forgoing Advantage (+{dice}d10 damage if it hits).")));
    }

    /// <summary>
    /// The Brutal Strike effect(s) carried by this attack roll (one, or two with Improved Brutal Strike, greater): the planned
    /// ones when the attack is a Strength attack that does not have Disadvantage once the Advantage of Reckless Attack is
    /// forgone (otherwise the plan waits for another roll). <paramref name="setup"/> is the one without that Advantage.
    /// </summary>
    private IReadOnlyList<string> TakeBrutalStrike(Combatant attacker, AttackOption option, ref D20TestSetup setup, Combatant target, CombatRange range)
    {
        if (attacker.BrutalStrike is not { } effect || !attacker.IsPlayer || option.Ability != Ability.Strength || option.SpellId is not null)
            return [];
        if (setup.EffectiveMode == RollMode.Disadvantage)
        {
            // The chosen roll mustn't have Disadvantage: with the plan set aside, this roll keeps Reckless Attack's Advantage.
            var second = attacker.BrutalStrike2;
            attacker.BrutalStrike = attacker.BrutalStrike2 = null;
            setup = BuildAttack(attacker, option, target, range);
            attacker.BrutalStrike = effect;
            attacker.BrutalStrike2 = second;
            return [];
        }
        List<string> effects = [effect];
        if (attacker.BrutalStrike2 is { } second2)
            effects.Add(second2);
        attacker.BrutalStrike = attacker.BrutalStrike2 = null;
        attacker.BrutalStrikeTurn = _turnCounter;
        return effects;
    }

    private void ApplyBrutalStrike(Combatant attacker, Combatant target, string effect)
    {
        var name = BrutalStrikeEffects.Concat(ImprovedBrutalStrikeEffects).First(e => e.Id == effect).Name;
        var source = LocalizedText.Create(l => $"{Stats().BrutalStrikeSource![l]}, {name[l]}");
        switch (effect)
        {
            case "hamstring":
                target.HamstrungBy = attacker.Id;
                target.MovementLeft = Math.Max(0, target.MovementLeft - 15);
                Say(LocalizedText.Create(l => l.Pick($"  {source[l]} : la Vitesse de {target.Name[l]} est réduite de {RulesText.Distance(15, l)} jusqu’au début du prochain tour de {attacker.Name[l]}.",
                    $"  {source[l]}: {target.Name[l]}’s Speed is reduced by {RulesText.Distance(15, l)} until the start of {attacker.Name[l]}’s next turn.")));
                return;
            case "staggering":
                // Improved Brutal Strike: Disadvantage on the target's next saving throw (one-shot), no Opportunity Attacks until the start of the Barbarian's next turn.
                target.StaggeringBlowDisadvantage = true;
                target.StaggeringBlowBy = attacker.Id;
                Say(LocalizedText.Create(l => l.Pick(
                    $"  {source[l]} : {target.Name[l]} a le Désavantage à son prochain jet de sauvegarde et ne peut pas effectuer d’attaque d’Opportunité jusqu’au début du prochain tour de {attacker.Name[l]}.",
                    $"  {source[l]}: {target.Name[l]} has Disadvantage on its next saving throw and can’t make Opportunity Attacks until the start of {attacker.Name[l]}’s next turn.")));
                return;
            case "sundering":
                // Improved Brutal Strike: +5 to the next attack roll made by another creature against the target, before the Barbarian's next turn.
                target.SunderingBlowBy = attacker.Id;
                Say(LocalizedText.Create(l => l.Pick(
                    $"  {source[l]} : le prochain jet d’attaque contre {target.Name[l]} par une autre créature, avant le prochain tour de {attacker.Name[l]}, bénéficie d’un bonus de +5.",
                    $"  {source[l]}: the next attack roll made by another creature against {target.Name[l]}, before {attacker.Name[l]}’s next turn, gains a +5 bonus.")));
                return;
        }
        Say(LocalizedText.Create(l => l.Pick(
            $"  {source[l]} : {target.Name[l]} est repoussé de {RulesText.Distance(15, l)}, {attacker.Name[l]} le suit (moitié de sa Vitesse, sans attaque d’Opportunité) : les positions ne changent pas.",
            $"  {source[l]}: {target.Name[l]} is pushed {RulesText.Distance(15, l)} away, {attacker.Name[l]} follows (half their Speed, no Opportunity Attacks): positions are unchanged.")));
    }

    /// <summary>Entering a Rage: Instinctive Pounce (a move of half the Speed) and Mindless Rage (Charmed and Frightened end).</summary>
    private void OnRageEntered(Combatant c)
    {
        var stats = Stats();
        if (stats.InstinctivePounceSource is { } pounce && Speed(c) > 0 && !c.SteadyAimSpeedZero)
        {
            int feet = Speed(c) / 2;
            c.MovementLeft += feet;
            Say(LocalizedText.Create(l => l.Pick($"  {pounce[l]} : {c.Name[l]} peut se déplacer de {RulesText.Distance(feet, l)} de plus.",
                $"  {pounce[l]}: {c.Name[l]} can move {RulesText.Distance(feet, l)} more.")));
        }
        if (stats.MindlessRageSource is { } mindless)
            foreach (var condition in new[] { Condition.Charmed, Condition.Frightened })
                if (c.Conditions.Has(condition))
                {
                    c.Conditions = c.Conditions.Without(condition);
                    Say(LocalizedText.Create(l => l.Pick($"  {mindless[l]} : l’état {RulesText.Name(condition)[l]} prend fin sur {c.Name[l]}.",
                        $"  {mindless[l]}: the {RulesText.Name(condition)[l]} condition ends on {c.Name[l]}.")));
                }
    }

    /// <summary>Mindless Rage: Immunity to Charmed and Frightened while the Rage is active.</summary>
    private bool MindlessRageImmune(Combatant target, Condition condition) =>
        target.IsPlayer && target.Raging && condition is Condition.Charmed or Condition.Frightened && StatsOf(target).MindlessRageSource is not null;

    /// <summary>Retaliation: when a creature within 5 feet damages the character, the Reaction answers with the best melee attack.</summary>
    private void Retaliate(Combatant attacker, Combatant pc)
    {
        if (attacker.Dead || pc.ReactionUsed || pc.Incapacitated || pc.IsDown || IsOver || RangeBetween(attacker, pc) != CombatRange.Melee)
            return;
        if (StatsOf(pc).RetaliationSource is null)
            return;
        var option = AttacksOf(pc).Where(o => o.Melee && CheckAttack(pc, o, attacker) is null)
            .MaxBy(o => ExpectedDamage(pc, o, attacker, CombatRange.Melee));
        if (option is null)
            return;
        pc.ReactionUsed = true;
        ResolveAttack(pc, option, attacker, AttackKind.Retaliation);
    }

    /// <summary>
    /// Tactical Master: the planned mastery replaces the one of the weapon for this attack (a weapon with a mastery the
    /// character can use); the plan is spent.
    /// </summary>
    private AttackOption TacticalMasterMastery(Combatant attacker, AttackOption option, AttackKind kind)
    {
        if (!attacker.IsPlayer || attacker.TacticalMaster is not { } id || option.Mastery is null || kind == AttackKind.Cleave)
            return option;
        attacker.TacticalMaster = null;
        var mastery = id switch { "push" => WeaponMastery.Push, "sap" => WeaponMastery.Sap, _ => WeaponMastery.Slow };
        return option with { Mastery = mastery };
    }

    /// <summary>The damage type of a hit: an Unarmed Strike of a Monk with Empowered Strikes deals Force damage when the target resists or is immune to its own type.</summary>
    private DamageType EmpoweredDamageType(Combatant attacker, AttackOption option, Combatant target) =>
        attacker.IsPlayer && option.Id == AttackOptions.UnarmedStrikeId && Stats().EmpoweredStrikesSource is not null
            && DefenseFactor(target, option.DamageType) < DefenseFactor(target, DamageType.Force)
            ? DamageType.Force : option.DamageType;
}

public sealed partial class Fight
{
    /// <summary>The masteries Tactical Master can swap in.</summary>
    public static IReadOnlyList<(string Id, LocalizedText Name)> TacticalMasterOptions { get; } =
        [("push", RulesText.Name(WeaponMastery.Push)), ("sap", RulesText.Name(WeaponMastery.Sap)), ("slow", RulesText.Name(WeaponMastery.Slow))];

    /// <summary>Null when the player character can plan <paramref name="mastery"/> for their next attack with a mastery weapon.</summary>
    public LocalizedText? CanTacticalMaster(string mastery) => Try(() => PrepareTacticalMaster(mastery));

    private (string Id, LocalizedText Name) PrepareTacticalMaster(string mastery)
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer || Stats().TacticalMasterSource is null)
            throw new LocalizedException("Aptitude Botte tactique absente.", "No Tactical Master feature.");
        var chosen = TacticalMasterOptions.FirstOrDefault(o => o.Id == mastery);
        if (chosen.Id is null)
            throw new LocalizedException($"Botte inconnue : « {mastery} » (poussée, sape, ralentissement).", $"Unknown mastery: \"{mastery}\" (push, sap, slow).");
        if (c.TacticalMaster is not null)
            throw new LocalizedException("Une botte tactique est déjà prévue.", "A Tactical Master mastery is already planned.");
        if (!AttacksOf(c).Any(o => o.Mastery is not null))
            throw new LocalizedException("Aucune arme dont vous pouvez exploiter la botte.", "No weapon whose mastery you can use.");
        return chosen;
    }

    /// <summary>Tactical Master: <paramref name="mastery"/> replaces the mastery of the weapon for the next attack of this turn that has one.</summary>
    public void TacticalMaster(string mastery)
    {
        var (id, name) = PrepareTacticalMaster(mastery);
        var c = Current;
        c.TacticalMaster = id;
        var source = Stats().TacticalMasterSource!;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} — {source[l]} : {name[l]} remplace la botte de l’arme à la prochaine attaque.",
            $"{c.Name[l]} — {source[l]}: {name[l]} replaces the weapon’s mastery on the next attack.")));
    }

    /// <summary>The mastery the automatic turn swaps in, or null: only a weak mastery (Graze, Nick) of the best melee attack gives way, to Sap.</summary>
    internal string? TacticalMasterChoice(Combatant pc)
    {
        if (pc.TacticalMaster is not null || Enemies.FirstOrDefault(e => !e.Dead && e.Range == CombatRange.Melee) is not { } target)
            return null;
        var best = AttacksOf(pc).Where(o => o.Melee && o.Mastery is not null && CheckAttack(pc, o, target) is null)
            .MaxBy(o => ExpectedDamage(pc, o, target, CombatRange.Melee));
        return best?.Mastery is WeaponMastery.Graze or WeaponMastery.Nick ? "sap" : null;
    }

    /// <summary>Indomitable: a failed saving throw of a party character is rerolled with the Fighter level added (once per Long Rest per use).</summary>
    private D20TestResult Indomitable(Combatant c, D20TestSetup setup, D20TestResult result)
    {
        if (!c.IsPlayer || result.Success != false || result.AutoFailed || Stats().Indomitable is not { } feature || Stats().RemainingUses(feature) == 0)
            return result;
        ActorSheet = ActorSheet.WithExpendedUse(feature.Id);
        // The Fighter level (multiclass characters add the level of the class that gave the feature).
        int level = Stats().ClassLevel("fighter");
        var first = Dice(result);
        setup.AddModifier(feature.Name, level);
        Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} — {feature.Name[l]} : relance son jet de sauvegarde raté {first} avec +{level}.",
            $"  {c.Name[l]} — {feature.Name[l]}: rerolls their failed saving throw {first} with +{level}.")));
        return D20TestResolver.Resolve(setup, _random);
    }

    /// <summary>Heroic Warrior: a turn begun without Heroic Inspiration gives it.</summary>
    private void HeroicWarrior(Combatant c)
    {
        if (!c.IsPlayer || c.IsDown || StatsOf(c).HeroicWarriorSource is not { } warrior || c.Sheet.HeroicInspiration)
            return;
        c.Sheet = c.Sheet with { HeroicInspiration = true };
        Say(LocalizedText.Create(l => l.Pick($"  {warrior[l]} : {c.Name[l]} se donne l’Inspiration héroïque.", $"  {warrior[l]}: {c.Name[l]} gives themselves Heroic Inspiration.")));
    }

    /// <summary>Self-Restoration: at the end of the turn, one of Frightened, Charmed or Poisoned ends.</summary>
    private void SelfRestoration(Combatant c)
    {
        if (!c.IsPlayer || c.IsDown || StatsOf(c).SelfRestorationSource is not { } source)
            return;
        foreach (var condition in new[] { Condition.Frightened, Condition.Charmed, Condition.Poisoned })
            if (c.Conditions.Has(condition))
            {
                c.Conditions = c.Conditions.Without(condition);
                Say(LocalizedText.Create(l => l.Pick($"  {source[l]} : l’état {RulesText.Name(condition)[l]} prend fin sur {c.Name[l]}.", $"  {source[l]}: the {RulesText.Name(condition)[l]} condition ends on {c.Name[l]}.")));
                return;
            }
    }
}
