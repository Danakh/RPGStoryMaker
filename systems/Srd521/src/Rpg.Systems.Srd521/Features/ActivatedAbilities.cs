using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Features;

/// <summary>What using an ability takes in a fight; outside fights nothing is counted.</summary>
public enum AbilityCost
{
    None,
    /// <summary>The turn's action.</summary>
    Action,
    /// <summary>The Magic action (not the action given by Action Surge).</summary>
    MagicAction,
    BonusAction,
}

[Flags]
public enum AbilityScope
{
    Fight = 1,
    /// <summary>Outside fights (exploration, between scenes).</summary>
    Field = 2,
    Both = Fight | Field,
}

/// <summary>A member of the party, or an enemy, an ability may be used on, as the context sees them now.</summary>
public sealed record AbilityTarget(string Id, LocalizedText Name, int HitPoints, int MaxHitPoints, bool Self)
{
    /// <summary>SRD "Bloodied": half the Hit Points or fewer.</summary>
    public bool Bloodied => HitPoints * 2 <= MaxHitPoints;

    /// <summary>An enemy (<see cref="IRulesContext.Enemies"/>), not a member of the party.</summary>
    public bool Enemy { get; init; }

    /// <summary>How far from the actor, in feet (0 for the party).</summary>
    public int Feet { get; init; }
}

/// <summary>
/// How an ability is used: on whom (null = the character), how much of a pool (null = what is needed) and which of its
/// options (<see cref="AbilityDefinition.Options"/>: a Wild Shape form, a Cunning Strike effect, "focus"…).
/// </summary>
public sealed record AbilityUse(string? TargetId = null, int? Amount = null, string? Option = null)
{
    /// <summary>The enemy aimed at (<see cref="AbilityDefinition.TargetsEnemy"/>); null: none, or the ability's automatic choice.</summary>
    public string? EnemyId { get; init; }
}

/// <summary>
/// When the automatic turn (<c>CombatTactics</c>) considers an ability, in the order of the turn: abilities of one phase are
/// tried in the registry's order; in an exclusive phase only the first used counts.
/// </summary>
public enum AbilityTacticPhase
{
    /// <summary>Never by the automatic turn.</summary>
    None,
    /// <summary>Before anything (Stunning Strike).</summary>
    Opening,
    /// <summary>After Hunter's Mark: rage, reckless attack, healing oneself.</summary>
    Buff,
    /// <summary>After a potion: weapon enhancements (Sacred Weapon).</summary>
    Weapon,
    /// <summary>After a healing word: the spectral weapon's attack.</summary>
    Summon,
    /// <summary>Channel Divinity and the like (exclusive).</summary>
    Channel,
    /// <summary>A Magic action again before attacking (Vampiric Touch).</summary>
    Magic,
    /// <summary>After the attacks, the Bonus Action's strikes (exclusive).</summary>
    Bonus,
}

/// <summary>
/// What an activated ability may read and do, whether a fight is going on (<c>Fight.AbilityContext</c>: turn economy, the
/// combatants) or not (<c>Srd521PlayerCharacter</c>'s field context: the party's sheets). An ability is written once against
/// this interface and works in both.
/// </summary>
public interface IRulesContext
{
    bool InFight { get; }

    /// <summary>The actor's turn in the fight going on (its economy and the states abilities set on it); null outside fights.</summary>
    IFightTurn? Turn => null;

    /// <summary>The character using the ability.</summary>
    LocalizedText ActorName { get; }

    /// <summary>The actor's statistics, computed from their sheet as it is now.</summary>
    CharacterStats Stats { get; }

    /// <summary>The actor's sheet (limited uses are spent on it).</summary>
    CharacterSheet Sheet { get; set; }

    IRandomSource Random { get; }

    /// <summary>The living members of the party, the actor first, with their Hit Points now.</summary>
    IReadOnlyList<AbilityTarget> Party { get; }

    /// <summary>Why the actor cannot act at all or cannot pay <paramref name="cost"/> now; null when they can.</summary>
    LocalizedText? CannotPay(AbilityCost cost);

    void Pay(AbilityCost cost);

    /// <summary>Restores up to <paramref name="amount"/> Hit Points to a party member; returns them as they are afterwards and what they regained.</summary>
    (AbilityTarget Now, int Healed) Heal(AbilityTarget target, int amount);

    /// <summary>A line for the fight log, or for the player and the GM outside fights.</summary>
    void Say(LocalizedText text);

    /// <summary>What the context adds once the ability is used (a fight's free move of Tactical Shift after Second Wind…).</summary>
    void After(AbilityDefinition ability);

    /// <summary>The living enemies the actor may aim at, with their distance; none outside fights.</summary>
    IReadOnlyList<AbilityTarget> Enemies => [];

    /// <summary>Gives a party member a Bardic Inspiration die (<see cref="CharacterSheet.BardicDie"/>).</summary>
    void GiveBardicDie(AbilityTarget target, string die);

    /// <summary>Whether a party member already holds a Bardic Inspiration die.</summary>
    bool HasBardicDie(AbilityTarget target);

    /// <summary>
    /// The enemy <paramref name="target"/>'s saving throw against <paramref name="dc"/>, told; whether it succeeds. With
    /// <paramref name="against"/>, the condition it resists (immunities, Advantage); <paramref name="magical"/> for Magic Resistance.
    /// </summary>
    bool Save(AbilityTarget target, Ability ability, int dc, Condition? against = null, bool magical = false) => throw new InvalidOperationException("No enemy outside fights.");

    /// <summary>Gives the enemy <paramref name="target"/> a condition (its immunities apply), told with <paramref name="source"/>.</summary>
    void Inflict(AbilityTarget target, Condition condition, LocalizedText source) => throw new InvalidOperationException("No enemy outside fights.");

    /// <summary>The actor deals <paramref name="amount"/> damage of <paramref name="type"/> to the enemy <paramref name="target"/> (its defenses apply), told with <paramref name="detail"/>.</summary>
    void Damage(AbilityTarget target, int amount, DamageType type, LocalizedText source, LocalizedText detail) => throw new InvalidOperationException("No enemy outside fights.");

    /// <summary>Gives the actor Temporary Hit Points (the higher of the two counts); in a fight they are the combatant's.</summary>
    void GiveTemporaryHitPoints(int amount) => Sheet = Sheet with { TemporaryHitPoints = TemporaryHitPointsEffect.Keep(Sheet.TemporaryHitPoints, amount) };

    /// <summary>The actor turns against an enemy (what lasts only while they harm no one ends: Sanctuary).</summary>
    void Hostile()
    {
    }
}

/// <summary>Whom an ability's area catches on a map (<see cref="IFightTurn.Caught"/>), enemies first.</summary>
/// <param name="CanLay">False when no enemy is within its reach and the player aims nowhere.</param>
public sealed record AreaCatch(bool CanLay, IReadOnlyList<AbilityTarget> Targets);

/// <summary>
/// The actor's turn in a fight, as activated abilities read and change it (<see cref="IRulesContext.Turn"/>): what the turn
/// has spent, the basic actions an ability grants, and the combatant whose states the fight's rules read afterwards.
/// </summary>
public interface IFightTurn
{
    /// <summary>The fight's turn counter (states kept "for this turn" record it).</summary>
    int Number { get; }

    /// <summary>The turn's action is spent (its attacks may remain: <see cref="AttacksLeft"/>).</summary>
    bool ActionUsed { get; }

    /// <summary>Attacks left in the turn's Attack action.</summary>
    int AttacksLeft { get; }

    /// <summary>Action Surge was used this turn.</summary>
    bool SurgeUsed { get; }

    /// <summary>The combatant has moved this turn.</summary>
    bool Moved { get; }

    /// <summary>Action Surge: one more action (not the Magic action), once the turn's action is spent.</summary>
    void GrantAction();

    /// <summary>Movement equal to the Speed (Dash).</summary>
    void Dash();

    /// <summary>No Opportunity Attacks this turn (Disengage).</summary>
    void Disengage();

    /// <summary>Attacks against the combatant have Disadvantage until its next turn (Dodge).</summary>
    void Dodge();

    /// <summary>Speed 0 until the end of the turn (Steady Aim).</summary>
    void HoldStill();

    /// <summary>Rolls damage dice the fight's way (Great Weapon Fighting and the like aside); the total and its detail.</summary>
    (int Total, string Text) Roll(string dice);

    /// <summary>Ends the actor's Concentration (the reason is told).</summary>
    void EndConcentration(LocalizedText why);

    /// <summary>The combatant itself: the states abilities set on it (Rage, Reckless Attack, Sacred Weapon…) are its own, saved with it.</summary>
    Combatant Actor { get; }

    /// <summary>The fight's round (durations of 1 minute = 10 rounds).</summary>
    int Round { get; }

    /// <summary>The combatant's Speed now (0 when held still).</summary>
    int Speed { get; }

    /// <summary>The combatant's attacks (weapons, Unarmed Strike, a Wild Shape form's).</summary>
    IReadOnlyList<AttackOption> Attacks { get; }

    /// <summary>The combatant's Armor Class is read again (a Wild Shape form taken, a Shield raised).</summary>
    void RefreshArmorClass();

    /// <summary>The combatant's Wild Shape form ends (the reason is told).</summary>
    void EndWildShape(LocalizedText why);

    /// <summary>One attack of the Attack action is left to spend (or the action itself, or Haste's).</summary>
    bool CanSpendAttack { get; }

    /// <summary>Spends one attack of the Attack action (starting it when needed).</summary>
    void SpendAttack();

    /// <summary>The combatant stops hiding and loses an Invisibility that ends when it acts (a breath, a spell aimed at someone).</summary>
    void Reveal(LocalizedText why);

    /// <summary>Teleports farther from every enemy (Cloud's Jaunt).</summary>
    void MoveAwayFromEnemies();

    /// <summary>The actor deals <paramref name="amount"/> damage from <paramref name="source"/> (its damage type, a spell's own rules) to the enemy <paramref name="target"/>, told with <paramref name="detail"/>.</summary>
    void Damage(AbilityTarget target, AttackOption source, int amount, LocalizedText detail);

    /// <summary>On a map, whom an area of the actor catches, friends included: where the player aims it, else the best place; null on zones.</summary>
    AreaCatch? Caught(AreaOfEffect shape);

    /// <summary>The save DC of a spell the actor knows (Innate Sorcery's +1 included).</summary>
    int SpellSaveDc(CharacterSpell known);

    /// <summary>The elemental damage type (acid, cold, fire, lightning, thunder) <paramref name="target"/> resists least; <paramref name="current"/> on a tie.</summary>
    DamageType BestElement(Combatant target, DamageType current);

    /// <summary>Why the combatant cannot attack <paramref name="target"/> with <paramref name="option"/> now (reach, sight, a charm…); null when it can.</summary>
    LocalizedText? CheckAttack(AttackOption option, AbilityTarget target);

    /// <summary>The combatant attacks <paramref name="target"/> (the fight resolves the roll, its damage and what follows); whether it hits.</summary>
    bool Attack(AbilityTarget target, AttackOption option, AbilityAttack kind = AbilityAttack.Normal);

    /// <summary>The spell attack of a lasting spell the actor knows (its slot level kept), to attack with again.</summary>
    AttackOption SpellAttack(CharacterSpell known);

    /// <summary>Vampiric Touch: the actor regains half the Necrotic damage <paramref name="dealt"/>.</summary>
    void DrainLife(SpellDefinition spell, int dealt);

    /// <summary>Whether <paramref name="c"/> is out of reach of anything (a ghost inside the body it possesses).</summary>
    bool Absent(Combatant c);

    /// <summary>The fight's content (its spells, its monsters).</summary>
    RulesCatalog Catalog { get; }

    /// <summary>Whether <paramref name="spell"/> has a use in this fight (a special spell's handler may say it has none).</summary>
    bool UsableHere(SpellDefinition spell);

    /// <summary>Why the actor cannot cast <paramref name="spell"/> without a slot now, at <paramref name="targetId"/> (an enemy or a party member); null when they can.</summary>
    LocalizedText? CanCastFree(CharacterSpell spell, string? targetId);

    /// <summary>The actor casts <paramref name="spell"/> without a slot (its action, its target, its effects: the fight's spellcasting).</summary>
    void CastFree(CharacterSpell spell, string? targetId);

    /// <summary>The damage <paramref name="spell"/> cast without a slot is expected to deal to <paramref name="target"/>.</summary>
    double ExpectedDamage(CharacterSpell spell, AbilityTarget target);

    /// <summary>Whether <paramref name="c"/> is immune to <paramref name="condition"/>.</summary>
    bool Immune(Combatant c, Condition condition);

    /// <summary>The fight is over (the last enemy fell).</summary>
    bool Over { get; }

    /// <summary>The combatant behind a target of <see cref="IRulesContext.Party"/> or <see cref="IRulesContext.Enemies"/> (its creature type, its states).</summary>
    Combatant Find(AbilityTarget target);
}

/// <summary>What an ability's attack counts as, for the rules that care (Martial Arts' Bonus Action strike, Flurry of Blows).</summary>
public enum AbilityAttack
{
    Normal,
    BonusUnarmed,
    Flurry,
}

/// <summary>
/// An ability a character activates (a class feature spending an action, a limited use, points of a pool…), written once
/// for fights and for the rest of the game. From it come the fight command, the buttons, the GM's use_ability action outside
/// fights and what the automatic turn may do.
/// </summary>
public sealed record AbilityDefinition
{
    public required string Id { get; init; }
    public required LocalizedText Name { get; init; }
    public AbilityCost Cost { get; init; }
    public AbilityScope Scope { get; init; } = AbilityScope.Both;

    /// <summary>May be used on another member of the party.</summary>
    public bool TargetsAlly { get; init; }

    /// <summary>May be aimed at an enemy (<see cref="AbilityUse.EnemyId"/>; its button belongs to each enemy's group).</summary>
    public bool TargetsEnemy { get; init; }

    /// <summary>Takes an amount (Hit Points of a pool).</summary>
    public bool TakesAmount { get; init; }

    /// <summary>Needs dice: outside fights the GM's action waits for the player's roll.</summary>
    public bool Rolls { get; init; }

    /// <summary>
    /// The limited use the character spends, when they have the ability; null when they do not have it. Missing for an
    /// ability without a limited use, or whose cost is not one use of one pool (its <see cref="Check"/> and <see cref="Run"/>
    /// see to it; <see cref="Owned"/> then says who has it).
    /// </summary>
    public Func<CharacterStats, LimitedUse?>? Feature { get; init; }

    /// <summary>Whether the character has the ability; by default, whether <see cref="Feature"/> gives its limited use.</summary>
    public Func<CharacterStats, bool>? Owned { get; init; }

    public LocalizedText NoUseLeft { get; init; } = LocalizedText.Empty;

    /// <summary>What it does, for buttons and the GM's catalog.</summary>
    public required LocalizedText Summary { get; init; }

    /// <summary>Why it cannot be used this way now, besides the feature, its uses and its cost; null when it can.</summary>
    public Func<IRulesContext, AbilityUse, LimitedUse?, LocalizedText?> Check { get; init; } = (_, _, _) => null;

    /// <summary>What it does once paid for: its rules, written against the context (a fight's turn through <see cref="IRulesContext.Turn"/>).</summary>
    public required Action<IRulesContext, AbilityUse, LimitedUse?> Run { get; init; }

    /// <summary>The label of its button in an enemy's group; by default <see cref="Label"/>.</summary>
    public Func<Fight, LocalizedText>? EnemyLabel { get; init; }

    /// <summary>The hint of its button in an enemy's group; by default <see cref="Hint"/>.</summary>
    public Func<Fight, LocalizedText>? EnemyHint { get; init; }

    /// <summary>When the automatic turn considers it.</summary>
    public AbilityTacticPhase TacticPhase { get; init; }

    /// <summary>Its rank within its phase (lower first; then the registry's order).</summary>
    public int TacticRank { get; init; }

    /// <summary>What the automatic turn does with it now (the use to make), or null when it would not use it.</summary>
    public Func<Fight, Combatant, AbilityUse?>? Tactic { get; init; }

    /// <summary>The area it covers with an option, aimed at a square on a map; null for an ability without one.</summary>
    public Func<string?, AreaOfEffect>? Area { get; init; }

    /// <summary>Only aimed at an enemy (<see cref="TargetsEnemy"/>): no button in the character's own group.</summary>
    public bool EnemyOnly { get; init; }

    /// <summary>Whether the character may use it on themselves or an ally (a button in their own group), not only at an enemy.</summary>
    public bool SelfUse => !EnemyOnly;

    /// <summary>The fight command of its button ("rage", "lay on hands"); an option is added after it.</summary>
    public required string Command { get; init; }

    /// <summary>First words of the fight command that name it, normalized (either language): "rage", "temerite", "reckless"…</summary>
    public IReadOnlyList<string> Aliases { get; init; } = [];

    /// <summary>The options offered now (a button each), with what follows the command; null for an ability without options.</summary>
    public Func<Fight, IReadOnlyList<string>>? Options { get; init; }

    /// <summary>Reads the option from the words after the command; null = none.</summary>
    public Func<string[], string?>? ParseOption { get; init; }

    /// <summary>The fight button's label (with what is left of its uses); by default <see cref="Name"/>.</summary>
    public Func<Fight, string?, LocalizedText>? Label { get; init; }

    /// <summary>The fight button's hint, starting with what it spends ("Action Bonus : …"); by default <see cref="Summary"/>.</summary>
    public Func<Fight, string?, LocalizedText>? Hint { get; init; }

    public bool Has(CharacterStats stats) => Owned?.Invoke(stats) ?? Feature?.Invoke(stats) is not null;
}

/// <summary>
/// The registry of activated abilities: each is written once against <see cref="IRulesContext"/>, in fights and outside. New
/// abilities are added here, never as methods of <c>Fight</c> (which keeps only thin wrappers for its callers).
/// </summary>
public static class ActivatedAbilities
{
    public const string SecondWind = "second-wind";
    public const string LayOnHands = "lay-on-hands";
    public const string BardicInspiration = "bardic-inspiration";
    public const string PreserveLife = "preserve-life";
    public const string DivineSpark = "divine-spark";

    public static IReadOnlyList<AbilityDefinition> All { get; } =
    [
        new()
        {
            Id = SecondWind,
            Name = new("Second souffle", "Second Wind"),
            Command = "second wind",
            Aliases = ["s", "sw", "secondsouffle", "secondwind"],
            Label = (fight, _) => LocalizedText.Create(l => l.Pick($"Second souffle (×{fight.RemainingSecondWinds})", $"Second Wind (×{fight.RemainingSecondWinds})")),
            Hint = (_, _) => new("Action Bonus : 1d10 + niveau PV", "Bonus Action: 1d10 + level HP"),
            Cost = AbilityCost.BonusAction,
            Rolls = true,
            Feature = stats => stats.SecondWind,
            NoUseLeft = new("Plus d’utilisation de Second souffle (repos nécessaire).", "No Second Wind use left (rest needed)."),
            Summary = new("regagne 1d10 + niveau de Guerrier points de vie", "regain 1d10 + Fighter level Hit Points"),
            // In a fight it may be used for Tactical Shift alone; outside, only to heal.
            Check = (context, _, _) => !context.InFight && context.Party[0].HitPoints >= context.Party[0].MaxHitPoints
                ? new("Vous avez déjà tous vos points de vie.", "You already have all your Hit Points.") : null,
            TacticPhase = AbilityTacticPhase.Buff,
            TacticRank = 2,
            Tactic = (fight, pc) => pc.Bloodied && !pc.BonusActionUsed ? new AbilityUse() : null,
            Run = (context, _, feature) =>
            {
                context.Sheet = context.Sheet.WithExpendedUse(feature!.Id);
                int level = context.Stats.ClassLevel("fighter");
                int roll = context.Random.NextInt(1, 10);
                var (now, healed) = context.Heal(context.Party[0], roll + level);
                context.Say(LocalizedText.Create(l => $"{context.ActorName[l]} — {feature.Name[l]} : 1d10 [{roll}] + {level} = {roll + level}"
                    + l.Pick($" → +{healed} PV ({now.HitPoints}/{now.MaxHitPoints}).", $" → +{healed} HP ({now.HitPoints}/{now.MaxHitPoints}).")));
            },
        },
        new()
        {
            Id = LayOnHands,
            Name = new("Imposition des mains", "Lay On Hands"),
            Command = "lay on hands",
            Aliases = ["imposition", "impositiondesmains", "lay", "layonhands"],
            Label = (fight, _) => LocalizedText.Create(l => l.Pick($"Imposition des mains ({fight.LayOnHandsPool} PV)", $"Lay On Hands ({fight.LayOnHandsPool} HP)")),
            Hint = (_, _) => new("Action Bonus : rend les PV manquants, dans la limite de la réserve", "Bonus Action: restores the missing HP, within the pool"),
            Cost = AbilityCost.BonusAction,
            TargetsAlly = true,
            TakesAmount = true,
            Feature = stats => stats.LayOnHands,
            NoUseLeft = new("La réserve d’Imposition des mains est vide (Repos long nécessaire).", "The Lay On Hands pool is empty (Long Rest needed)."),
            Summary = new("rend des points de vie de la réserve, à soi ou à un membre du groupe", "restores Hit Points from the pool, to oneself or a member of the party"),
            TacticPhase = AbilityTacticPhase.Buff,
            TacticRank = 3,
            Tactic = (_, pc) => pc.Bloodied ? new AbilityUse() : null,
            Check = (context, use, _) => Target(context, use) is not { } target ? InvalidTarget
                : target.HitPoints < target.MaxHitPoints ? null
                : target.Self ? new LocalizedText("Vous avez déjà tous vos points de vie.", "You already have all your Hit Points.")
                : LocalizedText.Create(l => l.Pick($"{target.Name[l]} a déjà tous ses points de vie.", $"{target.Name[l]} already has all their Hit Points.")),
            Run = (context, use, pool) =>
            {
                var target = Target(context, use)!;
                int spent = Math.Min(Math.Min(use.Amount ?? int.MaxValue, context.Stats.RemainingUses(pool!)), target.MaxHitPoints - target.HitPoints);
                if (spent <= 0)
                    throw new LocalizedException("Nombre de points de vie invalide.", "Invalid number of Hit Points.");
                context.Sheet = context.Sheet.WithExpendedUse(pool!.Id, spent);
                var (now, healed) = context.Heal(target, spent);
                int left = context.Stats.RemainingUses(pool);
                var who = target.Self ? LocalizedText.Empty : LocalizedText.Create(l => " → " + target.Name[l]);
                context.Say(LocalizedText.Create(l => l.Pick(
                    $"{context.ActorName[l]} — {pool.Name[l]}{who[l]} : +{healed} PV ({now.HitPoints}/{now.MaxHitPoints}), {left} PV restants dans la réserve.",
                    $"{context.ActorName[l]} — {pool.Name[l]}{who[l]}: +{healed} HP ({now.HitPoints}/{now.MaxHitPoints}), {left} HP left in the pool.")));
                RestoringTouch(context, target);
            },
        },
        new()
        {
            Id = BardicInspiration,
            Name = new("Inspiration bardique", "Bardic Inspiration"),
            Command = "bardic",
            Aliases = ["bardic", "inspirationbardique", "bardique", "bardicinspiration", "inspirer", "inspire"],
            Label = (fight, _) => LocalizedText.Create(l => l.Pick($"Inspiration bardique (×{fight.RemainingBardicInspiration})", $"Bardic Inspiration (×{fight.RemainingBardicInspiration})")),
            Hint = (_, _) => new("Action Bonus : un dé d’Inspiration bardique à un allié (ajouté à son prochain JS ou test raté)", "Bonus Action: a Bardic Inspiration die to an ally (added to their next failed save or check)"),
            Cost = AbilityCost.BonusAction,
            TargetsAlly = true,
            Feature = stats => stats.BardicInspiration,
            NoUseLeft = new("Plus d’utilisation d’Inspiration bardique (repos nécessaire).", "No Bardic Inspiration use left (rest needed)."),
            Summary = new("donne un dé d’Inspiration bardique à un autre membre du groupe", "gives a Bardic Inspiration die to another member of the party"),
            Check = (context, use, _) => Target(context, use) is not { } target ? InvalidTarget
                : target.Self ? new LocalizedText("L’Inspiration bardique se donne à une autre créature.", "Bardic Inspiration is given to another creature.")
                : context.HasBardicDie(target) ? LocalizedText.Create(l => l.Pick($"{target.Name[l]} a déjà un dé d’Inspiration bardique.", $"{target.Name[l]} already has a Bardic Inspiration die."))
                : null,
            Run = (context, use, feature) =>
            {
                var target = Target(context, use)!;
                var die = context.Stats.BardicInspirationDie ?? "d6";
                context.Sheet = context.Sheet.WithExpendedUse(feature!.Id);
                context.GiveBardicDie(target, die);
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} — {feature.Name[l]} → {target.Name[l]} : {die}.", $"{context.ActorName[l]} — {feature.Name[l]} → {target.Name[l]}: {die}.")));
            },
        },
        new()
        {
            Id = PreserveLife,
            Name = new("Survivance", "Preserve Life"),
            Command = "preserve life",
            Aliases = ["survivance", "preservelife", "preserve"],
            Label = (fight, _) => LocalizedText.Create(l => l.Pick($"Survivance (×{fight.RemainingChannelDivinity})", $"Preserve Life (×{fight.RemainingChannelDivinity})")),
            Hint = (_, _) => new("Action Magie, Conduit divin : soins jusqu’à la moitié de vos PV (5 × niveau au plus)", "Magic action, Channel Divinity: healing up to half your HP (5 × level at most)"),
            Cost = AbilityCost.MagicAction,
            Feature = stats => stats.PreserveLifeSource is null ? null : stats.ChannelDivinity,
            NoUseLeft = new("Plus d’utilisation de Conduit divin (repos nécessaire).", "No Channel Divinity use left (rest needed)."),
            Summary = new("Conduit divin : 5 × niveau de Clerc points de vie répartis entre les membres du groupe En péril, jusqu’à la moitié de leurs points de vie",
                "Channel Divinity: 5 × Cleric level Hit Points divided among the Bloodied members of the party, up to half their Hit Points"),
            // When Bloodied, if it heals more than Divine Spark would.
            TacticPhase = AbilityTacticPhase.Channel,
            TacticRank = 1,
            Tactic = (fight, pc) => pc.Bloodied && pc.MaxHitPoints / 2 - pc.HitPoints > 5 + fight.Stats().AbilityModifier(Ability.Wisdom) ? new AbilityUse() : null,
            Check = (context, _, _) => context.Party.Any(NeedsPreserveLife) ? null
                : new("Survivance ne soigne qu’une créature En péril, jusqu’à la moitié de ses points de vie.", "Preserve Life only heals a Bloodied creature, up to half its Hit Points."),
            Run = (context, _, feature) =>
            {
                context.Sheet = context.Sheet.WithExpendedUse(feature!.Id);
                int pool = 5 * context.Stats.ClassLevel("cleric");
                var healedOnes = new List<(AbilityTarget Now, int Healed)>();
                // The actor first, then the most wounded.
                foreach (var target in context.Party.Where(NeedsPreserveLife).OrderByDescending(t => t.Self).ThenBy(t => t.HitPoints))
                {
                    if (pool <= 0)
                        break;
                    var result = context.Heal(target, Math.Min(pool, target.MaxHitPoints / 2 - target.HitPoints));
                    pool -= result.Healed;
                    healedOnes.Add(result);
                }
                var name = new LocalizedText("Survivance", "Preserve Life");
                context.Say(LocalizedText.Create(l => $"{context.ActorName[l]} — {feature.Name[l]}, {name[l]}" + l.Pick(" : ", ": ")
                    + string.Join(", ", healedOnes.Select(h => (h.Now.Self && healedOnes.Count == 1 ? "" : h.Now.Name[l] + " ")
                        + l.Pick($"+{h.Healed} PV ({h.Now.HitPoints}/{h.Now.MaxHitPoints}", $"+{h.Healed} HP ({h.Now.HitPoints}/{h.Now.MaxHitPoints}")
                        + (healedOnes.Count == 1 ? l.Pick(", au plus la moitié du maximum)", ", at most half the maximum)") : ")"))) + "."));
            },
        },
        new()
        {
            Id = DivineSpark,
            Name = new("Étincelle divine", "Divine Spark"),
            Command = "spark",
            Aliases = ["etincelle", "etincelledivine", "divinespark", "spark"],
            Options = _ => ["heal"],
            ParseOption = _ => "heal",
            Label = (fight, _) => LocalizedText.Create(l => l.Pick($"Étincelle divine, soins (×{fight.RemainingChannelDivinity})", $"Divine Spark, healing (×{fight.RemainingChannelDivinity})")),
            Hint = (_, _) => new("Action Magie, Conduit divin : 1d8 + Sag PV", "Magic action, Channel Divinity: 1d8 + Wis HP"),
            EnemyLabel = _ => new("Étincelle divine", "Divine Spark"),
            EnemyHint = _ => new("Action Magie, Conduit divin : 1d8 + Sag dégâts radiants (JS de Con pour la moitié)", "Magic action, Channel Divinity: 1d8 + Wis Radiant damage (Con save for half)"),
            Cost = AbilityCost.MagicAction,
            TargetsAlly = true,
            TargetsEnemy = true,
            Rolls = true,
            Feature = stats => stats.ChannelDivinityEffects.Contains("divineSpark") ? stats.ChannelDivinity : null,
            NoUseLeft = new("Plus d’utilisation de Conduit divin (repos nécessaire).", "No Channel Divinity use left (rest needed)."),
            Summary = new("Conduit divin : 1d8 + modificateur de Sagesse points de vie rendus à soi ou à un membre du groupe, ou dégâts radiants à un adversaire à 9 m (JS de Constitution pour la moitié)",
                "Channel Divinity: 1d8 + Wisdom modifier Hit Points restored to oneself or a member of the party, or Radiant damage to an enemy within 30 feet (Constitution save for half)"),
            Check = (context, use, _) =>
            {
                if (use.EnemyId is { } enemyId)
                    return context.Enemies.FirstOrDefault(e => e.Id == enemyId) is not { } enemy ? new LocalizedText("Cible invalide.", "Invalid target.")
                        : enemy.Feet > 30 ? LocalizedText.Create(l => l.Pick($"{enemy.Name[l]} est à plus de 9 m.", $"{enemy.Name[l]} is more than 30 feet away."))
                        : null;
                return Target(context, use) is not { } target ? InvalidTarget
                    : target.HitPoints < target.MaxHitPoints ? null
                    : target.Self ? new LocalizedText("Vous avez déjà tous vos points de vie.", "You already have all your Hit Points.")
                    : LocalizedText.Create(l => l.Pick($"{target.Name[l]} a déjà tous ses points de vie.", $"{target.Name[l]} already has all their Hit Points."));
            },
            Run = (context, use, feature) =>
            {
                context.Sheet = context.Sheet.WithExpendedUse(feature!.Id);
                var name = new LocalizedText("Étincelle divine", "Divine Spark");
                int wisdom = context.Stats.AbilityModifier(Ability.Wisdom);
                // One more d8 at Cleric levels 7, 13 and 18.
                int level = context.Stats.ClassLevel("cleric");
                int count = 1 + (level >= 7 ? 1 : 0) + (level >= 13 ? 1 : 0) + (level >= 18 ? 1 : 0);
                // Supreme Healing (Life Domain, level 17) maxes the dice of the healing use, not of the damage one.
                bool maxed = use.EnemyId is null && context.Stats.SupremeHealingSource is not null;
                var rolls = maxed ? Enumerable.Repeat(8, count).ToList() : Enumerable.Range(0, count).Select(_ => context.Random.NextInt(1, 8)).ToList();
                int roll = rolls.Sum();
                int total = Math.Max(0, roll + wisdom);
                var dice = $"{count}d8 [{string.Join(", ", rolls)}] {RulesText.Signed(wisdom)}";
                if (use.EnemyId is { } enemyId)
                {
                    var enemy = context.Enemies.First(e => e.Id == enemyId);
                    context.Hostile();
                    context.Say(LocalizedText.Create(l => $"{context.ActorName[l]} — {feature.Name[l]}, {name[l]} → {enemy.Name[l]}."));
                    bool saved = context.Save(enemy, Ability.Constitution, context.Stats.SpellSaveDc(Ability.Wisdom));
                    int amount = saved ? total / 2 : total;
                    if (amount > 0)
                        context.Damage(enemy, amount, DamageType.Radiant, name, LocalizedText.Invariant(dice + (saved ? " / 2" : "")));
                    return;
                }
                var target = Target(context, use)!;
                var (now, healed) = context.Heal(target, total);
                var who = target.Self ? LocalizedText.Empty : LocalizedText.Create(l => " → " + target.Name[l]);
                context.Say(LocalizedText.Create(l => $"{context.ActorName[l]} — {feature.Name[l]}, {name[l]}{who[l]} : {dice} = {total}"
                    + l.Pick($" → +{healed} PV ({now.HitPoints}/{now.MaxHitPoints}).", $" → +{healed} HP ({now.HitPoints}/{now.MaxHitPoints}).")));
            },
            // When Bloodied, after Turn Undead and Preserve Life.
            TacticPhase = AbilityTacticPhase.Channel,
            TacticRank = 2,
            Tactic = (fight, pc) => pc.Bloodied ? new AbilityUse(Option: "heal") : null,
        },
        new()
        {
            Id = LargeForm,
            Name = CharacterStats.LargeFormName,
            Command = "large form",
            Aliases = ["formedegeant", "geant", "large", "largeform"],
            Label = (_, _) => CharacterStats.LargeFormName,
            Hint = (_, _) => new("Action Bonus : taille G pendant 10 minutes, Avantage aux tests de Force, Vitesse +3 m", "Bonus Action: Large for 10 minutes, Advantage on Strength checks, Speed +10 feet"),
            Cost = AbilityCost.BonusAction,
            Feature = stats => stats.LargeForm,
            NoUseLeft = new("Forme de géant déjà utilisée (Repos long nécessaire).", "Large Form already used (Long Rest needed)."),
            Summary = new("taille G pendant 10 minutes : Avantage aux tests de Force, Vitesse +3 m", "Large for 10 minutes: Advantage on Strength checks, Speed +10 feet"),
            Check = (context, _, _) => context.Stats.InLargeForm ? new LocalizedText("Déjà de taille G.", "Already Large.") : null,
            Run = (context, _, feature) =>
            {
                context.Sheet = context.Sheet.WithExpendedUse(feature!.Id)
                    .WithEffect(new TimedEffect(TimedEffect.OfAbility(LargeForm), EffectEnd.Timer, 10));
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} — Forme de géant : taille G pendant 10 minutes, Avantage aux tests de Force, Vitesse {RulesText.Distance(context.Stats.Speed, l)}.",
                    $"{context.ActorName[l]} — Large Form: Large for 10 minutes, Advantage on Strength checks, Speed {RulesText.Distance(context.Stats.Speed, l)}.")));
            },
        },
        .. FightAbilities.All,
        WeaponChargeAbility.Definition,
        .. MartialAbilities.All,
        .. Martial11To15Abilities.All,
        .. Martial16To20Abilities.All,
        .. ClericDruidAbilities.All,
        .. ClericDruid11To15Abilities.All,
        .. ClericDruid16To20Abilities.All,
        .. PaladinRangerAbilities.All,
        .. PaladinRanger11To15Abilities.All,
        .. PaladinRanger16To20Abilities.All,
        .. BardWarlock11To15Abilities.All,
        .. WizardSorcerer11To15Abilities.All,
        .. EpicBoonAbilities.All,
    ];

    public const string LargeForm = CharacterStats.LargeFormId;

    private static readonly LocalizedText InvalidTarget = new("Cible invalide : un membre du groupe.", "Invalid target: a member of the party.");

    private static readonly Conditions.Condition[] RestoringTouchConditions =
    [
        Conditions.Condition.Blinded, Conditions.Condition.Charmed, Conditions.Condition.Deafened,
        Conditions.Condition.Frightened, Conditions.Condition.Paralyzed, Conditions.Condition.Stunned,
    ];

    /// <summary>
    /// Restoring Touch (Paladin level 14), in a fight: after Lay On Hands heals <paramref name="target"/>, removes every
    /// removable condition the pool can still afford (5 Hit Points each, no extra healing from those points).
    /// </summary>
    private static void RestoringTouch(IRulesContext context, AbilityTarget target)
    {
        if (context.Turn is not { } turn || context.Stats.RestoringTouchSource is null || context.Stats.LayOnHands is not { } pool)
            return;
        var c = turn.Find(target);
        foreach (var condition in RestoringTouchConditions.Where(c.Conditions.Has))
        {
            if (context.Stats.RemainingUses(pool) < 5)
                break;
            context.Sheet = context.Sheet.WithExpendedUse(pool.Id, 5);
            c.Conditions = c.Conditions.Without(condition);
            if (condition == Conditions.Condition.Charmed)
                c.CharmedBy = null;
            context.Say(LocalizedText.Create(l => l.Pick(
                $"  {pool.Name[l]}, Toucher réparateur : l’état {RulesText.Name(condition)[l]} de {c.Name[l]} est supprimé (5 PV de la réserve).",
                $"  {pool.Name[l]}, Restoring Touch: {c.Name[l]}’s {RulesText.Name(condition)[l]} condition is removed (5 HP of the pool).")));
        }
    }

    private static bool NeedsPreserveLife(AbilityTarget target) => target.HitPoints < target.MaxHitPoints / 2;

    private static AbilityTarget? Target(IRulesContext context, AbilityUse use) =>
        use.TargetId is null ? context.Party[0] : context.Party.FirstOrDefault(t => t.Id == use.TargetId);

    public static AbilityDefinition Get(string id) => All.First(a => a.Id == id);

    /// <summary>An ability by id or name in either language (case, accents and spacing ignored).</summary>
    public static AbilityDefinition? Find(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var key = RulesText.Normalize(text);
        return All.FirstOrDefault(a => RulesText.Normalize(a.Id) == key || RulesText.Normalize(a.Name.French) == key || RulesText.Normalize(a.Name.English) == key);
    }

    /// <summary>The abilities of <paramref name="scope"/> the character has.</summary>
    public static IEnumerable<AbilityDefinition> Of(CharacterStats stats, AbilityScope scope) =>
        All.Where(a => (a.Scope & scope) != 0 && a.Has(stats));

    /// <summary>The ability a fight command names by its first word (normalized, <see cref="AbilityDefinition.Aliases"/>).</summary>
    public static AbilityDefinition? ByCommand(string word) => All.FirstOrDefault(a => a.Aliases.Contains(word));

    /// <summary>Why <paramref name="ability"/> cannot be used this way now; null when it can.</summary>
    public static LocalizedText? CannotUse(AbilityDefinition ability, IRulesContext context, AbilityUse? use = null)
    {
        use ??= new AbilityUse();
        if (context.CannotPay(AbilityCost.None) is { } cannotAct)
            return cannotAct;
        if ((ability.Scope & (context.InFight ? AbilityScope.Fight : AbilityScope.Field)) == 0)
            return LocalizedText.Create(l => context.InFight
                ? l.Pick($"{ability.Name[l]} ne s’emploie pas en combat.", $"{ability.Name[l]} is not used in a fight.")
                : l.Pick($"{ability.Name[l]} ne s’emploie qu’en combat.", $"{ability.Name[l]} is only used in a fight."));
        if (use.EnemyId is not null && !ability.TargetsEnemy)
            return LocalizedText.Create(l => l.Pick($"{ability.Name[l]} ne vise pas un adversaire.", $"{ability.Name[l]} is not aimed at an enemy."));
        var feature = ability.Feature?.Invoke(context.Stats);
        if (feature is null && (ability.Feature is not null || !ability.Has(context.Stats)))
            return LocalizedText.Create(l => l.Pick($"Aptitude {ability.Name[l]} absente.", $"No {ability.Name[l]} feature."));
        if (feature is not null && context.Stats.RemainingUses(feature) == 0)
            return ability.NoUseLeft;
        if (context.CannotPay(ability.Cost) is { } cannotPay)
            return cannotPay;
        if (use.TargetId is not null && !ability.TargetsAlly)
            return LocalizedText.Create(l => l.Pick($"{ability.Name[l]} ne s’emploie que sur soi.", $"{ability.Name[l]} is only used on oneself."));
        return ability.Check(context, use, feature);
    }

    /// <summary>Uses the ability: pays its cost, runs it.</summary>
    /// <exception cref="LocalizedException">It cannot be used this way now.</exception>
    public static void Use(AbilityDefinition ability, IRulesContext context, AbilityUse? use = null)
    {
        use ??= new AbilityUse();
        if (CannotUse(ability, context, use) is { } error)
            throw new LocalizedException(error);
        var feature = ability.Feature?.Invoke(context.Stats);
        context.Pay(ability.Cost);
        ability.Run(context, use, feature);
        context.After(ability);
    }
}
