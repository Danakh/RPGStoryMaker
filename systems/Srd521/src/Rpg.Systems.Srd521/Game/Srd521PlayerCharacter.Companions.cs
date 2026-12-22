using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// An SRD character as a member of a party (<see cref="Srd521Party"/>): the party they belong to, the other members a spell
/// or an item may reach, their line among the companions' sheets, and what a fight leaves on a sheet.
/// </summary>
public sealed partial class Srd521PlayerCharacter
{
    private Srd521Party? _group;

    /// <summary>The party this character belongs to (set by <see cref="Srd521Party"/>); alone in one of their own otherwise.</summary>
    public Srd521Party Group => _group ??= Srd521Party.Alone(this);

    internal void JoinGroup(Srd521Party group) => _group = group;

    /// <summary>The followers of the party (NPCs following the hero, <see cref="Follower"/>).</summary>
    internal IReadOnlyList<Follower> Followers => Group.Followers;

    /// <summary>
    /// Another living character of the party named by <paramref name="target"/> (full name or first name): what a spell or an
    /// item does to them changes their sheet (a companion healing the character, the character healing a companion).
    /// </summary>
    private Srd521PlayerCharacter? PartyMember(string? target) => Group.Other(this, target);

    /// <summary>Whether the character has other living members with them.</summary>
    private bool HasCompanions => Group.Members.Skip(1).Any();

    /// <summary>
    /// The living members of the party: the character first, then the others (for a companion: the hero, then the other
    /// companions). Only the character without companions.
    /// </summary>
    private IEnumerable<Srd521PlayerCharacter> PartyMembers => Group.MembersFrom(this);

    /// <summary>Regains up to <paramref name="amount"/> Hit Points (an Unconscious character wakes up); returns how many.</summary>
    private int ReceiveHealing(int amount)
    {
        if (Sheet.CannotRegainHitPoints)
            return 0;
        int healed = Math.Clamp(amount, 0, Stats().MaxHitPoints - Sheet.CurrentHitPoints);
        Sheet = Sheet with { CurrentHitPoints = Sheet.CurrentHitPoints + healed };
        if (Sheet.CurrentHitPoints > 0 && Sheet.ActiveConditions.Contains(Conditions.Condition.Unconscious))
            Sheet = Sheet with { ActiveConditions = Sheet.ActiveConditions.Where(c => c != Conditions.Condition.Unconscious).ToList() };
        return healed;
    }

    /// <summary>"→ Mira +6 PV (8/10)."</summary>
    private static LocalizedText HealedText(Srd521PlayerCharacter who, int healed) => who.Sheet.CannotRegainHitPoints
        ? LocalizedText.Create(l => l.Pick($" → {who.Name} ne peut pas récupérer de points de vie ({Curses.Name(Curses.MummyRot)[l]}).",
            $" → {who.Name} can’t regain Hit Points ({Curses.Name(Curses.MummyRot)[l]})."))
        : LocalizedText.Create(l => l.Pick(
        $" → {who.Name} +{healed} PV ({who.Sheet.CurrentHitPoints}/{who.Stats().MaxHitPoints}).", $" → {who.Name} +{healed} HP ({who.Sheet.CurrentHitPoints}/{who.Stats().MaxHitPoints})."));

    public LocalizedText Summary
    {
        get
        {
            var stats = Stats();
            return LocalizedText.Create(l => l.Pick(
                $"{stats.Species.Name[l]}, {stats.ClassLabel[l]} niveau {Sheet.Level}, PV {Sheet.CurrentHitPoints}/{stats.MaxHitPoints}",
                $"{stats.Species.Name[l]}, level {Sheet.Level} {stats.ClassLabel[l]}, HP {Sheet.CurrentHitPoints}/{stats.MaxHitPoints}")
                + (Sheet.Dead ? l.Pick(", mort", ", dead") : ""));
        }
    }

    public LocalizedText Portrait
    {
        get
        {
            var stats = Stats();
            var description = Pregenerated.Description(Sheet.Id);
            return LocalizedText.Create(l => l.Pick(
                $"{stats.Species.Name[l]}, {stats.ClassLabel[l]} niveau {Sheet.Level}",
                $"{stats.Species.Name[l]}, level {Sheet.Level} {stats.ClassLabel[l]}") + (description is null ? "" : $". {description[l]}"));
        }
    }

    /// <summary>"Mira" for the character's own things, "Lampe (Mira)" for another member's.</summary>
    private string OwnedLabel(Srd521PlayerCharacter member, string name) => member == this ? name : $"{name} ({member.Name})";

    /// <summary>"Mira — Humaine, Clerc niveau 1, PV 10/10, CA 18. Équipé : … Sac : … Sorts … Dés de vie …"</summary>
    internal string CompanionLine(Language l)
    {
        var stats = Stats();
        var worn = Sheet.Inventory.Where(e => e.Equipped).Select(e => ItemLabel(e, l))
            .Concat(Sheet.StoryItems.Where(i => i.Equipped).Select(i => Quantity(i.Name, i.Quantity))).ToList();
        var carried = Sheet.Inventory.Where(e => !e.Equipped).Select(e => ItemLabel(e, l))
            .Concat(Sheet.StoryItems.Where(i => !i.Equipped).Select(i => Quantity(i.Name, i.Quantity))).ToList();
        var parts = new List<string>
        {
            $"{Sheet.Name}{(PronounsText.Label(Sheet.Pronouns) is { } pronouns ? $" ({pronouns[l]})" : "")} — {Summary[l]}" + l.Pick(", CA ", ", AC ") + stats.ArmorClass.Total
                + (stats.Darkvision > 0 ? l.Pick(", Vision dans le noir ", ", Darkvision ") + RulesText.Distance(stats.Darkvision, l) : ""),
            l.Pick("Équipé : ", "Equipped: ") + (worn.Count == 0 ? l.Pick("rien", "nothing") : string.Join(", ", worn)),
            l.Pick("Sac : ", "Pack: ") + (carried.Count == 0 ? l.Pick("rien", "nothing") : string.Join(", ", carried)),
        };
        if (Sheet.Ground.Count > 0)
            parts.Add(l.Pick("Posé au sol ici : ", "Set down here: ") + string.Join(", ", Sheet.Ground.Select(e => GroundLabel(e, l))));
        var conditions = Sheet.ActiveConditions.Select(c => RulesText.Name(c)[l]).ToList();
        if (conditions.Count > 0)
            parts.Add(l.Pick("États : ", "Conditions: ") + string.Join(", ", conditions));
        if (stats.Spells.Count > 0)
            parts.Add(SpellsLine(stats, l).TrimEnd('.'));
        parts.Add(l.Pick("Dés de vie ", "Hit Point Dice ") + $"{stats.RemainingHitDice}/{stats.MaxHitDice}"
            + string.Concat(stats.LimitedUses.Select(f => $", {f.Name[l]} {stats.RemainingUses(f)}/{f.Maximum}")));
        return string.Join(". ", parts) + ".";
    }

    internal static LocalizedText Join(LocalizedText first, LocalizedText then) =>
        then[Language.French].Length == 0 ? first : LocalizedText.Create(l => first[l] + then[l]);

    /// <summary>A Long Rest for this character alone; returns what it gave.</summary>
    internal LocalizedText LongRest()
    {
        var result = Rests.LongRest(Stats());
        Sheet = result.Sheet;
        return RestText(RestKind.Long, result);
    }

    /// <summary>
    /// The sheet of a party character once a fight is over: effects lasting about a minute end (spells, a coated weapon), and
    /// so do the fight's conditions — standing up, the grapple or the effect over —; those on the clock
    /// (<see cref="CharacterSheet.Lasting"/>: inflicted outside fights, or by a monster's action that outlasts the fight) remain. A character at 0 HP
    /// who survived (Stable, or still dying while the party won: tended by it) regains 1 HP after 1d4 hours.
    /// </summary>
    /// <param name="heldTheField">The party stayed where the fight took place (not fled, not beaten): what was shot or thrown is picked up.</param>
    internal static CharacterSheet AfterFight(CharacterSheet sheet, bool dead, bool heldTheField = true)
    {
        sheet = Ammunition.Recover(sheet, Content.ContentLoader.LoadSrd(), heldTheField && !dead).Sheet;
        sheet = Consumables.AfterFight(Magic.Spellcasting.EndShortEffects(sheet, afterFight: true));
        sheet = (sheet with { ActiveConditions = sheet.ActiveConditions.Where(sheet.Lasting).ToList(), Raging = false }).WithoutStaleEffects();
        if (dead)
            return sheet with { Dead = true };
        return sheet.CurrentHitPoints == 0 ? sheet with { CurrentHitPoints = 1 } : sheet;
    }
}
