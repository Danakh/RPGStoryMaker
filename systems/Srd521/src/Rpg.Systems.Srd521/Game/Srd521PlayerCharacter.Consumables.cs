using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using static Rpg.Systems.Srd521.Game.Srd521GameRules;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// Consumables outside fights (see <see cref="Consumables"/>): the GM's use_item action (a potion's healing is a pending
/// roll, like a healing spell), the sheet's buttons ("use &lt;item&gt;" commands) and the net catching a potion drunk in
/// the narration without use_item. In fights, <c>Fight.UseItem</c> / <c>Fight.ThrowItem</c> take over.
/// </summary>
public sealed partial class Srd521PlayerCharacter
{
    /// <summary>Checks a use_item action: an owned consumable that can be used outside a fight, on that target.</summary>
    private LocalizedText? ValidateUseItem(GmAction action, out GearDefinition? item)
    {
        item = null;
        if (action.GetText("item") is not { } name)
            return Missing("item");
        try
        {
            item = Consumables.Find(Sheet, catalog, name);
        }
        catch (LocalizedException ex)
        {
            return ex.Text;
        }
        var gear = item;
        bool self = IsSelf(action.GetText("target"));
        return item.Use switch
        {
            ThrownItemUse => LocalizedText.Create(l => l.Pick(
                $"{gear.Name[l]} se lance : sur une créature, c'est une attaque (start_combat ; le joueur le lance avec les commandes de combat) ; versé ou jeté ailleurs, take_item.",
                $"{gear.Name[l]} is thrown: at a creature, that is an attack (start_combat; the player throws it with the combat commands); poured or thrown elsewhere, take_item.")),
            StabilizeItemUse when self => LocalizedText.Create(l => l.Pick(
                $"{gear.Name[l]} stabilise une autre créature inconsciente à 0 point de vie : nomme-la dans « target ».",
                $"{gear.Name[l]} stabilizes another Unconscious creature at 0 Hit Points: name it in \"target\".")),
            HealItemUse when self && Sheet.CurrentHitPoints >= Stats().MaxHitPoints => new(
                $"{Sheet.Name} a déjà tous ses points de vie : la potion serait perdue.", $"{Sheet.Name} already has all their Hit Points: the potion would be wasted."),
            WeaponPoisonItemUse when Consumables.HasEffect(Sheet, Consumables.WeaponPoisonEffect) => new(
                "L’arme du personnage est déjà enduite de poison.", "The character’s weapon is already coated with poison."),
            WeaponPoisonItemUse when !PoisonableWeaponInHand() => new(
                "Il faut une arme perforante ou tranchante en main (le joueur l’équipe depuis sa fiche).", "A Piercing or Slashing weapon in hand is needed (the player equips it from their sheet)."),
            _ => null,
        };
    }

    private bool PoisonableWeaponInHand() =>
        Equipment.WeaponsInHand(Sheet, catalog).Any(w => w.DamageType is DamageType.Piercing or DamageType.Slashing);

    private GmActionResult ApplyUseItem(GmAction action)
    {
        ValidateUseItem(action, out var item);
        var gear = item!;
        var target = action.GetText("target");
        bool self = IsSelf(target);
        // Healing dice: the player confirms the roll, like a healing spell.
        if (gear.Use is HealItemUse heal)
            return new GmRollRequired(LocalizedText.Create(l => $"{gear.Name[l]} ({heal.Dice})" + (self ? "" : l.Pick($" pour {target}", $" for {target}"))));

        Sheet = Consumables.Spend(Sheet, gear);
        LocalizedText note;
        switch (gear.Use)
        {
            case AntitoxinItemUse when self:
                Sheet = Consumables.WithEffect(Sheet, Consumables.AntitoxinEffect);
                note = LocalizedText.Create(l => l.Pick($"{Sheet.Name} boit {gear.Name[l]} : Avantage aux jets de sauvegarde contre l’état Empoisonné pendant 1 heure.",
                    $"{Sheet.Name} drinks {gear.Name[l]}: Advantage on saving throws against the Poisoned condition for 1 hour."));
                break;
            case AntitoxinItemUse when PartyMember(target) is { } drinker:
                drinker.Sheet = Consumables.WithEffect(drinker.Sheet, Consumables.AntitoxinEffect);
                note = LocalizedText.Create(l => l.Pick($"{drinker.Name} boit {gear.Name[l]} : Avantage aux jets de sauvegarde contre l’état Empoisonné pendant 1 heure.",
                    $"{drinker.Name} drinks {gear.Name[l]}: Advantage on saving throws against the Poisoned condition for 1 hour."));
                break;
            case AntitoxinItemUse:
                note = LocalizedText.Create(l => l.Pick($"{target} boit {gear.Name[l]} : Avantage aux jets de sauvegarde contre l’état Empoisonné pendant 1 heure.",
                    $"{target} drinks {gear.Name[l]}: Advantage on saving throws against the Poisoned condition for 1 hour."));
                break;
            case WeaponPoisonItemUse poison:
                Sheet = Consumables.WithEffect(Sheet, Consumables.WeaponPoisonEffect);
                note = LocalizedText.Create(l => l.Pick($"{Sheet.Name} enduit son arme de {gear.Name[l]} : son prochain coup perforant ou tranchant (dans la minute) inflige {poison.Dice} dégâts de poison de plus.",
                    $"{Sheet.Name} coats their weapon with {gear.Name[l]}: its next Piercing or Slashing hit (within a minute) deals {poison.Dice} more Poison damage."));
                break;
            default: // Healer's Kit
            {
                var left = Sheet.Inventory.Any(e => e.ItemId == gear.Id) ? Consumables.UsesLeft(Sheet, gear) ?? gear.Use!.Uses : 0;
                note = LocalizedText.Create(l => l.Pick($"{gear.Name[l]} : {target} est stabilisé (0 point de vie, plus de jets de sauvegarde contre la mort)",
                        $"{gear.Name[l]}: {target} is Stable (0 Hit Points, no more death saving throws)")
                    + (left > 0 ? l.Pick($" — {left} utilisation(s) restante(s).", $" — {left} use(s) left.") : l.Pick(" — la trousse est épuisée.", " — the kit is used up.")));
                break;
            }
        }
        return new GmActionApplied(note);
    }

    /// <summary>A potion of the GM's use_item, rolled after the player confirmed: the item is used up, the Hit Points regained.</summary>
    private GmRollResolution UseItemWithRoll(GmAction action, IRandomSource random)
    {
        ValidateUseItem(action, out var item);
        var gear = item!;
        var target = action.GetText("target");
        bool self = IsSelf(target);
        Sheet = Consumables.Spend(Sheet, gear);
        var (roll, healed) = DrinkHealing(gear, random, self);
        var member = self ? null : PartyMember(target);
        if (member is not null)
            healed = member.ReceiveHealing(Math.Max(0, roll.Total));
        var detail = LocalizedText.Create(l => $"{gear.Name[l]}{l.Pick(" : ", ": ")}{roll.Describe(l)}" + (self
            ? l.Pick($" → +{healed} PV ({Sheet.CurrentHitPoints}/{Stats().MaxHitPoints}).", $" → +{healed} HP ({Sheet.CurrentHitPoints}/{Stats().MaxHitPoints}).")
            : member is not null ? HealedText(member, healed)[l]
            : l.Pick($" points de vie rendus à {target}.", $" Hit Points restored to {target}.")));
        return new GmRollResolution(detail, detail, null);
    }

    /// <summary>Rolls a healing consumable's dice; for the character (<paramref name="self"/>) the Hit Points are regained.</summary>
    private (DiceRollResult Roll, int Healed) DrinkHealing(GearDefinition gear, IRandomSource random, bool self)
    {
        var roll = new DiceRoller(random).Roll(DiceExpression.Parse(((HealItemUse)gear.Use!).Dice));
        if (!self)
            return (roll, 0);
        int healed = Math.Min(Math.Max(0, roll.Total), Stats().MaxHitPoints - Sheet.CurrentHitPoints);
        Sheet = Sheet with { CurrentHitPoints = Sheet.CurrentHitPoints + healed };
        if (Sheet.CurrentHitPoints > 0 && Sheet.ActiveConditions.Contains(Condition.Unconscious))
            Sheet = Sheet with { ActiveConditions = Sheet.ActiveConditions.Where(c => c != Condition.Unconscious).ToList() };
        return (roll, healed);
    }

    /// <summary>"use &lt;item&gt;" from the sheet, outside fights, for the character: a potion, Antitoxin, Basic Poison.</summary>
    private (CharacterSheet Sheet, LocalizedText Note) UseFromSheet(string name, IRandomSource? random)
    {
        var gear = Consumables.Find(Sheet, catalog, name);
        if (gear.Use is ThrownItemUse)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"{gear.Name[l]} se lance sur un adversaire, en combat (lancer {gear.Id} <adversaire>).", $"{gear.Name[l]} is thrown at an enemy, in a fight (throw {gear.Id} <enemy>).")));
        if (gear.Use is StabilizeItemUse)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"{gear.Name[l]} stabilise une autre créature : dites au MJ qui vous soignez.", $"{gear.Name[l]} stabilizes another creature: tell the GM whom you tend.")));
        var action = GmAction.Create(UseItem, new { item = gear.Id, target = SelfTarget.English });
        if (ValidateUseItem(action, out _) is { } error)
            throw new LocalizedException(error);
        if (gear.Use is not HealItemUse)
            return (Sheet, ((GmActionApplied)ApplyUseItem(action)).Note);
        if (random is null)
            throw new InvalidOperationException("A healing item needs dice.");
        Sheet = Consumables.Spend(Sheet, gear);
        var (roll, healed) = DrinkHealing(gear, random, self: true);
        return (Sheet, LocalizedText.Create(l => $"{gear.Name[l]}{l.Pick(" : ", ": ")}{roll.Describe(l)}"
            + l.Pick($" → +{healed} PV ({Sheet.CurrentHitPoints}/{Stats().MaxHitPoints}).", $" → +{healed} HP ({Sheet.CurrentHitPoints}/{Stats().MaxHitPoints}).")));
    }

    /// <summary>
    /// The button of a consumable's line: in a fight, a Bonus Action item usable now (a fight command, green; flasks are
    /// thrown from each enemy's buttons); outside fights, what the character can use on themselves right now.
    /// </summary>
    private IReadOnlyList<SheetCommand> ConsumableCommands(GearDefinition item)
    {
        if (_fight is { } fight)
            return item.Use is not ThrownItemUse && fight.CanUseItem(item.Id) is null
                ? [new SheetCommand(Consumables.Verb(item), $"use {item.Id}", Consumables.Summary(item), CommandColor.Green)]
                : [];
        if (item.Use is ThrownItemUse or StabilizeItemUse)
            return [];
        return ValidateUseItem(GmAction.Create(UseItem, new { item = item.Id, target = SelfTarget.English }), out _) is null
            ? [new SheetCommand(Consumables.Verb(item), $"use {item.Id}", Consumables.Summary(item))]
            : [];
    }

    private static LocalizedText ItemEffectName(string effect) => effect switch
    {
        Consumables.AntitoxinEffect => new("Antidote (Avantage aux JS contre l’état Empoisonné)", "Antitoxin (Advantage on saves against the Poisoned condition)"),
        Consumables.WeaponPoisonEffect => new("Arme enduite de poison (+1d4 poison au prochain coup)", "Weapon coated with poison (+1d4 Poison on the next hit)"),
        _ => LocalizedText.Invariant(effect),
    };

    /// <summary>"Effets d’objets : …" for the GM's character sheet, or null.</summary>
    private string? ItemEffectsText(Language l) => Sheet.ItemEffects.Count == 0 ? null
        : l.Pick("Effets d’objets : ", "Item effects: ") + string.Join(", ", Sheet.ItemEffects.Select(e => ItemEffectName(e)[l])) + ".";

    /// <summary>Words of a player using an item ("je bois ma potion", "I drink the antitoxin").</summary>
    private static readonly HashSet<string> UseWords = new(StringComparer.Ordinal)
    {
        "bois", "boit", "boire", "buvons", "bu", "avale", "avaler", "utilise", "utiliser", "applique", "appliquer", "enduis", "enduit", "enduire",
        "mange", "manger", "drink", "drinks", "quaff", "quaffs", "gulp", "use", "uses", "apply", "applies", "coat", "coats", "eat", "eats",
    };

    /// <summary>
    /// A carried consumable (potion, Antitoxin, poison, Healer's Kit) the player uses in their input ("je bois ma potion")
    /// with neither use_item nor a place in "remaining": the potion is otherwise narrated without its effect. A fight started
    /// by the answer covers it (items are used with the fight's commands).
    /// </summary>
    private LocalizedText? MissedConsumable(string[] words, IReadOnlyList<GmAction> actions, IReadOnlyList<string> remaining)
    {
        if (!words.Any(UseWords.Contains) || actions.Any(a => a.Type == StartCombat))
            return null;
        var used = actions.Where(a => a.Type == UseItem).Select(a => FindCatalogItem(a.GetString("item") ?? "")).OfType<ItemDefinition>().ToHashSet();
        var later = remaining.Select(Words).ToList();
        var missed = Consumables.Carried(Sheet, catalog).Select(c => c.Item)
            .Where(i => i.Use is not ThrownItemUse && !used.Contains(i))
            .Where(i => ItemNames(i).Any(name => Contains(words, name)) && !later.Any(r => ItemNames(i).Any(name => Contains(r, name))))
            .ToList();
        if (missed.Count == 0)
            return null;
        return LocalizedText.Create(l =>
        {
            var names = string.Join(", ", missed.Select(i => l.Pick($"« {i.Name[l]} »", $"\"{i.Name[l]}\"")));
            return l.Pick(
                $"le joueur utilise {names} : ajoute l'action {UseItem} (le moteur applique l'effet et retire l'objet), ou mets-le dans « remaining » s'il vient après un jet, un combat ou un changement de scène. Si le personnage ne l'utilise pas, renvoie ta réponse telle quelle.",
                $"the player uses {names}: add the {UseItem} action (the engine applies the effect and removes the item), or put it in \"remaining\" if it comes after a roll, a fight or a scene change. If the character does not use it, send your answer again unchanged.");
        });

        // The full names, and their first word when it is telling enough ("potion", "antidote", "trousse").
        static IEnumerable<string[]> ItemNames(GearDefinition item)
        {
            foreach (var name in new[] { item.Name.French, item.Name.English }.Concat(item.Aliases))
            {
                var nameWords = Words(name);
                yield return nameWords;
                if (nameWords.Length > 1 && nameWords[0].Length >= 5)
                    yield return [nameWords[0]];
            }
        }
    }
}
