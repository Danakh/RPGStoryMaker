using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Features;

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

    /// <summary>The registry's abilities the current character has and may use in a fight.</summary>
    public IEnumerable<AbilityDefinition> Abilities => Current.IsPlayer ? ActivatedAbilities.Of(Stats(), AbilityScope.Fight) : [];

    /// <summary>
    /// The abilities the current character can use on themselves right now, one entry per option: the label and hint of the
    /// button and the fight command it sends. Everything comes from the ability's definition.
    /// </summary>
    public IEnumerable<(AbilityDefinition Ability, LocalizedText Label, string Command, LocalizedText Hint)> UsableAbilities()
    {
        if (IsOver || !Current.IsPlayer)
            yield break;
        foreach (var ability in Abilities)
        {
            IReadOnlyList<string?> options = ability.Options is { } offered ? [.. offered(this)] : [null];
            foreach (var option in options)
            {
                if (CanUseAbility(ability.Id, new AbilityUse(Option: option)) is not null)
                    continue;
                yield return (ability, ability.Label?.Invoke(this, option) ?? ability.Name,
                    string.IsNullOrEmpty(option) ? ability.Command : $"{ability.Command} {option}",
                    ability.Hint?.Invoke(this, option) ?? ability.Summary);
            }
        }
    }

    private sealed class AbilityContext(Fight fight) : IRulesContext
    {
        public bool InFight => true;

        Fight? IRulesContext.Fight => fight;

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

        public void After(AbilityDefinition ability)
        {
            // Tactical Shift: Second Wind comes with a free move.
            if (ability.Id == ActivatedAbilities.SecondWind && fight.Stats().TacticalShiftSource is { } shift)
                fight.FreeMove(fight.Current, shift);
        }
    }
}
