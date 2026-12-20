using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// Reversible death (milestone 2a): what can bring a dead member of the party back, who decides that the game is over, and the
/// resurrection itself — cast by a living member (slot, costly component paid from the party's purses), or by an NPC priest
/// (the GM's resurrect action) at the SRD's "Spellcasting Services" price: the cost of the spell's level plus its component
/// (Raise Dead 2,500 GP, Reincarnate 3,000 GP, Resurrection 21,000 GP, True Resurrection 125,000 GP). The rules are in
/// <see cref="Resurrection"/>.
/// <para>
/// The game's rule on the end of the game: it is over when the hero is dead and nothing can bring them back — no living member who
/// can cast Revivify (within its minute), Raise Dead or Reincarnate now with the party's coins, and no NPC priest for Raise
/// Dead, Reincarnate, Resurrection or True Resurrection (the body carried by a living member, within the spell's window, the
/// party's coins covering the service's price).
/// </para>
/// </summary>
public sealed partial class Srd521Party
{
    /// <summary>The caster id of the NPC priest in commands and actions.</summary>
    public const string PriestCaster = "priest";

    /// <summary>A way to bring a dead member back: who casts (null: an NPC priest), the spell and what its component costs.</summary>
    public sealed record BringBack(Srd521PlayerCharacter? Caster, SpellDefinition Spell, int CostGp, bool Scroll = false);

    /// <summary>Every member of the party, dead ones included (the hero first).</summary>
    internal IEnumerable<Srd521PlayerCharacter> Everyone => Party.Members.Select(m => m.Character).OfType<Srd521PlayerCharacter>();

    /// <summary>The dead members (not those turned into a monster, lost for good).</summary>
    public IEnumerable<Srd521PlayerCharacter> Fallen => Everyone.Where(m => m.Sheet.Dead && m.Sheet.BecameMonster is null);

    /// <summary>The game is over when the hero is dead and the party cannot bring them back (see the class remarks).</summary>
    public bool IsOver => Hero.Sheet.Dead && (Hero.Sheet.BecameMonster is not null || BringBackOptions(Hero).Count == 0);

    private static bool Fits(Srd521PlayerCharacter dead, SpellDefinition spell, long coins, int costGp) =>
        Resurrection.Cannot(dead.Sheet, spell) is null && coins >= Money.Gp(costGp).CopperPieces;

    /// <summary>The spells an NPC priest casts on a dead member for pay (the SRD's "Spellcasting Services": Revivify's minute is too short to reach one).</summary>
    private static readonly string[] PriestSpells =
        [Resurrection.RaiseDeadEffect, Resurrection.ReincarnateEffect, Resurrection.ResurrectionEffect, Resurrection.TrueResurrectionEffect];

    /// <summary>What an NPC priest asks for <paramref name="spell"/>, in gold pieces: the service's cost and the component.</summary>
    public static int PriestCostGp(SpellDefinition spell) => Srd521Trade.SpellServiceCostGp(spell);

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

    /// <summary>The plan of reading a Spell Scroll of <paramref name="spell"/> the caster carries, or null (none carried, not on their list).</summary>
    private static CastPlan? ScrollPlan(CharacterStats stats, SpellDefinition spell)
    {
        if (!stats.Sheet.Inventory.Any(e => e.ItemId == Crafting.ScrollId(spell.Id)))
            return null;
        try
        {
            return Spellcasting.PlanScroll(stats, spell);
        }
        catch (LocalizedException)
        {
            return null;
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
                if (Fits(dead, spell, coins, spell.MaterialCostGp ?? 0) && CanCast(stats, spell))
                    options.Add(new(caster, spell, spell.MaterialCostGp ?? 0));
            // A Spell Scroll of such a spell, on the caster's spell list: no slot and no Material component (the SRD's Spell Scroll),
            // offered when the spell itself cannot be cast or paid for.
            foreach (var spell in Hero.Catalog.Spells.Values.Where(Resurrection.IsResurrection))
                if (Resurrection.Cannot(dead.Sheet, spell) is null && !options.Any(o => o.Caster == caster && o.Spell == spell) && ScrollPlan(stats, spell) is not null)
                    options.Add(new(caster, spell, 0, Scroll: true));
        }
        if (living.Count > 0)
            foreach (var priestSpell in Hero.Catalog.Spells.Values.Where(s => s.Effect is SpellSpecialEffect { Id: var id } && PriestSpells.Contains(id)).OrderBy(s => s.Level))
                if (Fits(dead, priestSpell, coins, PriestCostGp(priestSpell)))
                    options.Add(new(null, priestSpell, PriestCostGp(priestSpell)));
        return options;
    }

    /// <summary>"Retour à la vie (Mira, 300 po) ; Rappel à la vie (un prêtre, 500 po)"; "rien" when nothing can.</summary>
    public LocalizedText BringBackText(Srd521PlayerCharacter dead) => LocalizedText.Create(l =>
    {
        var options = BringBackOptions(dead);
        return options.Count == 0
            ? l.Pick("rien ne peut la ramener maintenant", "nothing can bring them back now")
            : string.Join(" ; ", options.Select(o => $"{o.Spell.Name[l]} ({(o.Caster?.Name ?? l.Pick("un prêtre PNJ", "an NPC priest"))}, {(o.Scroll ? l.Pick("parchemin", "scroll") : Money.Gp(o.CostGp).Format(l))})"));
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
            if (spell.Effect is not SpellSpecialEffect { Id: var priestId } || !PriestSpells.Contains(priestId))
                return LocalizedText.Create(l => l.Pick(
                    $"Un prêtre PNJ ne lance que Rappel à la vie, Réincarnation, Résurrection ou Résurrection suprême, pas {spell.Name[l]}.",
                    $"An NPC priest only casts Raise Dead, Reincarnate, Resurrection or True Resurrection, not {spell.Name[l]}."));
            if (!Everyone.Any(m => !m.Sheet.Dead && m != dead))
                return LocalizedText.Create(l => l.Pick($"Personne ne peut porter le corps de {dead.Name} jusqu'au prêtre.", $"Nobody can carry {dead.Name}'s body to the priest."));
        }
        else
        {
            if (caster.Sheet.Dead || caster.Sheet.CurrentHitPoints == 0 || caster.Sheet.ActiveConditions.Contains(Condition.Unconscious))
                return LocalizedText.Create(l => l.Pick($"{caster.Name} ne peut pas lancer de sort.", $"{caster.Name} cannot cast spells."));
            var stats = caster.Stats();
            LocalizedText? slotError = null;
            try
            {
                plan = Spellcasting.Plan(stats, spell, spell.Ritual && !stats.Spells.Any(s => s.Spell == spell));
            }
            catch (LocalizedException ex)
            {
                slotError = ex.Text;
            }
            // The party cannot pay the component, or the spell cannot be cast: a Spell Scroll of it needs neither.
            bool affordable = Resurrection.Pay([.. Everyone.Select(m => m.Sheet.Purse)], spell.MaterialCostGp ?? 0) is not null;
            if ((plan is null || !affordable) && ScrollPlan(stats, spell) is { } scroll)
                plan = scroll;
            else if (slotError is not null)
                return slotError;
        }
        int cost = caster is null ? PriestCostGp(spell) : plan?.Cost == CastCost.Scroll ? 0 : spell.MaterialCostGp ?? 0;
        if (Resurrection.Pay([.. Everyone.Select(m => m.Sheet.Purse)], cost) is null)
            return NotEnough(caster, spell, cost);
        return null;
    }

    internal (LocalizedText? Error, GmActionApplied? Done) Resurrect(Srd521PlayerCharacter? caster, SpellDefinition spell, Srd521PlayerCharacter dead, IRandomSource random)
    {
        if (CheckResurrect(caster, spell, dead, out var plan) is { } error)
            return (error, null);
        bool scroll = plan?.Cost == CastCost.Scroll && caster is not null;
        int gp = caster is null ? PriestCostGp(spell) : scroll ? 0 : spell.MaterialCostGp ?? 0;
        var payers = Everyone.OrderByDescending(m => m == caster).ToList();
        var left = Resurrection.Pay([.. payers.Select(m => m.Sheet.Purse)], gp);
        if (left is null)
            return (NotEnough(caster, spell, gp), null);
        for (int i = 0; i < payers.Count; i++)
            payers[i].Sheet = payers[i].Sheet with { Purse = left[i] };
        var by = caster?.Name;
        if (scroll && plan!.ScrollCheckDc is { } scrollDc)
        {
            // A scroll of a spell beyond the reader's slots: an ability check decides whether it is cast.
            var stats = caster!.Stats();
            var result = D20TestResolver.Resolve(stats.BuildTest(D20TestSpec.Check(plan.Spell.Ability, scrollDc)), random);
            if (result.Success != true)
            {
                caster.Sheet = Equipment.Remove(caster.Sheet, plan.ScrollId!);
                return (null, new GmActionApplied(LocalizedText.Create(l => l.Pick(
                    $"{by} lit le parchemin de {spell.Name[l]} sur {dead.Name} : le test échoue (DD {scrollDc}) et le sort s’efface du parchemin sans effet.",
                    $"{by} reads the scroll of {spell.Name[l]} over {dead.Name}: the check fails (DC {scrollDc}) and the spell vanishes from the scroll with no effect.")))
                { Elapsed = SpellMinutes(spell) });
            }
        }
        if (caster is not null)
            caster.Sheet = Spellcasting.Cast(caster.Sheet, plan!, caster.Stats(), random);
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
            // Reincarnate's new body, Resurrection and True Resurrection ("all its Hit Points"): full Hit Points.
            if (spell.Effect is SpellSpecialEffect { Id: Resurrection.ReincarnateEffect or Resurrection.ResurrectionEffect or Resurrection.TrueResurrectionEffect })
                dead.Sheet = dead.Sheet with { CurrentHitPoints = dead.Stats().MaxHitPoints };
            outcome = note;
        }
        var message = LocalizedText.Create(l => l.Pick(
            scroll ? $"{by} lit le parchemin de {spell.Name[l]} sur {dead.Name} (sans composante) : "
                : by is null ? $"Un prêtre PNJ lance {spell.Name[l]} sur {dead.Name} ({Money.Gp(gp).Format(l)}, service et composante) : "
                : $"{by} lance {spell.Name[l]} sur {dead.Name} ({Money.Gp(gp).Format(l)} de composante) : ",
            scroll ? $"{by} reads the scroll of {spell.Name[l]} over {dead.Name} (no component): "
                : by is null ? $"An NPC priest casts {spell.Name[l]} on {dead.Name} ({Money.Gp(gp).Format(l)}, service and component): "
                : $"{by} casts {spell.Name[l]} on {dead.Name} ({Money.Gp(gp).Format(l)} component): ") + outcome[l] + ".");
        return (null, new GmActionApplied(message) { Elapsed = SpellMinutes(spell) });
    }

    private static LocalizedText NotEnough(Srd521PlayerCharacter? caster, SpellDefinition spell, int gp) => LocalizedText.Create(l => caster is null
        ? l.Pick($"Un prêtre demande {Money.Gp(gp).Format(l)} pour {spell.Name[l]} (le service et {spell.Material![l]}) : le groupe ne les a pas.",
            $"A priest asks {Money.Gp(gp).Format(l)} for {spell.Name[l]} (the service and {spell.Material![l]}): the party doesn't have it.")
        : l.Pick($"{spell.Name[l]} demande {spell.Material![l]} : le groupe n’a pas {gp} po.", $"{spell.Name[l]} needs {spell.Material![l]}: the party doesn’t have {gp} GP."));

    private static int SpellMinutes(SpellDefinition spell) => spell.CastingTime switch { SpellCastingTime.Hour => 60, SpellCastingTime.TenMinutes => 10, SpellCastingTime.Minute => 1, _ => 0 };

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
