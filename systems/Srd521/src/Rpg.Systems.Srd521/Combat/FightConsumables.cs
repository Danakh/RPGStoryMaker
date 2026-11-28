using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Consumables in fights (player character only, see <see cref="Consumables"/>): drinking a potion or Antitoxin and coating
/// a weapon with Basic Poison (Bonus Action), throwing Acid, Alchemist's Fire, Holy Water or Oil in place of one attack of
/// the Attack action (the flask is taken into a free hand with the throw); then burning creatures and creatures covered in oil.
/// </summary>
public sealed partial class Fight
{
    /// <summary>The consumables the player character carries, with their quantity.</summary>
    public IReadOnlyList<(GearDefinition Item, int Quantity)> CarriedConsumables => Consumables.Carried(ActorSheet, _catalog);

    /// <summary>A carried consumable named by <paramref name="text"/> (id, name, alias, start of the name), or null.</summary>
    public GearDefinition? FindConsumable(string text)
    {
        try
        {
            return Consumables.Find(ActorSheet, _catalog, text);
        }
        catch (LocalizedException)
        {
            return null;
        }
    }

    // ───────────── Drinking, coating (Bonus Action) ─────────────

    /// <param name="targetId">
    /// A healing item given to another character of the party, or the Healer's Kit used on one who is dying; the creature an
    /// item forcing a save aims at (<see cref="SaveItemUse.SingleTarget"/>); null: the user.
    /// </param>
    /// <param name="cone">The Cone of an item forcing a save that has one (Gem of Brightness).</param>
    /// <param name="count">The charges spent by pipes calling creatures (Pipes of the Sewers); null: one, or none while some follow.</param>
    public LocalizedText? CanUseItem(string item, string? targetId = null, bool cone = false, int? count = null) =>
        PipesOf(item) is { } pipes ? Try(() => PreparePipes(pipes, count))
        : ScrollOf(item) is { } scroll ? CanCast(scroll.Spell, targetId, scroll: true)
        : SaveItemOf(item) is { } saveItem ? Try(() => PrepareSaveItem(saveItem, targetId, cone))
        : Try(() => PrepareUse(item, targetId));

    /// <summary>The carried item forcing a save that <paramref name="item"/> names, or null.</summary>
    private GearDefinition? SaveItemOf(string item) => FindConsumable(item) is { Use: SaveItemUse } gear ? gear : null;

    /// <summary>Whether using <paramref name="gear"/> takes the turn's action (Magic or Utilize action), not a Bonus Action.</summary>
    public static bool TakesAction(GearDefinition gear) => MagicAction(gear) || gear.Use is StabilizeItemUse or SaveItemUse or SummonItemUse or InvisibilityItemUse or CallItemUse;

    /// <summary>The Spell Scroll or the wand <paramref name="item"/> names among the carried ones (its spell), or null.</summary>
    private ScrollItemUse? ScrollOf(string item)
    {
        try
        {
            return Consumables.Find(ActorSheet, _catalog, item).Use switch
            {
                ScrollItemUse scroll => scroll,
                SpellItemUse wand => new ScrollItemUse(wand.Spell),
                _ => null,
            };
        }
        catch (LocalizedException)
        {
            return null;
        }
    }

    private (GearDefinition Gear, Combatant Target) PrepareUse(string item, string? targetId)
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer)
            throw new InvalidOperationException("Only party characters use items.");
        var gear = Consumables.Find(ActorSheet, _catalog, item);
        var target = targetId is null ? c : Find(targetId);
        if (!target.IsPlayer || target.Dead)
            throw new LocalizedException("Cible invalide : un membre du groupe.", "Invalid target: a member of the party.");
        if (Consumables.CannotUse(Stats(), gear) is { } unusable)
            throw new LocalizedException(unusable);
        if (target != c && (gear.Use is not (HealItemUse or StabilizeItemUse) || gear.Charges > 0))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{gear.Name[l]} ne s’utilise que sur soi.", $"{gear.Name[l]} is only used on oneself.")));
        if (gear.Use is StabilizeItemUse && targetId is null)
            target = Dying.FirstOrDefault(p => p != c) ?? c;
        if (target != c && RangeBetween(c, target) != CombatRange.Melee)
            throw new LocalizedException(OutOfReach(c, target));
        switch (gear.Use)
        {
            case ThrownItemUse:
                throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                    $"{gear.Name[l]} se lance sur un adversaire : lancer {gear.Id} <adversaire>.", $"{gear.Name[l]} is thrown at an enemy: throw {gear.Id} <enemy>.")));
            case StabilizeItemUse when target == c || target.HitPoints > 0 || target.Stable:
                throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                    $"{gear.Name[l]} stabilise une autre créature à 0 point de vie : personne à soigner dans ce combat.",
                    $"{gear.Name[l]} stabilizes another creature at 0 Hit Points: no one to tend in this fight.")));
            case StabilizeItemUse when c.ActionUsed:
                throw new LocalizedException("L’action de ce tour est déjà utilisée (action Utilisation).", "This turn’s action is already used (Utilize action).");
            case StabilizeItemUse:
                if (WildShapeBeast is not null)
                    throw new LocalizedException("Impossible en Forme sauvage.", "Impossible in Wild Shape.");
                return (gear, target);
            case SummonItemUse { Utilize: true } or InvisibilityItemUse when c.ActionUsed:
                throw new LocalizedException("L’action de ce tour est déjà utilisée (action Utilisation).", "This turn’s action is already used (Utilize action).");
            case LastingItemUse { ApplyMinutes: > 0, Poured: null } applied:
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{gear.Name[l]} s’applique en {applied.ApplyMinutes} minutes : pas en combat.",
                    $"{gear.Name[l]} takes {applied.ApplyMinutes} minutes to apply: not in a fight.")));
            case SpellSlotItemUse slotUse when MagicItems.RegainSlot(Stats(), slotUse.MaxLevel).Level is null:
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{c.Name[l]} n’a dépensé aucun emplacement de sort du niveau {slotUse.MaxLevel} ou moins.",
                    $"{c.Name[l]} has no expended spell slot of level {slotUse.MaxLevel} or lower.")));
            case HealItemUse when target.HitPoints >= target.MaxHitPoints:
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{target.Name[l]} a déjà tous ses points de vie.", $"{target.Name[l]} already has all their Hit Points.")));
            case AntitoxinItemUse when Consumables.HasEffect(ActorSheet, Consumables.AntitoxinEffect):
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{c.Name[l]} est déjà sous l’effet d’un antidote.", $"{c.Name[l]} is already under the effect of Antitoxin.")));
            case WeaponPoisonItemUse or PoisonItemUse { Type: PoisonKind.Injury } when Consumables.IsCoated(ActorSheet, _catalog):
                throw new LocalizedException("L’arme est déjà enduite de poison.", "The weapon is already coated with poison.");
            case WeaponPoisonItemUse or PoisonItemUse { Type: PoisonKind.Injury } when !PoisonableWeaponInHand():
                throw new LocalizedException("Il faut une arme perforante ou tranchante en main à enduire.", "A Piercing or Slashing weapon in hand is needed to coat it.");
            case PoisonItemUse { Type: not PoisonKind.Injury } other:
                throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                    $"{gear.Name[l]} est un poison par {Poisons.KindName(other.Type)[l]} : il se donne hors combat (une boisson, une poudre, un objet enduit).",
                    $"{gear.Name[l]} is an {Poisons.KindName(other.Type)[l]} poison: it is given outside fights (a drink, a powder, a coated object).")));
        }
        if (WildShapeBeast is not null)
            throw new LocalizedException("Impossible en Forme sauvage.", "Impossible in Wild Shape.");
        if (MagicAction(gear))
        {
            if (c.ActionUsed)
                throw new LocalizedException("L’action de ce tour est déjà utilisée (action Magie).", "This turn’s action is already used (Magic action).");
            return (gear, target);
        }
        if (c.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
        return (gear, target);
    }

    /// <summary>A magic item used with the Magic action (Pearl of Power, Periapt of Health), not a Bonus Action.</summary>
    private static bool MagicAction(GearDefinition gear) => gear.Use is SpellSlotItemUse or SummonItemUse or LastingItemUse { Magic: true } or LastingItemUse { Poured: not null }
        || gear.Use is HealItemUse && gear.Charges > 0;

    private bool PoisonableWeaponInHand() =>
        Equipment.WeaponsInHand(ActorSheet, _catalog).Any(w => w.DamageType is DamageType.Piercing or DamageType.Slashing);

    /// <summary>
    /// Drinks a potion or Antitoxin, eats a Goodberry or coats the weapon in hand with Basic Poison: a Bonus Action. A healing
    /// item may be given to another character of the party (<paramref name="targetId"/>, a Bonus Action too); the Healer's Kit
    /// stabilizes a dying one (Utilize action).
    /// </summary>
    public void UseItem(string item, string? targetId = null, bool cone = false, int? count = null)
    {
        if (PipesOf(item) is { } pipes)
        {
            PlayPipes(pipes, count);
            return;
        }
        if (SaveItemOf(item) is { } saveItem)
        {
            UseSaveItem(saveItem, targetId, cone);
            return;
        }
        // A Spell Scroll is read: its spell is cast.
        if (ScrollOf(item) is { } scroll)
        {
            CastSpell(scroll.Spell, targetId, scroll: true);
            return;
        }
        var (gear, target) = PrepareUse(item, targetId);
        var c = Current;
        if (gear.Use is StabilizeItemUse or InvisibilityItemUse || MagicAction(gear))
            UseAction();
        else
            c.BonusActionUsed = true;
        ActorSheet = Consumables.Spend(ActorSheet, gear);
        switch (gear.Use)
        {
            case StabilizeItemUse:
                target.Stable = true;
                target.DeathSaveSuccesses = target.DeathSaveFailures = 0;
                Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} — {gear.Name[l]} (action Utilisation) : {target.Name[l]} est Stabilisé.",
                    $"{c.Name[l]} — {gear.Name[l]} (Utilize action): {target.Name[l]} is Stable.")));
                break;
            case HealItemUse heal:
            {
                var roll = new DiceRoller(_random).Roll(DiceExpression.Parse(heal.Dice));
                int healed = Heal(target, Math.Max(0, roll.Total));
                Say(LocalizedText.Create(l => $"{c.Name[l]} — {gear.Name[l]}{(target == c ? "" : " → " + target.Name[l])}{l.Pick(" : ", ": ")}{roll.Describe(l)}"
                    + l.Pick($" → +{healed} PV ({target.HitPoints}/{target.MaxHitPoints}).", $" → +{healed} HP ({target.HitPoints}/{target.MaxHitPoints}).")));
                break;
            }
            case ResistanceItemUse resist:
                ActorSheet = Consumables.WithEffect(ActorSheet, Consumables.ResistanceEffect(resist.DamageType));
                Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} boit {gear.Name[l]} : Résistance aux dégâts {RulesText.Name(resist.DamageType)[l].ToLowerInvariant()} pendant 1 heure.",
                    $"{c.Name[l]} drinks {gear.Name[l]}: Resistance to {RulesText.Name(resist.DamageType)[l]} damage for 1 hour.")));
                break;
            case LastingItemUse { Poured: not null } poured:
                Pour(gear, poured);
                break;
            case LastingItemUse:
                ActorSheet = Consumables.WithLastingEffect(ActorSheet, gear);
                Say(Consumables.LastingNote(c.Name, gear, MagicItems.ChargesLeft(ActorSheet, gear)));
                break;
            case SummonItemUse summon:
                SummonFromItem(gear, summon);
                break;
            case InvisibilityItemUse invisible:
                Disappear(gear, invisible);
                break;
            case SpellSlotItemUse slotUse:
            {
                var (regained, level) = MagicItems.RegainSlot(Stats(), slotUse.MaxLevel);
                ActorSheet = regained;
                Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} — {gear.Name[l]} (action Magie) : un emplacement de sort du niveau {level} regagné.",
                    $"{c.Name[l]} — {gear.Name[l]} (Magic action): one level {level} spell slot regained.")));
                break;
            }
            case AntitoxinItemUse:
                ActorSheet = Consumables.WithEffect(ActorSheet, Consumables.AntitoxinEffect);
                Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} boit {gear.Name[l]} : Avantage aux jets de sauvegarde contre l’état Empoisonné pendant 1 heure.",
                    $"{c.Name[l]} drinks {gear.Name[l]}: Advantage on saving throws against the Poisoned condition for 1 hour.")));
                break;
            case PoisonItemUse injury:
                ActorSheet = Consumables.WithCoating(ActorSheet, gear);
                Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} enduit son arme de {gear.Name[l]} : la prochaine créature qui en subit des dégâts perforants ou tranchants y est exposée ({Poisons.Effect(injury)[l]}).",
                    $"{c.Name[l]} coats their weapon with {gear.Name[l]}: the next creature taking Piercing or Slashing damage from it is exposed ({Poisons.Effect(injury)[l]}).")));
                break;
            case WeaponPoisonItemUse poison:
                ActorSheet = Consumables.WithEffect(ActorSheet, Consumables.WeaponPoisonEffect);
                Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} enduit son arme de {gear.Name[l]} : le prochain coup perforant ou tranchant inflige {poison.Dice} dégâts de poison de plus.",
                    $"{c.Name[l]} coats their weapon with {gear.Name[l]}: the next Piercing or Slashing hit deals {poison.Dice} more Poison damage.")));
                break;
        }
    }

    /// <summary>
    /// Dust of Disappearance thrown into the air (Utilize action, the dust is already spent): the user and every creature in its
    /// band within the dust's Emanation (the melee band), whatever its side, have the Invisible condition for the rolled minutes;
    /// a party character keeps it as the item's effect on the clock, another creature until it acts (<see cref="MonsterActed"/>).
    /// </summary>
    private void Disappear(GearDefinition gear, InvisibilityItemUse use)
    {
        var c = Current;
        var roll = new DiceRoller(_random).Roll(DiceExpression.Parse(use.Minutes));
        int minutes = Math.Max(1, roll.Total);
        var touched = _order.Where(o => !o.Dead && o.HitPoints > 0 && !Absent(o) && (o == c || RangeBetween(c, o) == CombatRange.Melee)).ToList();
        foreach (var o in touched)
        {
            if (o.IsPlayer)
                As(o, () => ActorSheet = Consumables.WithItemInvisibility(ActorSheet, gear, minutes));
            else
                o.ItemInvisible = true;
            o.Conditions = o.Conditions.With(Condition.Invisible);
        }
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} lance {gear.Name[l]} en l’air (action Utilisation) : ", $"{c.Name[l]} throws {gear.Name[l]} into the air (Utilize action): ")
            + string.Join(", ", touched.Select(o => o.Name[l])) + l.Pick(touched.Count > 1 ? " Invisibles pendant " : " Invisible pendant ", " Invisible for ")
            + $"{use.Minutes} [{string.Join(", ", roll.Terms.SelectMany(t => t.Dice).Select(d => d.Value))}] = {minutes} minute{(minutes > 1 ? "s" : "")}"
            + l.Pick(" (jusqu’à ce que chacun attaque, inflige des dégâts ou lance un sort).", " (until each one attacks, deals damage or casts a spell).")));
    }

    /// <summary>Basic Poison on the weapon: a Piercing or Slashing weapon hit that dealt damage adds its Poison damage, then it is gone.</summary>
    private void WeaponPoisonDamage(Combatant attacker, AttackOption option, Combatant target, int dealt, bool critical)
    {
        if (attacker.IsPlayer && dealt > 0 && !target.Dead && option.ItemId is not null && option.SpellId is null
            && option.DamageType is DamageType.Piercing or DamageType.Slashing && Consumables.CoatedPoison(ActorSheet, _catalog) is { Use: PoisonItemUse injury } coated)
        {
            ActorSheet = Consumables.WithoutEffect(ActorSheet, coated.Id);
            DeliverPoison(attacker, coated, injury, target);
            return;
        }
        if (!attacker.IsPlayer || dealt <= 0 || target.Dead || option.ItemId is null || option.SpellId is not null
            || option.DamageType is not (DamageType.Piercing or DamageType.Slashing) || !Consumables.HasEffect(ActorSheet, Consumables.WeaponPoisonEffect)
            || _catalog.Items.Values.OfType<GearDefinition>().FirstOrDefault(i => i.Use is WeaponPoisonItemUse) is not { Use: WeaponPoisonItemUse poison } gear)
            return;
        ActorSheet = Consumables.WithoutEffect(ActorSheet, Consumables.WeaponPoisonEffect);
        var (value, text) = RollDamage(DiceExpression.Parse(poison.Dice), critical, greatWeapon: false);
        Damage(attacker, ItemSource(gear.Id, gear.Name, DamageType.Poison), target, value, DamageType.Poison, critical, LocalizedText.Create(l => $"{gear.Name[l]} {text}"));
    }

    /// <summary>
    /// An injury poison delivered by a hit (<see cref="PoisonItemUse"/>): the target's Constitution saving throw, the poison's
    /// damage, the Poisoned condition (for the rest of the fight: none of the SRD's injury poisons lasts less) and, failed by 5
    /// or more for Spider's Sting, Unconscious until damage or a shake wakes it (<see cref="Combatant.PoisonSleep"/>).
    /// </summary>
    private void DeliverPoison(Combatant attacker, GearDefinition gear, PoisonItemUse poison, Combatant target)
    {
        var result = RollSave(target, Ability.Constitution, poison.Dc, poison.Poisoned ? Condition.Poisoned : null);
        Say(LocalizedText.Create(l => $"  {gear.Name[l]}{l.Pick(" : ", ": ")}" + D20TestText.Describe(result, SaveLabel(target, Ability.Constitution))[l]));
        bool failed = result.Success != true;
        if (poison.Damage is not null && (failed || poison.HalfOnSuccess))
        {
            var (value, text) = RollDamage(DiceExpression.Parse(poison.Damage), false, greatWeapon: false);
            if (!failed)
                value /= 2;
            Damage(attacker, ItemSource(gear.Id, gear.Name, DamageType.Poison), target, value, DamageType.Poison, false,
                LocalizedText.Create(l => $"{gear.Name[l]} {text}" + (failed ? "" : l.Pick(", moitié", ", half"))));
        }
        if (!failed || target.Dead || !poison.Poisoned)
            return;
        bool had = target.Conditions.Has(Condition.Poisoned);
        Inflict(target, Condition.Poisoned, gear.Name);
        if (!target.Conditions.Has(Condition.Poisoned) || had && poison.While is null)
            return;
        if (poison.While is { } also && poison.Dc - result.Total >= poison.WhileFailedBy && !target.Conditions.Has(also))
        {
            Inflict(target, also, gear.Name);
            if (also == Condition.Unconscious && target.Conditions.Has(Condition.Unconscious))
                target.PoisonSleep = gear.Id;
        }
    }

    /// <summary>A poison's sleep ends (damage, or a shake): Unconscious goes, Poisoned stays.</summary>
    internal void WakeFromPoison(Combatant c)
    {
        c.PoisonSleep = null;
        c.Conditions = c.Conditions.Without(Condition.Unconscious);
        Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} se réveille.", $"  {c.Name[l]} wakes up.")));
    }

    // ───────────── Throwing (one attack of the Attack action) ─────────────

    public LocalizedText? CanThrowItem(string item, string? targetId) => Try(() => PrepareThrow(item, targetId));

    private (GearDefinition Item, ThrownItemUse Use, Combatant Target) PrepareThrow(string item, string? targetId)
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer)
            throw new InvalidOperationException("Only the player character throws items.");
        var gear = Consumables.Find(ActorSheet, _catalog, item);
        if (gear.Use is not ThrownItemUse use)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{gear.Name[l]} ne se lance pas.", $"{gear.Name[l]} is not thrown.")));
        if (WildShapeBeast is not null)
            throw new LocalizedException("Impossible en Forme sauvage.", "Impossible in Wild Shape.");
        if (c.AttacksLeft == 0 && c.ActionUsed && !CanUseHasteAction)
            throw new LocalizedException("L’action de ce tour est déjà utilisée.", "This turn’s action is already used.");
        // A two-handed weapon can be held in one hand for the throw.
        if (Equipment.FreeHands(ActorSheet, _catalog) < 1 && !Equipment.WeaponsInHand(ActorSheet, _catalog).Any(w => Equipment.HandsOf(w) == 2))
            throw new LocalizedException("Il faut une main libre pour lancer : rangez d’abord une arme (manipulation) ou posez la torche.",
                "A free hand is needed to throw: put a weapon away first (manipulation) or set the torch down.");
        var living = Enemies.Where(e => !e.Dead).ToList();
        var target = targetId is not null ? Find(targetId)
            : living.Count == 1 ? living[0]
            : throw new LocalizedException("Précisez l’adversaire (numéro).", "Specify the enemy (number).");
        if (target.Dead || target.Side == c.Side)
            throw new LocalizedException("Cible invalide.", "Invalid target.");
        // Zones: the 20-foot throw reaches an enemy in melee or near (the near band stands for a few steps), not a far one.
        if (RangeOf(target) == CombatRange.Far)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"{target.Name[l]} est hors de portée ({RulesText.Distance(use.RangeFeet, l)}) : approchez-vous d’abord.",
                $"{target.Name[l]} is out of range ({RulesText.Distance(use.RangeFeet, l)}): move closer first.")));
        if (BehindTotalCover(target, RangeOf(target)) is { } hidden)
            throw new LocalizedException(hidden);
        if (use.Sight && !CanSee(c, target))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{c.Name[l]} ne voit pas {target.Name[l]}.", $"{c.Name[l]} cannot see {target.Name[l]}.")));
        return (gear, use, target);
    }

    /// <summary>
    /// Throws a flask or vial at an enemy in place of one attack of the Attack action (the first one starts the action):
    /// the target makes a Dexterity saving throw against 8 + Dexterity modifier + Proficiency Bonus, or suffers the effect.
    /// </summary>
    public void ThrowItem(string item, string? targetId)
    {
        var (gear, use, target) = PrepareThrow(item, targetId);
        var c = Current;
        if (c.AttacksLeft == 0)
        {
            if (c.ActionUsed)
            {
                // Haste: the Attack action with one attack only.
                c.HasteActionUsed = true;
                c.AttacksLeft = 1;
            }
            else
            {
                c.ActionUsed = true;
                c.AttacksLeft = Stats().AttacksPerAction;
            }
        }
        c.AttacksLeft--;
        ActorSheet = Consumables.Spend(ActorSheet, gear);
        int dc = Consumables.ThrowDc(Stats());
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} lance {gear.Name[l]} sur {target.Name[l]} (DD {dc}).", $"{c.Name[l]} throws {gear.Name[l]} at {target.Name[l]} (DC {dc}).")));
        var save = RollSave(target, Ability.Dexterity, dc, null);
        Say(LocalizedText.Create(l => "  " + D20TestText.Describe(save, SaveLabel(target, Ability.Dexterity))[l]));
        if (save.Success == true)
        {
            Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} l’évite.", $"  {target.Name[l]} avoids it.")));
            return;
        }
        if (use.Damage is { } damage && use.DamageType is { } type)
        {
            if (use.CreatureTypes.Count > 0 && !use.CreatureTypes.Any(t => target.Monster?.IsOfType(t) == true))
                Say(LocalizedText.Create(l => l.Pick(
                    $"  {target.Name[l]} n’est pas {string.Join(" ni ", use.CreatureTypes.Select(t => Consumables.CreatureType(t)[l]))} : sans effet.",
                    $"  {target.Name[l]} is not {string.Join(" nor ", use.CreatureTypes.Select(t => Consumables.CreatureType(t)[l]))}: no effect.")));
            else
            {
                var (value, text) = RollDamage(DiceExpression.Parse(damage), critical: false, greatWeapon: false);
                Damage(c, ItemSource(gear.Id, gear.Name, type), target, value, type, critical: false, LocalizedText.Invariant(text));
            }
        }
        if (use.Burning && !target.Dead)
        {
            target.Burning = true;
            Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} prend feu : 1d4 dégâts de feu au début de chacun de ses tours.",
                $"  {target.Name[l]} starts burning: 1d4 Fire damage at the start of each of its turns.")));
        }
        if (use.Oil && !target.Dead)
        {
            target.OiledUntilRound = Round + 10;
            Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} est couvert d’huile : les prochains dégâts de feu (1 minute) lui infligent 5 dégâts de feu de plus.",
                $"  {target.Name[l]} is covered in oil: the next Fire damage (1 minute) deals it 5 more Fire damage.")));
        }
        CheckOutcome();
    }

    // ───────────── Burning, oil ─────────────

    private static readonly LocalizedText BurningName = new("Embrasement", "Burning");

    /// <summary>Start of a burning creature's turn: 1d4 Fire damage.</summary>
    private void BurnAtTurnStart(Combatant c)
    {
        if (!c.Burning || c.Dead)
            return;
        var (value, text) = RollDamage(DiceExpression.Parse("1d4"), critical: false, greatWeapon: false);
        Damage(Player, ItemSource("burning", BurningName, DamageType.Fire), c, value, DamageType.Fire, critical: false,
            LocalizedText.Create(l => $"{BurningName[l]} {text}"));
    }

    /// <summary>
    /// A burning monster with some wits (Intelligence 5 or more) spends its action putting the fire out: it drops Prone and
    /// rolls on the ground. Mindless ones (zombies, beasts) keep burning. Returns whether the turn was spent.
    /// </summary>
    private bool PutOutFire(Combatant c)
    {
        if (!c.Burning || c.Monster is not { } monster || monster.Abilities[Ability.Intelligence] < 5)
            return false;
        c.Burning = false;
        c.Conditions = c.Conditions.With(Condition.Prone);
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} se jette au sol et se roule pour éteindre les flammes (À terre).",
            $"{c.Name[l]} drops to the ground and rolls to put out the flames (Prone).")));
        return true;
    }

    /// <summary>Oil on <paramref name="target"/>: the Fire damage it just took sets it alight, 5 Fire damage more (once).</summary>
    private void IgniteOil(Combatant attacker, Combatant target, bool fire)
    {
        if (!fire || target.Dead || target.OiledUntilRound < Round)
            return;
        target.OiledUntilRound = 0;
        var oil = new LocalizedText("Huile enflammée", "Burning oil");
        Damage(attacker, ItemSource("oil", oil, DamageType.Fire), target, 5, DamageType.Fire, critical: false, LocalizedText.Create(l => $"{oil[l]} 5"));
    }

    /// <summary>An option standing for a consumable in damage logs (no attack roll).</summary>
    private static AttackOption ItemSource(string id, LocalizedText name, DamageType type) => new()
    {
        Id = "item:" + id,
        Name = name,
        Melee = false,
        BuildTest = () => new D20TestSetup(new D20TestSpec(D20TestKind.AttackRoll, Ability.Dexterity)),
        DamageBonus = 0,
        DamageType = type,
    };
}
