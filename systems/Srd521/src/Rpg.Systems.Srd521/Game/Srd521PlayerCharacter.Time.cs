using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// Game time on an SRD character's sheet: timed effects counted down (spells by their duration, consumables'
/// effects, conditions inflicted outside fights, light sources burning), and what a journey asks of one member (finding the
/// way, the fatigue of a forced march, the mount ridden); the party's journey is <see cref="Srd521Party"/>'s.
/// </summary>
public sealed partial class Srd521PlayerCharacter
{
    /// <summary>
    /// Counts <paramref name="minutes"/> down on this character's clock (<see cref="CharacterSheet.Effects"/>) — half of them,
    /// when <paramref name="uncertain"/>, for the effects started since time last passed —; ends those that ran out and
    /// returns their names. A poison's save that falls due (every 24 hours, at midnight) is rolled with <paramref name="random"/>;
    /// without dice it waits on the clock.
    /// </summary>
    internal List<LocalizedText> CountDown(int minutes, bool uncertain, IRandomSource? random = null)
    {
        var due = new List<PoisonDue>();
        var (sheet, burnt) = LightSources.Burn(Sheet.WithoutStaleEffects(), catalog, minutes, uncertain);
        _clockNotes.AddRange(burnt);
        bool hadAid = sheet.ActiveSpells.Contains("aid");
        var ended = new List<LocalizedText>();
        var left = new List<TimedEffect>();
        foreach (var effect in sheet.Effects)
        {
            // Light sources burn only while lit: counted above.
            if (effect.Subject(TimedEffect.LightPrefix) is not null)
            {
                left.Add(effect);
                continue;
            }
            int passed = uncertain && effect.Started ? minutes / 2 : minutes;
            if (effect.Subject(TimedEffect.CursePrefix) == Curses.MummyRot && effect.Minutes is { } untilDecrease)
            {
                int left24 = untilDecrease - passed, decreases = 0;
                for (; left24 <= 0; left24 += Curses.MummyRotMinutes)
                    decreases++;
                left.Add(effect with { Minutes = left24, Started = false });
                if (decreases > 0)
                    sheet = Rot(sheet, decreases * Curses.MummyRotDecrease);
                continue;
            }
            // Pale Tincture: a save every 24 hours while Poisoned (as many as went by).
            if (effect.Subject(TimedEffect.PoisonPrefix) is { } daily && Poisons.Find(catalog, daily) is { Use.Repeat: PoisonRepeat.Day } && effect.Minutes is { } untilSave)
            {
                int next = untilSave - passed, saves = 0;
                if (random is not null)
                    for (; next <= 0; next += GameTime.MinutesPerDay)
                        saves++;
                left.Add(effect with { Minutes = Math.Max(0, next), Started = false });
                if (saves > 0)
                    due.Add(new(daily, saves, Delayed: false));
                continue;
            }
            // Midnight Tears: the save at the stroke of midnight.
            if (effect.Subject(TimedEffect.DelayedPoisonPrefix) is { } delayed && effect.Minutes is { } untilMidnight)
            {
                if (untilMidnight > passed || random is null)
                    left.Add(effect with { Minutes = Math.Max(0, untilMidnight - passed), Started = false });
                else
                    due.Add(new(delayed, 1, Delayed: true));
                continue;
            }
            if (effect.Minutes is not { } remaining)
                left.Add(effect with { Started = false });
            else if (remaining > passed)
                left.Add(effect with { Minutes = remaining - passed, Started = false });
            else
            {
                ended.Add(EffectName(effect));
                sheet = EndOf(sheet, effect);
            }
        }
        Sheet = Poisons.Settle(sheet with { Effects = left });
        if (due.Count > 0)
            RollDuePoisons(due, random!);
        // Aid's Hit Points go with it.
        if (hadAid && !Sheet.ActiveSpells.Contains("aid"))
            Sheet = Sheet with { CurrentHitPoints = Math.Min(Sheet.CurrentHitPoints, Stats().MaxHitPoints) };
        return ended;
    }

    /// <summary>A mummy's curse lowers the Hit Point maximum by <paramref name="amount"/>; the character dies when it reaches 0.</summary>
    private CharacterSheet Rot(CharacterSheet sheet, int amount)
    {
        int before = CharacterEvaluator.Evaluate(sheet, catalog).Stats?.MaxHitPoints ?? 0;
        int maximum = Math.Max(0, before - amount);
        sheet = sheet with { HitPointMaximumReduction = sheet.HitPointMaximumReduction + (before - maximum), CurrentHitPoints = Math.Min(sheet.CurrentHitPoints, maximum) };
        var name = Curses.Name(Curses.MummyRot);
        _clockNotes.Add(LocalizedText.Create(l => l.Pick($"{sheet.Name} — {name[l]} : maximum de points de vie {before} → {maximum}.",
            $"{sheet.Name} — {name[l]}: Hit Point maximum {before} → {maximum}.")));
        if (maximum > 0 || sheet.Dead)
            return sheet;
        _clockNotes.Add(LocalizedText.Create(l => l.Pick($"{sheet.Name} meurt : son maximum de points de vie atteint 0.", $"{sheet.Name} dies: their Hit Point maximum reaches 0.")));
        return sheet with { Dead = true };
    }

    /// <summary>The sheet once what <paramref name="effect"/> is about is over (the spell ends, the condition goes, the torch is burnt).</summary>
    private CharacterSheet EndOf(CharacterSheet sheet, TimedEffect effect)
    {
        if (effect.Subject(TimedEffect.SpellPrefix) is { } spell)
            return sheet with
            {
                ActiveSpells = sheet.ActiveSpells.Where(id => id != spell).ToList(),
                ActiveSpellSlots = sheet.ActiveSpellSlots.Where(s => s.Key != spell).ToDictionary(),
            };
        if (effect.Subject(TimedEffect.ItemPrefix) is { } item)
            return sheet with { ItemEffects = sheet.ItemEffects.Where(e => e != item).ToList() };
        if (effect.Condition is { } condition)
            return sheet with { ActiveConditions = sheet.ActiveConditions.Where(c => c != condition).ToList() };
        return effect.Subject(TimedEffect.AbilityPrefix) switch
        {
            "wild-shape" => sheet with { WildShapeForm = null },
            "rage" => sheet with { Raging = false },
            _ => sheet,
        };
    }

    /// <summary>What happened to the light sources since last asked (a torch burnt out, a lamp refilled), for the player and the GM.</summary>
    private readonly List<LocalizedText> _clockNotes = [];

    internal IReadOnlyList<LocalizedText> TakeClockNotes()
    {
        var notes = _clockNotes.ToList();
        _clockNotes.Clear();
        return notes;
    }

    /// <summary>Starts the sources just lit burning, refills an empty lamp from the pack or puts it out; the notes are added to <paramref name="note"/>.</summary>
    private LocalizedText TendLights(LocalizedText note)
    {
        var (sheet, notes) = LightSources.Tend(Sheet, catalog);
        Sheet = sheet;
        return notes.Count == 0 ? note : LocalizedText.Create(l => string.Join(" ", new[] { note[l] }.Concat(notes.Select(n => n[l])).Where(t => t.Length > 0)));
    }

    private LocalizedText EffectName(TimedEffect effect) =>
        effect.Subject(TimedEffect.SpellPrefix) is { } spell ? catalog.Spells.TryGetValue(spell, out var definition) ? definition.Name : LocalizedText.Invariant(spell)
        : effect.Subject(TimedEffect.ItemPrefix) is { } item ? ItemEffectName(item)
        : effect.Condition is { } condition ? RulesText.Name(condition)
        : effect.Subject(TimedEffect.LightPrefix) is { } light && catalog.Items.TryGetValue(light, out var source) ? source.Name
        : effect.Subject(TimedEffect.AbilityPrefix) is "wild-shape" ? new("Forme sauvage", "Wild Shape")
        : effect.Subject(TimedEffect.AbilityPrefix) is "rage" ? new("Rage", "Rage")
        : effect.Subject(TimedEffect.CursePrefix) is { } curse ? Curses.Name(curse)
        : (effect.Subject(TimedEffect.PoisonPrefix) ?? effect.Subject(TimedEffect.DelayedPoisonPrefix)) is { } poison && catalog.Items.TryGetValue(poison, out var venom) ? venom.Name
        : LocalizedText.Invariant(effect.Id);

    /// <summary>
    /// "Effets en cours : Armure du mage (7 h), Antidote (45 min)." for the GM's sheet: the timed effects and what is left of
    /// them; null when none.
    /// </summary>
    private string? TimedEffectsText(Language l)
    {
        var lit = LightSources.Lit(Sheet, catalog).Select(i => TimedEffect.OfLight(i.Id)).ToHashSet();
        var effects = Sheet.WithoutStaleEffects().Effects.Where(e => e.Minutes is not null && e.Subject(TimedEffect.CursePrefix) is null
                && e.Subject(TimedEffect.PoisonPrefix) is null && e.Subject(TimedEffect.DelayedPoisonPrefix) is null
                && (e.Subject(TimedEffect.LightPrefix) is null || e.Minutes > 0 && lit.Contains(e.Id)))
            .Select(e => (e.Subject(TimedEffect.ItemPrefix) is { } item ? ShortItemEffectName(item) : EffectName(e))[l] + $" ({GameTime.Duration(e.Minutes!.Value)[l]})")
            .ToList();
        return effects.Count == 0 ? null : l.Pick("Effets en cours (temps restant) : ", "Ongoing effects (time left): ") + string.Join(", ", effects) + ".";
    }

    private LocalizedText ShortItemEffectName(string effect) => effect switch
    {
        Consumables.AntitoxinEffect => new("Antidote", "Antitoxin"),
        Consumables.WeaponPoisonEffect => new("Arme enduite de poison", "Weapon coated with poison"),
        _ when catalog.Items.TryGetValue(effect, out var potion) => potion.Name,
        _ => ItemEffectName(effect),
    };


    /// <summary>The character drinks a full day's water: the Exhaustion levels of dehydration go (SRD "Dehydration").</summary>
    internal LocalizedText Quench()
    {
        int before = Sheet.ExhaustionLevel;
        Sheet = Sheet with { ExhaustionLevel = Math.Max(0, before - Sheet.DehydrationExhaustion), DehydrationExhaustion = 0 };
        int after = Sheet.ExhaustionLevel;
        return LocalizedText.Create(l => l.Pick($"{Sheet.Name} boit son quota d’eau d’une journée : ", $"{Sheet.Name} drinks a full day’s water: ")
            + RulesText.Exhaustion[l] + $" {before} → {after}.");
    }

    /// <summary>
    /// A day drinking less than half the water needed (<paramref name="drunk"/> of <paramref name="need"/> pints): 1 Exhaustion
    /// level that no rest removes until a full day's water — none for a Monk's Self-Restoration.
    /// </summary>
    internal LocalizedText Dehydrate(int drunk, int need)
    {
        if (Sheet.Dead)
            return LocalizedText.Empty;
        if (Stats().SelfRestorationSource is { } restoration)
            return LocalizedText.Create(l => l.Pick($"{Sheet.Name} ne boit que {Srd521Party.Water(drunk, l)} sur {Srd521Party.Water(need, l)}, sans en souffrir ({restoration[l]}).",
                $"{Sheet.Name} drinks only {Srd521Party.Water(drunk, l)} of {Srd521Party.Water(need, l)}, without suffering from it ({restoration[l]})."));
        int before = Sheet.ExhaustionLevel;
        int level = Math.Min(ConditionState.MaxExhaustion, before + 1);
        Sheet = Sheet with { ExhaustionLevel = level, DehydrationExhaustion = Sheet.DehydrationExhaustion + 1, Dead = level >= ConditionState.MaxExhaustion };
        bool dead = Sheet.Dead;
        return LocalizedText.Create(l => l.Pick($"{Sheet.Name} n’a bu que {Srd521Party.Water(drunk, l)} sur {Srd521Party.Water(need, l)} (déshydratation) : ",
                $"{Sheet.Name} drank only {Srd521Party.Water(drunk, l)} of {Srd521Party.Water(need, l)} (dehydration): ")
            + RulesText.Exhaustion[l] + $" {before} → {level}"
            + (dead ? l.Pick($". {Sheet.Name} meurt de soif.", $". {Sheet.Name} dies of thirst.")
                : l.Pick(", qu’aucun repos n’ôte tant qu’il n’a pas bu son quota d’eau d’une journée.", ", which no rest removes until they drink a full day’s water.")));
    }

    /// <summary>This member's Wisdom (Survival) check (finding the way, foraging), with the roll for the GM, named in a party.</summary>
    internal (bool Success, LocalizedText Roll) SurvivalCheck(int dc, RollMode mode, IRandomSource random, bool named)
    {
        var result = D20TestResolver.Resolve(Stats().BuildTest(D20TestSpec.Check(Skill.Survival, dc) with { Situational = mode }), random);
        var described = D20TestText.Describe(result, RulesText.Name(Skill.Survival));
        return (result.Success == true, named ? LocalizedText.Create(l => $"{Sheet.Name} — {described[l]}") : described);
    }

    /// <summary>The mount this character owns and can ride, or null.</summary>
    internal GearDefinition? Mount() => Sheet.Inventory
        .Select(e => catalog.Items.GetValueOrDefault(e.ItemId))
        .OfType<GearDefinition>()
        .FirstOrDefault(g => g.MountCapacity is not null && (!g.SmallRiders || Stats().Size == Size.Small));

    /// <summary>One hour of extended travel for this member: the Constitution saving throw, and 1 Exhaustion level on a failure.</summary>
    internal LocalizedText TravelFatigue(int dc, IRandomSource random)
    {
        var spec = D20TestSpec.Save(Ability.Constitution, dc);
        var setup = Stats().BuildTest(spec);
        AddSaveEffects(setup, spec, random);
        var result = D20TestResolver.Resolve(setup, random);
        var inspired = Inspire(ref result, random);
        var described = D20TestText.Describe(result, LocalizedText.Create(l => l.Pick($"Jet de sauvegarde {RulesText.OfAbility(Ability.Constitution)}",
            $"{RulesText.Name(Ability.Constitution)[l]} saving throw")));
        if (inspired is not null)
        {
            var save = described;
            described = LocalizedText.Create(l => save[l] + inspired[l]);
        }
        if (result.Success == true)
            return described;
        int level = Math.Min(ConditionState.MaxExhaustion, Sheet.ExhaustionLevel + 1);
        Sheet = Sheet with { ExhaustionLevel = level, Dead = level >= ConditionState.MaxExhaustion };
        bool dead = Sheet.Dead;
        return Join(described, LocalizedText.Create(l => RulesText.Exhaustion[l] + l.Pick(" : ", ": ") + $"{level - 1} → {level}"
            + (dead ? l.Pick($". {Sheet.Name} meurt d’épuisement.", $". {Sheet.Name} dies of exhaustion.") : ".")));
    }
}
