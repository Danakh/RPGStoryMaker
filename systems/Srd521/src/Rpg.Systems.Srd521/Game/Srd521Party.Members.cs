using System.Text;
using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// The members together: Experience Points shared, rests taken together, the companions and followers as they join a fight
/// and what the fight leaves them, the party's encounter budget, and the companions' sheets for the GM.
/// </summary>
public sealed partial class Srd521Party
{
    /// <summary>
    /// The living companions with fewer Experience Points than the hero catch up with them (what the party earns, each member
    /// earns): they gain the levels that go with them, their choices made by <see cref="Builds.Complete"/> (the player only
    /// chooses for the hero). Returns what changed ("Mira : niveau 3"), empty when no level was gained.
    /// </summary>
    internal LocalizedText ShareExperience()
    {
        var notes = new List<LocalizedText>();
        foreach (var (_, companion) in LivingCompanions)
        {
            var sheet = companion.Sheet;
            if (sheet.Experience >= Hero.Sheet.Experience)
                continue;
            var (raised, levelUp) = Advancement.Apply(sheet with { Experience = Hero.Sheet.Experience }, companion.Catalog);
            if (levelUp is not null)
            {
                try
                {
                    raised = Builds.Complete(raised, companion.Catalog);
                }
                catch (Exception ex) when (ex is InvalidOperationException or LocalizedException)
                {
                    // No automatic choice found for that level: the companion keeps their level (and their Experience Points).
                    continue;
                }
                notes.Add(LocalizedText.Create(l => l.Pick($"{raised.Name} : niveau {raised.Level}", $"{raised.Name}: level {raised.Level}")));
            }
            // A companion's level-up replacement is not offered (the player chooses for the hero only).
            companion.Sheet = raised with { LevelUpReplacementReady = false };
        }
        return notes.Count == 0 ? LocalizedText.Empty
            : LocalizedText.Create(l => l.Pick("Compagnons — ", "Companions — ") + string.Join(", ", notes.Select(n => n[l])) + ".");
    }

    /// <summary>Whether a living companion would spend Hit Point Dice on a Short Rest (the rest is then rolled).</summary>
    internal bool CompanionsNeedHitDice => LivingCompanions.Any(c => c.Character.Stats() is var s && s.RemainingHitDice > 0 && c.Character.Sheet.CurrentHitPoints < s.MaxHitPoints);

    /// <summary>
    /// The companions rest along with the hero (<paramref name="random"/>: the dice of a Short Rest's Hit Point Dice; null when
    /// none is to be spent). Returns what it gave them, one line each.
    /// </summary>
    internal LocalizedText Rest(RestKind kind, IRandomSource? random)
    {
        var lines = new List<LocalizedText>();
        foreach (var (_, companion) in LivingCompanions)
        {
            if (Rests.CannotRest(companion.Sheet, kind) is not null)
                continue;
            var result = kind == RestKind.Long ? Rests.LongRest(companion.Stats()) : Rests.ShortRest(companion.Stats(), random ?? Srd521PlayerCharacter.NoDice.Instance);
            companion.Sheet = result.Sheet;
            var stats = companion.Stats();
            lines.Add(LocalizedText.Create(l => l.Pick($"{companion.Name} : PV {companion.Sheet.CurrentHitPoints}/{stats.MaxHitPoints}",
                $"{companion.Name}: HP {companion.Sheet.CurrentHitPoints}/{stats.MaxHitPoints}")));
        }
        return lines.Count == 0 ? LocalizedText.Empty
            : LocalizedText.Create(l => "\n" + l.Pick("Compagnons : ", "Companions: ") + string.Join(", ", lines.Select(x => x[l])) + ".");
    }

    /// <summary>
    /// The followers as they join a fight: those with a creature of the catalog fight at the party's side (allies), the others
    /// only bring the light they hold (<see cref="Fight.Bystanders"/>).
    /// </summary>
    internal IReadOnlyList<FightAlly> FightAllies => [.. Followers.Select(f => new FightAlly(f.Name,
        f.Creature is { } creature && Hero.Catalog.Monsters.ContainsKey(creature) ? creature : null,
        f.Npc.Light is { } light && Consumables.FindInCatalog(Hero.Catalog, light) is Definitions.GearDefinition { Light: not null } item ? item.Id : null,
        f.Npc.SourceId is { } source && source.StartsWith(SummonPrefix, StringComparison.Ordinal) ? source[SummonPrefix.Length..] : null))];

    /// <summary>The <see cref="Rpg.Game.World.Npc.SourceId"/> of a summoned follower: this prefix, then the summon's key.</summary>
    private const string SummonPrefix = "summon:";

    /// <summary>The followers who fight (a creature of the catalog): their XP, for the party's encounter budget.</summary>
    private int FightingFollowersXp => Followers.Where(f => f.Creature is { } c && Hero.Catalog.Monsters.ContainsKey(c)).Sum(f => Hero.Catalog.Monsters[f.Creature!].Experience);

    /// <summary>The living companions as they join a fight.</summary>
    internal IReadOnlyList<FightCompanion> FightCompanions => LivingCompanions
        .Select(c => new FightCompanion(c.Member.Id, c.Character.Sheet, c.Member.Tactics is { } tactics ? CompanionTactics.Parse(tactics) : CompanionTactics.Default))
        .ToList();

    /// <summary>The companions' sheets follow the fight; when it is over, its consequences stay (death, stabilized, effects ended).</summary>
    internal void UpdateCompanions(Fight fight)
    {
        foreach (var combatant in fight.Companions)
        {
            if (Fight.CompanionId(combatant) is not { } id || Companion(id) is not { } companion)
                continue;
            var sheet = fight.ResultingSheetOf(combatant);
            if (!fight.IsOver)
            {
                companion.Update(sheet, fight);
                continue;
            }
            companion.Update(Srd521PlayerCharacter.AfterFight(sheet, combatant.Dead, fight.Outcome == CombatOutcome.Victory));
        }
    }

    /// <summary>
    /// The SRD encounter budget of the living party (null for a level the table does not hold); followers who fight add half
    /// their XP to each threshold (the game's reading: an ally helps without counting as a member).
    /// </summary>
    internal EncounterDifficulty? Budget()
    {
        var levels = Members.Select(p => p.Sheet.Level).ToList();
        if (!levels.All(level => level is >= 1 and <= 20))
            return null;
        var budget = EncounterDifficulty.Evaluate(levels, []);
        int bonus = FightingFollowersXp / 2;
        return bonus == 0 ? budget : budget with { Low = budget.Low + bonus, Moderate = budget.Moderate + bonus, High = budget.High + bonus };
    }

    /// <summary>
    /// How hard <paramref name="adventure"/> is for the living party: its planned fight of the most XP against the party's
    /// budget (<see cref="Budget"/>: Low, Moderate, High, beyond). An adventure without planned fights is easy.
    /// </summary>
    public Challenge? ChallengeOf(Rpg.Game.Adventures.Adventure adventure)
    {
        if (Budget() is not { } budget)
            return null;
        var catalog = Hero.Catalog;
        int hardest = adventure.Scenes.SelectMany(s => s.Encounters)
            .Select(e => e.Foes.Sum(f => (catalog.Monsters.GetValueOrDefault(f.Creature) ?? Encounters.FindMonster(catalog, f.Creature))?.Experience * f.Count ?? 0))
            .DefaultIfEmpty(0).Max();
        return (budget with { TotalExperience = hardest }).Level switch
        {
            EncounterDifficultyLevel.Low => Challenge.Low,
            EncounterDifficultyLevel.Moderate => Challenge.Moderate,
            EncounterDifficultyLevel.High => Challenge.High,
            _ => Challenge.Deadly,
        };
    }

    /// <summary>"Thorin, niveau 3" alone, "le groupe (Thorin niveau 3, Mira niveau 2)" with companions.</summary>
    internal string Label(Language l)
    {
        var members = Members.ToList();
        return members.Count == 1
            ? l.Pick($"{Hero.Sheet.Name}, niveau {Hero.Sheet.Level}", $"{Hero.Sheet.Name}, level {Hero.Sheet.Level}")
            : l.Pick("le groupe (", "the party (") + string.Join(", ", members.Select(m => l.Pick($"{m.Name} niveau {m.Sheet.Level}", $"{m.Name} level {m.Sheet.Level}"))) + ")";
    }

    /// <summary>
    /// For the GM, at the end of the hero's sheet: each living companion's useful sheet (what they hold, carry and can cast),
    /// and the party's encounter budget — the GM only knew their class and Hit Points.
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
        if (Budget() is { } budget)
            sb.AppendLine().Append(l.Pick(
                $"Équilibre pour le groupe : {budget.Low} (facile) à {budget.High} PX (difficile) de monstres ; au-delà, un combat improvisé est refusé.",
                $"Balance for the party: {budget.Low} (easy) to {budget.High} XP (hard) of monsters; beyond that, an improvised fight is refused."));
        return sb.ToString();
    }
}
