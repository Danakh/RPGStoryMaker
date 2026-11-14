using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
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
