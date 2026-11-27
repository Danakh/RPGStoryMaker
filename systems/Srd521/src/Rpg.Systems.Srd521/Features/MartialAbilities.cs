using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Features;

/// <summary>
/// Abilities of the martial classes at levels 6 to 10 (Barbarian, Fighter, Monk, Rogue): Brutal Strike and Tactical Master (their
/// rules touch the fight's attack roll, so they name <see cref="Fight"/> methods) and Wholeness of Body (written against
/// <see cref="IRulesContext"/>: a fight or the rest of the game).
/// </summary>
internal static class MartialAbilities
{
    private static LocalizedText T(string french, string english) => new(french, english);

    private static string? ParseBrutal(string[] words)
    {
        var text = string.Concat(words.Select(RulesText.Normalize));
        return text.Contains("appuye", StringComparison.Ordinal) || text.Contains("forceful", StringComparison.Ordinal) ? "forceful"
            : text.Contains("jarret", StringComparison.Ordinal) || text.Contains("hamstring", StringComparison.Ordinal) ? "hamstring"
            : text.Contains("stupefi", StringComparison.Ordinal) || text.Contains("staggering", StringComparison.Ordinal) ? "staggering"
            : text.Contains("dechir", StringComparison.Ordinal) || text.Contains("sundering", StringComparison.Ordinal) ? "sundering" : text;
    }

    private static string? ParseMastery(string[] words)
    {
        var text = string.Concat(words.Select(RulesText.Normalize));
        return text.Contains("pouss", StringComparison.Ordinal) || text.Contains("push", StringComparison.Ordinal) ? "push"
            : text.Contains("sap", StringComparison.Ordinal) ? "sap"
            : text.Contains("ralent", StringComparison.Ordinal) || text.Contains("slow", StringComparison.Ordinal) ? "slow" : text;
    }

    public static IReadOnlyList<AbilityDefinition> All { get; } =
    [
        new()
        {
            Id = "brutal-strike",
            Name = T("Coup brutal", "Brutal Strike"),
            Scope = AbilityScope.Fight,
            Command = "coup brutal",
            Aliases = ["coupbrutal", "brutal", "brutalstrike"],
            Owned = stats => stats.BrutalStrikeSource is not null,
            Summary = T("Avec Témérité, une attaque de Force sans Avantage : 1d10 dégâts de plus et un effet", "With Reckless Attack, a Strength attack without Advantage: 1d10 more damage and an effect"),
            Options = fight => [.. Fight.BrutalStrikeEffects.Select(e => e.Id), .. fight.Stats().ImprovedBrutalStrikeSource is not null ? Fight.ImprovedBrutalStrikeEffects.Select(e => e.Id) : []],
            ParseOption = ParseBrutal,
            Label = (_, effect) => Fight.BrutalStrikeEffects.Concat(Fight.ImprovedBrutalStrikeEffects).FirstOrDefault(e => e.Id == effect).Name is { } name
                ? LocalizedText.Create(l => l.Pick($"Coup brutal : {name[l]}", $"Brutal Strike: {name[l]}")) : T("Coup brutal", "Brutal Strike"),
            Hint = (_, effect) => effect switch
            {
                "hamstring" => T("Prochaine attaque de Force sans Avantage : +1d10 dégâts, Vitesse de la cible −4,50 m", "Next Strength attack without Advantage: +1d10 damage, target’s Speed −15 ft"),
                "staggering" => T("Prochaine attaque de Force sans Avantage : +1d10 dégâts, Désavantage au prochain JS de la cible, pas d’attaque d’Opportunité", "Next Strength attack without Advantage: +1d10 damage, Disadvantage on the target’s next save, no Opportunity Attacks"),
                "sundering" => T("Prochaine attaque de Force sans Avantage : +1d10 dégâts, +5 au prochain jet d’attaque d’une autre créature contre la cible", "Next Strength attack without Advantage: +1d10 damage, +5 to the next attack roll made by another creature against the target"),
                _ => T("Prochaine attaque de Force sans Avantage : +1d10 dégâts, cible repoussée de 4,50 m", "Next Strength attack without Advantage: +1d10 damage, target pushed 15 ft"),
            },
            FightCheck = (fight, effect) => fight.CanBrutalStrike(effect ?? ""),
            FightRun = (fight, effect) => fight.BrutalStrike(effect ?? ""),
            // Once Reckless, with an enemy to hit: the Hamstring Blow (the Forceful Blow changes nothing on bands).
            TacticPhase = AbilityTacticPhase.Buff,
            TacticRank = 4,
            Tactic = (fight, pc) => pc.Reckless && fight.Enemies.Any(e => !e.Dead && e.Range == CombatRange.Melee) ? new AbilityUse(Option: "hamstring") : null,
        },
        new()
        {
            Id = "tactical-master",
            Name = T("Botte tactique", "Tactical Master"),
            Scope = AbilityScope.Fight,
            Command = "botte tactique",
            Aliases = ["bottetactique", "botte", "tacticalmaster"],
            Owned = stats => stats.TacticalMasterSource is not null,
            Summary = T("Remplace la botte de l’arme par Poussée, Ralentissement ou Sape à la prochaine attaque", "Replaces the weapon’s mastery with Push, Slow or Sap on the next attack"),
            Options = _ => [.. Fight.TacticalMasterOptions.Select(o => o.Id)],
            ParseOption = ParseMastery,
            Label = (_, mastery) => Fight.TacticalMasterOptions.FirstOrDefault(o => o.Id == mastery).Name is { } name
                ? LocalizedText.Create(l => l.Pick($"Botte tactique : {name[l]}", $"Tactical Master: {name[l]}")) : T("Botte tactique", "Tactical Master"),
            Hint = (_, mastery) => Fight.TacticalMasterOptions.FirstOrDefault(o => o.Id == mastery).Name is { } name
                ? LocalizedText.Create(l => l.Pick($"À la prochaine attaque avec une arme à botte : {name[l]} remplace sa botte", $"On the next attack with a mastery weapon: {name[l]} replaces its mastery"))
                : T("Remplace la botte de l’arme", "Replaces the weapon’s mastery"),
            FightCheck = (fight, mastery) => fight.CanTacticalMaster(mastery ?? ""),
            FightRun = (fight, mastery) => fight.TacticalMaster(mastery ?? ""),
            TacticPhase = AbilityTacticPhase.Weapon,
            TacticRank = 1,
            Tactic = (fight, pc) => fight.TacticalMasterChoice(pc) is { } mastery ? new AbilityUse(Option: mastery) : null,
        },
        new()
        {
            Id = "wholeness-of-body",
            Name = T("Plénitude physique", "Wholeness of Body"),
            Command = "plenitude",
            Aliases = ["plenitude", "plenitudephysique", "wholeness", "wholenessofbody"],
            Cost = AbilityCost.BonusAction,
            Rolls = true,
            Feature = stats => stats.WholenessOfBody,
            NoUseLeft = T("Plus d’utilisation de Plénitude physique (Repos long nécessaire).", "No Wholeness of Body use left (Long Rest needed)."),
            Summary = T("Action Bonus : vous récupérez un dé d’Arts martiaux + modificateur de Sagesse points de vie", "Bonus Action: you regain a Martial Arts die + Wisdom modifier Hit Points"),
            Label = (fight, _) => fight.Stats().WholenessOfBody is { } feature
                ? LocalizedText.Create(l => l.Pick($"Plénitude physique (×{fight.Stats().RemainingUses(feature)})", $"Wholeness of Body (×{fight.Stats().RemainingUses(feature)})"))
                : T("Plénitude physique", "Wholeness of Body"),
            Hint = (_, _) => T("Action Bonus : dé d’Arts martiaux + Sag PV", "Bonus Action: Martial Arts die + Wis HP"),
            Check = (context, _, _) => context.Party[0].HitPoints >= context.Party[0].MaxHitPoints
                ? T("Vous avez déjà tous vos points de vie.", "You already have all your Hit Points.") : null,
            Run = (context, _, feature) =>
            {
                context.Sheet = context.Sheet.WithExpendedUse(feature.Id);
                var die = context.Stats.MartialArtsDie ?? "1d6";
                int sides = int.Parse(die[(die.IndexOf('d') + 1)..], System.Globalization.CultureInfo.InvariantCulture);
                int roll = context.Random.NextInt(1, sides);
                int wisdom = context.Stats.AbilityModifier(Ability.Wisdom);
                int total = Math.Max(1, roll + wisdom);
                var (now, healed) = context.Heal(context.Party[0], total);
                context.Say(LocalizedText.Create(l => $"{context.ActorName[l]} — {feature.Name[l]} : {die} [{roll}] {RulesText.Signed(wisdom)} = {total}"
                    + l.Pick($" → +{healed} PV ({now.HitPoints}/{now.MaxHitPoints}).", $" → +{healed} HP ({now.HitPoints}/{now.MaxHitPoints}).")));
            },
            TacticPhase = AbilityTacticPhase.Buff,
            TacticRank = 5,
            Tactic = (_, pc) => pc.Bloodied && !pc.BonusActionUsed ? new AbilityUse() : null,
        },
    ];
}
