using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Magic items forcing a saving throw (<see cref="SaveItemUse"/>): the Pipes of Haunting frighten the enemies within 30 feet,
/// the Gem of Brightness blinds one creature with its beam (or every enemy in its Cone, 5 charges), the Dust of Sneezing and
/// Choking leaves everyone within 30 feet sneezing — the user and its party included —, Incapacitated and choking. The
/// condition ends with a save repeated at the end of each of the creature's turns (<see cref="Hold"/>). Others deal damage, half
/// on a success (Horn of Blasting, Javelin of Lightning), or give a condition of their own duration.
/// </summary>
public sealed partial class Fight
{
    /// <summary>Key of <see cref="Combatant.ImmuneTo"/> for an item a creature saved against (Pipes of Haunting).</summary>
    private static string ItemImmunity(ItemDefinition gear) => "item:" + gear.Id;

    private (ItemDefinition Gear, SaveItemUse Use, List<Combatant> Targets) PrepareSaveItem(ItemDefinition gear, string? targetId, bool cone)
    {
        EnsureCanAct();
        var c = Current;
        var use = (SaveItemUse)gear.Use!;
        if (!c.IsPlayer)
            throw new InvalidOperationException("Only party characters use items.");
        if (Consumables.CannotUse(Stats(), gear) is { } unusable)
            throw new LocalizedException(unusable);
        if (cone && use.ConeCharges is null)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{gear.Name[l]} n’a pas d’effet en cône.", $"{gear.Name[l]} has no Cone effect.")));
        if (cone && MagicItems.ChargesLeft(ActorSheet, gear) < use.ConeCharges)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"Le cône de {gear.Name[l]} coûte {use.ConeCharges} charges ({MagicItems.ChargesLeft(ActorSheet, gear)} restantes).",
                $"The Cone of {gear.Name[l]} costs {use.ConeCharges} charges ({MagicItems.ChargesLeft(ActorSheet, gear)} left).")));
        if (WildShapeBeast is not null)
            throw new LocalizedException("Impossible en Forme sauvage.", "Impossible in Wild Shape.");
        if (c.ActionUsed)
            throw new LocalizedException(use.Utilize
                ? new LocalizedText("L’action de ce tour est déjà utilisée (action Utilisation).", "This turn’s action is already used (Utilize action).")
                : new LocalizedText("L’action de ce tour est déjà utilisée (action Magie).", "This turn’s action is already used (Magic action)."));
        // Creatures already held by a condition that a save ends are left out of another one: one such effect at a time.
        bool Affectable(Combatant e) => !e.Dead && !Absent(e) && (e.HoldDc == 0 || !use.Repeats);
        if (use.SingleTarget && !cone)
        {
            var living = Enemies.Where(e => !e.Dead && !Absent(e)).ToList();
            var target = targetId is not null ? Find(targetId)
                : living.Count == 1 ? living[0]
                : throw new LocalizedException("Précisez la créature visée (numéro).", "Specify the targeted creature (number).");
            if (target.Dead || target == c || Absent(target))
                throw new LocalizedException("Cible invalide.", "Invalid target.");
            if (DistanceTo(target) > use.RangeFeet)
                throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                    $"{target.Name[l]} est hors de portée ({RulesText.Distance(use.RangeFeet, l)}).", $"{target.Name[l]} is out of range ({RulesText.Distance(use.RangeFeet, l)}).")));
            if (BehindTotalCover(target, DistanceTo(target)) is { } hidden)
                throw new LocalizedException(hidden);
            if (!CanSee(c, target))
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{c.Name[l]} ne voit pas {target.Name[l]}.", $"{c.Name[l]} cannot see {target.Name[l]}.")));
            if (target.HoldDc > 0 && use.Repeats)
                throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                    $"{target.Name[l]} subit déjà un état qu’un jet de sauvegarde répété fait cesser.", $"{target.Name[l]} already has a condition that a repeated save ends.")));
            return (gear, use, [target]);
        }
        int reach = cone ? use.ConeFeet : use.RangeFeet;
        // On a map, whoever stands in the area; "each creature of your choice" for an Emanation.
        if (Grid is not null && ItemShape(gear, cone) is var (shape, range))
        {
            var caught = CaughtByCurrent(shape, range, gear.Name);
            if (caught is null && !use.Everyone)
                throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                    $"Aucun adversaire à portée de {gear.Name[l]} ({RulesText.Distance(reach, l)}).", $"No enemy within reach of {gear.Name[l]} ({RulesText.Distance(reach, l)}).")));
            var affected = (caught ?? Laid(c, shape, Grid.At(c)).Caught).Where(t => t != c && Affectable(t) && !t.ImmuneTo.Contains(ItemImmunity(gear)));
            return (gear, use, [.. affected.Concat(use.Everyone ? [c] : [])]);
        }
        var targets = use.Everyone
            ? _order.Where(o => o == c || Affectable(o) && DistanceTo(o) <= reach).Where(o => !o.Dead).ToList()
            : Enemies.Where(e => Affectable(e) && DistanceTo(e) <= reach && !e.ImmuneTo.Contains(ItemImmunity(gear))).ToList();
        if (!use.Everyone && targets.Count == 0)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"Aucun adversaire à portée de {gear.Name[l]} ({RulesText.Distance(reach, l)}).", $"No enemy within reach of {gear.Name[l]} ({RulesText.Distance(reach, l)}).")));
        return (gear, use, targets);
    }

    /// <summary>The save item is used: its charges or the item spent, then each target saves or has the condition.</summary>
    private void UseSaveItem(ItemDefinition gear, string? targetId, bool cone)
    {
        var (_, use, targets) = PrepareSaveItem(gear, targetId, cone);
        var c = Current;
        UseAction();
        int charges = cone ? use.ConeCharges!.Value : 1;
        for (int i = 0; i < charges; i++)
            ActorSheet = Consumables.Spend(ActorSheet, gear);
        var action = use.Utilize ? new LocalizedText("action Utilisation", "Utilize action") : new LocalizedText("action Magie", "Magic action");
        Say(LocalizedText.Create(l => $"{c.Name[l]} — {gear.Name[l]}{(cone ? l.Pick($" (cône de {RulesText.Distance(use.ConeFeet, l)})", $" ({RulesText.Distance(use.ConeFeet, l)} Cone)") : "")} ({action[l]})"
            + l.Pick($" : JS de {RulesText.Name(use.Ability)[l]} DD {use.Dc} ou ", $": DC {use.Dc} {RulesText.Name(use.Ability)[l]} save or ") + Consumables.SaveFailure(use, l)
            + (gear.Charges > 0 ? l.Pick($" — {MagicItems.ChargesLeft(ActorSheet, gear)} charge(s) restante(s).", $" — {MagicItems.ChargesLeft(ActorSheet, gear)} charge(s) left.") : ".")));
        // The damage is rolled once for every creature affected.
        (int Value, string Text)? rolled = use.Damage is { } dealt ? RollDamage(dealt.Expression, critical: false, greatWeapon: false) : null;
        foreach (var t in targets)
        {
            if (t.Dead || IsOver)
                continue;
            if (use.UnaffectedTypes.FirstOrDefault(type => t.Monster?.IsOfType(type) == true) is { } unaffected)
            {
                Say(LocalizedText.Create(l => l.Pick($"  {t.Name[l]} ({Consumables.CreatureType(unaffected)[l]}) réussit automatiquement.",
                    $"  {t.Name[l]} ({Consumables.CreatureType(unaffected)[l]}) succeeds automatically.")));
                continue;
            }
            var result = RollSave(t, use.Ability, use.Dc, use.Condition, magical: true);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(t, use.Ability))[l]));
            if (rolled is { } damage)
                SaveDamage(c, ItemSource(gear.Id, gear.Name, use.Damage!.Type), t, use.Save, damage, use.Damage.Type, failed: result.Success != true);
            if (result.Success == true)
            {
                if (use.ImmuneOnSuccess && !t.ImmuneTo.Contains(ItemImmunity(gear)))
                    t.ImmuneTo = [.. t.ImmuneTo, ItemImmunity(gear)];
                continue;
            }
            if (!ApplyCondition(t, use.Save, gear.Name, c))
                continue;
            // On the party's side the condition ends with the fight at the latest (ResultingSheetOf).
            if (t.IsPlayer)
                t.SpellConditions = [.. t.SpellConditions, use.Condition.ToString()!];
            if (use.Choking)
            {
                t.Choking = true;
                Say(LocalizedText.Create(l => l.Pick($"  {t.Name[l]} éternue sans pouvoir s’arrêter et s’asphyxie (1 niveau d’Épuisement à la fin de chacun de ses tours).",
                    $"  {t.Name[l]} sneezes uncontrollably and is choking (1 Exhaustion level at the end of each of its turns).")));
            }
        }
        Explode(c, gear, use);
        CheckOutcome();
    }

    /// <summary>"Each use has a 20 percent chance of causing the horn to explode": the user is hurt and the item destroyed.</summary>
    private void Explode(Combatant c, ItemDefinition gear, SaveItemUse use)
    {
        if (use.ExplosionDamage is not { } explosion || _random.NextInt(1, 100) > use.ExplosionPercent)
            return;
        // Off the actor's sheet before the damage, which may end the fight.
        ActorSheet = Consumables.Remove(ActorSheet, gear);
        Say(LocalizedText.Create(l => l.Pick($"  {gear.Name[l]} explose et est détruit !", $"  {gear.Name[l]} explodes and is destroyed!")));
        var (value, text) = RollDamage(explosion.Expression, critical: false, greatWeapon: false);
        Damage(c, ItemSource(gear.Id, gear.Name, explosion.Type), c, value, explosion.Type, critical: false, LocalizedText.Invariant(text));
    }

    /// <summary>
    /// End of the turn of a choking creature (Dust of Sneezing and Choking): 1 Exhaustion level ("Suffocation": a choking
    /// creature gains 1 Exhaustion level at the end of each of its turns), unless it breathes in any environment.
    /// </summary>
    private void Choke(Combatant c)
    {
        if (!c.Choking || c.Dead)
            return;
        if (c.IsPlayer && StatsOf(c).BreathAnywhereSource is { } breathing)
        {
            Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} respire malgré tout ({breathing[l]}).", $"  {c.Name[l]} breathes all the same ({breathing[l]}).")));
            return;
        }
        if (c.Monster?.ExhaustionImmunity == true)
            return;
        c.ChokingExhaustion++;
        c.Conditions = c.Conditions.WithExhaustion(Math.Min(ConditionState.MaxExhaustion - 1, c.Conditions.ExhaustionLevel + 1));
        Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} s’asphyxie : Épuisement {c.Conditions.ExhaustionLevel}.", $"  {c.Name[l]} is choking: Exhaustion {c.Conditions.ExhaustionLevel}.")));
    }

    /// <summary>The choking ends: the Exhaustion levels it gave are removed ("When a creature can breathe again…").</summary>
    private void StopChoking(Combatant c)
    {
        if (!c.Choking)
            return;
        c.Choking = false;
        if (c.ChokingExhaustion > 0)
            c.Conditions = c.Conditions.WithExhaustion(Math.Max(0, c.Conditions.ExhaustionLevel - c.ChokingExhaustion));
        c.ChokingExhaustion = 0;
    }
}
