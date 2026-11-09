using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// Companions of an SRD character (<see cref="Companion"/>): other SRD characters who fight at their side (played by
/// <see cref="CompanionTactics"/>) and rest with them. They gain no experience yet.
/// </summary>
public sealed partial class Srd521PlayerCharacter
{
    private IReadOnlyList<(Companion Companion, Srd521PlayerCharacter Character)> _companions = [];

    public void JoinCompanions(IReadOnlyList<Companion> companions)
    {
        _companions = companions.Select(c => (c, c.Character as Srd521PlayerCharacter
            ?? throw new ArgumentException($"Companion {c.Id} is not an SRD 5.2.1 character.", nameof(companions)))).ToList();
        IReadOnlyList<Srd521PlayerCharacter> party = [this, .. _companions.Select(c => c.Character)];
        foreach (var member in party)
            member._party = party;
    }

    /// <summary>The character and their companions (set on each of them by <see cref="JoinCompanions"/>); empty without companions.</summary>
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

    /// <summary>The living companions, in order.</summary>
    internal IEnumerable<(Companion Companion, Srd521PlayerCharacter Character)> LivingCompanions => _companions.Where(c => !c.Character.Sheet.Dead);

    /// <summary>The companion of id <paramref name="id"/> in the game, or null.</summary>
    internal Srd521PlayerCharacter? CompanionCharacter(string id) => _companions.FirstOrDefault(c => c.Companion.Id == id).Character;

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
            sheet = Consumables.AfterFight(Magic.Spellcasting.EndShortEffects(sheet, afterFight: true));
            if (combatant.Dead)
                sheet = sheet with { Dead = true };
            else if (combatant.HitPoints == 0)
                // Stable (or still dying when the fight ends: tended by the party): 1 HP after 1d4 hours.
                sheet = sheet with
                {
                    CurrentHitPoints = 1,
                    ActiveConditions = sheet.ActiveConditions.Where(c => c is not (Conditions.Condition.Unconscious or Conditions.Condition.Prone)).ToList(),
                };
            companion.Update(sheet);
        }
    }
}
