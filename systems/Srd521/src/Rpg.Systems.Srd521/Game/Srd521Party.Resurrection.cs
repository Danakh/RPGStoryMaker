using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// Reversible death (milestone 2a): what can bring a dead member of the party back, who decides that the game is over, and the
/// resurrection itself — cast by a living member (slot, costly component paid from the party's purses), or by an NPC priest
/// (the GM's resurrect action, the same cost). The rules are in <see cref="Resurrection"/>.
/// <para>
/// The game's rule on the end of the game: it is over when the hero is dead and nothing can bring them back — no living member who
/// can cast Revivify (within its minute), Raise Dead or Reincarnate now with the party's coins, and no NPC priest for Raise
/// Dead or Reincarnate (the body carried by a living member, 10 days, the party's coins covering the component).
/// </para>
/// </summary>
public sealed partial class Srd521Party
{
    /// <summary>The caster id of the NPC priest in commands and actions.</summary>
    public const string PriestCaster = "priest";

    /// <summary>A way to bring a dead member back: who casts (null: an NPC priest), the spell and what its component costs.</summary>
    public sealed record BringBack(Srd521PlayerCharacter? Caster, SpellDefinition Spell, int CostGp);

    /// <summary>Every member of the party, dead ones included (the hero first).</summary>
    internal IEnumerable<Srd521PlayerCharacter> Everyone => Party.Members.Select(m => m.Character).OfType<Srd521PlayerCharacter>();

    /// <summary>The dead members (not those turned into a monster, lost for good).</summary>
    public IEnumerable<Srd521PlayerCharacter> Fallen => Everyone.Where(m => m.Sheet.Dead && m.Sheet.BecameMonster is null);

    /// <summary>The game is over when the hero is dead and the party cannot bring them back (see the class remarks).</summary>
    public bool IsOver => Hero.Sheet.Dead && (Hero.Sheet.BecameMonster is not null || BringBackOptions(Hero).Count == 0);

    private static bool Fits(Srd521PlayerCharacter dead, SpellDefinition spell, long coins) =>
        Resurrection.Cannot(dead.Sheet, spell) is null && coins >= Money.Gp(spell.MaterialCostGp ?? 0).CopperPieces;

    private static bool CanCast(CharacterStats stats, SpellDefinition spell)
    {
        try
        {
            Spellcasting.Plan(stats, spell, spell.Ritual && !stats.Spells.Any(s => s.Spell == spell));
            return true;
        }
        catch (LocalizedException)
        {
            return false;
        }
    }

    /// <summary>What can bring <paramref name="dead"/> back right now.</summary>
    public IReadOnlyList<BringBack> BringBackOptions(Srd521PlayerCharacter dead)
    {
        var options = new List<BringBack>();
        if (!dead.Sheet.Dead || dead.Sheet.BecameMonster is not null)
            return options;
        var living = Everyone.Where(m => !m.Sheet.Dead && m != dead).ToList();
        long coins = Everyone.Sum(m => m.Sheet.Purse.CopperPieces);
        foreach (var caster in living.Where(m => m.Sheet.CurrentHitPoints > 0 && !m.Sheet.ActiveConditions.Contains(Condition.Unconscious)))
        {
            var stats = caster.Stats();
            foreach (var spell in stats.Spells.Select(s => s.Spell).Where(Resurrection.IsResurrection).DistinctBy(s => s.Id))
                if (Fits(dead, spell, coins) && CanCast(stats, spell))
                    options.Add(new(caster, spell, spell.MaterialCostGp ?? 0));
        }
        if (living.Count > 0)
            foreach (var id in new[] { Resurrection.RaiseDeadEffect, Resurrection.ReincarnateEffect })
                if (Hero.Catalog.Spells.TryGetValue(id, out var priestSpell) && Fits(dead, priestSpell, coins))
                    options.Add(new(null, priestSpell, priestSpell.MaterialCostGp ?? 0));
        return options;
    }

    /// <summary>"Retour à la vie (Mira, 300 po) ; Rappel à la vie (un prêtre, 500 po)"; "rien" when nothing can.</summary>
    public LocalizedText BringBackText(Srd521PlayerCharacter dead) => LocalizedText.Create(l =>
    {
        var options = BringBackOptions(dead);
        return options.Count == 0
            ? l.Pick("rien ne peut la ramener maintenant", "nothing can bring them back now")
            : string.Join(" ; ", options.Select(o => $"{o.Spell.Name[l]} ({(o.Caster?.Name ?? l.Pick("un prêtre PNJ", "an NPC priest"))}, {Money.Gp(o.CostGp).Format(l)})"));
    });

    /// <summary>The GM's note on the dead of the party, at the end of its conversation; empty when nobody is dead.</summary>
    internal LocalizedText DeadSituation()
    {
        var fallen = Fallen.ToList();
        if (fallen.Count == 0)
            return LocalizedText.Empty;
        return LocalizedText.Create(l =>
        {
            var parts = new List<string>();
            foreach (var dead in fallen)
            {
                parts.Add(dead == Hero
                    ? l.Pick($"{dead.Name}, le personnage du joueur, est MORT mais la partie continue : le groupe peut le ramener (ramener : {BringBackText(dead)[l]}). Il ne peut ni agir ni parler ; le joueur ne peut rien faire pour lui. Raconte les compagnons qui portent son corps et cherchent à le ramener.",
                        $"{dead.Name}, the player's character, is DEAD but the game goes on: the party can bring them back (means: {BringBackText(dead)[l]}). They cannot act or speak; the player can do nothing for them. Narrate the companions carrying the body and trying to bring them back.")
                    : l.Pick($"{dead.Name} est MORT (compagnon) : ne le fais jamais agir, parler ni combattre. Pour le ramener : {BringBackText(dead)[l]}.",
                        $"{dead.Name} is DEAD (a companion): never have them act, speak or fight. To bring them back: {BringBackText(dead)[l]}."));
            }
            parts.Add(l.Pick(
                $"Le retour à la vie se fait par l'action « {Srd521GameRules.Resurrect} » (le moteur vérifie le délai, l'emplacement de sort et le composant coûteux) ; ne le raconte jamais sans elle.",
                $"Bringing the dead back is done with the \"{Srd521GameRules.Resurrect}\" action (the engine checks the time limit, the spell slot and the costly component); never narrate it without that action."));
            return string.Join(" ", parts);
        });
    }

    /// <summary>
    /// <paramref name="caster"/> (null: an NPC priest) casts <paramref name="spell"/> on <paramref name="dead"/>: checks, pays the
    /// slot and the component, then revives (or, Gentle Repose, preserves the body). The error is for the player or the GM.
    /// </summary>
    internal LocalizedText? CheckResurrect(Srd521PlayerCharacter? caster, SpellDefinition spell, Srd521PlayerCharacter dead, out CastPlan? plan)
    {
        plan = null;
        if (!Resurrection.TargetsDead(spell))
            return LocalizedText.Create(l => l.Pick($"{spell.Name[l]} ne s’emploie pas sur un mort.", $"{spell.Name[l]} is not used on the dead."));
        if (Resurrection.Cannot(dead.Sheet, spell) is { } cannot)
            return cannot;
        if (caster is null)
        {
            if (spell.Effect is not SpellSpecialEffect { Id: Resurrection.RaiseDeadEffect or Resurrection.ReincarnateEffect })
                return LocalizedText.Create(l => l.Pick($"Un prêtre PNJ ne lance que Rappel à la vie ou Réincarnation, pas {spell.Name[l]}.", $"An NPC priest only casts Raise Dead or Reincarnate, not {spell.Name[l]}."));
            if (!Everyone.Any(m => !m.Sheet.Dead && m != dead))
                return LocalizedText.Create(l => l.Pick($"Personne ne peut porter le corps de {dead.Name} jusqu'au prêtre.", $"Nobody can carry {dead.Name}'s body to the priest."));
        }
        else
        {
            if (caster.Sheet.Dead || caster.Sheet.CurrentHitPoints == 0 || caster.Sheet.ActiveConditions.Contains(Condition.Unconscious))
                return LocalizedText.Create(l => l.Pick($"{caster.Name} ne peut pas lancer de sort.", $"{caster.Name} cannot cast spells."));
            try
            {
                var stats = caster.Stats();
                plan = Spellcasting.Plan(stats, spell, spell.Ritual && !stats.Spells.Any(s => s.Spell == spell));
            }
            catch (LocalizedException ex)
            {
                return ex.Text;
            }
        }
        int cost = spell.MaterialCostGp ?? 0;
        if (Resurrection.Pay([.. Everyone.Select(m => m.Sheet.Purse)], cost) is null)
            return LocalizedText.Create(l => l.Pick(
                $"{spell.Name[l]} demande {spell.Material![l]} : le groupe n’a pas {cost} po.", $"{spell.Name[l]} needs {spell.Material![l]}: the party doesn’t have {cost} GP."));
        return null;
    }

    internal (LocalizedText? Error, GmActionApplied? Done) Resurrect(Srd521PlayerCharacter? caster, SpellDefinition spell, Srd521PlayerCharacter dead, IRandomSource random)
    {
        if (CheckResurrect(caster, spell, dead, out var plan) is { } error)
            return (error, null);
        int gp = spell.MaterialCostGp ?? 0;
        var payers = Everyone.OrderByDescending(m => m == caster).ToList();
        var left = Resurrection.Pay([.. payers.Select(m => m.Sheet.Purse)], gp);
        if (left is null)
            return (LocalizedText.Create(l => l.Pick(
                $"{spell.Name[l]} demande {spell.Material![l]} : le groupe n’a pas {gp} po.", $"{spell.Name[l]} needs {spell.Material![l]}: the party doesn’t have {gp} GP.")), null);
        for (int i = 0; i < payers.Count; i++)
            payers[i].Sheet = payers[i].Sheet with { Purse = left[i] };
        if (caster is not null)
            caster.Sheet = Spellcasting.Cast(caster.Sheet, plan!);
        var by = caster?.Name;
        LocalizedText outcome;
        if (spell.Effect is SpellSpecialEffect { Id: Resurrection.GentleReposeEffect })
        {
            dead.Sheet = Resurrection.Preserve(dead.Sheet);
            outcome = LocalizedText.Create(l => l.Pick($"le corps de {dead.Name} est protégé de la putréfaction : le temps passé ne compte plus pendant 10 jours.",
                $"{dead.Name}'s body is protected from decay: the time that passes doesn't count for 10 days."));
        }
        else
        {
            var (revived, note) = Resurrection.Revive(dead.Sheet, spell, dead.Catalog, random);
            dead.Sheet = revived;
            if (spell.Effect is SpellSpecialEffect { Id: Resurrection.ReincarnateEffect })
                dead.Sheet = dead.Sheet with { CurrentHitPoints = dead.Stats().MaxHitPoints };
            outcome = note;
        }
        var message = LocalizedText.Create(l => l.Pick(
            $"{by ?? "Un prêtre PNJ"} lance {spell.Name[l]} sur {dead.Name} ({Money.Gp(gp).Format(l)} de composante) : ",
            $"{by ?? "An NPC priest"} casts {spell.Name[l]} on {dead.Name} ({Money.Gp(gp).Format(l)} component): ") + outcome[l] + ".");
        int elapsed = spell.CastingTime switch { SpellCastingTime.Hour => 60, SpellCastingTime.TenMinutes => 10, SpellCastingTime.Minute => 1, _ => 0 };
        return (null, new GmActionApplied(message) { Elapsed = elapsed });
    }

    /// <summary>The dead member named <paramref name="name"/> (full name or first name), or null.</summary>
    internal Srd521PlayerCharacter? FindFallen(string? name) => name is null ? null
        : Fallen.FirstOrDefault(m => SameName(name, m.Name) || SameName(name, m.Name.Split(' ')[0]));

    /// <summary>The living member named <paramref name="name"/> (full name or first name), or null.</summary>
    internal Srd521PlayerCharacter? FindLiving(string? name) => name is null ? null
        : Everyone.FirstOrDefault(m => !m.Sheet.Dead && (SameName(name, m.Name) || SameName(name, m.Name.Split(' ')[0])));

    /// <summary>The time the dead have been dead goes on with the game clock.</summary>
    private void AgeTheDead(int minutes)
    {
        foreach (var dead in Fallen)
            dead.Sheet = Resurrection.Age(dead.Sheet, minutes);
    }
}
