using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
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

/// <summary>A member of the party an ability may be used on, as the context sees them now.</summary>
public sealed record AbilityTarget(string Id, LocalizedText Name, int HitPoints, int MaxHitPoints, bool Self)
{
    /// <summary>SRD "Bloodied": half the Hit Points or fewer.</summary>
    public bool Bloodied => HitPoints * 2 <= MaxHitPoints;
}

/// <summary>
/// How an ability is used: on whom (null = the character), how much of a pool (null = what is needed) and which of its
/// options (<see cref="AbilityDefinition.Options"/>: a Wild Shape form, a Cunning Strike effect, "focus"…).
/// </summary>
public sealed record AbilityUse(string? TargetId = null, int? Amount = null, string? Option = null);

/// <summary>
/// What an activated ability may read and do, whether a fight is going on (<c>Fight.AbilityContext</c>: turn economy, the
/// combatants) or not (<c>Srd521PlayerCharacter</c>'s field context: the party's sheets). An ability is written once against
/// this interface and works in both.
/// </summary>
public interface IRulesContext
{
    bool InFight { get; }

    /// <summary>
    /// The fight going on, for the abilities whose rules are still written in <see cref="Combat.Fight"/> (they only exist in
    /// fights); null outside fights.
    /// </summary>
    Fight? Fight => null;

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

    /// <summary>Takes an amount (Hit Points of a pool).</summary>
    public bool TakesAmount { get; init; }

    /// <summary>Needs dice: outside fights the GM's action waits for the player's roll.</summary>
    public bool Rolls { get; init; }

    /// <summary>
    /// The limited use the character spends, when they have the ability; null when they do not have it. Missing for an
    /// ability whose rules are still in <c>Fight</c> (<see cref="FightCheck"/> / <see cref="FightRun"/>): that code checks
    /// the feature, its uses and its cost itself.
    /// </summary>
    public Func<CharacterStats, LimitedUse?>? Feature { get; init; }

    /// <summary>Whether the character has the ability; by default, whether <see cref="Feature"/> gives its limited use.</summary>
    public Func<CharacterStats, bool>? Owned { get; init; }

    public LocalizedText NoUseLeft { get; init; } = LocalizedText.Empty;

    /// <summary>What it does, for buttons and the GM's catalog.</summary>
    public required LocalizedText Summary { get; init; }

    /// <summary>Why it cannot be used this way now, besides the feature, its uses and its cost; null when it can.</summary>
    public Func<IRulesContext, AbilityUse, LimitedUse, LocalizedText?> Check { get; init; } = (_, _, _) => null;

    public Action<IRulesContext, AbilityUse, LimitedUse>? Run { get; init; }

    /// <summary>For an ability still written in <c>Fight</c>: why it cannot be used with this option now; null when it can.</summary>
    public Func<Fight, string?, LocalizedText?>? FightCheck { get; init; }

    /// <summary>For an ability still written in <c>Fight</c>: the method that runs it (and pays for it).</summary>
    public Action<Fight, string?>? FightRun { get; init; }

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
/// The registry of activated abilities. New abilities are added here; the older ones still written as methods of <c>Fight</c>
/// move here when they are touched (see docs/ARCHITECTURE.md, T5).
/// </summary>
public static class ActivatedAbilities
{
    public const string SecondWind = "second-wind";
    public const string LayOnHands = "lay-on-hands";
    public const string PreserveLife = "preserve-life";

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
            Run = (context, _, feature) =>
            {
                context.Sheet = context.Sheet.WithExpendedUse(feature.Id);
                int level = context.Sheet.Level;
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
            Check = (context, use, _) => Target(context, use) is not { } target ? InvalidTarget
                : target.HitPoints < target.MaxHitPoints ? null
                : target.Self ? new LocalizedText("Vous avez déjà tous vos points de vie.", "You already have all your Hit Points.")
                : LocalizedText.Create(l => l.Pick($"{target.Name[l]} a déjà tous ses points de vie.", $"{target.Name[l]} already has all their Hit Points.")),
            Run = (context, use, pool) =>
            {
                var target = Target(context, use)!;
                int spent = Math.Min(Math.Min(use.Amount ?? int.MaxValue, context.Stats.RemainingUses(pool)), target.MaxHitPoints - target.HitPoints);
                if (spent <= 0)
                    throw new LocalizedException("Nombre de points de vie invalide.", "Invalid number of Hit Points.");
                context.Sheet = context.Sheet.WithExpendedUse(pool.Id, spent);
                var (now, healed) = context.Heal(target, spent);
                int left = context.Stats.RemainingUses(pool);
                var who = target.Self ? LocalizedText.Empty : LocalizedText.Create(l => " → " + target.Name[l]);
                context.Say(LocalizedText.Create(l => l.Pick(
                    $"{context.ActorName[l]} — {pool.Name[l]}{who[l]} : +{healed} PV ({now.HitPoints}/{now.MaxHitPoints}), {left} PV restants dans la réserve.",
                    $"{context.ActorName[l]} — {pool.Name[l]}{who[l]}: +{healed} HP ({now.HitPoints}/{now.MaxHitPoints}), {left} HP left in the pool.")));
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
            Check = (context, _, _) => context.Party.Any(NeedsPreserveLife) ? null
                : new("Survivance ne soigne qu’une créature En péril, jusqu’à la moitié de ses points de vie.", "Preserve Life only heals a Bloodied creature, up to half its Hit Points."),
            Run = (context, _, feature) =>
            {
                context.Sheet = context.Sheet.WithExpendedUse(feature.Id);
                int pool = 5 * context.Sheet.Level;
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
        .. FightAbilities.All,
    ];

    private static readonly LocalizedText InvalidTarget = new("Cible invalide : un membre du groupe.", "Invalid target: a member of the party.");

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
        if (ability.FightCheck is { } fightCheck)
            return fightCheck(context.Fight!, use.Option);
        if (ability.Feature?.Invoke(context.Stats) is not { } feature)
            return LocalizedText.Create(l => l.Pick($"Aptitude {ability.Name[l]} absente.", $"No {ability.Name[l]} feature."));
        if (context.Stats.RemainingUses(feature) == 0)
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
        if (ability.FightRun is { } fightRun)
        {
            // Still written in Fight: its method checks, pays and runs (and throws its own errors).
            if (context.Fight is not { } fight)
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{ability.Name[l]} ne s’emploie qu’en combat.", $"{ability.Name[l]} is only used in a fight.")));
            fightRun(fight, use.Option);
            return;
        }
        if (CannotUse(ability, context, use) is { } error)
            throw new LocalizedException(error);
        var feature = ability.Feature!(context.Stats)!;
        context.Pay(ability.Cost);
        ability.Run!(context, use, feature);
        context.After(ability);
    }
}
