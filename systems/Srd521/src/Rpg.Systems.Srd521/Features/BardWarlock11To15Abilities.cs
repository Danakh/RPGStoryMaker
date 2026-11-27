using Rpg.Localization;
using Rpg.Systems.Srd521.Combat;

namespace Rpg.Systems.Srd521.Features;

/// <summary>
/// Activated abilities of the Bard and Warlock at levels 11 to 15: Fiend Patron's Hurl Through Hell (Warlock level 14). Its
/// rule touches the fight's attack resolution (planned ahead of a hit, like Brutal Strike and Cunning Strike), so it names
/// <see cref="Fight"/> methods rather than <see cref="IRulesContext"/>. Peerless Skill (Bard level 14) and Mystic Arcanum are
/// not activated abilities: see <c>Fight.ResolveAttackCore</c>, <c>Srd521PlayerCharacter.Roll</c> and the class data.
/// </summary>
internal static class BardWarlock11To15Abilities
{
    private static LocalizedText T(string french, string english) => new(french, english);

    public static IReadOnlyList<AbilityDefinition> All { get; } =
    [
        new()
        {
            Id = "hurl-through-hell",
            Name = T("Traversée des enfers", "Hurl Through Hell"),
            Scope = AbilityScope.Fight,
            Command = "traverser",
            Aliases = ["traverser", "traverseedesenfers", "enfers", "hurl", "hurlthroughhell"],
            Owned = stats => stats.HurlThroughHell is not null,
            Label = (fight, _) => LocalizedText.Create(l => l.Pick(
                $"Traversée des enfers (×{fight.Stats().RemainingUses(fight.Stats().HurlThroughHell!)})",
                $"Hurl Through Hell (×{fight.Stats().RemainingUses(fight.Stats().HurlThroughHell!)})")),
            Hint = (_, _) => T("Aucun coût : prévue pour la prochaine attaque touchée de ce tour (JS de Charisme, sinon 8d10 dégâts psychiques et Neutralisé jusqu’à la fin de votre tour suivant)",
                "No cost: planned for the next hit of this turn (Charisma save, or 8d10 Psychic damage and Incapacitated until the end of your next turn)"),
            Summary = T("une fois par tour, planifie un JS de Charisme sur la prochaine cible touchée (dégâts et Neutralisé en cas d’échec)",
                "once per turn, plans a Charisma save on the next target hit (damage and Incapacitated on a failure)"),
            FightCheck = (fight, _) => fight.CanHurlThroughHell(),
            FightRun = (fight, _) => fight.HurlThroughHellPlan(),
            TacticPhase = AbilityTacticPhase.Buff,
            TacticRank = 5,
            // Planned whenever available and an enemy stands within reach of an attack this turn.
            Tactic = (fight, pc) => fight.CanHurlThroughHell() is null && fight.Enemies.Any(e => !e.Dead) ? new AbilityUse() : null,
        },
    ];
}
