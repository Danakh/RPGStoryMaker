using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Cleric and Druid features of levels 16 to 20 in fights: Supreme Healing (Life Domain, level 17 — the heal dice of a
/// spell or Channel Divinity use their maximum instead of being rolled, read by <c>FightSpells.cs</c> and Divine Spark's
/// registry ability), Beast Spells (Druid level 18 — lifts the "no spells in Wild Shape" restriction in
/// <c>FightSpells.cs</c>'s <c>PrepareCast</c>), Evergreen Wild Shape (Archdruid, level 20 — a free Wild Shape use at the
/// start of a fight with none left, applied when Initiative is rolled) and Nature Magician (Archdruid, level 20 — converts
/// Wild Shape uses into one spell slot, no action required; left out of the automatic turn, a strategic trade-off for the
/// player alone).
/// <para>
/// Greater Divine Intervention (Cleric level 20, "Intervention divine suprême") is purely narrated: it only adds Wish as an
/// option of the unchanged Divine Intervention feature (already in the registry, capped at Cleric spells of level 5 or
/// lower) with a 2d4-Long-Rest cooldown instead of one. The engine has no multi-Long-Rest cooldown mechanism, and Wish's
/// "reshape reality" use already requires the GM's narration (<see cref="FightLevel9Spells.AlterReality"/>) like a plain
/// "cast wish" — adding a second, free-casting path for it through Divine Intervention would duplicate that narrated flow
/// rather than reuse it.
/// </para>
/// </summary>
public sealed partial class Fight
{
    // ───────────── Supreme Healing (Life Domain, level 17) ─────────────

    /// <summary>
    /// The total of a healing dice expression, and its displayed breakdown: the expression's maximum with Supreme Healing
    /// (no roll), else rolled normally.
    /// </summary>
    internal (int Total, string Display) HealRoll(DiceExpression dice)
    {
        if (Stats().SupremeHealingSource is not null)
            return (dice.Maximum, "(max)");
        var roll = new DiceRoller(_random).Roll(dice);
        return (roll.Total, $"[{string.Join(", ", roll.Terms.SelectMany(t => t.Dice).Select(d => d.Value))}]");
    }

    // ───────────── Evergreen Wild Shape (Archdruid, level 20) ─────────────

    /// <summary>Evergreen Wild Shape: at the start of a fight, a party character with no Wild Shape use left regains one.</summary>
    internal void ApplyEvergreenWildShape(Combatant member) => As(member, () =>
    {
        var stats = Stats();
        if (stats.EvergreenWildShapeSource is not { } source || stats.WildShape is not { } feature || stats.RemainingUses(feature) > 0)
            return;
        ActorSheet = ActorSheet.WithExpendedUse(feature.Id, -1);
        Say(LocalizedText.Create(l => l.Pick($"  {member.Name[l]} — {source[l]} : une utilisation de Forme sauvage regagnée.",
            $"  {member.Name[l]} — {source[l]}: a Wild Shape use regained.")));
    });

    // ───────────── Nature Magician (Archdruid, level 20) ─────────────

    /// <summary>Null when Nature Magician can convert <paramref name="option"/> (a number of Wild Shape uses) into a spell slot now.</summary>
    public LocalizedText? CanNatureMagician(string? option) => Try(() => PrepareNatureMagician(option));

    private (LimitedUse Feature, int Uses, int Level) PrepareNatureMagician(string? option)
    {
        EnsureCanAct();
        var pc = Current;
        var stats = Stats();
        if (!pc.IsPlayer || stats.NatureMagician is not { } feature)
            throw new LocalizedException("Aptitude Mage de dame Nature absente.", "No Nature Magician feature.");
        if (stats.RemainingUses(feature) == 0)
            throw new LocalizedException("Mage de dame Nature déjà utilisé (Repos long nécessaire).", "Nature Magician already used (Long Rest needed).");
        if (!int.TryParse(option, out int uses) || uses < 1)
            throw new LocalizedException("Choisissez un nombre d’utilisations de Forme sauvage à convertir.", "Choose a number of Wild Shape uses to convert.");
        if (stats.WildShape is not { } wildShape || stats.RemainingUses(wildShape) < uses)
            throw new LocalizedException("Pas assez d’utilisations de Forme sauvage (aucune dépensée dans ce calcul).", "Not enough Wild Shape uses left.");
        int level = uses * 2;
        if (level > stats.SpellSlots.Count)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Un emplacement du niveau {level} n’existe pas.", $"A level {level} spell slot does not exist.")));
        return (feature, uses, level);
    }

    /// <summary>
    /// Nature Magician (no action required, once per Long Rest): converts <paramref name="option"/> uses of Wild Shape
    /// into one spell slot of twice that many levels (two uses → a level 4 slot, for example).
    /// </summary>
    public void NatureMagician(string? option)
    {
        var (feature, uses, level) = PrepareNatureMagician(option);
        var pc = Current;
        ActorSheet = ActorSheet.WithExpendedUse(Stats().WildShape!.Id, uses).WithExpendedUse(CharacterStats.SpellSlotId(level), -1).WithExpendedUse(feature.Id);
        Say(LocalizedText.Create(l => l.Pick(
            $"{pc.Name[l]} — {feature.Name[l]} : {uses} utilisation(s) de Forme sauvage → un emplacement de sort du niveau {level}.",
            $"{pc.Name[l]} — {feature.Name[l]}: {uses} Wild Shape use(s) → one level {level} spell slot.")));
    }
}
