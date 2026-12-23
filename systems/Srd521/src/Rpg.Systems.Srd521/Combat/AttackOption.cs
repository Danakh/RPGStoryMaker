using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// One way a combatant can attack (a weapon used in melee, the same weapon thrown, a monster's Bite…),
/// with everything that does not depend on the target: attack modifiers, damage, mastery.
/// </summary>
public sealed record AttackOption
{
    /// <summary>Unique among the combatant's options, e.g. "dagger", "dagger-thrown", "unarmed-strike", "bite".</summary>
    public required string Id { get; init; }
    public required LocalizedText Name { get; init; }
    /// <summary>Melee attack (reach) or ranged attack (range).</summary>
    public required bool Melee { get; init; }
    public int? RangeNormal { get; init; }
    public int? RangeLong { get; init; }
    /// <summary>Reach in feet of a melee attack: 5 for most, 10 (within the melee band of a fight without a map), 60 for the roper's Tentacle.</summary>
    public int Reach { get; init; } = 5;
    /// <summary>A hit deals no damage, only its effects (the roper's Tentacle grapples).</summary>
    public bool NoDamage { get; init; }
    /// <summary>The shape-shifter's forms that can make this attack (<see cref="MonsterAttackDefinition.Forms"/>); empty: every form.</summary>
    public IReadOnlyList<string> Forms { get; init; } = [];
    /// <summary>Attack roll modifiers that do not depend on the target (ability, proficiency, Archery, conditions…).</summary>
    public required Func<D20TestSetup> BuildTest { get; init; }
    /// <summary>Damage dice without the flat bonus; null for a flat amount (Unarmed Strike).</summary>
    public DiceExpression? DamageDice { get; init; }
    public required int DamageBonus { get; init; }
    public required DamageType DamageType { get; init; }
    public DiceExpression? ExtraDamageWithAdvantage { get; init; }
    /// <summary>Damage of another type added on a hit (a monster's Necrotic Bite); resisted on its own.</summary>
    public (DiceExpression Dice, DamageType Type)? ExtraDamage { get; init; }
    public Condition? ConditionOnHit { get; init; }
    public Size? ConditionOnHitMaxSize { get; init; }
    /// <summary>When <see cref="ConditionOnHit"/> ends by itself; null: it lasts.</summary>
    public ConditionEnd? ConditionOnHitUntil { get; init; }
    /// <summary>The Hit Point maximum of the target decreases by the extra damage it takes (the clay golem's Slam).</summary>
    public bool DrainsMaximum { get; init; }
    /// <summary>A monster's attack that grapples what it hits in melee (the giant frog's Bite).</summary>
    public MonsterGrapple? Grapple { get; init; }
    /// <summary>A monster's attack whose target saves against a condition when hit (the ghast's Claw).</summary>
    public MonsterHitSave? SaveOnHit { get; init; }
    /// <summary>A monster's attack that leaves a party character it drops to 0 Hit Points Stable with these conditions (the phase spider's Bite).</summary>
    public IReadOnlyList<MonsterExtraCondition> OnDropToZero { get; init; } = [];
    /// <summary>A monster's attack that curses the creature it hits (<see cref="MonsterAttackDefinition.Curse"/>).</summary>
    public MonsterCurse? Curse { get; init; }
    /// <summary>The Constitution save against <see cref="Curse"/> (lycanthropy), or null.</summary>
    public int? CurseDc { get; init; }
    /// <summary>A monster's attack with Advantage against a target it grapples (the mimic's Bite).</summary>
    public bool AdvantageIfGrappled { get; init; }
    /// <summary>The damage dice and bonus that replace the attack's against a target the monster grapples (the mimic's Bite).</summary>
    public (DiceExpression? Dice, int Bonus)? DamageIfGrappled { get; init; }

    /// <summary>Mastery property the attacker can use with this weapon.</summary>
    public WeaponMastery? Mastery { get; init; }
    /// <summary>Ability of a player character's weapon attack or Unarmed Strike (Rage Damage, Reckless Attack); null otherwise.</summary>
    public Ability? Ability { get; init; }
    /// <summary>Ability modifier used for the attack (Graze damage, Topple DC); 0 for monsters.</summary>
    public int AbilityModifier { get; init; }
    public int ProficiencyBonus { get; init; }
    /// <summary>Finesse or Ranged weapon: enables Sneak Attack.</summary>
    public bool FinesseOrRanged { get; init; }
    public bool Light { get; init; }
    /// <summary>Melee weapon held with two hands (Two-Handed, or Versatile without a shield): Great Weapon Fighting.</summary>
    public bool TwoHandedMelee { get; init; }
    /// <summary>Inventory item of the weapon, to require a different weapon for the Light property's extra attack.</summary>
    public string? ItemId { get; init; }

    /// <summary>A Monk weapon used with Martial Arts (Stunning Strike).</summary>
    public bool MonkWeapon { get; init; }

    /// <summary>Set for a spell attack (cast through <see cref="Fight.CastSpell"/>, not the Attack action).</summary>
    public string? SpellId { get; init; }
    /// <summary>Id of the ammunition a player character's ranged weapon shoots (one piece per attack).</summary>
    public string? AmmunitionId { get; init; }
    /// <summary>Id of the weapon a player character throws with this attack: it leaves their hand.</summary>
    public string? ThrownWeaponId { get; init; }

    /// <summary>Whether a target this many feet away is close enough: within the reach of a melee attack, the long range of a ranged one.</summary>
    public bool CanReach(int feet) => feet <= (Melee ? Math.Max(Fight.Reach, Reach) : RangeLong ?? 0);

    public bool IsLongRange(int feet) => !Melee && feet > (RangeNormal ?? 0);

    /// <summary>Average damage on a hit, for tactics.</summary>
    public double AverageDamage => (DamageDice is null ? 0 : Average(DamageDice)) + DamageBonus;

    internal static double Average(DiceExpression dice) => dice.Terms.Sum(t => t switch
    {
        DiceTerm d => t.Sign * d.Count * (d.Sides + 1) / 2.0,
        ConstantTerm c => t.Sign * (double)c.Value,
        _ => 0,
    });

    /// <summary>"Dague (+6, 1d4+4 perforants, lancer 6/18 m)".</summary>
    public LocalizedText Describe() => LocalizedText.Create(l =>
    {
        var damage = DamageDice is null
            ? $"{DamageBonus}"
            : DamageBonus == 0 ? DamageDice.ToString() : $"{DamageDice}{RulesText.Signed(DamageBonus).Replace('−', '-')}";
        var range = Melee
            ? l.Pick("corps à corps", "melee")
            : l.Pick("portée ", "range ") + $"{RulesText.Distance(RangeNormal ?? 0, l).Replace(" m", "").Replace(" ft.", "")}/{RulesText.Distance(RangeLong ?? 0, l)}";
        var mastery = Mastery is { } m ? $", {RulesText.Name(m)[l]}" : "";
        return $"{Name[l]} ({RulesText.Signed(BuildTest().TotalModifier)}, {damage} {RulesText.Name(DamageType)[l]}, {range}{mastery})";
    });
}

/// <summary>Builds the attack options of player characters (from their weapons) and monsters (from their stat block).</summary>
public static class AttackOptions
{
    public const string UnarmedStrikeId = "unarmed-strike";

    internal static readonly LocalizedText AttackBonus = new("Bonus d’attaque", "Attack bonus");
    private static readonly LocalizedText ThrownSuffix = new(" (lancer)", " (thrown)");

    public static IReadOnlyList<AttackOption> ForMonster(MonsterDefinition monster, Func<ConditionState> conditions) =>
        monster.Attacks.SelectMany(attack =>
        {
            IEnumerable<(bool Melee, string Id, LocalizedText Name)> modes = attack.Kind switch
            {
                MonsterAttackKind.Melee => [(true, attack.Id, attack.Name)],
                MonsterAttackKind.Ranged => [(false, attack.Id, attack.Name)],
                _ => [(true, attack.Id, attack.Name), (false, attack.Id + "-thrown", Suffixed(attack.Name, ThrownSuffix))],
            };
            return modes.Select(mode =>
            {
                var (dice, bonus) = Split(attack.DamageExpression);
                return new AttackOption
                {
                    Id = mode.Id,
                    Name = mode.Name,
                    Melee = mode.Melee,
                    RangeNormal = mode.Melee ? null : attack.RangeNormal,
                    RangeLong = mode.Melee ? null : attack.RangeLong,
                    Reach = mode.Melee ? attack.Reach : 5,
                    NoDamage = attack.NoDamage,
                    Forms = attack.Forms,
                    BuildTest = () =>
                    {
                        var setup = new D20TestSetup(new D20TestSpec(D20TestKind.AttackRoll, Ability.Strength)).AddModifier(AttackBonus, attack.Bonus);
                        ConditionRules.ApplyToOwnTest(setup, conditions());
                        return setup;
                    },
                    DamageDice = dice,
                    DamageBonus = bonus,
                    DamageType = attack.DamageType,
                    ExtraDamageWithAdvantage = attack.ExtraDamageWithAdvantage is { } extra ? DiceExpression.Parse(extra) : null,
                    ExtraDamage = attack.ExtraDamage is { } other && attack.ExtraDamageType is { } otherType ? (DiceExpression.Parse(other), otherType) : null,
                    ConditionOnHit = attack.ConditionOnHit,
                    ConditionOnHitMaxSize = attack.ConditionOnHitMaxSize,
                    ConditionOnHitUntil = attack.ConditionOnHitUntil,
                    DrainsMaximum = attack.DrainsMaximum,
                    Grapple = attack.Grapple,
                    SaveOnHit = attack.SaveOnHit,
                    OnDropToZero = attack.OnDropToZero,
                    Curse = attack.Curse,
                    CurseDc = attack.CurseDc,
                    AdvantageIfGrappled = attack.AdvantageIfGrappled,
                    DamageIfGrappled = attack.DamageIfGrappled is { } grappled ? Split(DiceExpression.Parse(grappled)) : null,
                    ProficiencyBonus = monster.ProficiencyBonus,
                };
            });
        }).ToList();

    /// <summary>
    /// The weapons in hand (thrown weapons twice: melee and thrown) plus the Unarmed Strike; weapons carried but not
    /// in hand must be drawn first (<see cref="Fight.Draw"/>). A Versatile weapon is wielded with two hands when it is
    /// the only thing in hand (no shield, no second weapon); ammunition is only required, not counted.
    /// </summary>
    public static IReadOnlyList<AttackOption> ForCharacter(Func<CharacterStats> stats, RulesCatalog catalog)
    {
        var current = stats();
        var options = new List<AttackOption>();
        // Special ammunition, listed last: the weapon's ordinary attack keeps its number.
        var chosen = new List<AttackOption>();
        var inHand = Equipment.WeaponsInHand(current.Sheet, catalog);
        var weapons = inHand.DistinctBy(w => w.Id);
        bool otherHand = current.EquippedShield is not null || inHand.Count > 1;

        foreach (var weapon in weapons)
        {
            if (weapon.Ranged)
            {
                foreach (var special in Ammunition.Special(current.Sheet, catalog, weapon))
                    chosen.Add(WeaponOption(weapon, melee: false, $"{weapon.Id}-{special.Id}", LocalizedText.Create(l => $"{weapon.Name[l]} ({special.Name[l]})"), stats, current, otherHand, special)
                        with { AmmunitionId = special.Id });
                // The piece nocked: the best magic ammunition carried for this weapon, else the ordinary one (none: no attack).
                var loaded = weapon.AmmunitionId is null ? null : Ammunition.Loaded(current.Sheet, catalog, weapon);
                if (weapon.AmmunitionId is not null && loaded is null)
                    continue;
                options.Add(WeaponOption(weapon, melee: false, weapon.Id, weapon.Name, stats, current, otherHand, loaded) with { AmmunitionId = loaded?.Id });
                continue;
            }
            options.Add(WeaponOption(weapon, melee: true, weapon.Id, weapon.Name, stats, current, otherHand));
            if (weapon.Has(WeaponProperty.Thrown))
                options.Add(WeaponOption(weapon, melee: false, weapon.Id + "-thrown", Suffixed(weapon.Name, ThrownSuffix), stats, current, otherHand) with { ThrownWeaponId = weapon.Id });
        }

        // Martial Arts: the Martial Arts die and the better of Strength and Dexterity.
        bool martial = current.MartialArtsActive;
        var unarmedAbility = martial && current.AbilityModifier(Ability.Dexterity) > current.AbilityModifier(Ability.Strength) ? Ability.Dexterity : Ability.Strength;
        int unarmedModifier = current.AbilityModifier(unarmedAbility);
        options.Add(new AttackOption
        {
            Id = UnarmedStrikeId,
            Name = new("Attaque à mains nues", "Unarmed Strike"),
            Melee = true,
            BuildTest = () => stats().BuildTest(new D20TestSpec(D20TestKind.AttackRoll, unarmedAbility)).AddModifier(RulesText.ProficiencyBonus, current.ProficiencyBonus),
            DamageDice = current.EnlargedBy is not null ? Enlarged(martial ? DiceExpression.Parse(current.MartialArtsDie!) : null)
                : martial ? DiceExpression.Parse(current.MartialArtsDie!) : null,
            DamageBonus = (martial ? 0 : 1) + unarmedModifier,
            DamageType = DamageType.Bludgeoning,
            Ability = unarmedAbility,
            AbilityModifier = unarmedModifier,
            ProficiencyBonus = current.ProficiencyBonus,
        });
        options.AddRange(chosen);
        return options;
    }

    private static AttackOption WeaponOption(WeaponDefinition weapon, bool melee, string id, LocalizedText name, Func<CharacterStats> stats, CharacterStats current, bool otherHand, GearDefinition? ammunition = null)
    {
        // Ranged weapons use Dexterity; melee and thrown weapons Strength; Finesse the better of the two.
        var ability = weapon.Ranged ? Ability.Dexterity
            : weapon.Has(WeaponProperty.Finesse) && current.AbilityModifier(Ability.Dexterity) > current.AbilityModifier(Ability.Strength) ? Ability.Dexterity
            : Ability.Strength;
        bool proficient = current.IsProficientWith(weapon) || PactWeapon.IsPactWeapon(current, weapon.Id);
        // otherHand: a shield or a second weapon.
        bool twoHanded = !weapon.Ranged && (weapon.Has(WeaponProperty.TwoHanded) || (weapon.Has(WeaponProperty.Versatile) && !otherHand));
        var damage = melee && twoHanded && weapon.VersatileDamage is { } versatile ? versatile : weapon.Damage;
        // Shillelagh: a Club or Quarterstaff in melee uses the spellcasting ability (if better) and a d8 damage die.
        if (melee && current.Sheet.ActiveSpells.Contains("shillelagh") && weapon.Kind is "club" or "quarterstaff"
            && current.Spells.FirstOrDefault(s => s.Spell.Id == "shillelagh") is { } shillelagh)
        {
            if (current.AbilityModifier(shillelagh.Ability) > current.AbilityModifier(ability))
                ability = shillelagh.Ability;
            damage = "1d8";
            var weaponName = name;
            name = LocalizedText.Create(l => $"{weaponName[l]} ({shillelagh.Spell.Name[l]})");
        }
        bool monk = current.MartialArtsActive && current.IsMonkWeapon(weapon);
        // Pact of the Blade: Charisma for the bonded weapon, with proficiency.
        bool pact = PactWeapon.IsPactWeapon(current, weapon.Id);
        if (pact && current.AbilityModifier(Ability.Charisma) > current.AbilityModifier(ability))
            ability = Ability.Charisma;
        if (monk && current.AbilityModifier(Ability.Dexterity) > current.AbilityModifier(ability))
            ability = Ability.Dexterity;
        if (monk && AttackOption.Average(DiceExpression.Parse(current.MartialArtsDie!)) > AttackOption.Average(DiceExpression.Parse(damage)))
            damage = current.MartialArtsDie!;
        int modifier = current.AbilityModifier(ability);
        var (dice, flat) = Split(DiceExpression.Parse(damage));
        // A magic weapon's bonus; else Magic Weapon (simplification: every weapon of the character): +1 to attack and damage rolls.
        // The piece shot carries its own bonus ("Ammunition, +1, +2, or +3"), added to the weapon's.
        int ammunitionBonus = ammunition?.MagicBonus ?? 0;
        int magic = (weapon.MagicBonus > 0 ? weapon.MagicBonus : current.Sheet.ActiveSpells.Contains("magic-weapon") ? 1 : 0) + ammunitionBonus;
        flat += magic;
        // Bracers of Archery: more damage with ranged weapons.
        if (weapon.Ranged)
            flat += current.RangedWeaponDamageBonus;
        // Enlarge: the enlarged weapon (and its ammunition) deals 1d4 more damage.
        if (current.EnlargedBy is not null)
            dice = Enlarged(dice);

        return new AttackOption
        {
            Id = id,
            Name = name,
            Melee = melee,
            RangeNormal = melee ? null : weapon.RangeNormal,
            RangeLong = melee ? null : weapon.RangeLong,
            BuildTest = () =>
            {
                var setup = stats().BuildTest(new D20TestSpec(D20TestKind.AttackRoll, ability));
                if (proficient)
                    setup.AddModifier(RulesText.ProficiencyBonus, current.ProficiencyBonus);
                if (magic - ammunitionBonus > 0)
                    setup.AddModifier(weapon.MagicBonus > 0 ? weapon.Name : new("Arme magique", "Magic Weapon"), magic - ammunitionBonus);
                if (ammunitionBonus > 0)
                    setup.AddModifier(ammunition!.Name, ammunitionBonus);
                if (Corrosion.Of(stats().Sheet, weapon.Id) is > 0 and var eaten)
                    setup.AddModifier(Corrosion.Label(weapon), -eaten);
                if (weapon.Ranged)
                    foreach (var bonus in current.RangedAttackBonuses)
                        setup.AddModifier(bonus.Source, bonus.Value);
                return setup;
            },
            DamageDice = dice,
            DamageBonus = flat + modifier,
            DamageType = weapon.DamageType,
            Mastery = current.WeaponMasteries.Contains(weapon.Kind) ? weapon.Mastery : null,
            Ability = ability,
            AbilityModifier = modifier,
            ProficiencyBonus = current.ProficiencyBonus,
            FinesseOrRanged = weapon.Ranged || weapon.Has(WeaponProperty.Finesse),
            Light = weapon.Has(WeaponProperty.Light),
            TwoHandedMelee = melee && twoHanded,
            ItemId = weapon.Id,
            MonkWeapon = monk,
        };
    }

    /// <summary>Damage dice of an enlarged character's weapon or Unarmed Strike: 1d4 more.</summary>
    private static DiceExpression Enlarged(DiceExpression? dice) =>
        DiceExpression.Parse(dice is null ? CharacterStats.EnlargeDamage : $"{dice}+{CharacterStats.EnlargeDamage}");

    /// <summary>Separates the dice from the flat bonus: "1d6+2" → (1d6, 2); "1" → (null, 1).</summary>
    private static (DiceExpression? Dice, int Bonus) Split(DiceExpression expression)
    {
        var dice = expression.Terms.OfType<DiceTerm>().ToList();
        int bonus = expression.Terms.OfType<ConstantTerm>().Sum(c => c.Sign * c.Value);
        if (dice.Count == 0)
            return (null, bonus);
        var text = string.Concat(dice.Select((d, i) => (i == 0 ? (d.Sign < 0 ? "-" : "") : d.Sign < 0 ? "-" : "+") + $"{d.Count}d{d.Sides}"));
        return (DiceExpression.Parse(text), bonus);
    }

    private static LocalizedText Suffixed(LocalizedText name, LocalizedText suffix) => LocalizedText.Create(l => name[l] + suffix[l]);
}
