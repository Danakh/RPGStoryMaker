using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Text;

/// <summary>What a <see cref="HitEffect"/> does, in one sentence (the glossary's article, the button that readies it).</summary>
public static class HitEffectText
{
    public static LocalizedText Describe(HitEffect effect) => LocalizedText.Create(l =>
    {
        var parts = new List<string>();
        if (effect.Damage is { } damage)
            parts.Add($"+{damage.Dice} {RulesText.DamageOf(damage.Type, l)}" + (effect.MaxCharges > 1 ? l.Pick($" par charge ({effect.MaxCharges} au plus)", $" per charge ({effect.MaxCharges} at most)") : ""));
        if (effect.DrainsLife)
            parts.Add(l.Pick("autant de points de vie temporaires", "as many Temporary Hit Points"));
        if (effect.AtMostHitPoints is { } hitPoints)
            parts.Add(l.Pick($"s’il reste {hitPoints} PV ou moins", $"with {hitPoints} HP or fewer left"));
        if (effect.Save is { } save)
        {
            var failure = new List<string>();
            if (save.Damage is { } hurt)
                failure.Add($"{hurt.Dice} {RulesText.DamageOf(hurt.Type, l)}" + (save.HalfOnSuccess ? l.Pick(" (réussite : moitié)", " (success: half)") : ""));
            if (save.Condition is { } condition)
                failure.Add(RulesText.Name(condition.Condition)[l]);
            failure.AddRange(Consequences(effect, l));
            parts.Add(l.Pick($"JS de {RulesText.Name(save.Ability)[l]} DD {save.Dc} ou ", $"DC {save.Dc} {RulesText.Name(save.Ability)[l]} save or ") + string.Join(", ", failure)
                + (effect.OnSuccess is { } instead ? l.Pick($" (réussite : {RulesText.Name(instead.Condition)[l]})", $" (success: {RulesText.Name(instead.Condition)[l]})") : ""));
        }
        else
            parts.AddRange(Consequences(effect, l));
        return string.Join(", ", parts);
    });

    /// <summary>When it happens: "20 naturel, Artificiel", "une fois par aube"; null: on every hit.</summary>
    public static LocalizedText? When(HitEffect effect)
    {
        if (effect is { Natural20: false, MaxCharges: 0, Daily: null, CreatureTypes.Count: 0, ExceptTypes.Count: 0 })
            return null;
        return LocalizedText.Create(l => string.Join(", ", new[]
        {
            effect.Natural20 ? l.Pick("20 naturel", "natural 20") : null,
            effect.MaxCharges > 0 ? l.Pick("en dépensant des charges", "spending charges") : null,
            effect.Daily is not null ? l.Pick("une fois jusqu’à l’aube", "once until dawn") : null,
            effect.BonusAction ? l.Pick("action Bonus", "Bonus Action") : null,
            effect.CreatureTypes.Count > 0 ? string.Join(l.Pick(" ou ", " or "), effect.CreatureTypes.Select(t => Consumables.CreatureType(t)[l])) : null,
            effect.ExceptTypes.Count > 0 ? l.Pick("sauf ", "except ") + string.Join(l.Pick(" et ", " and "), effect.ExceptTypes.Select(t => Consumables.CreatureType(t)[l])) : null,
        }.OfType<string>()));
    }

    private static IEnumerable<string> Consequences(HitEffect effect, Language l)
    {
        if (effect.Destroys)
            yield return l.Pick("la créature est détruite", "the creature is destroyed");
        if (effect.Exhaustion > 0)
            yield return l.Pick($"{effect.Exhaustion} niveau d’Épuisement", $"{effect.Exhaustion} Exhaustion level");
        if (effect.Aftermath == HitAftermath.Wounded)
            yield return l.Pick("plus de récupération de points de vie", "no Hit Points regained");
        if (effect.Aftermath == HitAftermath.Withered)
            yield return l.Pick("Désavantage aux tests et JS de Force et de Constitution", "Disadvantage on Strength and Constitution checks and saves");
    }
}
