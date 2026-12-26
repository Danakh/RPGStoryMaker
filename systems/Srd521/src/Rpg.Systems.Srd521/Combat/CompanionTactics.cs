using System.Text.Json;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>What a rule of <see cref="CompanionTactics"/> makes the companion do.</summary>
public enum CompanionAction
{
    /// <summary>Heal (or stabilize) a character of the party who is dying or below the rule's threshold.</summary>
    Heal,
    /// <summary>Fight as well as possible (the automatic turn of <see cref="CombatTactics"/>), preferring the rule's target.</summary>
    Attack,
    /// <summary>Take the Dodge action when an enemy is in melee and the action is still unused.</summary>
    Dodge,
    /// <summary>Take the Help action against an enemy in melee: the next attack of an ally against it has Advantage.</summary>
    Help,
    /// <summary>Grapple the strongest enemy in melee that nobody holds (one attack of the Attack action; a free hand).</summary>
    Grapple,
}

/// <summary>Whom a healing rule looks after.</summary>
public enum CompanionWho
{
    /// <summary>Every character of the party, the dying first, then the most wounded.</summary>
    Party,
    /// <summary>The player character only.</summary>
    Hero,
    /// <summary>The companion only.</summary>
    Self,
}

/// <summary>Which enemy an attack rule prefers, when it can be attacked this turn.</summary>
public enum CompanionTarget
{
    /// <summary>The attack with the best expected damage, whatever the enemy.</summary>
    Best,
    Nearest,
    /// <summary>The enemy with the fewest Hit Points left.</summary>
    Weakest,
    /// <summary>The enemy with the most Hit Points left.</summary>
    Strongest,
}

/// <summary>One rule of a companion's tactics.</summary>
/// <param name="Below">Healing: Hit Points threshold in percent of the maximum (a dying character always counts).</param>
/// <param name="Who">Healing: whom it looks after.</param>
/// <param name="Target">Attack: the preferred enemy.</param>
public sealed record CompanionRule(CompanionAction Action, int Below = 50, CompanionWho Who = CompanionWho.Party, CompanionTarget Target = CompanionTarget.Best);

/// <summary>
/// How a companion fights, without a language model: rules tried in order on each of its turns while it can still act
/// (e.g. "heal a character of the party under half their Hit Points, then attack the weakest enemy"). A rule that does
/// nothing (nobody to heal, no healing left) gives way to the next one; a heal uses the Bonus Action when it can, leaving the
/// action to attack. Ready-made tactics are in <see cref="Presets"/>; players may write their own (JSON, <see cref="Parse"/>).
/// </summary>
public sealed record CompanionTactics(IReadOnlyList<CompanionRule> Rules)
{
    /// <summary>Ready-made tactics: id, name, description.</summary>
    public static IReadOnlyList<(string Id, LocalizedText Name, LocalizedText Description, CompanionTactics Tactics)> Presets { get; } =
    [
        ("support", new("Soutien", "Support"),
            new("Soigne un membre du groupe mourant ou sous la moitié de ses points de vie, sinon combat au mieux.",
                "Heals a member of the party who is dying or under half their Hit Points, else fights as well as possible."),
            new([new(CompanionAction.Heal, 50, CompanionWho.Party), new(CompanionAction.Attack)])),
        ("fighter", new("Combattant", "Fighter"),
            new("Combat au mieux ; ne soigne que lui-même (aptitudes, potions).", "Fights as well as possible; only heals themselves (features, potions)."),
            new([new(CompanionAction.Attack)])),
        ("healer", new("Soigneur", "Healer"),
            new("Soigne d’abord : tout membre du groupe sous les trois quarts de ses points de vie ; attaque l’adversaire le plus faible sinon.",
                "Heals first: any member of the party under three quarters of their Hit Points; else attacks the weakest enemy."),
            new([new(CompanionAction.Heal, 75, CompanionWho.Party), new(CompanionAction.Attack, Target: CompanionTarget.Weakest)])),
        ("guardian", new("Garde du corps", "Bodyguard"),
            new("Veille sur le personnage (soins sous la moitié de ses points de vie), attaque l’adversaire le plus proche.",
                "Watches over the character (heals them under half their Hit Points), attacks the nearest enemy."),
            new([new(CompanionAction.Heal, 50, CompanionWho.Hero), new(CompanionAction.Attack, Target: CompanionTarget.Nearest)])),
        ("cautious", new("Prudent", "Cautious"),
            new("Se soigne sous la moitié de ses points de vie, aide un mourant, attaque, et esquive s’il n’a rien pu faire.",
                "Heals themselves under half their Hit Points, helps a dying one, attacks, and dodges when they could do nothing."),
            new([new(CompanionAction.Heal, 50, CompanionWho.Self), new(CompanionAction.Heal, 0, CompanionWho.Party), new(CompanionAction.Attack), new(CompanionAction.Dodge)])),
        ("second", new("Second", "Second"),
            new("Aide un mourant, puis épaule le personnage : action Soutien contre un adversaire au contact (Avantage à la prochaine attaque d’un allié), attaque sinon.",
                "Helps a dying one, then backs the character up: the Help action against an enemy in melee (Advantage on an ally’s next attack), else attacks."),
            new([new(CompanionAction.Heal, 0, CompanionWho.Party), new(CompanionAction.Help), new(CompanionAction.Attack)])),
        ("wrestler", new("Lutteur", "Wrestler"),
            new("Agrippe l’adversaire le plus fort au contact (il ne peut plus s’éloigner et attaque les autres avec Désavantage), puis combat au mieux.",
                "Grapples the strongest enemy in melee (it cannot move away and attacks the others with Disadvantage), then fights as well as possible."),
            new([new(CompanionAction.Grapple), new(CompanionAction.Attack)])),
    ];

    /// <summary>Same rules in the same order.</summary>
    public bool Equals(CompanionTactics? other) => other is not null && Rules.SequenceEqual(other.Rules);

    public override int GetHashCode() => Rules.Aggregate(17, (hash, rule) => hash * 31 + rule.GetHashCode());

    /// <summary>The tactics of a companion with none chosen: <c>support</c>.</summary>
    public static CompanionTactics Default => Presets[0].Tactics;

    /// <summary>The preset of this id or name (either language), or null.</summary>
    public static CompanionTactics? Preset(string idOrName)
    {
        var key = RulesText.Normalize(idOrName);
        return Presets.FirstOrDefault(p => p.Id == idOrName || RulesText.Normalize(p.Name.French) == key || RulesText.Normalize(p.Name.English) == key).Tactics;
    }

    /// <summary>The id of the preset these tactics are, or null for custom ones.</summary>
    public string? PresetId => Presets.FirstOrDefault(p => p.Tactics.Rules.SequenceEqual(Rules)).Id;

    /// <summary>
    /// Tactics from a preset (id or name) or a JSON array of rules, e.g.
    /// <c>[{"action":"heal","below":50,"who":"hero"},{"action":"attack","target":"weakest"}]</c>.
    /// </summary>
    public static CompanionTactics Parse(string text)
    {
        if (Preset(text.Trim()) is { } preset)
            return preset;
        try
        {
            var rules = JsonSerializer.Deserialize<List<CompanionRule>>(text, CharacterSheetJson.Options);
            if (rules is { Count: > 0 } && rules.All(r => r.Below is >= 0 and <= 100))
                return new CompanionTactics(rules);
        }
        catch (JsonException)
        {
        }
        throw new LocalizedException(LocalizedText.Create(l => l.Pick(
            $"Tactique inconnue : « {text} ». Tactiques : {string.Join(", ", Presets.Select(p => p.Id))}, ou une liste JSON de règles ([{{\"action\":\"heal\",\"below\":50,\"who\":\"party\"}},{{\"action\":\"attack\",\"target\":\"weakest\"}}]).",
            $"Unknown tactics: \"{text}\". Tactics: {string.Join(", ", Presets.Select(p => p.Id))}, or a JSON list of rules ([{{\"action\":\"heal\",\"below\":50,\"who\":\"party\"}},{{\"action\":\"attack\",\"target\":\"weakest\"}}]).")));
    }

    public JsonElement ToJson() => JsonSerializer.SerializeToElement(Rules, CharacterSheetJson.Options);

    /// <summary>Tactics saved with <see cref="ToJson"/> (or a preset id as a string); <see cref="Default"/> when missing or invalid.</summary>
    public static CompanionTactics FromJson(JsonElement? json)
    {
        try
        {
            return json switch
            {
                { ValueKind: JsonValueKind.String } text => Parse(text.GetString()!),
                { ValueKind: JsonValueKind.Array } array => Parse(array.GetRawText()),
                _ => Default,
            };
        }
        catch (LocalizedException)
        {
            return Default;
        }
    }

    /// <summary>The rules in words ("Soigne le groupe sous 50 % de ses PV, puis attaque l’adversaire le plus faible").</summary>
    public LocalizedText Describe() => PresetId is { } id
        ? Presets.First(p => p.Id == id).Name
        : LocalizedText.Create(l => string.Join(l.Pick(", puis ", ", then "), Rules.Select(r => Describe(r)[l])));

    private static LocalizedText Describe(CompanionRule rule) => rule.Action switch
    {
        CompanionAction.Heal => LocalizedText.Create(l =>
        {
            var who = rule.Who switch
            {
                CompanionWho.Hero => l.Pick("le personnage", "the character"),
                CompanionWho.Self => l.Pick("lui-même", "themselves"),
                _ => l.Pick("le groupe", "the party"),
            };
            return rule.Below == 0
                ? l.Pick($"stabilise ou soigne un mourant ({who})", $"stabilizes or heals a dying one ({who})")
                : l.Pick($"soigne {who} sous {rule.Below} % des PV", $"heals {who} under {rule.Below}% HP");
        }),
        CompanionAction.Dodge => new("esquive", "dodges"),
        CompanionAction.Help => new("soutient un allié contre un adversaire au contact", "helps an ally against an enemy in melee"),
        CompanionAction.Grapple => new("agrippe l’adversaire le plus fort au contact", "grapples the strongest enemy in melee"),
        _ => rule.Target switch
        {
            CompanionTarget.Nearest => new("attaque l’adversaire le plus proche", "attacks the nearest enemy"),
            CompanionTarget.Weakest => new("attaque l’adversaire le plus faible", "attacks the weakest enemy"),
            CompanionTarget.Strongest => new("attaque l’adversaire le plus fort", "attacks the strongest enemy"),
            _ => new("combat au mieux", "fights as well as possible"),
        },
    };

    // ───────────────────────────── Playing ─────────────────────────────

    /// <summary>Plays the turn of <paramref name="companion"/> (the current combatant) by its rules; the fight ends the turn.</summary>
    public static void PlayTurn(Fight fight, Combatant companion)
    {
        Revive(fight, companion);
        foreach (var rule in (companion.Tactics ?? Default).Rules)
        {
            if (fight.IsOver || companion.IsDown || fight.Current != companion || companion.Incapacitated)
                return;
            switch (rule.Action)
            {
                case CompanionAction.Heal:
                    Heal(fight, companion, rule);
                    break;
                case CompanionAction.Attack:
                    CombatTactics.PlayCharacterTurn(fight, companion, rule.Target);
                    break;
                case CompanionAction.Dodge:
                    if (!companion.ActionUsed && fight.Enemies.Any(e => !e.Dead && !e.Incapacitated && fight.InMelee(companion, e)))
                        fight.Dodge();
                    break;
                case CompanionAction.Help:
                    // Worth the action only when another member of the party stands to use it.
                    if (!companion.ActionUsed && fight.Party.Any(p => p != companion && !p.IsDown)
                        && InMelee(fight, companion).Where(e => e.HelpedBy is null).FirstOrDefault(e => fight.CanHelp(e.Id) is null) is { } helped)
                        fight.Help(helped.Id);
                    break;
                case CompanionAction.Grapple:
                    if (!fight.Enemies.Any(e => !e.Dead && e.GrappledBy == companion.Id)
                        && InMelee(fight, companion).Where(e => e.GrappledBy is null).FirstOrDefault(e => fight.CanGrapple(e.Id) is null) is { } held)
                        fight.Grapple(held.Id);
                    break;
            }
        }
    }

    /// <summary>
    /// Before the rules: a companion who can cast Revivify on a party character fallen within the last minute does so first (the
    /// hero before the others).
    /// </summary>
    private static void Revive(Fight fight, Combatant companion)
    {
        if (companion.IsDown || companion.Incapacitated || !fight.Fallen.Any())
            return;
        var spell = fight.CombatSpells().FirstOrDefault(s => s.Spell.Effect is SpellSpecialEffect { Id: Magic.Resurrection.ReviveEffect });
        if (spell is null)
            return;
        foreach (var fallen in fight.Fallen.OrderBy(p => p.IsHero ? 0 : 1).ToList())
            if (fight.CanCast(spell.Spell.Id, fallen.Id) is null)
            {
                fight.CastSpell(spell.Spell.Id, fallen.Id);
                return;
            }
    }

    /// <summary>The enemies in melee that still fight, the strongest first.</summary>
    private static IEnumerable<Combatant> InMelee(Fight fight, Combatant companion) =>
        fight.Enemies.Where(e => !e.Dead && !e.Incapacitated && fight.InMelee(companion, e)).OrderByDescending(e => e.HitPoints);

    /// <summary>Who a healing rule would look after now, the dying first, then the most wounded (the player character first on a tie).</summary>
    internal static IReadOnlyList<Combatant> NeedingCare(Fight fight, Combatant healer, CompanionRule rule)
    {
        var candidates = rule.Who switch
        {
            CompanionWho.Hero => [fight.Player],
            CompanionWho.Self => [healer],
            _ => fight.Party.ToList(),
        };
        return candidates
            .Where(p => !p.Dead && ((p.HitPoints == 0 && !p.Stable) || (p.HitPoints > 0 && p.HitPoints < p.MaxHitPoints && p.HitPoints * 100 <= rule.Below * p.MaxHitPoints)))
            .OrderBy(p => p.HitPoints == 0 ? 0 : 1)
            .ThenBy(p => (double)p.HitPoints / p.MaxHitPoints)
            .ThenBy(p => p.IsHero ? 0 : 1)
            .ToList();
    }

    private static void Heal(Fight fight, Combatant healer, CompanionRule rule)
    {
        var patients = NeedingCare(fight, healer, rule);
        foreach (var patient in patients)
            if (TryHeal(fight, healer, patient))
                return;
        // On a map: the first of them a heal can reach from somewhere they can walk to.
        if (fight.Grid is not null)
        {
            foreach (var patient in patients.Where(p => p != healer))
                if (MapTactics.Of(fight, healer)?.Reach(patient, () => Healing(fight, healer, patient) is not null) == true)
                {
                    if (!fight.IsOver && !healer.Incapacitated)
                        TryHeal(fight, healer, patient);
                    return;
                }
        }
        // Gone ahead, nothing reaches the wounded from there: go back to them, and try again.
        if ((fight.Grid is null && !fight.Apart(healer)) || patients.FirstOrDefault(p => p != healer && !fight.InMelee(healer, p)) is not { } far)
            return;
        while (fight.Speed(healer) > 0 && fight.NextStep(healer, far) is { } step && healer.MovementLeft >= step.Cost)
        {
            fight.Approach(far.Id);
            // An Opportunity Attack on the way may have stopped them.
            if (fight.IsOver || healer.Incapacitated || TryHeal(fight, healer, far))
                return;
        }
    }

    /// <summary>The first healing the companion can give <paramref name="patient"/>: Bonus Action first (Healing Word, Lay On Hands, a potion), then the action; a dying one is at least stabilized.</summary>
    private static Action? Healing(Fight fight, Combatant healer, Combatant patient)
    {
        string? target = patient == healer ? null : patient.Id;
        var spells = fight.CombatSpells();
        var heals = HealingOptions(fight, spells, target);
        // Enough: what is missing, up to half their Hit Point maximum — half of that for a Bonus Action, which leaves the action
        // to fight. The cheapest heal that does it (a Bonus Action first, then the lowest slot); a level 1 Healing Word does not
        // put a level 18 back on their feet.
        double goal = Math.Min(patient.MaxHitPoints - patient.HitPoints, patient.MaxHitPoints / 2.0);
        if (heals.Where(h => h.Amount >= (h.Bonus ? goal / 2 : goal)).OrderBy(h => h.Bonus ? 0 : 1).ThenBy(h => Cost(h.Plan)).FirstOrDefault() is { Spell: not null } enough)
            return () => fight.CastSpell(enough.Spell, target, Slot(enough.Plan));
        if (patient == healer && fight.RemainingSecondWinds > 0 && !healer.BonusActionUsed)
            return fight.SecondWind;
        if (fight.CanLayOnHands(target) is null)
            return () => fight.LayOnHands(null, target);
        var potion = fight.CarriedConsumables.Select(c => c.Item).Where(i => i.Use is HealItemUse)
            .OrderBy(i => AttackOption.Average(Rpg.Core.Dice.DiceExpression.Parse(((HealItemUse)i.Use!).Dice)))
            .FirstOrDefault(i => fight.CanUseItem(i.Id, target) is null);
        if (potion is not null)
            return () => fight.UseItem(potion.Id, target);
        // Nothing heals enough: the heal that does the most (the Bonus Action, then the lowest slot, on a tie).
        if (heals.OrderByDescending(h => h.Amount).ThenBy(h => h.Bonus ? 0 : 1).ThenBy(h => Cost(h.Plan)).FirstOrDefault() is { Spell: not null } best)
            return () => fight.CastSpell(best.Spell, target, Slot(best.Plan));
        if (patient.HitPoints > 0 || patient == healer)
            return null;
        if (spells.FirstOrDefault(s => s.Spell.Effect is SpellSpecialEffect { Id: "stabilize" }) is { } spare && fight.CanCast(spare.Spell.Id, patient.Id) is null)
            return () => fight.CastSpell(spare.Spell.Id, patient.Id);
        var kit = fight.CarriedConsumables.Select(c => c.Item).FirstOrDefault(i => i.Use is StabilizeItemUse && fight.CanUseItem(i.Id, patient.Id) is null);
        return kit is not null ? () => fight.UseItem(kit.Id, patient.Id) : null;
    }

    /// <summary>
    /// The healing spells the current combatant can cast on <paramref name="target"/> now, at each slot level it has (and at
    /// their usual cost: a free cast), with what each heals on average. A mass healing counts only with two wounded or more.
    /// </summary>
    private static List<(string Spell, CastPlan Plan, double Amount, bool Bonus)> HealingOptions(Fight fight, IReadOnlyList<CharacterSpell> spells, string? target)
    {
        int wounded = fight.Party.Count(p => !p.Dead && p.HitPoints < p.MaxHitPoints);
        var options = new List<(string Spell, CastPlan Plan, double Amount, bool Bonus)>();
        foreach (var spell in spells)
        {
            bool mass = spell.Spell.Effect is SpellHealEffect { Mass: true } or SpellSpecialEffect { Id: "mass-heal" };
            if (!(spell.Spell.Effect is SpellHealEffect || spell.Spell.Effect is SpellSpecialEffect { Id: var id } && Fight.SpecialHeals.Contains(id))
                || (mass && wounded < 2))
                continue;
            foreach (int? level in new int?[] { null }.Concat(Enumerable.Range(Math.Max(1, spell.Spell.Level), 10 - Math.Max(1, spell.Spell.Level)).Select(l => (int?)l)))
                if (fight.ExpectedHealing(spell.Spell.Id, target, level) is { } heal && heal.Amount > 0
                    && !options.Any(o => o.Spell == spell.Spell.Id && o.Plan.Cost == heal.Plan.Cost && o.Plan.SlotLevel == heal.Plan.SlotLevel))
                    options.Add((spell.Spell.Id, heal.Plan, heal.Amount, spell.Spell.CastingTime == SpellCastingTime.BonusAction));
        }
        return options;
    }

    /// <summary>The slot level to ask for: a slot's own, none for a cast that spends no slot.</summary>
    private static int? Slot(CastPlan plan) => plan.Cost == CastCost.Slot ? plan.SlotLevel : null;

    /// <summary>What a cast spends, to prefer the cheapest: nothing for a cast without a slot, else the slot's level.</summary>
    private static int Cost(CastPlan plan) => plan.Cost == CastCost.Slot ? plan.SlotLevel : 0;

    private static bool TryHeal(Fight fight, Combatant healer, Combatant patient)
    {
        if (Healing(fight, healer, patient) is not { } heal)
            return false;
        heal();
        return true;
    }
}
