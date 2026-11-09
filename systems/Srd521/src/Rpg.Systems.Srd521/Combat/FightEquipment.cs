using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>What drawing or putting away a weapon costs now (<see cref="Fight.WeaponHandlingCost"/>).</summary>
public enum HandlingCost
{
    /// <summary>A manipulation: the turn's free object interaction, or the one allowed by an attack of the Attack action.</summary>
    Manipulation,
    /// <summary>No manipulation left: the Utilize action.</summary>
    Action,
}

/// <summary>
/// Weapons and shield in a fight. SRD: one free object interaction per turn, and with the Attack action one weapon
/// equipped or unequipped per attack, before or after it; anything more takes the Utilize action, as does donning or doffing
/// a shield. Here: a weapon is drawn into free hands only (<see cref="Equipment.Draw"/>); drawing it with an attack
/// (<see cref="Attack"/> with <c>draw</c>) uses that attack's allowance; otherwise drawing or putting away a weapon spends a
/// manipulation — the attacks' allowances not used to draw, then the free interaction —, else the Utilize action.
/// Taking off the shield is the Utilize action (it is not put back on in a fight).
/// </summary>
public sealed partial class Fight
{
    /// <summary>Carried weapons of the player character with no unit in hand.</summary>
    public IReadOnlyList<WeaponDefinition> WeaponsToDraw
    {
        get
        {
            var inHand = Equipment.WeaponsInHand(ActorSheet, _catalog).Select(w => w.Id).ToHashSet();
            return ActorSheet.Inventory
                .Where(e => !e.Equipped && !inHand.Contains(e.ItemId))
                .Select(e => _catalog.Items.GetValueOrDefault(e.ItemId) as WeaponDefinition)
                .OfType<WeaponDefinition>()
                .DistinctBy(w => w.Id)
                .ToList();
        }
    }

    /// <summary>The player character's weapons in hand (once each).</summary>
    public IReadOnlyList<WeaponDefinition> WeaponsInHand => Equipment.WeaponsInHand(ActorSheet, _catalog).DistinctBy(w => w.Id).ToList();

    /// <summary>The shield the player character wears, if any.</summary>
    public ArmorDefinition? WornShield => ActorSheet.Inventory.Where(e => e.Equipped)
        .Select(e => _catalog.Items.GetValueOrDefault(e.ItemId)).OfType<ArmorDefinition>().FirstOrDefault(a => a.Category == ArmorCategory.Shield);

    public int FreeHands => Equipment.FreeHands(ActorSheet, _catalog);

    /// <summary>Manipulations left this turn: the free object interaction, plus one per attack of the Attack action that drew nothing.</summary>
    public int ManipulationsLeft => Player is null ? 0 : (Actor.FreeInteractionUsed ? 0 : 1) + Actor.AttackManipulations;

    private bool PlayerCanHandle => !IsOver && Current.IsPlayer && Current == Actor && !Actor.Incapacitated && WildShapeBeast is null;

    /// <summary>Whether the Utilize action is available (the turn's action, or Haste's additional one).</summary>
    private bool CanUtilize => !Actor.ActionUsed || CanUseHasteAction;

    /// <summary>What drawing or putting away a weapon costs now; null when it is not possible (not the character's turn, nothing left).</summary>
    public HandlingCost? WeaponHandlingCost =>
        !PlayerCanHandle ? null
        : ManipulationsLeft > 0 ? HandlingCost.Manipulation
        : CanUtilize ? HandlingCost.Action
        : null;

    /// <summary>Null when the character can take off their shield now (Utilize action).</summary>
    public LocalizedText? CanDoffShield() =>
        !PlayerCanHandle ? new("Ce n’est pas le moment.", "Not now.")
        : WornShield is null ? new("Aucun bouclier porté.", "No shield worn.")
        : !CanUtilize ? new("L’action de ce tour est déjà utilisée.", "This turn’s action is already used.")
        : null;

    /// <summary>Draws a carried weapon (id or name) into free hands: a manipulation, else the Utilize action.</summary>
    public void Draw(string weapon)
    {
        var c = EnsureHandling();
        // A light source lying at the character's feet (and none in the pack) is picked up.
        if (Equipment.FindOnGround(ActorSheet, _catalog, weapon) is { } lying && Equipment.IsHeldGear(lying)
            && !ActorSheet.Inventory.Any(e => e.ItemId == lying.Id && !e.Equipped))
        {
            PickUp(weapon);
            return;
        }
        if (Equipment.FindOwned(ActorSheet, _catalog, weapon) is not (WeaponDefinition or GearDefinition { Hands: > 0 }))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"Arme à dégainer inconnue : « {weapon} ». Armes rangées : {Names(WeaponsToDraw, l)}.",
                $"Unknown weapon to draw: \"{weapon}\". Weapons put away: {Names(WeaponsToDraw, l)}.")));
        var (sheet, note) = Equipment.Draw(ActorSheet, _catalog, weapon);
        var cost = SpendHandling(c);
        ActorSheet = sheet;
        Say(LocalizedText.Create(l => $"{c.Name[l]} {l.Pick("dégaine", "draws")} ({cost[l]}) : {note[l]}"));
    }

    /// <summary>
    /// Puts away a weapon in hand (a manipulation, else the Utilize action) or takes off the shield (the Utilize action;
    /// it goes back to the inventory).
    /// </summary>
    public void Stow(string item)
    {
        var c = EnsureHandling();
        var found = Equipment.FindOwned(ActorSheet, _catalog, item);
        if (found is ArmorDefinition { Category: ArmorCategory.Shield } && WornShield is not null)
        {
            if (CanDoffShield() is { } reason)
                throw new LocalizedException(reason);
            var (doffed, removed) = Equipment.Unequip(ActorSheet, _catalog, found.Id);
            UseAction(hasteAllowed: true);
            ActorSheet = doffed;
            Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} (action Utilisation) : {removed[l]}", $"{c.Name[l]} (Utilize action): {removed[l]}")));
            return;
        }
        // A light source is not put away lit: it is set down at the character's feet, still lighting (free).
        if (Equipment.IsHeldGear(found) && ActorSheet.Inventory.Any(e => e.ItemId == found!.Id && e.Equipped))
        {
            Drop(found!.Id);
            return;
        }
        if (found is not WeaponDefinition weapon || !ActorSheet.Inventory.Any(e => e.ItemId == weapon.Id && e.Equipped))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"À ranger : une arme en main ({Names(WeaponsInHand, l)}) ou le bouclier ; « {item} » n’en est pas une.",
                $"To put away: a weapon in hand ({Names(WeaponsInHand, l)}) or the shield; \"{item}\" is neither.")));
        var (sheet, note) = Equipment.Unequip(ActorSheet, _catalog, weapon.Id);
        var cost = SpendHandling(c);
        ActorSheet = sheet;
        Say(LocalizedText.Create(l => $"{c.Name[l]} ({cost[l]}) : {note[l]}"));
    }

    /// <summary>
    /// Attacks with the carried weapons that fit in the free hands, as if drawn: drawing is part of the attack
    /// (<see cref="Attack"/> with <c>draw</c>), it spends no manipulation. Empty unless an attack of the Attack action is available.
    /// </summary>
    public IReadOnlyList<AttackOption> DrawableAttacksOf(Combatant c)
    {
        if (!c.IsPlayer || WildShapeBeast is not null || (c.AttacksLeft == 0 && c.ActionUsed && !CanUseHasteAction))
            return [];
        return WeaponsToDraw
            .Where(w => Equipment.Drawable(ActorSheet, _catalog, w.Id) is not null)
            .SelectMany(w => WithSheet(Equipment.Draw(ActorSheet, _catalog, w.Id).Sheet, () => AttacksOf(c).Where(o => o.ItemId == w.Id).ToList()))
            .ToList();
    }

    /// <summary>What <paramref name="evaluate"/> gives with <paramref name="weaponId"/> put away (tactics).</summary>
    internal T IfStowed<T>(string weaponId, Func<T> evaluate) => WithSheet(Equipment.Unequip(ActorSheet, _catalog, weaponId).Sheet, evaluate);

    private T WithSheet<T>(CharacterSheet sheet, Func<T> evaluate)
    {
        var saved = ActorSheet;
        ActorSheet = sheet;
        try
        {
            return evaluate();
        }
        finally
        {
            ActorSheet = saved;
        }
    }

    /// <summary>Takes <paramref name="weapon"/> in hand as part of an attack (<see cref="Attack"/>).</summary>
    private void DrawForAttack(Combatant c, string weapon)
    {
        if (!c.IsPlayer || WildShapeBeast is not null)
            throw new LocalizedException("Seul le personnage dégaine une arme.", "Only the character draws a weapon.");
        ActorSheet = Equipment.Draw(ActorSheet, _catalog, weapon).Sheet;
    }

    private Combatant EnsureHandling()
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer)
            throw new LocalizedException("Seul le personnage manipule son équipement.", "Only the character handles their equipment.");
        if (WildShapeBeast is not null)
            throw new LocalizedException("Impossible sous une forme sauvage.", "Not possible while in Wild Shape.");
        return c;
    }

    /// <summary>Spends what a weapon handling costs and says what it was.</summary>
    private LocalizedText SpendHandling(Combatant c)
    {
        if (c.AttackManipulations > 0)
        {
            c.AttackManipulations--;
            return new("manipulation de l’attaque", "attack’s manipulation");
        }
        if (!c.FreeInteractionUsed)
        {
            c.FreeInteractionUsed = true;
            return new("interaction gratuite", "free interaction");
        }
        if (!CanUtilize)
            throw new LocalizedException("Plus de manipulation ni d’action ce tour-ci.", "No manipulation nor action left this turn.");
        UseAction(hasteAllowed: true);
        return new("action Utilisation", "Utilize action");
    }

    private static string Names(IEnumerable<ItemDefinition> items, Language l)
    {
        var names = items.Select(i => i.Name[l]).ToList();
        return names.Count == 0 ? l.Pick("aucune", "none") : string.Join(", ", names);
    }
}
