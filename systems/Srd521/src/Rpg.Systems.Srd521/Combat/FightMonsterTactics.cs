using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// An effect of a monster's action that is not a condition (<see cref="MonsterHindrance"/>), inflicted by combatant
/// <see cref="Source"/> with its action <see cref="Action"/> at turn counter <see cref="Since"/>; Weakening Breath is saved
/// against again with <see cref="Ability"/> and <see cref="Dc"/>.
/// </summary>
public sealed record Hindrance(MonsterHindrance Kind, string Source, string Action, Ability Ability, int Dc, int Since);

/// <summary>
/// Monster traits that change how a fight unfolds: the hindrances of metallic dragons' breaths (Slowing Breath, Weakening
/// Breath), Rampage, Redirect Attack, Charge and Leap, and Split (the oozes multiply).
/// </summary>
public sealed partial class Fight
{
    // ───────────── Hindrances (Slowing Breath, Weakening Breath) ─────────────

    /// <summary>A failed save against a monster's action that hinders (Slowing Breath, Weakening Breath).</summary>
    private void Hinder(Combatant target, Combatant monster, MonsterSaveAttackDefinition action, MonsterHindrance kind)
    {
        target.Hindrances = [.. target.Hindrances.Where(h => h.Kind != kind), new Hindrance(kind, monster.Id, action.Id, action.Ability, action.Dc, _turnCounter)];
        Say(LocalizedText.Create(l => "  " + (kind == MonsterHindrance.Slowed
            ? l.Pick($"{target.Name[l]} est ralenti ({action.Name[l]}) : pas de Réaction, Vitesse réduite de moitié, une action ou une action Bonus mais pas les deux, jusqu’à la fin de son prochain tour.",
                $"{target.Name[l]} is slowed ({action.Name[l]}): no Reactions, Speed halved, an action or a Bonus Action but not both, until the end of their next turn.")
            : l.Pick($"{target.Name[l]} est affaibli ({action.Name[l]}) : Désavantage aux Tests d20 basés sur la Force, 1d4 soustrait à ses jets de dégâts ; nouveau JS à la fin de chacun de ses tours.",
                $"{target.Name[l]} is weakened ({action.Name[l]}): Disadvantage on Strength-based D20 Tests, 1d4 subtracted from their damage rolls; a new save at the end of each of their turns."))));
    }

    /// <summary>The name of the action behind <paramref name="c"/>'s hindrance of this kind.</summary>
    private LocalizedText HindranceName(Combatant c, MonsterHindrance kind)
    {
        var hindrance = c.Hindrances.First(h => h.Kind == kind);
        return _order.FirstOrDefault(o => o.Id == hindrance.Source)?.Monster?.SaveAttacks.FirstOrDefault(a => a.Id == hindrance.Action)?.Name
            ?? LocalizedText.Invariant(hindrance.Action);
    }

    /// <summary>End of <paramref name="c"/>'s turn: Slowing Breath ends after its next turn, Weakening Breath is saved against again.</summary>
    private void EndHindrances(Combatant c)
    {
        foreach (var hindrance in c.Hindrances.ToList())
        {
            if (c.Dead || IsOver)
                return;
            var name = HindranceName(c, hindrance.Kind);
            if (hindrance.Kind == MonsterHindrance.Slowed)
            {
                if (hindrance.Since >= _turnCounter)
                    continue;
                c.Hindrances = [.. c.Hindrances.Where(h => h != hindrance)];
                Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} n’est plus ralenti ({name[l]}).", $"  {c.Name[l]} is no longer slowed ({name[l]}).")));
                continue;
            }
            var save = RollSave(c, hindrance.Ability, hindrance.Dc, null);
            Say(LocalizedText.Create(l => $"  {name[l]}{l.Pick(" : ", ": ")}{D20TestText.Describe(save, SaveLabel(c, hindrance.Ability))[l]}"));
            if (save.Success == true)
            {
                c.Hindrances = [.. c.Hindrances.Where(h => h != hindrance)];
                Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} n’est plus affaibli.", $"  {c.Name[l]} is no longer weakened.")));
            }
        }
    }

    /// <summary>Weakening Breath: Disadvantage on a Strength-based D20 Test; Staff of Withering: on a Strength or Constitution check or save.</summary>
    private void AddWeakness(D20TestSetup setup, Combatant c, Ability ability, bool attack = false)
    {
        if (c.Withered && !attack && ability is Ability.Strength or Ability.Constitution)
            setup.AddAdvantage(new("Flétrissement", "Withering"), RollMode.Disadvantage);
        if (c.Weakened && ability == Ability.Strength)
            setup.AddAdvantage(HindranceName(c, MonsterHindrance.Weakened), RollMode.Disadvantage);
    }

    /// <summary>Weakening Breath: 1d4 subtracted from a damage roll (at least 0). Returns the new total.</summary>
    private int Weaken(Combatant attacker, int total, List<LocalizedText> parts)
    {
        if (!attacker.Weakened || total <= 0)
            return total;
        var hindrance = attacker.Hindrances.First(h => h.Kind == MonsterHindrance.Weakened);
        string dice = _order.FirstOrDefault(o => o.Id == hindrance.Source)?.Monster?.SaveAttacks.FirstOrDefault(a => a.Id == hindrance.Action)?.HindranceDice ?? "1d4";
        var (subtracted, text) = RollDamage(DiceExpression.Parse(dice), critical: false, greatWeapon: false);
        var name = HindranceName(attacker, MonsterHindrance.Weakened);
        parts.Add(LocalizedText.Create(l => $"− {text} {name[l]}"));
        return Math.Max(0, total - subtracted);
    }

    // ───────────── Rampage, Redirect Attack, Charge and Leap ─────────────

    /// <summary>A monster with Rampage damaged a creature that was already Bloodied, during its own turn.</summary>
    private void ArmRampage(Combatant attacker, bool wasBloodied, int dealt)
    {
        if (dealt > 0 && wasBloodied && attacker == Current && attacker.Monster?.Has<RampageTrait>() == true)
            attacker.RampageReady = true;
    }

    /// <summary>
    /// Rampage (Bonus Action, after damaging a creature already Bloodied): the monster moves up to half its Speed toward the
    /// opponent it does best against and makes its one attack. Returns whether it did.
    /// </summary>
    internal bool Rampage(Combatant monster)
    {
        bool ready = monster.RampageReady;
        monster.RampageReady = false;
        if (!ready || IsOver || monster.IsDown || monster.Incapacitated || monster.BonusActionUsed
            || monster.Monster?.Traits.OfType<RampageTrait>().FirstOrDefault() is not { } rampage)
            return false;
        const string key = "rampage";
        int used = monster.SpellsCast.GetValueOrDefault(key);
        if (used >= rampage.PerDay || AttacksOf(monster).FirstOrDefault(o => o.Id == rampage.Attack) is not { } option)
            return false;
        int reach = Speed(monster) / 2;
        // The target: the best expected damage from where half its Speed takes it.
        var target = Opponents(monster).Where(o => !o.IsDown && !Hidden(o) && o.SwallowedBy is null)
            .Select(o => (Target: o, Feet: CloserWithin(monster, o, reach, option)))
            .Where(x => option.CanReach(x.Feet))
            .OrderByDescending(x => ExpectedDamage(monster, option, x.Target, x.Feet))
            .Select(x => x.Target).FirstOrDefault();
        if (target is null)
            return false;
        monster.BonusActionUsed = true;
        monster.SpellsCast = new Dictionary<string, int>(monster.SpellsCast) { [key] = used + 1 };
        Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} se déchaîne ({rampage.Name[l]}, action Bonus).", $"{monster.Name[l]} goes on a rampage ({rampage.Name[l]}, Bonus Action).")),
            LocalizedText.Create(l => l.Pick($"{monster.Name[l]}, excité par le sang, se déchaîne !", $"{monster.Name[l]}, maddened by blood, goes on a rampage!")));
        int movement = monster.MovementLeft;
        monster.MovementLeft = reach;
        while (!IsOver && !monster.IsDown && !target.Dead && !option.CanReach(Distance(monster, target))
            && NextStep(monster, target) is { } step && monster.MovementLeft >= step.Cost)
            Approach(target.Id);
        monster.MovementLeft = movement;
        if (IsOver || monster.IsDown || target.Dead || CheckAttack(monster, option, target) is not null)
            return true;
        ResolveAttack(monster, option, target, AttackKind.Bonus);
        CheckOutcome();
        return true;
    }

    /// <summary>
    /// How far from <paramref name="target"/> <paramref name="mover"/> gets, in feet, stepping closer with this much
    /// <paramref name="movement"/> and stopping once <paramref name="option"/> reaches.
    /// </summary>
    internal int CloserWithin(Combatant mover, Combatant target, int movement, AttackOption option)
    {
        int feet = Distance(mover, target);
        foreach (var step in StepsToward(mover, target))
        {
            if (option.CanReach(feet) || movement < step.Cost)
                break;
            movement -= step.Cost;
            feet = step.Distance;
        }
        return feet;
    }

    /// <summary>
    /// Redirect Attack (Reaction): a monster that sees its attacker swaps places with a Small or Medium ally within 5 feet,
    /// which becomes the target. Returns the target of the attack.
    /// </summary>
    private Combatant RedirectAttack(Combatant attacker, Combatant target)
    {
        if (target.IsPlayer || target.OnPartySide == attacker.OnPartySide || target.ReactionUsed || target.Incapacitated
            || target.Monster?.Traits.OfType<RedirectAttackTrait>().FirstOrDefault() is not { } redirect || !CanSee(target, attacker))
            return target;
        var side = target.OnPartySide ? PartySide : Enemies;
        var ally = side.Where(a => a != target && !a.IsDown && a.SwallowedBy is null && Size(a) is Definitions.Size.Small or Definitions.Size.Medium
                && InMelee(target, a) && SwallowBlocks(attacker, a) is null)
            .OrderByDescending(a => a.HitPoints).FirstOrDefault();
        if (ally is null)
            return target;
        target.ReactionUsed = true;
        Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} échange sa place avec {ally.Name[l]} ({redirect.Name[l]}, Réaction) : {ally.Name[l]} devient la cible.",
                $"  {target.Name[l]} swaps places with {ally.Name[l]} ({redirect.Name[l]}, Reaction): {ally.Name[l]} becomes the target.")),
            LocalizedText.Create(l => l.Pick($"{target.Name[l]} pousse {ally.Name[l]} au-devant du coup.", $"{target.Name[l]} shoves {ally.Name[l]} into the blow.")));
        return ally;
    }

    /// <summary>
    /// Charge, Leap (Bonus Action): a monster with no opponent in melee gains the trait's movement to close in. Returns whether
    /// it did.
    /// </summary>
    internal bool BonusMove(Combatant monster)
    {
        if (monster.BonusActionUsed || monster.Incapacitated || Speed(monster) == 0
            || monster.Monster?.Traits.OfType<BonusMoveTrait>().FirstOrDefault(m => !m.Underwater || Underwater) is not { } move
            || Opponents(monster).Any(o => !o.IsDown && InMelee(monster, o)))
            return false;
        monster.BonusActionUsed = true;
        monster.MovementLeft += move.Feet;
        Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} : {move.Name[l]} (action Bonus), {RulesText.Distance(move.Feet, l)} de déplacement en plus.",
            $"{monster.Name[l]}: {move.Name[l]} (Bonus Action), {RulesText.Distance(move.Feet, l)} more movement.")));
        return true;
    }

    // ───────────── Split ─────────────

    /// <summary>
    /// Split (Reaction): a monster still Large or Medium with 10+ Hit Points that just became Bloodied or was subjected to one
    /// of the trait's damage types (even without taking damage: the oozes are immune to them) splits into two, one size
    /// smaller, sharing its Hit Points (rounded down); the new one acts right after it and is worth no XP of its own.
    /// </summary>
    private void Split(Combatant target, int before, DamageType type, DamageType? otherType)
    {
        if (target.IsDown || target.IsPlayer || target.ReactionUsed || target.Incapacitated || target.HitPoints < 10 || IsOver
            || Size(target) < Definitions.Size.Medium || target.Monster?.Traits.OfType<SplitTrait>().FirstOrDefault() is not { } split)
            return;
        bool bloodied = before > target.MaxHitPoints / 2 && target.Bloodied;
        if (!bloodied && !split.Triggers.Contains(type) && !(otherType is { } other && split.Triggers.Contains(other)))
            return;
        var monster = target.Monster!;
        int half = target.HitPoints / 2;
        int number = 2;
        while (_order.Any(c => c.Id == $"{monster.Id}-{number}"))
            number++;
        var twin = new Combatant($"{monster.Id}-{number}", LocalizedText.Create(l => $"{monster.Name[l]} {number}"), target.Side, monster)
        {
            HitPoints = half,
            MaxHitPoints = half,
            ArmorClass = target.ArmorClass,
            InitiativeModifier = target.InitiativeModifier,
            Initiative = target.Initiative,
            Shrink = target.Shrink + 1,
            SplitFrom = target.SplitFrom ?? target.Id,
            ReactionUsed = true,
        };
        target.ReactionUsed = true;
        target.HitPoints = target.MaxHitPoints = half;
        target.Shrink++;
        Field.PlaceWith(twin, target);
        InsertAfter(target, twin);
        var size = RulesText.Name(Size(target));
        Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} se divise ({split.Name[l]}, Réaction) : {target.Name[l]} et {twin.Name[l]}, de taille {size[l]}, {half} PV chacun.",
                $"  {target.Name[l]} splits ({split.Name[l]}, Reaction): {target.Name[l]} and {twin.Name[l]}, {size[l]}, {half} HP each.")),
            LocalizedText.Create(l => l.Pick($"{target.Name[l]} se divise en deux !", $"{target.Name[l]} splits in two!")));
    }

    /// <summary>Adds a creature born from <paramref name="origin"/> (Split, Loathsome Limbs) to its side, acting right after it.</summary>
    private void InsertAfter(Combatant origin, Combatant born)
    {
        _monsterOptions[born.Id] = AttackOptions.ForMonster(born.Monster!, () => born.Conditions);
        int at = _order.IndexOf(origin) + 1;
        _order.Insert(at, born);
        if (at <= _turnIndex)
            _turnIndex++;
        if (origin.IsEnemy)
            Enemies = [.. Enemies, born];
        else
            Allies = [.. Allies, born];
    }

    // ───────────── Shape-Shift ─────────────

    /// <summary>The form a shape-shifter has now (its true form until it shifts), or null for a monster without Shape-Shift.</summary>
    public static MonsterForm? FormOf(Combatant c) =>
        c.Monster?.Traits.OfType<ShapeShiftTrait>().FirstOrDefault() is { Forms.Count: > 0 } shift
            ? shift.Forms.FirstOrDefault(f => f.Id == c.Form) ?? shift.Forms[0]
            : null;

    /// <summary>Shape-Shift (Bonus Action): the monster takes another of its forms; its Speed this turn follows the new form.</summary>
    internal void ShapeShift(Combatant monster, string formId)
    {
        var shift = monster.Monster!.Traits.OfType<ShapeShiftTrait>().First();
        var form = shift.Forms.First(f => f.Id == formId);
        int before = Speed(monster);
        monster.BonusActionUsed = true;
        monster.Form = formId == shift.Forms[0].Id ? null : formId;
        monster.MovementLeft = Math.Max(0, monster.MovementLeft + Speed(monster) - before);
        // On a map, whoever grew finds room.
        Grid?.Settle(monster);
        var size = RulesText.Name(Size(monster));
        Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} : {shift.Name[l]} (action Bonus) → {form.Name[l]} (taille {size[l]}, Vitesse {RulesText.Distance(Speed(monster), l)}).",
                $"{monster.Name[l]}: {shift.Name[l]} (Bonus Action) → {form.Name[l]} ({size[l]}, Speed {RulesText.Distance(Speed(monster), l)}).")),
            LocalizedText.Create(l => l.Pick($"{monster.Name[l]} prend sa {form.Name[l]} !", $"{monster.Name[l]} takes its {form.Name[l]}!")));
    }

    // ───────────── Adhesive ─────────────

    /// <summary>
    /// Adhesive (the mimic in object form): a member of the party's side that hits it with a melee attack sticks to it — the
    /// Grappled condition (escape DC of the trait, checks to escape with Disadvantage), whatever else the mimic holds.
    /// </summary>
    private void Adhere(Combatant attacker, AttackOption option, Combatant mimic)
    {
        if (!option.Melee || option.SpellId is not null || !attacker.OnPartySide || !mimic.IsEnemy || mimic.Dead || attacker.Dead || IsOver
            || mimic.Monster?.Traits.OfType<AdhesiveTrait>().FirstOrDefault() is not { } adhesive
            || (adhesive.Form is { } form && FormOf(mimic)?.Id != form)
            || attacker.GrappledBy is not null || attacker.SwallowedBy is not null || Size(attacker) > adhesive.MaxSize)
            return;
        attacker.GrappledBy = mimic.Id;
        attacker.GrappleDc = adhesive.EscapeDc;
        attacker.GrappleEscapeDisadvantage = true;
        attacker.MovementLeft = 0;
        attacker.Conditions = attacker.Conditions.With(Condition.Grappled);
        Say(LocalizedText.Create(l => l.Pick(
                $"  {mimic.Name[l]} — {adhesive.Name[l]} : {attacker.Name[l]} reste collé et subit l’état Agrippé (évasion DD {adhesive.EscapeDc}, tests avec Désavantage).",
                $"  {mimic.Name[l]} — {adhesive.Name[l]}: {attacker.Name[l]} sticks to it and has the Grappled condition (escape DC {adhesive.EscapeDc}, checks with Disadvantage).")),
            LocalizedText.Create(l => l.Pick($"{attacker.Name[l]} reste collé à {mimic.Name[l]} !", $"{attacker.Name[l]} is stuck to {mimic.Name[l]}!")));
    }

    // ───────────── Loathsome Limbs ─────────────

    private static LoathsomeLimbsTrait? LoathsomeLimbs(Combatant c) => c.Monster?.Traits.OfType<LoathsomeLimbsTrait>().FirstOrDefault();

    /// <summary>Loathsome Limbs: damage of the trait's type a troll takes counts toward severing a limb this turn.</summary>
    private static void CountLimbDamage(Combatant target, DamageType type, int amount)
    {
        if (amount > 0 && LoathsomeLimbs(target) is { } limbs && limbs.DamageType == type)
            target.LimbDamage += amount;
    }

    /// <summary>
    /// The end of any turn: each troll still in the fight that is Bloodied and took 15+ Slashing damage during the turn loses
    /// a limb (a use a day), which becomes a Troll Limb acting right after it; the troll gains an Exhaustion level per missing
    /// limb. Then the damage counts start again for the next turn.
    /// </summary>
    private void SeverLimbs()
    {
        foreach (var troll in _order.Where(c => c.LimbDamage > 0).ToList())
        {
            int taken = troll.LimbDamage;
            troll.LimbDamage = 0;
            if (troll.Dead || IsOver || !troll.Bloodied || LoathsomeLimbs(troll) is not { } limbs || taken < limbs.Threshold
                || troll.SpellsCast.GetValueOrDefault(LimbsKey) >= limbs.PerDay || !_catalog.Monsters.TryGetValue(limbs.Limb, out var limbMonster))
                continue;
            troll.SpellsCast = new Dictionary<string, int>(troll.SpellsCast) { [LimbsKey] = troll.SpellsCast.GetValueOrDefault(LimbsKey) + 1 };
            troll.SeveredLimbs++;
            troll.Conditions = troll.Conditions.WithExhaustion(troll.Conditions.ExhaustionLevel + 1);
            int number = 1;
            while (_order.Any(c => c.Id == $"{limbMonster.Id}-{number}"))
                number++;
            var limb = new Combatant($"{limbMonster.Id}-{number}", LocalizedText.Create(l => $"{limbMonster.Name[l]} {number}"), troll.Side, limbMonster)
            {
                HitPoints = limbMonster.HitPoints,
                MaxHitPoints = limbMonster.HitPoints,
                ArmorClass = limbMonster.ArmorClass,
                InitiativeModifier = troll.InitiativeModifier,
                Initiative = troll.Initiative,
                SplitFrom = troll.Id,
            };
            Field.PlaceWith(limb, troll);
            InsertAfter(troll, limb);
            Say(LocalizedText.Create(l => l.Pick(
                    $"{troll.Name[l]} — {limbs.Name[l]} : un membre tranché ({taken} dégâts tranchants ce tour) tombe et devient {limb.Name[l]}, qui agit juste après lui ; {troll.Name[l]} subit 1 niveau d’Épuisement par membre manquant ({troll.SeveredLimbs}).",
                    $"{troll.Name[l]} — {limbs.Name[l]}: a severed limb ({taken} Slashing damage this turn) falls and becomes {limb.Name[l]}, acting right after it; {troll.Name[l]} has 1 Exhaustion level per missing limb ({troll.SeveredLimbs}).")),
                LocalizedText.Create(l => l.Pick($"Un membre tranché de {troll.Name[l]} se met à combattre seul !", $"A severed limb of {troll.Name[l]} fights on its own!")));
        }
    }

    /// <summary>Loathsome Limbs: a troll that regains Hit Points grows its missing limbs back (their Exhaustion levels end).</summary>
    private void RegrowLimbs(Combatant troll)
    {
        if (troll.SeveredLimbs == 0)
            return;
        int missing = troll.SeveredLimbs;
        troll.SeveredLimbs = 0;
        troll.Conditions = troll.Conditions.WithExhaustion(troll.Conditions.ExhaustionLevel - missing);
        Say(LocalizedText.Create(l => l.Pick($"  Les membres manquants de {troll.Name[l]} repoussent (Épuisement −{missing}).", $"  {troll.Name[l]}’s missing limbs grow back (Exhaustion −{missing}).")));
    }

    private const string LimbsKey = "trait:loathsome-limbs";

    /// <summary>The XP an enemy is worth when defeated: none for one that split from another (Split).</summary>
    public static int ExperienceOf(Combatant enemy) => ExperienceOf(enemy, lair: false);

    /// <summary>
    /// The XP an enemy is worth when defeated; <paramref name="lair"/> reads its lair XP instead, when the stat block has
    /// one (<see cref="MonsterDefinition.ExperienceInLair"/>). None for one that split from another (Split).
    /// </summary>
    public static int ExperienceOf(Combatant enemy, bool lair) =>
        enemy.SplitFrom is not null ? 0 : lair ? enemy.Monster?.ExperienceInLair ?? enemy.Monster?.Experience ?? 0 : enemy.Monster?.Experience ?? 0;
}
