using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// The d20 tests of a character in a Wild Shape form (Druid, "Game Statistics"): the Beast's Strength, Dexterity and
/// Constitution replace the character's; Intelligence, Wisdom and Charisma, the skill and saving throw proficiencies (with
/// the character's Proficiency Bonus), class features and feats are kept; a skill or saving throw modifier written in the
/// Beast's stat block is used when it is higher. Read in fights by <c>Combat.CharacterCreatureStats</c>, outside fights by
/// the field rolls of <c>Game.Srd521PlayerCharacter</c>.
/// </summary>
public sealed partial class CharacterStats
{
    /// <summary>
    /// <see cref="BuildTest(D20TestSpec, bool)"/> made in the form of <paramref name="beast"/> (none: the character's own).
    /// Attack rolls are not concerned: a Beast's attacks carry their own bonus.
    /// </summary>
    public D20TestSetup BuildTest(D20TestSpec spec, MonsterDefinition? beast, bool applyConditions = true)
    {
        if (beast is null || spec.Kind == D20TestKind.AttackRoll)
            return BuildTest(spec, applyConditions);
        var setup = BuildFormTest(spec, beast, applyConditions);
        if (StatBlockModifier(spec, beast) is { } written)
        {
            // "Yours" is the modifier as written on a sheet: the conditions of the moment (Exhaustion) are not part of it.
            int own = applyConditions ? BuildFormTest(spec, beast, applyConditions: false).TotalModifier : setup.TotalModifier;
            if (written > own)
                setup.AddModifier(beast.Name, written - own);
        }
        return setup;
    }

    /// <summary>The saving throw bonus in the form of <paramref name="beast"/>, conditions aside (the tactics' estimates).</summary>
    public int SavingThrowModifier(Ability ability, MonsterDefinition? beast) =>
        BuildTest(D20TestSpec.Save(ability), beast, applyConditions: false).TotalModifier;

    private static bool IsPhysical(Ability ability) => ability is Ability.Strength or Ability.Dexterity or Ability.Constitution;

    /// <summary>The test with the Beast's physical score in place of the character's (Indomitable Might reads its Strength score).</summary>
    private D20TestSetup BuildFormTest(D20TestSpec spec, MonsterDefinition beast, bool applyConditions)
    {
        if (!IsPhysical(spec.Ability))
            return BuildTest(spec, applyConditions);
        var setup = BuildTest(spec, applyConditions, abilityModifier: false);
        int modifier = beast.Abilities.Modifier(spec.Ability);
        if (modifier != 0)
            setup.Modifiers.Insert(0, new D20Modifier(RulesText.Abbreviation(spec.Ability), modifier));
        if (setup.MinimumTotalSource is not null && spec.Ability == Ability.Strength)
            setup.MinimumTotal = beast.Abilities[Ability.Strength];
        return setup;
    }

    /// <summary>The saving throw or skill bonus the stat block writes for this test, null when it writes none.</summary>
    private static int? StatBlockModifier(D20TestSpec spec, MonsterDefinition beast) => spec.Kind switch
    {
        D20TestKind.SavingThrow when beast.SavingThrows.TryGetValue(spec.Ability, out var save) => save,
        D20TestKind.AbilityCheck when spec.Skill is { } skill && Skills.AbilityOf(skill) == spec.Ability
            && beast.Skills.TryGetValue(skill, out var bonus) => bonus,
        _ => null,
    };
}
