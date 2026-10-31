using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Conditions;

/// <summary>Effects of conditions on d20 tests made by the affected creature.</summary>
public static class ConditionRules
{
    public static void ApplyToOwnTest(D20TestSetup setup, ConditionState conditions)
    {
        var spec = setup.Spec;
        bool isCheck = spec.Kind == D20TestKind.AbilityCheck;
        bool isSave = spec.Kind == D20TestKind.SavingThrow;
        bool isAttack = spec.Kind == D20TestKind.AttackRoll;

        if (conditions.ExhaustionLevel > 0)
            setup.AddModifier(LocalizedText.Create(l => $"{RulesText.Exhaustion[l]} {conditions.ExhaustionLevel}"), -2 * conditions.ExhaustionLevel);

        foreach (var condition in conditions.Active)
        {
            var name = RulesText.Name(condition);
            switch (condition)
            {
                case Condition.Blinded:
                    if (isCheck && spec.RequiresSight)
                        setup.AutoFailSources.Add(name);
                    if (isAttack)
                        setup.AddAdvantage(name, RollMode.Disadvantage);
                    break;

                case Condition.Deafened:
                    if (isCheck && spec.RequiresHearing)
                        setup.AutoFailSources.Add(name);
                    break;

                case Condition.Poisoned:
                case Condition.Frightened: // assumes the source of fear is in sight
                    if (isCheck || isAttack)
                        setup.AddAdvantage(name, RollMode.Disadvantage);
                    break;

                case Condition.Prone:
                    if (isAttack)
                        setup.AddAdvantage(name, RollMode.Disadvantage);
                    break;

                case Condition.Restrained:
                    if (isAttack || (isSave && spec.Ability == Ability.Dexterity))
                        setup.AddAdvantage(name, RollMode.Disadvantage);
                    break;

                case Condition.Invisible:
                    if (isAttack)
                        setup.AddAdvantage(name, RollMode.Advantage);
                    break;

                case Condition.Paralyzed:
                case Condition.Petrified:
                case Condition.Stunned:
                case Condition.Unconscious:
                    if (isSave && spec.Ability is Ability.Strength or Ability.Dexterity)
                        setup.AutoFailSources.Add(name);
                    break;
            }
        }
    }
}
