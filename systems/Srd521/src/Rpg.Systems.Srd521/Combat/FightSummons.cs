using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Text;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Creatures summoned during a fight (<see cref="Fight.AddAlly"/>): they join the party's side, act after their summoner, and
/// vanish with the Concentration that holds them; those no Concentration holds stay with the party afterwards
/// (<see cref="Fight.Summoned"/> → <see cref="Rpg.Game.Rules.IEncounter.Summoned"/>).
/// </summary>
public sealed partial class Fight
{
    /// <summary>The key of the steed a party character summons with Find Steed (the same out of fights).</summary>
    public static string SteedKey(Characters.CharacterSheet caster) => "find-steed:" + caster.Id;

    /// <summary>"Monture de Thorin" / "Thorin’s Steed".</summary>
    public static LocalizedText SteedName(string caster) => LocalizedText.Create(l => l.Pick($"Monture de {caster}", $"{caster}’s Steed"));

    /// <summary>Find Steed cast in the fight: the Otherworldly Steed of the slot's level, replacing the caster's previous steed.</summary>
    internal void SummonSteed(SpecialCast cast)
    {
        if (_catalog.Monsters.GetValueOrDefault(Summons.SteedId(Math.Max(cast.Plan.SlotLevel, cast.Spell.Level))) is not { } steed)
            return;
        AddAlly(SteedName(cast.Caster.Sheet.Name), steed, cast.Caster, SteedKey(cast.Caster.Sheet));
    }

    /// <summary>Summon Dragon: the Draconic Spirit of the slot's level, held by the caster's Concentration.</summary>
    internal void SummonDragon(SpecialCast cast)
    {
        int level = Math.Clamp(Math.Max(cast.Plan.SlotLevel, cast.Spell.Level), Summons.FirstDragonLevel, Summons.LastDragonLevel);
        if (_catalog.Monsters.GetValueOrDefault(Summons.DragonId(level)) is not { } dragon)
            return;
        AddAlly(dragon.Name, dragon, cast.Caster, "summon-dragon:" + cast.Caster.Sheet.Id, cast.Spell.Id);
    }

    /// <summary>
    /// Animate Objects: as many Medium Animated Objects as the spellcasting ability modifier (a Medium object counts as one),
    /// held by the caster's Concentration; the Slam grows with the slot's level.
    /// </summary>
    internal void AnimateObjects(SpecialCast cast)
    {
        int level = Math.Clamp(Math.Max(cast.Plan.SlotLevel, cast.Spell.Level), Summons.FirstObjectLevel, Summons.LastObjectLevel);
        if (_catalog.Monsters.GetValueOrDefault(Summons.ObjectId(level)) is not { } template)
            return;
        int count = Math.Max(1, As(cast.Caster, () => Stats().AbilityModifier(cast.Plan.Spell.Ability)));
        for (int i = 1; i <= count; i++)
            AddAlly(LocalizedText.Create(l => $"{template.Name[l]} {i}"), template, cast.Caster, $"animate-objects:{cast.Caster.Sheet.Id}:{i}", cast.Spell.Id);
    }

    /// <summary>The first effect Greater Restoration would remove from <paramref name="who"/>, or null when there is none.</summary>
    internal static string? GreaterRestorationEffect(Combatant who) =>
        who.Conditions.Has(Condition.Petrified) ? "petrified"
        : who.Conditions.Has(Condition.Charmed) ? "charmed"
        : Curses.Of(who.Sheet).Count > 0 ? "curse"
        : who.Sheet.HitPointMaximumReduction > 0 ? "maximum"
        : who.Conditions.ExhaustionLevel > 0 ? "exhaustion"
        : null;

    /// <summary>Greater Restoration: one effect ends on the touched member of the party (see <see cref="GreaterRestorationEffect"/>).</summary>
    internal void GreaterRestoration(SpecialCast cast)
    {
        var who = cast.Target ?? cast.Caster;
        var effect = GreaterRestorationEffect(who);
        LocalizedText text;
        switch (effect)
        {
            case "petrified" or "charmed":
            {
                var condition = effect == "petrified" ? Condition.Petrified : Condition.Charmed;
                who.Conditions = who.Conditions.Without(condition);
                text = LocalizedText.Create(l => l.Pick($"fin de l’état {RulesText.Name(condition)[l]}.", $"the {RulesText.Name(condition)[l]} condition ends."));
                break;
            }
            case "curse":
            {
                var (sheet, lifted) = Curses.Lift(who.Sheet);
                who.Sheet = sheet;
                text = lifted ?? LocalizedText.Empty;
                break;
            }
            case "maximum":
            {
                who.Sheet = who.Sheet with { HitPointMaximumReduction = 0 };
                who.MaxHitPoints = As(who, () => Stats().MaxHitPoints);
                text = new("le maximum de points de vie est rétabli.", "the Hit Point maximum is restored.");
                break;
            }
            default:
            {
                who.Conditions = who.Conditions.WithExhaustion(who.Conditions.ExhaustionLevel - 1);
                text = LocalizedText.Create(l => l.Pick($"un niveau d’Épuisement en moins ({who.Conditions.ExhaustionLevel}).", $"one Exhaustion level less ({who.Conditions.ExhaustionLevel})."));
                break;
            }
        }
        Say(cast.Line(l => $"{who.Name[l]} — {text[l]}"));
    }

    /// <summary>
    /// A magic item summons its creature (<see cref="SummonItemUse"/>; the action and the item or its charge are already
    /// spent): rolled on the item's table when it has several, it appears at the user's side and acts right after them.
    /// </summary>
    private void SummonFromItem(GearDefinition gear, SummonItemUse use)
    {
        var c = Current;
        var id = use.Creatures[0];
        DiceRollResult? roll = null;
        if (use.Creatures.Count > 1)
        {
            roll = new DiceRoller(_random).Roll(DiceExpression.Parse($"1d{use.Creatures.Count}"));
            id = use.Creatures[Math.Clamp(roll.Total, 1, use.Creatures.Count) - 1];
        }
        var monster = _catalog.Monsters[id];
        var action = use.Utilize ? new LocalizedText("action Utilisation", "Utilize action") : new LocalizedText("action Magie", "Magic action");
        Say(LocalizedText.Create(l => $"{c.Name[l]} — {gear.Name[l]} ({action[l]})" + (roll is null ? "" : l.Pick(" : ", ": ") + roll.Describe(l) + " → " + monster.Name[l])
            + (gear.Charges > 0 ? l.Pick($" — {MagicItems.ChargesLeft(ActorSheet, gear)} charge(s) restante(s).", $" — {MagicItems.ChargesLeft(ActorSheet, gear)} charge(s) left.") : ".")));
        AddAlly(monster.Name, monster, c, $"item:{gear.Id}:{_order.Count}", item: gear.Id);
    }

    /// <summary>
    /// The items that became a creature and come back (<see cref="SummonItemUse.Returns"/>, Staff of the Python): one whose
    /// creature did not die is back in <paramref name="c"/>'s pack once the fight is over (it reverts in its space and is
    /// picked up); one whose creature died is destroyed.
    /// </summary>
    /// <remarks>Empty while the fight goes on: the staff is a snake until then (the sheet followed mid-fight must not have it).</remarks>
    private IEnumerable<string> ReturningItems(Combatant c) => !IsOver ? [] : Allies
        .Where(a => a.SummonedBy == c.Id && a.SummonItem is { } item && !a.Killed
            && _catalog.Items.GetValueOrDefault(item) is GearDefinition { Use: SummonItemUse { Returns: true } })
        .Select(a => a.SummonItem!);
}
