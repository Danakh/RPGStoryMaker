using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Features;
using Rpg.Systems.Srd521.Magic;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Activated abilities of the registry (<see cref="ActivatedAbilities"/>) in a fight: the context they run in (the turn's
/// economy, the party's combatants) and the entry points of commands, buttons and tactics.
/// </summary>
public sealed partial class Fight
{
    /// <summary>Why the current character cannot use the ability <paramref name="id"/> now; null when they can.</summary>
    public LocalizedText? CanUseAbility(string id, AbilityUse? use = null) =>
        IsOver ? new LocalizedText("Le combat est terminé.", "The fight is over.")
        : !Current.IsPlayer ? new LocalizedText("Cible invalide.", "Invalid target.")
        : ActivatedAbilities.CannotUse(ActivatedAbilities.Get(id), new AbilityContext(this), use);

    /// <summary>The current character uses the ability <paramref name="id"/> of the registry.</summary>
    public void UseAbility(string id, AbilityUse? use = null)
    {
        EnsureCanAct();
        if (!Current.IsPlayer)
            throw new LocalizedException("Cible invalide.", "Invalid target.");
        ActivatedAbilities.Use(ActivatedAbilities.Get(id), new AbilityContext(this), use);
    }

    /// <summary>What the current character's abilities see of the fight (for tactics that weigh an ability's targets).</summary>
    internal IRulesContext RulesContext => new AbilityContext(this);

    /// <summary>The registry's abilities the current character has and may use in a fight.</summary>
    public IEnumerable<AbilityDefinition> Abilities => Current.IsPlayer ? ActivatedAbilities.Of(Stats(), AbilityScope.Fight) : [];

    /// <summary>
    /// The abilities the current character can use on themselves right now, one entry per option: the label and hint of the
    /// button and the fight command it sends. Everything comes from the ability's definition.
    /// </summary>
    public IEnumerable<(AbilityDefinition Ability, LocalizedText Label, string Command, LocalizedText Hint, AimedArea? Area)> UsableAbilities()
    {
        if (IsOver || !Current.IsPlayer)
            yield break;
        foreach (var ability in Abilities.Where(a => a.SelfUse))
        {
            IReadOnlyList<string?> options = ability.Options is { } offered ? [.. offered(this)] : [null];
            foreach (var option in options)
            {
                // On a map, an area may be aimed anywhere, enemies known or not.
                var area = ability.Area?.Invoke(option) is { } shape ? AreaOf(shape, 0) : null;
                if (Aiming(area is null ? null : AnyAim(area), () => CanUseAbility(ability.Id, new AbilityUse(Option: option))) is not null)
                    continue;
                yield return (ability, ability.Label?.Invoke(this, option) ?? ability.Name,
                    string.IsNullOrEmpty(option) ? ability.Command : $"{ability.Command} {option}",
                    ability.Hint?.Invoke(this, option) ?? ability.Summary, area);
            }
        }
    }

    /// <summary>
    /// The abilities the current character can aim at the enemy <paramref name="enemyId"/> right now (its group's buttons):
    /// label, hint and the fight command, "&lt;command&gt; &lt;number&gt;" (<paramref name="number"/>: the enemy's number).
    /// </summary>
    public IEnumerable<(AbilityDefinition Ability, LocalizedText Label, string Command, LocalizedText Hint)> UsableAbilitiesOn(string enemyId, int number)
    {
        if (IsOver || !Current.IsPlayer)
            yield break;
        foreach (var ability in Abilities.Where(a => a.TargetsEnemy))
        {
            if (CanUseAbility(ability.Id, new AbilityUse { EnemyId = enemyId }) is not null)
                continue;
            yield return (ability, ability.EnemyLabel?.Invoke(this) ?? ability.Label?.Invoke(this, null) ?? ability.Name, $"{ability.Command} {number}",
                ability.EnemyHint?.Invoke(this) ?? ability.Hint?.Invoke(this, null) ?? ability.Summary);
        }
    }

    /// <summary>
    /// The automatic turn's use of the registry's abilities of <paramref name="phase"/>, by rank: each one whose
    /// <see cref="AbilityDefinition.Tactic"/> gives a use that can be made now is used; in an <paramref name="exclusive"/>
    /// phase, only the first. Returns whether one was used.
    /// </summary>
    internal bool UseTacticalAbilities(Combatant pc, AbilityTacticPhase phase, bool exclusive = false)
    {
        bool used = false;
        foreach (var ability in Abilities.Where(a => a.TacticPhase == phase && a.Tactic is not null).OrderBy(a => a.TacticRank))
        {
            if (IsOver || pc.IsDown || Current != pc)
                break;
            if (ability.Tactic!(this, pc) is not { } use || CanUseAbility(ability.Id, use) is not null)
                continue;
            UseAbility(ability.Id, use);
            used = true;
            if (exclusive)
                break;
        }
        return used;
    }

    private sealed class AbilityContext(Fight fight) : IRulesContext
    {
        public bool InFight => true;

        public LocalizedText ActorName => fight.Current.Name;

        public CharacterStats Stats => fight.Stats();

        public CharacterSheet Sheet
        {
            get => fight.ActorSheet;
            set => fight.ActorSheet = value;
        }

        public IRandomSource Random => fight._random;

        public IReadOnlyList<AbilityTarget> Party =>
            [.. fight.Party.Where(c => !c.Dead).OrderByDescending(c => c == fight.Current).Select(Target)];

        private AbilityTarget Target(Combatant c) => new(c.Id, c.Name, c.HitPoints, c.MaxHitPoints, c == fight.Current);

        public LocalizedText? CannotPay(AbilityCost cost)
        {
            var c = fight.Current;
            if (c.Incapacitated)
                return LocalizedText.Create(l => l.Pick($"{c.Name[l]} ne peut pas agir.", $"{c.Name[l]} cannot act."));
            return cost switch
            {
                AbilityCost.BonusAction when c.BonusActionUsed => new("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used."),
                AbilityCost.Action or AbilityCost.MagicAction when c.ActionUsed => new("L’action de ce tour est déjà utilisée.", "This turn’s action is already used."),
                AbilityCost.MagicAction when c.SurgeUsed => new("L’action donnée par Fougue ne peut pas être l’action Magie.", "The action given by Action Surge cannot be the Magic action."),
                _ => null,
            };
        }

        public void Pay(AbilityCost cost)
        {
            var c = fight.Current;
            if (cost == AbilityCost.BonusAction)
                c.BonusActionUsed = true;
            else if (cost is AbilityCost.Action or AbilityCost.MagicAction)
            {
                c.ActionUsed = true;
                c.AttacksLeft = 0;
            }
        }

        public (AbilityTarget Now, int Healed) Heal(AbilityTarget target, int amount)
        {
            var c = fight.Find(target.Id);
            int healed = fight.Heal(c, Math.Max(0, amount));
            return (Target(c), healed);
        }

        public void Say(LocalizedText text) => fight.Say(text);

        public void GiveBardicDie(AbilityTarget target, string die)
        {
            var c = fight.Find(target.Id);
            c.Sheet = c.Sheet with { BardicDie = die };
        }

        public bool HasBardicDie(AbilityTarget target) => fight.Find(target.Id).Sheet.BardicDie is not null;

        public IReadOnlyList<AbilityTarget> Enemies =>
            [.. fight.Enemies.Where(e => !e.Dead).Select(e => new AbilityTarget(e.Id, e.Name, e.HitPoints, e.MaxHitPoints, false) { Enemy = true, Feet = fight.DistanceTo(e) })];

        public bool Save(AbilityTarget target, Ability ability, int dc, Conditions.Condition? against = null, bool magical = false)
        {
            var enemy = fight.Find(target.Id);
            var save = fight.RollSave(enemy, ability, dc, against, magical: magical);
            fight.Say(LocalizedText.Create(l => "  " + D20TestText.Describe(save, SaveLabel(enemy, ability))[l]));
            return save.Success == true;
        }

        public void Damage(AbilityTarget target, int amount, DamageType type, LocalizedText source, LocalizedText detail)
        {
            fight.Damage(fight.Current, ChannelSource(source) with { DamageType = type }, fight.Find(target.Id), amount, type, critical: false, detail);
            fight.CheckOutcome();
        }

        public void Inflict(AbilityTarget target, Conditions.Condition condition, LocalizedText source) => fight.Inflict(fight.Find(target.Id), condition, source);

        public void Hostile() => fight.EndSanctuary(fight.Current);

        public void GiveTemporaryHitPoints(int amount) => fight.GiveTemporaryHitPoints(fight.Current, amount);

        public IFightTurn Turn => new FightTurn(fight, fight.Current);

        public void After(AbilityDefinition ability)
        {
            // Tactical Shift: Second Wind comes with a free move.
            if (ability.Id == ActivatedAbilities.SecondWind && fight.Stats().TacticalShiftSource is { } shift)
                fight.FreeMove(fight.Current, shift);
            // Instinctive Pounce, Mindless Rage.
            if (ability.Id == "rage")
                fight.OnRageEntered(fight.Current);
            // Fleet Step: Step of the Wind comes with Patient Defense and Flurry of Blows.
            if (ability.Id is "patient-defense" or "flurry-of-blows")
                fight.FleetStep(fight.Current);
        }
    }

    /// <summary>The current combatant's turn as abilities see it (<see cref="IRulesContext.Turn"/>).</summary>
    private sealed class FightTurn(Fight fight, Combatant c) : IFightTurn
    {
        public int Number => fight._turnCounter;

        public bool ActionUsed => c.ActionUsed;

        public int AttacksLeft => c.AttacksLeft;

        public bool SurgeUsed => c.SurgeUsed;

        public bool Moved => c.MovementLeft < fight.Speed(c);

        public void GrantAction()
        {
            c.SurgeUsed = true;
            c.ActionUsed = false;
            c.AttacksLeft = 0;
        }

        public void Dash() => c.MovementLeft += fight.Speed(c);

        public void Disengage() => c.Disengaged = true;

        public void Dodge() => c.Dodging = true;

        public void HoldStill()
        {
            c.SteadyAimSpeedZero = true;
            c.MovementLeft = 0;
        }

        public (int Total, string Text) Roll(string dice) => fight.RollDamage(DiceExpression.Parse(dice), critical: false, greatWeapon: false);

        public void EndConcentration(LocalizedText why)
        {
            if (fight.ConcentrationSpell() is not null)
                fight.EndConcentration(why);
        }

        public Combatant Actor => c;

        public int Round => fight.Round;

        public Combatant Find(AbilityTarget target) => fight.Find(target.Id);

        public bool Over => fight.IsOver;

        public int Speed => c.SteadyAimSpeedZero ? 0 : fight.Speed(c);

        public IReadOnlyList<AttackOption> Attacks => fight.AttacksOf(c);

        public void RefreshArmorClass() => fight.As(c, fight.RefreshPlayerArmorClass);

        public void EndWildShape(LocalizedText why) => fight.EndWildShape(c, why);

        public bool CanSpendAttack => c.AttacksLeft > 0 || !c.ActionUsed || fight.CanUseHasteAction;

        public void SpendAttack() => fight.SpendAttack(c);

        public void Reveal(LocalizedText why)
        {
            fight.EndHiding(c, why);
            fight.EndInvisibility();
        }

        public void MoveAwayFromEnemies()
        {
            if (fight.Teleport(c, 30))
                return;
            foreach (var enemy in fight.Enemies.Where(e => !e.Dead))
                fight.Field.Push(c, enemy);
        }

        public void Damage(AbilityTarget target, AttackOption source, int amount, LocalizedText detail)
        {
            fight.Damage(c, source, fight.Find(target.Id), amount, source.DamageType, critical: false, detail);
            fight.CheckOutcome();
        }

        public AreaCatch? Caught(AreaOfEffect shape)
        {
            if (fight.Grid is null)
                return null;
            var caught = fight.CaughtByCurrent(shape, 0, Fight.AreaName);
            return new(caught is not null, [.. (caught ?? []).Select(t => new AbilityTarget(t.Id, t.Name, t.HitPoints, t.MaxHitPoints, t == c) { Enemy = t.IsEnemy, Feet = fight.Distance(c, t) })]);
        }

        public int SpellSaveDc(CharacterSpell known) => fight.Stats().SpellSaveDc(known.Ability) + (fight.InnateFor(known) ? 1 : 0);

        public DamageType BestElement(Combatant target, DamageType current) => fight.BestElement(target, current);

        public LocalizedText? CheckAttack(AttackOption option, AbilityTarget target) => fight.CheckAttack(c, option, fight.Find(target.Id));

        public bool Attack(AbilityTarget target, AttackOption option, AbilityAttack kind = AbilityAttack.Normal)
        {
            bool hit = fight.ResolveAttack(c, option, fight.Find(target.Id), kind switch
            {
                AbilityAttack.BonusUnarmed => AttackKind.BonusUnarmed,
                AbilityAttack.Flurry => AttackKind.Flurry,
                _ => AttackKind.Normal,
            });
            fight.CheckOutcome();
            return hit;
        }

        public AttackOption SpellAttack(CharacterSpell known) => fight.SpellAttackOption(known, Spellcasting.ExtraLevels(fight.ActorSheet, known.Spell));

        public void DrainLife(SpellDefinition spell, int dealt) => fight.DrainLife(c, spell, dealt);

        public bool Absent(Combatant other) => Fight.Absent(other);

        public RulesCatalog Catalog => fight._catalog;

        public bool UsableHere(SpellDefinition spell) => fight.UsableInThisFight(spell);

        public LocalizedText? CanCastFree(CharacterSpell spell, string? targetId) => fight.WithFreeCast(spell, () => fight.CanCast(spell.Spell.Id, targetId));

        public void CastFree(CharacterSpell spell, string? targetId) => fight.WithFreeCast<object?>(spell, () =>
        {
            fight.CastSpell(spell.Spell.Id, targetId);
            return null;
        });

        public double ExpectedDamage(CharacterSpell spell, AbilityTarget target) => fight.WithFreeCast(spell, () => fight.ExpectedSpellDamage(spell, fight.Find(target.Id)));

        public bool Immune(Combatant target, Conditions.Condition condition) => fight.ImmuneTo(target, condition);
    }
}
