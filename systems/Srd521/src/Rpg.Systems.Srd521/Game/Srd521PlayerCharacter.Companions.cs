using System.Text;
using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// Companions of an SRD character (<see cref="PartyMember"/>): other SRD characters who fight at their side (played by
/// <see cref="CompanionTactics"/>) and rest with them. They share the character's Experience Points
/// (<see cref="ShareExperience"/>) and make the choices of their new levels by themselves.
/// </summary>
public sealed partial class Srd521PlayerCharacter
{
    private IReadOnlyList<(PartyMember Companion, Srd521PlayerCharacter Character)> _companions = [];

    /// <summary>The followers of the party (NPCs following the hero, <see cref="Follower"/>), set by <see cref="Srd521Party"/>.</summary>
    internal IReadOnlyList<Follower> Followers { get; private set; } = [];

    /// <summary>
    /// Links the members of <paramref name="party"/> (the hero being this character): each knows the others
    /// (<see cref="PartyMembers"/>), and the hero knows the companions and the followers. Called by <see cref="Srd521Party"/>.
    /// </summary>
    internal void JoinParty(Party party)
    {
        _companions = party.Companions.Where(c => !c.Character.IsDead).Select(c => (c, c.Character as Srd521PlayerCharacter
            ?? throw new ArgumentException($"Companion {c.Id} is not an SRD 5.2.1 character.", nameof(party)))).ToList();
        Followers = party.Followers;
        IReadOnlyList<Srd521PlayerCharacter> members = [this, .. _companions.Select(c => c.Character)];
        foreach (var member in members)
        {
            member._party = members;
            member.Followers = party.Followers;
        }
        DropOrphanedSpells();
    }

    /// <summary>Spells received from a member who no longer keeps them up end (<see cref="Magic.Spellcasting.DropOrphanedSpells"/>).</summary>
    internal void DropOrphanedSpells()
    {
        IReadOnlyList<Srd521PlayerCharacter> members = _party.Count == 0 ? [this] : _party;
        var sheets = members.GroupBy(m => m.Name).ToDictionary(g => g.Key, g => g.First().Sheet);
        foreach (var member in members)
            member.Sheet = Magic.Spellcasting.DropOrphanedSpells(member.Sheet, sheets, catalog);
    }

    /// <summary>The character and their companions (set on each of them by <see cref="JoinParty"/>); empty without companions.</summary>
    private IReadOnlyList<Srd521PlayerCharacter> _party = [];

    /// <summary>
    /// Another living character of the party named by <paramref name="target"/> (full name or first name): what a spell or an
    /// item does to them changes their sheet (a companion healing the character, the character healing a companion).
    /// </summary>
    private Srd521PlayerCharacter? PartyMember(string? target) => target is null ? null
        : _party.FirstOrDefault(p => p != this && !p.Sheet.Dead && (SameName(target, p.Name) || SameName(target, p.Name.Split(' ')[0])));

    /// <summary>Regains up to <paramref name="amount"/> Hit Points (an Unconscious character wakes up); returns how many.</summary>
    private int ReceiveHealing(int amount)
    {
        int healed = Math.Clamp(amount, 0, Stats().MaxHitPoints - Sheet.CurrentHitPoints);
        Sheet = Sheet with { CurrentHitPoints = Sheet.CurrentHitPoints + healed };
        if (Sheet.CurrentHitPoints > 0 && Sheet.ActiveConditions.Contains(Conditions.Condition.Unconscious))
            Sheet = Sheet with { ActiveConditions = Sheet.ActiveConditions.Where(c => c != Conditions.Condition.Unconscious).ToList() };
        return healed;
    }

    /// <summary>"→ Mira +6 PV (8/10)."</summary>
    private static LocalizedText HealedText(Srd521PlayerCharacter who, int healed) => LocalizedText.Create(l => l.Pick(
        $" → {who.Name} +{healed} PV ({who.Sheet.CurrentHitPoints}/{who.Stats().MaxHitPoints}).", $" → {who.Name} +{healed} HP ({who.Sheet.CurrentHitPoints}/{who.Stats().MaxHitPoints})."));

    /// <summary>
    /// The living companions with fewer Experience Points than the character catch up with them (what the party earns, each
    /// member earns): they gain the levels that go with them, their choices made by <see cref="Builds.Complete"/> (the player
    /// only chooses for the hero). Returns what changed ("Mira : niveau 3"), empty when no level was gained.
    /// </summary>
    internal LocalizedText ShareExperience()
    {
        var notes = new List<LocalizedText>();
        foreach (var (_, companion) in LivingCompanions)
        {
            var sheet = companion.Sheet;
            if (sheet.Experience >= Sheet.Experience)
                continue;
            var (raised, levelUp) = Advancement.Apply(sheet with { Experience = Sheet.Experience }, catalog);
            if (levelUp is not null)
            {
                try
                {
                    raised = Builds.Complete(raised, catalog);
                }
                catch (Exception ex) when (ex is InvalidOperationException or LocalizedException)
                {
                    // No automatic choice found for that level: the companion keeps their level (and their Experience Points).
                    continue;
                }
                notes.Add(LocalizedText.Create(l => l.Pick($"{raised.Name} : niveau {raised.Level}", $"{raised.Name}: level {raised.Level}")));
            }
            companion.Sheet = raised;
        }
        return notes.Count == 0 ? LocalizedText.Empty
            : LocalizedText.Create(l => l.Pick("Compagnons — ", "Companions — ") + string.Join(", ", notes.Select(n => n[l])) + ".");
    }

    /// <summary>The living companions, in order.</summary>
    internal IEnumerable<(PartyMember Companion, Srd521PlayerCharacter Character)> LivingCompanions => _companions.Where(c => !c.Character.Sheet.Dead);

    /// <summary>The companion of id <paramref name="id"/> in the game, or null.</summary>
    internal Srd521PlayerCharacter? CompanionCharacter(string id) => _companions.FirstOrDefault(c => c.Companion.Id == id).Character;

    /// <summary>
    /// The followers as they join a fight: those with a creature of the catalog fight at the party's side (allies), the others
    /// only bring the light they hold (<see cref="Fight.Bystanders"/>).
    /// </summary>
    private IReadOnlyList<FightAlly> FightAllies => [.. Followers.Select(f => new FightAlly(f.Name,
        f.Creature is { } creature && catalog.Monsters.ContainsKey(creature) ? creature : null,
        f.Npc.Light is { } light && Consumables.FindInCatalog(catalog, light) is Definitions.GearDefinition { Light: not null } item ? item.Id : null))];

    /// <summary>The followers who fight (a creature of the catalog): their XP, for the party's encounter budget.</summary>
    private int FightingFollowersXp => Followers.Where(f => f.Creature is { } c && catalog.Monsters.ContainsKey(c)).Sum(f => catalog.Monsters[f.Creature!].Experience);

    /// <summary>The living companions as they join a fight.</summary>
    private IReadOnlyList<FightCompanion> FightCompanions => LivingCompanions
        .Select(c => new FightCompanion(c.Companion.Id, c.Character.Sheet, c.Companion.Tactics is { } tactics ? CompanionTactics.Parse(tactics) : CompanionTactics.Default))
        .ToList();

    public LocalizedText Summary
    {
        get
        {
            var stats = Stats();
            return LocalizedText.Create(l => l.Pick(
                $"{stats.Species.Name[l]}, {stats.Class.Name[l]} niveau {Sheet.Level}, PV {Sheet.CurrentHitPoints}/{stats.MaxHitPoints}",
                $"{stats.Species.Name[l]}, level {Sheet.Level} {stats.Class.Name[l]}, HP {Sheet.CurrentHitPoints}/{stats.MaxHitPoints}")
                + (Sheet.Dead ? l.Pick(", mort", ", dead") : ""));
        }
    }

    /// <summary>
    /// The living members of the party: the character first, then the others (for a companion: the hero, then the other
    /// companions). Only the character without companions.
    /// </summary>
    private IEnumerable<Srd521PlayerCharacter> PartyMembers => [this, .. _party.Where(p => p != this && !p.Sheet.Dead)];

    /// <summary>"Mira" for the character's own things, "Lampe (Mira)" for another member's.</summary>
    private string OwnedLabel(Srd521PlayerCharacter member, string name) => member == this ? name : $"{name} ({member.Name})";

    /// <summary>
    /// The SRD encounter budget of the living party (null for a level the table does not hold); followers who fight add half
    /// their XP to each threshold (the game's reading: an ally helps without counting as a member).
    /// </summary>
    private EncounterDifficulty? PartyBudget()
    {
        var levels = PartyMembers.Select(p => p.Sheet.Level).ToList();
        if (!levels.All(level => level is >= 1 and <= 20))
            return null;
        var budget = EncounterDifficulty.Evaluate(levels, []);
        int bonus = FightingFollowersXp / 2;
        return bonus == 0 ? budget : budget with { Low = budget.Low + bonus, Moderate = budget.Moderate + bonus, High = budget.High + bonus };
    }

    /// <summary>"Thorin, niveau 3" alone, "le groupe (Thorin niveau 3, Mira niveau 2)" with companions.</summary>
    private string PartyLabel(Language l)
    {
        var members = PartyMembers.ToList();
        return members.Count == 1
            ? l.Pick($"{Sheet.Name}, niveau {Sheet.Level}", $"{Sheet.Name}, level {Sheet.Level}")
            : l.Pick("le groupe (", "the party (") + string.Join(", ", members.Select(m => l.Pick($"{m.Name} niveau {m.Sheet.Level}", $"{m.Name} level {m.Sheet.Level}"))) + ")";
    }

    /// <summary>
    /// For the GM, at the end of the character's sheet: each living companion's useful sheet (what they hold, carry and can
    /// cast), and the party's encounter budget — the GM only knew their class and Hit Points.
    /// </summary>
    internal string? CompanionSheets(Language l)
    {
        var companions = LivingCompanions.Select(c => c.Character).ToList();
        if (companions.Count == 0)
            return null;
        var sb = new StringBuilder();
        sb.Append(l.Pick($"Compagnons (« {GmAction.ActorParameter} » = celui qui agit) :", $"Companions (\"{GmAction.ActorParameter}\" = who acts):"));
        foreach (var companion in companions)
            sb.AppendLine().Append("- ").Append(companion.CompanionLine(l));
        if (PartyBudget() is { } budget)
            sb.AppendLine().Append(l.Pick(
                $"Équilibre pour le groupe : {budget.Low} (facile) à {budget.High} PX (difficile) de monstres ; au-delà, un combat improvisé est refusé.",
                $"Balance for the party: {budget.Low} (easy) to {budget.High} XP (hard) of monsters; beyond that, an improvised fight is refused."));
        return sb.ToString();
    }

    /// <summary>"Mira — Humaine, Clerc niveau 1, PV 10/10, CA 18. Équipé : … Sac : … Sorts … Dés de vie …"</summary>
    private string CompanionLine(Language l)
    {
        var stats = Stats();
        var worn = Sheet.Inventory.Where(e => e.Equipped).Select(e => ItemLabel(e, l))
            .Concat(Sheet.StoryItems.Where(i => i.Equipped).Select(i => Quantity(i.Name, i.Quantity))).ToList();
        var carried = Sheet.Inventory.Where(e => !e.Equipped).Select(e => ItemLabel(e, l))
            .Concat(Sheet.StoryItems.Where(i => !i.Equipped).Select(i => Quantity(i.Name, i.Quantity))).ToList();
        var parts = new List<string>
        {
            $"{Sheet.Name} — {Summary[l]}" + l.Pick(", CA ", ", AC ") + stats.ArmorClass.Total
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

    /// <summary>Whether a living companion would spend Hit Point Dice on a Short Rest (the rest is then rolled).</summary>
    private bool CompanionsNeedHitDice => LivingCompanions.Any(c => c.Character.Stats() is var s && s.RemainingHitDice > 0 && c.Character.Sheet.CurrentHitPoints < s.MaxHitPoints);

    /// <summary>
    /// The companions rest along with the character (<paramref name="random"/>: the dice of a Short Rest's Hit Point Dice;
    /// null when none is to be spent). Returns what it gave them, one line each.
    /// </summary>
    private LocalizedText CompanionsRest(RestKind kind, IRandomSource? random)
    {
        var lines = new List<LocalizedText>();
        foreach (var (_, companion) in LivingCompanions)
        {
            if (Rests.CannotRest(companion.Sheet, kind) is not null)
                continue;
            var result = kind == RestKind.Long ? Rests.LongRest(companion.Stats()) : Rests.ShortRest(companion.Stats(), random ?? NoDice.Instance);
            companion.Sheet = result.Sheet;
            var stats = companion.Stats();
            lines.Add(LocalizedText.Create(l => l.Pick($"{companion.Name} : PV {companion.Sheet.CurrentHitPoints}/{stats.MaxHitPoints}",
                $"{companion.Name}: HP {companion.Sheet.CurrentHitPoints}/{stats.MaxHitPoints}")));
        }
        return lines.Count == 0 ? LocalizedText.Empty
            : LocalizedText.Create(l => "\n" + l.Pick("Compagnons : ", "Companions: ") + string.Join(", ", lines.Select(x => x[l])) + ".");
    }

    private static LocalizedText Join(LocalizedText first, LocalizedText then) =>
        then[Language.French].Length == 0 ? first : LocalizedText.Create(l => first[l] + then[l]);

    /// <summary>
    /// The sheet of a party character once a fight is over: effects lasting about a minute end (spells, a coated weapon), and
    /// so do the fight's conditions — standing up, the grapple or the effect over: every effect the fight models lasts a minute
    /// at most —; those inflicted outside fights (<see cref="CharacterSheet.Lasting"/>) remain. A character at 0 HP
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

    /// <summary>The companions' sheets follow the fight; when it is over, its consequences stay (death, stabilized, effects ended).</summary>
    internal void UpdateCompanions(Fight fight)
    {
        foreach (var combatant in fight.Companions)
        {
            if (Fight.CompanionId(combatant) is not { } id || CompanionCharacter(id) is not { } companion)
                continue;
            var sheet = fight.ResultingSheetOf(combatant);
            if (!fight.IsOver)
            {
                companion.Update(sheet, fight);
                continue;
            }
            companion.Update(AfterFight(sheet, combatant.Dead, fight.Outcome == CombatOutcome.Victory));
        }
    }
}
