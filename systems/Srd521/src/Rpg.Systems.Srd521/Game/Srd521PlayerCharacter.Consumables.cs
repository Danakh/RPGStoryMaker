using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;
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
        if (item.Use is not (ScrollItemUse or SpellItemUse) && Consumables.CannotUse(Stats(), item) is { } unusable)
            return unusable;
        return item.Use switch
        {
            ScrollItemUse => LocalizedText.Create(l => l.Pick(
                $"{gear.Name[l]} se lit : cast_spell avec le sort du parchemin et le mode « {ScrollMode.French} ».",
                $"{gear.Name[l]} is read: cast_spell with the scroll's spell and the mode \"{ScrollMode.English}\".")),
            SpellItemUse spellUse => LocalizedText.Create(l => l.Pick(
                $"{gear.Name[l]} lance un sort : cast_spell avec {string.Join(" ou ", spellUse.Spells.Select(s => $"« {catalog.Spells.GetValueOrDefault(s)?.Name[l] ?? s} »"))} et le mode « {ScrollMode.French} ».",
                $"{gear.Name[l]} casts a spell: cast_spell with {string.Join(" or ", spellUse.Spells.Select(s => $"\"{catalog.Spells.GetValueOrDefault(s)?.Name[l] ?? s}\""))} and the mode \"{ScrollMode.English}\".")),
            HealItemUse or SpellSlotItemUse or LastingItemUse { Magic: true } when (gear.Charges > 0 || gear.Use is LastingItemUse) && !self => LocalizedText.Create(l => l.Pick(
                $"{gear.Name[l]} ne sert qu’à son porteur.", $"{gear.Name[l]} only serves its wearer.")),
            SpellSlotItemUse slotUse when MagicItems.RegainSlot(Stats(), slotUse.MaxLevel).Level is null => LocalizedText.Create(l => l.Pick(
                $"{Sheet.Name} n’a dépensé aucun emplacement de sort du niveau {slotUse.MaxLevel} ou moins.",
                $"{Sheet.Name} has no expended spell slot of level {slotUse.MaxLevel} or lower.")),
            ThrownItemUse when ObjectTarget(action.GetText("target")) is null => LocalizedText.Create(l => l.Pick(
                $"{gear.Name[l]} se lance : sur une créature, c'est une attaque (start_combat ; le joueur le lance avec les commandes de combat) ; sur un objet (une serrure, une porte, des cordes), target « objet : <l'objet> ».",
                $"{gear.Name[l]} is thrown: at a creature, that is an attack (start_combat; the player throws it with the combat commands); at an object (a lock, a door, ropes), target \"object: <the object>\".")),
            SaveItemUse => LocalizedText.Create(l => l.Pick(
                $"{gear.Name[l]} impose un jet de sauvegarde : sur des adversaires, c'est un combat (start_combat ; le joueur l'utilise avec les commandes de combat) ; sinon, raconte-le sans use_item.",
                $"{gear.Name[l]} forces a saving throw: against enemies, that is a fight (start_combat; the player uses it with the combat commands); otherwise, narrate it without use_item.")),
            SummonItemUse => LocalizedText.Create(l => l.Pick(
                $"{gear.Name[l]} invoque une créature qui combat : contre des adversaires, c'est un combat (start_combat ; le joueur l'utilise avec les commandes de combat) ; sinon, raconte-le sans use_item.",
                $"{gear.Name[l]} summons a creature that fights: against enemies, that is a fight (start_combat; the player uses it with the combat commands); otherwise, narrate it without use_item.")),
            CallItemUse => LocalizedText.Create(l => l.Pick(
                $"{gear.Name[l]} appelle des créatures qui combattent : contre des adversaires, c'est un combat (start_combat ; le joueur en joue avec les commandes de combat) ; sinon, raconte-le sans use_item (tu décides s'il y a assez de rats aux alentours).",
                $"{gear.Name[l]} calls creatures that fight: against enemies, that is a fight (start_combat; the player plays it with the combat commands); otherwise, narrate it without use_item (you decide whether enough rats are around).")),
            StabilizeItemUse when self =>LocalizedText.Create(l => l.Pick(
                $"{gear.Name[l]} stabilise une autre créature inconsciente à 0 point de vie : nomme-la dans « target ».",
                $"{gear.Name[l]} stabilizes another Unconscious creature at 0 Hit Points: name it in \"target\".")),
            HealItemUse when self && Sheet.CurrentHitPoints >= Stats().MaxHitPoints => new(
                $"{Sheet.Name} a déjà tous ses points de vie : la potion serait perdue.", $"{Sheet.Name} already has all their Hit Points: the potion would be wasted."),
            WeaponPoisonItemUse or PoisonItemUse { Type: PoisonKind.Injury } when Consumables.IsCoated(Sheet, catalog) => new(
                "L’arme du personnage est déjà enduite de poison.", "The character’s weapon is already coated with poison."),
            PoisonItemUse { Type: not PoisonKind.Injury } when self || PartyMember(action.GetText("target")) is not null => LocalizedText.Create(l => l.Pick(
                $"Un membre du groupe qui subit {gear.Name[l]} : hazard avec « poison » = « {gear.Name[l]} » (le moteur lance son jet de sauvegarde) ; use_item sert à l’administrer à un PNJ (target = son nom).",
                $"A member of the party subjected to {gear.Name[l]}: hazard with \"poison\" = \"{gear.Name[l]}\" (the engine rolls their saving throw); use_item gives it to an NPC (target = their name).")),
            WeaponPoisonItemUse or PoisonItemUse { Type: PoisonKind.Injury } when !PoisonableWeaponInHand() => new(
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
        // Dust of Disappearance: its duration is rolled once the player confirms.
        if (gear.Use is InvisibilityItemUse invisible)
            return new GmRollRequired(LocalizedText.Create(l => $"{gear.Name[l]} ({invisible.Minutes} minutes)"));
        // Healing dice: the player confirms the roll, like a healing spell.
        if (gear.Use is HealItemUse heal)
            return new GmRollRequired(LocalizedText.Create(l => $"{gear.Name[l]} ({heal.Dice})" + (self ? "" : l.Pick($" pour {target}", $" for {target}"))));
        // A flask thrown at an object: its damage is rolled once the player confirms (an object makes no saving throw).
        if (gear.Use is ThrownItemUse { Damage: { } damage, CreatureTypes.Count: 0 } thrown && ObjectTarget(target) is { } thing)
            return new GmRollRequired(LocalizedText.Create(l => l.Pick($"Lancer : {gear.Name[l]} sur {thing} ({damage} {RulesText.Name(thrown.DamageType!.Value)[l].ToLowerInvariant()})",
                $"Throw: {gear.Name[l]} at {thing} ({damage} {RulesText.Name(thrown.DamageType!.Value)[l]})")));

        Sheet = Consumables.Spend(Sheet, gear);
        LocalizedText note;
        switch (gear.Use)
        {
            case ResistanceItemUse resist:
            {
                var drinker = self ? this : PartyMember(target);
                if (drinker is not null)
                    drinker.Sheet = Consumables.WithEffect(drinker.Sheet, Consumables.ResistanceEffect(resist.DamageType));
                var who = drinker?.Name ?? target ?? Sheet.Name;
                note = LocalizedText.Create(l => l.Pick($"{who} boit {gear.Name[l]} : Résistance aux dégâts {RulesText.Name(resist.DamageType)[l].ToLowerInvariant()} pendant 1 heure.",
                    $"{who} drinks {gear.Name[l]}: Resistance to {RulesText.Name(resist.DamageType)[l]} damage for 1 hour."));
                break;
            }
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
            case ThrownItemUse { Oil: true } when ObjectTarget(target) is { } oiled:
                note = LocalizedText.Create(l => l.Pick($"{Sheet.Name} répand {gear.Name[l]} sur {oiled} : les prochains dégâts de feu qu'il subit dans la minute augmentent de 5.",
                    $"{Sheet.Name} splashes {gear.Name[l]} over {oiled}: the next Fire damage it takes within a minute increases by 5."));
                break;
            case ThrownItemUse when ObjectTarget(target) is { } untouched:
                note = LocalizedText.Create(l => l.Pick($"{Sheet.Name} jette {gear.Name[l]} sur {untouched} : sans effet sur un objet.",
                    $"{Sheet.Name} throws {gear.Name[l]} at {untouched}: no effect on an object."));
                break;
            case PoisonItemUse { Type: PoisonKind.Injury } injury:
                Sheet = Consumables.WithCoating(Sheet, gear);
                note = LocalizedText.Create(l => l.Pick($"{Sheet.Name} enduit son arme de {gear.Name[l]} : le poison reste actif jusqu’au prochain coup perforant ou tranchant ({Poisons.Effect(injury)[l]}).",
                    $"{Sheet.Name} coats their weapon with {gear.Name[l]}: the poison stays potent until the next Piercing or Slashing hit ({Poisons.Effect(injury)[l]})."));
                break;
            case PoisonItemUse given:
                note = LocalizedText.Create(l => l.Pick($"{Sheet.Name} administre {gear.Name[l]} à {target} ({Poisons.KindName(given.Type)[l]}) : {Poisons.Effect(given)[l]}. À toi de jouer son effet sur ce PNJ.",
                    $"{Sheet.Name} gives {gear.Name[l]} to {target} ({Poisons.KindName(given.Type)[l]}): {Poisons.Effect(given)[l]}. Yours to play its effect on that NPC."));
                break;
            case WeaponPoisonItemUse poison:
                Sheet = Consumables.WithEffect(Sheet, Consumables.WeaponPoisonEffect);
                note = LocalizedText.Create(l => l.Pick($"{Sheet.Name} enduit son arme de {gear.Name[l]} : son prochain coup perforant ou tranchant (dans la minute) inflige {poison.Dice} dégâts de poison de plus.",
                    $"{Sheet.Name} coats their weapon with {gear.Name[l]}: its next Piercing or Slashing hit (within a minute) deals {poison.Dice} more Poison damage."));
                break;
            case LastingItemUse:
            {
                var drinker = self ? this : PartyMember(target);
                if (drinker is not null)
                    drinker.Sheet = Consumables.WithLastingEffect(drinker.Sheet, gear);
                var who = drinker?.Name ?? target ?? Sheet.Name;
                note = Consumables.LastingNote(LocalizedText.Invariant(who), gear, MagicItems.ChargesLeft(Sheet, gear));
                break;
            }
            case SpellSlotItemUse slotUse:
            {
                var (regained, level) = MagicItems.RegainSlot(Stats(), slotUse.MaxLevel);
                Sheet = regained;
                note = LocalizedText.Create(l => l.Pick($"{Sheet.Name} utilise {gear.Name[l]} (action Magie) : un emplacement de sort du niveau {level} regagné ; l’objet resservira à l’aube.",
                    $"{Sheet.Name} uses {gear.Name[l]} (Magic action): one level {level} spell slot regained; the item works again at dawn."));
                break;
            }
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

    /// <summary>
    /// The object a flask is thrown at: the use_item target written "objet : la serrure" / "object: the lock" (the rest of
    /// the text); null when the target is a creature.
    /// </summary>
    internal static string? ObjectTarget(string? target)
    {
        if (target is null)
            return null;
        foreach (var prefix in new[] { "objet", "object" })
            if (target.TrimStart().StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && target.TrimStart()[prefix.Length..] is var rest
                && (rest.Length == 0 || rest[0] is ':' or ' '))
                return rest.TrimStart(':', ' ') is { Length: > 0 } thing ? thing : prefix;
        return null;
    }

    /// <summary>A potion of the GM's use_item, rolled after the player confirmed: the item is used up, the Hit Points regained.</summary>
    private GmRollResolution UseItemWithRoll(GmAction action, IRandomSource random)
    {
        ValidateUseItem(action, out var item);
        var gear = item!;
        var target = action.GetText("target");
        bool self = IsSelf(target);
        Sheet = Consumables.Spend(Sheet, gear);
        if (gear.Use is InvisibilityItemUse)
        {
            var dust = Disappear(gear, random);
            return new GmRollResolution(dust, dust, null);
        }
        if (gear.Use is ThrownItemUse thrown && ObjectTarget(target) is { } thing)
        {
            var damage = new DiceRoller(random).Roll(DiceExpression.Parse(thrown.Damage!));
            var type = RulesText.Name(thrown.DamageType!.Value);
            var hit = LocalizedText.Create(l => l.Pick($"{gear.Name[l]} lancé sur {thing} : {damage.Describe(l)} → {Math.Max(0, damage.Total)} dégâts {RulesText.Of(type[l].ToLowerInvariant())}",
                    $"{gear.Name[l]} thrown at {thing}: {damage.Describe(l)} → {Math.Max(0, damage.Total)} {type[l]} damage")
                + (thrown.Burning ? l.Pick(" ; l'objet prend feu (1d4 dégâts de feu par round tant qu'on ne l'éteint pas).", "; the object catches fire (1d4 Fire damage each round until put out).") : "."));
            var forGm = LocalizedText.Create(l => hit[l] + l.Pick(
                " Un objet n'a pas de jet de sauvegarde ; à toi de dire s'il cède, selon sa solidité (SRD « Objets » : CA 11 à 19, PV selon sa taille, fragile ou résistant).",
                " An object makes no saving throw; you say whether it gives way, by its toughness (SRD \"Objects\": AC 11 to 19, HP by its size, fragile or resilient)."));
            return new GmRollResolution(hit, forGm, null);
        }
        var (roll, healed) = DrinkHealing(gear, random, self);
        var member = self ? null : PartyMember(target);
        if (member is not null)
            healed = member.ReceiveHealing(Math.Max(0, roll.Total));
        var detail = LocalizedText.Create(l => $"{gear.Name[l]}{l.Pick(" : ", ": ")}{roll.Describe(l)}" + (self && Sheet.CannotRegainHitPoints ? HealedText(this, healed)[l]
            : self ? l.Pick($" → +{healed} PV ({Sheet.CurrentHitPoints}/{Stats().MaxHitPoints}).", $" → +{healed} HP ({Sheet.CurrentHitPoints}/{Stats().MaxHitPoints}).")
            : member is not null ? HealedText(member, healed)[l]
            : l.Pick($" points de vie rendus à {target}.", $" Hit Points restored to {target}.")));
        return new GmRollResolution(detail, detail, null);
    }

    /// <summary>
    /// Dust of Disappearance thrown into the air outside fights (already spent): every member of the party has the Invisible
    /// condition for the rolled minutes (the item's effect on each sheet's clock), until they attack, deal damage or cast a spell.
    /// </summary>
    private LocalizedText Disappear(GearDefinition gear, IRandomSource random)
    {
        var use = (InvisibilityItemUse)gear.Use!;
        var roll = new DiceRoller(random).Roll(DiceExpression.Parse(use.Minutes));
        int minutes = Math.Max(1, roll.Total);
        var members = PartyMembers.Where(m => !m.Sheet.Dead).ToList();
        foreach (var member in members)
            member.Sheet = Consumables.WithItemInvisibility(member.Sheet, gear, minutes);
        var names = string.Join(", ", members.Select(m => m.Name));
        return LocalizedText.Create(l => l.Pick($"{Sheet.Name} lance {gear.Name[l]} en l’air : {names} et chaque créature ou objet à {RulesText.Distance(use.RadiusFeet, l)} deviennent Invisibles pendant ",
                $"{Sheet.Name} throws {gear.Name[l]} into the air: {names} and each creature or object within {RulesText.Distance(use.RadiusFeet, l)} have the Invisible condition for ")
            + $"{use.Minutes} [{string.Join(", ", roll.Terms.SelectMany(t => t.Dice).Select(d => d.Value))}] = {minutes} minute{(minutes > 1 ? "s" : "")}"
            + l.Pick(" ; l’état prend fin pour une créature dès qu’elle attaque, inflige des dégâts ou lance un sort.", "; it ends for a creature right after it attacks, deals damage or casts a spell."));
    }

    /// <summary>Rolls a healing consumable's dice; for the character (<paramref name="self"/>) the Hit Points are regained.</summary>
    private (DiceRollResult Roll, int Healed) DrinkHealing(GearDefinition gear, IRandomSource random, bool self)
    {
        var roll = new DiceRoller(random).Roll(DiceExpression.Parse(((HealItemUse)gear.Use!).Dice));
        if (!self)
            return (roll, 0);
        return (roll, ReceiveHealing(Math.Max(0, roll.Total)));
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
        if (gear.Use is ScrollItemUse or SpellItemUse)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"{gear.Name[l]} lance un sort : dites au MJ quel sort vous lancez.", $"{gear.Name[l]} casts a spell: tell the GM which spell you cast.")));
        var action = GmAction.Create(UseItem, new { item = gear.Id, target = SelfTarget.English });
        if (ValidateUseItem(action, out _) is { } error)
            throw new LocalizedException(error);
        if (gear.Use is not (HealItemUse or InvisibilityItemUse))
            return (Sheet, ((GmActionApplied)ApplyUseItem(action)).Note);
        if (random is null)
            throw new InvalidOperationException("A healing item needs dice.");
        Sheet = Consumables.Spend(Sheet, gear);
        if (gear.Use is InvisibilityItemUse)
            return (Sheet, Disappear(gear, random));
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
                ? [new SheetCommand(Consumables.Verb(item), $"use {item.Id}", Consumables.Summary(item), item.Use is ScrollItemUse ? CommandColor.Orange : CommandColor.Green)]
                : [];
        if (item.Use is ThrownItemUse or StabilizeItemUse or ScrollItemUse or SpellItemUse)
            return [];
        return ValidateUseItem(GmAction.Create(UseItem, new { item = item.Id, target = SelfTarget.English }), out _) is null
            ? [new SheetCommand(Consumables.Verb(item), $"use {item.Id}", Consumables.Summary(item))]
            : [];
    }

    private LocalizedText ItemEffectName(string effect) => effect switch
    {
        _ when catalog.Items.GetValueOrDefault(effect) is GearDefinition { Use: LastingItemUse lasting } potion
            => LocalizedText.Create(l => $"{potion.Name[l]} ({string.Join(", ", lasting.Grants.Select(g => Consumables.GrantName(g)[l]))})"),
        _ when effect.StartsWith("resistance:", StringComparison.Ordinal) && Enum.TryParse<DamageType>(effect["resistance:".Length..], ignoreCase: true, out var resisted)
            => LocalizedText.Create(l => l.Pick($"Résistance aux dégâts {RulesText.Name(resisted)[l].ToLowerInvariant()}", $"Resistance to {RulesText.Name(resisted)[l]} damage")),
        Consumables.AntitoxinEffect => new("Antidote (Avantage aux JS contre l’état Empoisonné)", "Antitoxin (Advantage on saves against the Poisoned condition)"),
        Consumables.WeaponPoisonEffect => new("Arme enduite de poison (+1d4 poison au prochain coup)", "Weapon coated with poison (+1d4 Poison on the next hit)"),
        _ when catalog.Items.GetValueOrDefault(effect) is GearDefinition { Use: PoisonItemUse coated } venom
            => LocalizedText.Create(l => l.Pick($"Arme enduite de {venom.Name[l]} ({Poisons.Effect(coated)[l]})", $"Weapon coated with {venom.Name[l]} ({Poisons.Effect(coated)[l]})")),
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
            .Where(i => i.Use is not (ThrownItemUse or ScrollItemUse) && !used.Contains(i))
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
