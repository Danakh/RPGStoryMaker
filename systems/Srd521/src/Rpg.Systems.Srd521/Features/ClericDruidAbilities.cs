using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Features;

/// <summary>Abilities of the Cleric and the Druid at levels 6 to 10: Divine Intervention.</summary>
internal static class ClericDruidAbilities
{
    private static LocalizedText T(string french, string english) => new(french, english);

    private static readonly LocalizedText InterventionName = T("Intervention divine", "Divine Intervention");

    /// <summary>The Cleric spells of level 1 to 5 Divine Intervention may cast in this fight (no Reaction), cast with Wisdom.</summary>
    private static IEnumerable<CharacterSpell> InterventionSpells(IFightTurn turn) =>
        turn.Catalog.Spells.Values.Where(s => s.Lists.Contains("cleric") && s.Level is >= 1 and <= 5 && s.Effect is not null
                && s.CastingTime is Definitions.SpellCastingTime.Action or Definitions.SpellCastingTime.BonusAction && turn.UsableHere(s))
            .Select(s => new CharacterSpell(s, Abilities.Ability.Wisdom, InterventionName));

    /// <summary>The spell cast and its target when none is named: the most damaging one at the enemy aimed at, or at any enemy.</summary>
    private static (CharacterSpell Spell, string? Target)? Choice(IRulesContext context, string? enemyId)
    {
        var turn = context.Turn!;
        var targets = enemyId is not null ? context.Enemies.Where(e => e.Id == enemyId).ToList()
            : [.. context.Enemies.Where(e => !turn.Absent(turn.Find(e))).OrderBy(e => e.Feet)];
        (CharacterSpell Spell, string? Target, double Score)? best = null;
        foreach (var spell in InterventionSpells(turn))
            foreach (var target in targets)
            {
                double score = turn.ExpectedDamage(spell, target);
                if (score > 0 && (best is null || score > best.Value.Score))
                    best = (spell, Fight.NeedsTarget(spell.Spell) ? target.Id : null, score);
            }
        return best is { } found ? (found.Spell, found.Target) : null;
    }

    public static IReadOnlyList<AbilityDefinition> All { get; } =
    [
        new()
        {
            Id = "divine-intervention",
            Name = T("Intervention divine", "Divine Intervention"),
            Scope = AbilityScope.Fight,
            Command = "intervention",
            Aliases = ["intervention", "interventiondivine", "divineintervention"],
            TargetsAlly = false,
            TargetsEnemy = true,
            Feature = stats => stats.DivineIntervention,
            NoUseLeft = T("Intervention divine déjà utilisée (Repos long nécessaire).", "Divine Intervention already used (Long Rest needed)."),
            Summary = T("Action Magie : lance sans emplacement un sort de Clerc du niveau 5 ou moins (une fois par Repos long)", "Magic action: casts a level 5 or lower Cleric spell without a slot (once per Long Rest)"),
            // The spell is the option: "intervention <spell>" ("intervention divine <spell>"); at an enemy with no spell, the most damaging one.
            ParseOption = words => words.Where(w => RulesText.Normalize(w) is not ("divine" or "divin")).ToArray() is { Length: > 0 } rest ? string.Join(' ', rest) : null,
            Options = fight => fight.RulesContext.Turn is { } turn ? [.. InterventionSpells(turn).Where(s => s.Spell.Level >= 4 && turn.CanCastFree(s, null) is null).Select(s => s.Spell.Id)] : [],
            Label = (fight, spell) => spell is null || !fight.Catalog.Spells.TryGetValue(spell, out var def)
                ? T("Intervention divine", "Divine Intervention")
                : LocalizedText.Create(l => l.Pick($"Intervention divine : {def.Name[l]}", $"Divine Intervention: {def.Name[l]}")),
            Hint = (_, _) => T("Action Magie : sort de Clerc sans emplacement, une fois par Repos long", "Magic action: Cleric spell with no slot, once per Long Rest"),
            EnemyHint = _ => T("Action Magie : le sort de Clerc le plus dévastateur sur cet adversaire, sans emplacement", "Magic action: the most damaging Cleric spell at this enemy, with no slot"),
            Check = (context, use, _) =>
            {
                var turn = context.Turn!;
                if (use.Option is null)
                    return Choice(context, use.EnemyId) is null ? T("Aucun sort utile pour l’Intervention divine.", "No useful spell for Divine Intervention.") : null;
                var spell = Magic.Spellcasting.Find(turn.Catalog, use.Option);
                return InterventionSpells(turn).FirstOrDefault(s => s.Spell == spell) is { } known ? turn.CanCastFree(known, use.EnemyId)
                    : T("Sort invalide pour l’Intervention divine (sort de Clerc du niveau 1 à 5, sans Réaction).", "Invalid spell for Divine Intervention (a level 1 to 5 Cleric spell, no Reaction).");
            },
            // Any Cleric spell of level 1 to 5 cast without a slot (the fight's spellcasting pays its Magic action); no spell
            // named: the most damaging one. The use is spent once the spell is cast.
            Run = (context, use, feature) =>
            {
                var turn = context.Turn!;
                var (known, target) = use.Option is null ? Choice(context, use.EnemyId)!.Value
                    : (InterventionSpells(turn).First(s => s.Spell == Magic.Spellcasting.Find(turn.Catalog, use.Option)), use.EnemyId);
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} — {feature!.Name[l]} : {known.Spell.Name[l]}.", $"{context.ActorName[l]} — {feature!.Name[l]}: {known.Spell.Name[l]}.")));
                turn.CastFree(known, target);
                context.Sheet = context.Sheet.WithExpendedUse(feature!.Id);
            },
            // A strong damaging spell at the enemies (20 expected damage or more), or healing when Bloodied.
            TacticPhase = AbilityTacticPhase.Magic,
            TacticRank = 1,
            Tactic = (fight, pc) =>
            {
                var context = fight.RulesContext;
                var turn = context.Turn!;
                if (Choice(context, null) is { } choice
                    && turn.ExpectedDamage(choice.Spell, choice.Target is { } id ? context.Enemies.First(e => e.Id == id) : context.Enemies.First()) >= 20)
                    return new AbilityUse(Option: choice.Spell.Spell.Id) { EnemyId = choice.Target };
                if (pc.Bloodied && InterventionSpells(turn).FirstOrDefault(s => s.Spell.Id == "mass-cure-wounds") is { } heal && turn.CanCastFree(heal, null) is null)
                    return new AbilityUse(Option: heal.Spell.Id);
                return null;
            },
        },
    ];
}
