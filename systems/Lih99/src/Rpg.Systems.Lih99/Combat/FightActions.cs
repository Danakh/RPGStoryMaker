using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Lih99.Characters;
using Rpg.Systems.Lih99.Definitions;

namespace Rpg.Systems.Lih99.Combat;

/// <summary>What a member does on their turn, the hero's commands, and the end of the fight.</summary>
public sealed partial class Fight
{
    /// <summary>The skills that are a weapon attack, the hardest first.</summary>
    internal static readonly IReadOnlyList<string> Strikes = ["royal-strike", "savage-strike", "slash", "power-strike", "pent-up-strike"];

    // ───── Actions of a member (checked, then done) ─────

    /// <summary>Why a member cannot use a skill now; null when they can.</summary>
    public LocalizedText? CannotUse(Fighter member, string skillId)
    {
        var stats = StatsOf(member);
        var skill = Catalog.Instance.Skill(skillId);
        if (!stats.Has(skillId))
            return LocalizedText.Create(l => l.Pick($"{member.Name[l]} n'a pas la compétence {skill.Name[l]}.", $"{member.Name[l]} does not have the skill {skill.Name[l]}."));
        if (skill.Cost is null || skillId == "make-remedy")
            return LocalizedText.Create(l => l.Pick($"{skill.Name[l]} ne sert pas en combat.", $"{skill.Name[l]} is of no use in a fight."));
        if (stats.MagicPoints < skill.CostAt(stats.Rank))
            return LocalizedText.Create(l => l.Pick($"{skill.Name[l]} coûte {skill.CostAt(stats.Rank)} PM, il en reste {stats.MagicPoints}.", $"{skill.Name[l]} costs {skill.CostAt(stats.Rank)} MP, {stats.MagicPoints} left."));
        if (skillId == "slash" && stats.Sheet.Weapon is not { Weapon: "sword" })
            return LocalizedText.Create(l => l.Pick($"{skill.Name[l]} demande une épée.", $"{skill.Name[l]} asks for a sword."));
        if (skillId == "pent-up-strike" && stats.Sheet.Abstinence == 0)
            return LocalizedText.Create(l => l.Pick($"{skill.Name[l]} demande au moins un jour plein sans aucun plaisir.", $"{skill.Name[l]} asks for at least one full day without any pleasure."));
        if (skillId == "storm" && !OpponentsOf(member).Any(o => o.IsMonster))
            return LocalizedText.Create(l => l.Pick($"{skill.Name[l]} n'agit que sur les monstres.", $"{skill.Name[l]} only works on monsters."));
        return Strikes.Contains(skillId) ? CannotAttack(member) : null;
    }

    internal void Attack(Fighter member, Fighter target, string? skillId = null)
    {
        if (skillId is not null)
            Refuse(CannotUse(member, skillId));
        Refuse(CannotReach(member, target));
        Strike(member, target, skillId is null ? null : Catalog.Instance.Skill(skillId));
    }

    internal void Cast(Fighter member, string skillId, Fighter? target = null, Element? element = null, bool greater = false, bool raw = false)
    {
        Refuse(CannotUse(member, skillId));
        var kind = skillId switch { "bolt" => ChantKind.Bolt, "storm" => ChantKind.Storm, "heal" => ChantKind.Heal, "wall" => ChantKind.Wall, "purification" => ChantKind.Purification, _ => ChantKind.GroupHeal };
        if (raw)
        {
            if (!StatsOf(member).Has("raw-magic") || kind is not (ChantKind.Bolt or ChantKind.Storm))
                Refuse(new("Seule la Magie brute du Sage lance un Trait ou une Tempête sans élément.", "Only a Sage's Raw Magic casts a Bolt or a Storm without element."));
            Declare(member, kind, target, null, Catalog.Instance.Skill(skillId), greater, raw: true);
            return;
        }
        bool elemental = kind is ChantKind.Bolt or ChantKind.Storm or ChantKind.Wall;
        Refuse(elemental ? CannotChant(member, skillId, element ?? Element.Fire, greater) : greater ? CannotHealMore(member, kind) : null);
        Declare(member, kind, target, elemental ? element ?? Element.Fire : null, Catalog.Instance.Skill(skillId), greater);
    }

    /// <summary>Why a member cannot cast a Greater healing spell: only a Group Heal has one, for a High Priest; null when they can.</summary>
    public LocalizedText? CannotHealMore(Fighter member, ChantKind kind = ChantKind.GroupHeal)
    {
        var stats = StatsOf(member);
        var skill = Catalog.Instance.Skill("greater-group-heal");
        if (kind != ChantKind.GroupHeal)
            return new("Seuls Trait, Tempête, Mur et Soin de groupe ont un sort supérieur.", "Only Bolt, Storm, Wall and Group Heal have a Greater spell.");
        if (!stats.Has(skill.Id))
            return LocalizedText.Create(l => l.Pick($"{member.Name[l]} n'a pas la compétence {skill.Name[l]}.", $"{member.Name[l]} does not have the skill {skill.Name[l]}."));
        int cost = SpellCost(Catalog.Instance.Skill("group-heal"), stats.Rank, true);
        return stats.MagicPoints < cost ? LocalizedText.Create(l => l.Pick($"{skill.Name[l]} coûte {cost} PM, il en reste {stats.MagicPoints}.", $"{skill.Name[l]} costs {cost} MP, {stats.MagicPoints} left.")) : null;
    }

    /// <summary>Why a member cannot chant this spell in this element, Greater or not; null when they can (RULES.md, 4.6 and 6.3).</summary>
    public LocalizedText? CannotChant(Fighter member, string skillId, Element element, bool greater)
    {
        var stats = StatsOf(member);
        var skill = Catalog.Instance.Skill(skillId);
        if (element is Element.Thunder or Element.Ice && !stats.Has("high-elements"))
            return LocalizedText.Create(l => l.Pick($"{member.Name[l]} ne connaît pas l'élément {Terms.Name(element)[l]}.", $"{member.Name[l]} does not know the element {Terms.Name(element)[l]}."));
        if (!greater)
            return null;
        if (!stats.Has("greater-spells"))
            return LocalizedText.Create(l => l.Pick($"{member.Name[l]} ne connaît pas les sorts supérieurs.", $"{member.Name[l]} does not know Greater spells."));
        if (element is Element.Thunder or Element.Ice)
            return new("Un sort supérieur n'existe que dans les quatre premiers éléments.", "A Greater spell exists in the first four elements only.");
        int cost = SpellCost(skill, stats.Rank, true);
        return stats.MagicPoints < cost ? LocalizedText.Create(l => l.Pick($"{skill.Name[l]} supérieur coûte {cost} PM, il en reste {stats.MagicPoints}.", $"Greater {skill.Name[l]} costs {cost} MP, {stats.MagicPoints} left.")) : null;
    }

    /// <summary>Bulwark (RULES.md, 4.6): Defense + Rank for the whole side, this round and the two next; Sacred, spells and circles lose the Rank too.</summary>
    internal void Bulwark(Fighter member, bool sacred = false)
    {
        var skill = Catalog.Instance.Skill(sacred ? "sacred-bulwark" : "bulwark");
        Refuse(CannotUse(member, skill.Id));
        Pay(member, skill);
        int rank = StatsOf(member).Rank;
        _state.Ramparts.RemoveAll(r => r.Until < _state.Round);
        _state.Ramparts.Add(new Rampart(member.IsFoe, rank, _state.Round + 2, sacred));
        Say(LocalizedText.Create(l => l.Pick($"{member.Name[l]} lève un rempart ({skill.Name[l]}) : +{rank} en Défense pour tout {(member.IsFoe ? "son camp" : "le groupe")}{(sacred ? $", −{rank} aux dégâts des sorts et des cercles" : "")}, trois rounds.", $"{member.Name[l]} raises a bulwark ({skill.Name[l]}): +{rank} Defense for the whole {(member.IsFoe ? "side" : "party")}{(sacred ? $", −{rank} to the damage of spells and circles" : "")}, three rounds.")));
    }

    /// <summary>Slow World (two actions, +4 Evasion, then nausea) or Overdrive (the same two turns in a row, more weapon dice, no nausea): takes no action.</summary>
    internal void Hasten(Fighter member, bool overdrive)
    {
        var skill = Catalog.Instance.Skill(overdrive ? "overdrive" : "slow-world");
        Refuse(CannotUse(member, skill.Id));
        if (member.Spare > 0 || member.Overdrive > 0)
            Refuse(LocalizedText.Create(l => l.Pick($"Le monde ralentit déjà autour de {member.Name[l]}.", $"The world already slows down around {member.Name[l]}.")));
        Pay(member, skill);
        (member.Spare, member.Quickened) = (1, true);
        if (overdrive)
            member.Overdrive = 2;
        else
            member.Nausea = 2;
        Say(LocalizedText.Create(l => l.Pick($"Le monde ralentit autour de {member.Name[l]} ({skill.Name[l]}) : deux actions{(overdrive ? ", deux tours de suite" : " ce tour")}.", $"The world slows down around {member.Name[l]} ({skill.Name[l]}): two actions{(overdrive ? ", two turns in a row" : " this turn")}.")));
    }

    internal void Jinx(Fighter member, Fighter target)
    {
        var skill = Catalog.Instance.Skill("jinx");
        Refuse(CannotUse(member, skill.Id));
        Pay(member, skill);
        target.Jinxed = true;
        Say(LocalizedText.Create(l => l.Pick($"{member.Name[l]} porte la guigne à {target.Name[l]} ({skill.Name[l]}).", $"{member.Name[l]} jinxes {target.Name[l]} ({skill.Name[l]}).")));
    }

    /// <summary>A bonus spell of a hero from our world (RULES.md, 13.3): one whose MP they do not have simply does not happen.</summary>
    internal void CastBonus(Fighter member, string spell, Fighter? target)
    {
        var stats = StatsOf(member);
        var sheet = stats.Sheet;
        var name = Isekai.Find(spell)!.Name;
        if (sheet.Level(spell) == 0)
            Refuse(LocalizedText.Create(l => l.Pick($"{member.Name[l]} ne connaît pas {name[l]}.", $"{member.Name[l]} does not know {name[l]}.")));
        int cost = Isekai.SpellCost(spell, stats.Rank) ?? stats.MagicPoints;
        if (cost == 0 || stats.MagicPoints < cost)
            Refuse(LocalizedText.Create(l => l.Pick($"{name[l]} demande {cost} PM, il en reste {stats.MagicPoints} : le sort n'aurait pas lieu.", $"{name[l]} needs {cost} MP, {stats.MagicPoints} left: the spell would not happen.")));
        var character = CharacterOf(member);
        character.Sheet = sheet with { MissingMagicPoints = sheet.MissingMagicPoints + cost };
        // Attack magic: from Villager 5, it opens the Mage job.
        if (sheet.Jobs.GetValueOrDefault("villager")?.Level >= 5)
            member.Deeds.Add(Deeds.AttackMagic);
        var kind = spell switch { Isekai.Starfall => ChantKind.Starfall, Isekai.StellarBurst => ChantKind.StellarBurst, Isekai.TotalRelease => ChantKind.TotalRelease, _ => ChantKind.LawOf99 };
        Begin(member, new Chant(kind, target?.Id, null, Spent: cost));
        if (ShortChant(member, name, null, target))
            return;
        Say(LocalizedText.Create(l => l.Pick($"{member.Name[l]} commence à chanter : {name[l]}{(target is null ? "" : $" → {target.Name[l]}")}.", $"{member.Name[l]} begins to chant: {name[l]}{(target is null ? "" : $" → {target.Name[l]}")}.")));
    }

    /// <summary>A monster at 5 HP or less is let go: it slinks away, no XP, no loot.</summary>
    internal void Spare(Fighter member, Fighter target)
    {
        if (!target.IsMonster || target.HitPoints > SparedAt)
            Refuse(LocalizedText.Create(l => l.Pick($"{target.Name[l]} n'est pas assez affaibli pour qu'on l'épargne ({SparedAt} PV au plus).", $"{target.Name[l]} is not weak enough to be spared ({SparedAt} HP at most).")));
        var species = target.Monster.Species.Id;
        var sheet = StatsOf(member).Sheet;
        if (sheet.Kills.GetValueOrDefault(species) + member.Deeds.Count(d => d == KillPrefix + species) >= TamerKills)
            member.Deeds.Add(Deeds.TamerMercy);
        target.Fled = true;
        Say(LocalizedText.Create(l => l.Pick($"{member.Name[l]} épargne {target.Name[l]}, qui s'éloigne sans se retourner.", $"{member.Name[l]} spares {target.Name[l]}, which slinks away without looking back.")));
        CheckOver();
    }

    public const int SparedAt = 5, TamerKills = 100;

    /// <summary>A Bulwark (a Sacred one, when asked) already stands over this member's side.</summary>
    public bool Sheltered(Fighter member, bool sacred = false) => _state.Ramparts.Any(r => r.Foes == member.IsFoe && r.Until >= _state.Round && (r.Sacred || !sacred));

    internal void Plate(Fighter member, Fighter target)
    {
        var skill = Catalog.Instance.Skill("plating");
        Refuse(CannotUse(member, skill.Id));
        if (target.Plated)
            Refuse(LocalizedText.Create(l => l.Pick($"{target.Name[l]} est déjà enduit.", $"{target.Name[l]} is already coated.")));
        Pay(member, skill);
        target.Plated = true;
        Say(LocalizedText.Create(l => l.Pick($"{member.Name[l]} couvre {target.Name[l]} d'un enduit invisible ({skill.Name[l]}).", $"{member.Name[l]} covers {target.Name[l]} with an invisible coat ({skill.Name[l]}).")));
    }

    /// <summary>Why a member cannot sweep two monsters at once; null when they can.</summary>
    public LocalizedText? CannotSweep(Fighter member) => StatsOf(member).Sheet.Weapon is not { Weapon: "hammer" or "club" } ? new("Un balayage demande un marteau ou un gourdin.", "A sweep asks for a hammer or a club.")
        : Enemies.Count(InFront) < 2 ? new("Il faut deux ennemis à balayer.", "It takes two enemies to sweep.") : CannotAttack(member);

    /// <summary>Why a member cannot strike with the element of their weapon's card; null when they can.</summary>
    public LocalizedText? CannotStrikeWithElement(Fighter member) => StatsOf(member) is var stats && stats.WeaponElement is null ? new("L'arme n'a pas de carte d'élément.", "The weapon has no elemental card.")
        : stats.MagicPoints < ElementCost ? new($"Il faut {ElementCost} PM.", $"It takes {ElementCost} MP.") : CannotAttack(member);

    /// <summary>Dead or Alive (RULES.md, 4.6): on 1 to 3 of a d100, the target dies at once.</summary>
    internal void DeadOrAlive(Fighter member, Fighter target)
    {
        var skill = Catalog.Instance.Skill("dead-or-alive");
        Refuse(CannotUse(member, skill.Id));
        if (target is { IsMonster: true, Monster.Boss: true })
            Refuse(LocalizedText.Create(l => l.Pick($"{skill.Name[l]} ne peut rien contre un boss.", $"{skill.Name[l]} has no effect on a boss.")));
        Pay(member, skill);
        member.Deeds.Add(Deeds.Fight);
        int roll = _random.NextInt(1, 100);
        bool dies = roll <= 3;
        Say(LocalizedText.Create(l => l.Pick($"{member.Name[l]} → {target.Name[l]} ({skill.Name[l]}) : d100 {roll}, {(dies ? "la mort répond" : "rien ne se passe")}.", $"{member.Name[l]} → {target.Name[l]} ({skill.Name[l]}): d100 {roll}, {(dies ? "death answers" : "nothing happens")}.")),
            dies ? LocalizedText.Create(l => l.Pick($"{target.Name[l]} tombe mort sur un mot de {member.Name[l]}", $"{target.Name[l]} drops dead at a word of {member.Name[l]}")) : null);
        if (!dies || (!target.IsMonster && BreakCharm(target)))
            return;
        // A person dies outright: no check to hold on.
        target.Dead = !target.IsMonster;
        LoseHitPoints(target, target.HitPoints, member);
    }

    public const string RuinOrb = "ruin-orb";

    /// <summary>
    /// The ruin orb (RULES.md, 8.5): attack magic, 10 damage per level on one target. Its user dies of it, unless a sacrifice charm
    /// breaks in their place.
    /// </summary>
    internal void BreakOrb(Fighter member, Fighter target)
    {
        var character = CharacterOf(member);
        if (character.Sheet.Count(RuinOrb) == 0)
            Refuse(new("Vous n'avez pas d'orbe de ruine.", "You have no ruin orb."));
        character.Sheet = character.Sheet.Remove(RuinOrb, 1);
        member.Deeds.Add(Deeds.Fight);
        member.Deeds.Add(Deeds.AttackMagic);
        int damage = 10 * character.Sheet.Level;
        Say(LocalizedText.Create(l => l.Pick($"{member.Name[l]} brise l'orbe de ruine : la lumière frappe {target.Name[l]}, {damage} dégâts.", $"{member.Name[l]} breaks the ruin orb: the light strikes {target.Name[l]}, {damage} damage.")),
            LocalizedText.Create(l => l.Pick($"{member.Name[l]} brise un orbe de ruine", $"{member.Name[l]} breaks a ruin orb")));
        if (!BreakCharm(member))
        {
            (member.HitPoints, member.Down, member.Dead, member.Chant) = (0, true, true, null);
            Say(LocalizedText.Create(l => l.Pick($"L'orbe prend la vie de {member.Name[l]}.", $"The orb takes {member.Name[l]}'s life.")), LocalizedText.Create(l => l.Pick($"{member.Name[l]} meurt de l'orbe", $"{member.Name[l]} dies of the orb")));
        }
        LoseHitPoints(target, damage, member);
    }

    /// <summary>Why a medicine cannot be used on someone; null when it can.</summary>
    public LocalizedText? CannotUseItem(Fighter member, ItemDefinition item, Fighter target)
    {
        if (item.Kind != ItemKind.Medicine)
            return LocalizedText.Create(l => l.Pick($"{item.Name[l]} ne sert à rien en combat.", $"{item.Name[l]} is of no use in a fight."));
        if (CharacterOf(member).Sheet.Count(item.Id) == 0)
            return LocalizedText.Create(l => l.Pick($"{member.Name[l]} n'a pas : {item.Name[l]}.", $"{member.Name[l]} does not have: {item.Name[l]}."));
        return target.Dead ? LocalizedText.Create(l => l.Pick($"{target.Name[l]} est mort.", $"{target.Name[l]} is dead.")) : null;
    }

    internal void UseItem(Fighter member, ItemDefinition item, Fighter target)
    {
        Refuse(CannotUseItem(member, item, target));
        var character = CharacterOf(member);
        character.Sheet = character.Sheet.Remove(item.Id, 1);
        Say(LocalizedText.Create(l => $"{member.Name[l]} → {target.Name[l]} : {item.Name[l]}."));
        if (item.Cures || item.Restores)
            target.Poison = 0;
        if (item.Frees || item.Restores)
            target.Paralyzed = false;
        if (item.Restores)
        {
            Cleanse(target);
            Restore(target, target.MaxHitPoints);
        }
        if (item.Restores && !target.IsMonster)
        {
            CharacterOf(target).Sheet = CharacterOf(target).Sheet with { MissingMagicPoints = 0 };
        }
        if (item.Remedies is { } from && (target.Poison > 0 || target.Helpless || target.Stone) && _random.NextInt(1, 10) >= from)
        {
            // One condition only, the worst first.
            if (target.Stone)
                Soften(target);
            else if (target.Paralyzed || target.Asleep)
                (target.Paralyzed, target.Asleep) = (false, target.Paralyzed && target.Asleep);
            else
                target.Poison = 0;
            Say(LocalizedText.Create(l => l.Pick($"{target.Name[l]} se remet.", $"{target.Name[l]} recovers.")));
        }
        if (item.Hp is { } hp)
            Restore(target, _random.Roll(hp));
        if (item.Mp is { } mp && !target.IsMonster)
        {
            var receiver = CharacterOf(target);
            receiver.Sheet = receiver.Sheet with { MissingMagicPoints = Math.Max(0, receiver.Sheet.MissingMagicPoints - _random.Roll(mp)) };
        }
    }

    /// <summary>Whom to strike: the party finishes the most wounded, a foe takes anyone, as monsters do.</summary>
    internal Fighter Choose(Fighter member, IReadOnlyList<Fighter> among) => member.IsFoe ? among[among.Count == 1 ? 0 : _random.NextInt(0, among.Count - 1)] : among.OrderBy(e => e.HitPoints).First();

    internal void Defend(Fighter member)
    {
        member.Defending = true;
        Say(LocalizedText.Create(l => l.Pick($"{member.Name[l]} se défend (+3 en Esquive).", $"{member.Name[l]} defends (+3 Evasion).")));
    }

    internal void ChangeRow(Fighter member, bool back)
    {
        if (member.Back == back)
            return;
        Refuse(CannotMove(member, back));
        member.Back = back;
        Step(member);
        Say(LocalizedText.Create(l => l.Pick($"{member.Name[l]} passe à {(back ? "l'arrière" : "l'avant")}.", $"{member.Name[l]} moves to the {(back ? "back" : "front")} row.")));
        // The rows are only what stands in front: a back row alone is the front.
        if (back && InFront(member))
            Say(new("Plus personne ne tient l'avant : tout le groupe reste exposé.", "Nobody holds the front any more: the whole party stays exposed."));
    }

    /// <summary>Fleeing: the party's whole turn, on its slowest member's legs; in formation, once a round, the turns of those who have not acted.</summary>
    private void Flee()
    {
        if (Formation && _state.FledRound == _state.Round)
            throw new LocalizedException("Le groupe a déjà tenté de fuir ce round.", "The party already tried to flee this round.");
        var actor = Actor;
        if (HasBoss)
            throw new LocalizedException("On ne fuit pas une salle du boss : la porte est close.", "Nobody flees a boss room: the door is shut.");
        int agility = Members.Where(m => m is { Gone: false, IsMonster: false }).Min(m => StatsOf(m)[Stat.Agi]), difficulty = 10 + Enemies.Max(AccuracyOf);
        var roll = CheckRoll.Roll(_random, agility, StatsOf(Hero).Despairs ? RollBias.Unfavorable : RollBias.Normal);
        bool away = roll.Total >= difficulty;
        Say(LocalizedText.Create(l => l.Pick($"Le groupe tente de fuir : {roll} contre {difficulty}, {(away ? "il s'échappe" : "l'ennemi lui coupe la route")}.", $"The party tries to flee: {roll} against {difficulty}, {(away ? "it gets away" : "the enemy cuts it off")}.")),
            away ? new("Le groupe prend la fuite", "The party runs away") : null);
        _state.FledRound = _state.Round;
        if (away)
            Finish(FightOutcome.Fled);
        else
            _state.Queue.RemoveAll(id => id != actor.Id && Members.Any(m => m.Id == id && !m.Down));
    }

    // ───── Equipment ─────

    /// <summary>
    /// Why this one cannot change this piece of equipment now (RULES.md, 6.1: a weapon, a shield or an accessory takes the move of the
    /// turn; the rest is not changed in a fight); null when they can.
    /// </summary>
    public LocalizedText? CannotHandle(Fighter member, ItemDefinition item) =>
        item.BodySlot is not (Slots.Weapon or Slots.OffHand or Slots.Accessory) ? new("En plein combat, on ne change que d'arme, de bouclier ou d'accessoire.", "In a fight, one only changes weapon, shield or accessory.")
        : member.Moved ? LocalizedText.Create(l => l.Pick($"{member.Name[l]} a déjà pris son déplacement ce tour.", $"{member.Name[l]} has already used their move this turn."))
        : null;

    /// <summary>What this one carries and could take in hand or put on now.</summary>
    public IReadOnlyList<ItemDefinition> EquipmentFor(Fighter member)
    {
        var sheet = CharacterOf(member).Sheet;
        return [.. sheet.Items.Where(i => i.Value > sheet.CountWorn(i.Key)).Select(i => Catalog.Instance.Item(i.Key)).Where(i => CannotHandle(member, i) is null && sheet.CannotEquip(i) is null)];
    }

    /// <summary>Takes a piece of equipment in hand or puts it away: the move of the turn, the action remains.</summary>
    private void Handle(Fighter member, string name, bool putOn)
    {
        var character = CharacterOf(member);
        var item = character.Sheet.Find(name) ?? throw new LocalizedException("Aucun équipement de ce nom sur vous.", "You carry no equipment of that name.");
        Refuse(CannotHandle(member, item));
        int worn = character.Sheet.CountWorn(item.Id);
        if (putOn && worn > 0 && worn >= character.Sheet.Count(item.Id))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{item.Name[l]} : déjà équipé.", $"{item.Name[l]}: already equipped.")));
        if (!putOn && worn == 0)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{item.Name[l]} : pas équipé.", $"{item.Name[l]}: not equipped.")));
        character.Sheet = putOn ? character.Sheet.Equip(item) : character.Sheet.Unequip(item);
        Step(member);
        MeasureMembers();
        Say(LocalizedText.Create(l => putOn ? l.Pick($"{member.Name[l]} s'équipe : {item.Name[l]}.", $"{member.Name[l]} equips: {item.Name[l]}.")
            : l.Pick($"{member.Name[l]} range : {item.Name[l]}.", $"{member.Name[l]} puts away: {item.Name[l]}.")));
    }

    /// <summary>The members' maximum HP as their sheets now make them. Nothing is given back.</summary>
    private void MeasureMembers()
    {
        foreach (var fighter in Members.Where(m => m.Member is not null))
        {
            fighter.MaxHitPoints = StatsOf(fighter).MaxHitPoints;
            fighter.HitPoints = Math.Min(fighter.HitPoints, fighter.MaxHitPoints);
        }
    }

    private static void Refuse(LocalizedText? reason)
    {
        if (reason is not null)
            throw new LocalizedException(reason);
    }

    // ───── The hero's commands ─────

    public static readonly LocalizedText Help = new(
        """
        attaquer N (a N) : attaquer l'ennemi N avec l'arme en main
        frappe N, taillade N, sauvage N, contenue N : Frappe puissante, Taillade, Frappe sauvage, Frappe contenue
        royale N : la Frappe royale d'un Roi-fauve
        rempart [sacré] : Défense + Rang pour tout le groupe, trois rounds
        purifier [nom] : ôte toutes ses altérations à un allié, à la fin du round
        balayer N M : au marteau ou au gourdin, deux ennemis d'un coup (−4 en Précision, moitié des dégâts)
        trait N [feu|eau|vent|terre], tempête [élément] : sorts d'attaque, à la fin du round
        mur [élément] : blesse qui attaque en mêlée, jusqu'à la fin du round suivant
        placage [nom] : la prochaine attaque contre cet allié fait moitié moins de dégâts
        élément N : attaque de l'élément de la carte de votre arme (2 PM)
        orbe N : briser un orbe de ruine, ce qui tue qui le brise
        mort N : Mort ou vif, la mort sur 1 à 3 au d100
        soin [nom], soin de groupe : soins, à la fin du round
        (plusieurs sorts du groupe dans le même round se gênent : chacun demande un test d'Esprit, ou il est perdu)
        objet <médicament> [nom] : utiliser un médicament
        défendre : +3 en Esquive jusqu'au prochain tour
        avant, arrière : changer de rangée (déplacement, l'action reste)
        équiper <objet>, ranger <objet> : changer d'arme, de bouclier ou d'accessoire (déplacement, l'action reste)
        aider <nom> : la prochaine attaque de ce compagnon est favorable
        exiger : exiger la reddition (contre des personnes, une fois par combat) ; une personne tombée à 0 PV est à terre, vivante le plus souvent
        dire <paroles> : parler sans perdre son tour (une phrase entière suffit)
        remise <options> [/ classe <classe>] [/ autres <classes>] [/ forme <arme>] : la Remise à zéro d'un héros venu d'ailleurs, son action (« remise » seul : ce qu'il a)
        fuir ; se rendre (contre des personnes) ; passer ; auto : jouer ce tour automatiquement
        """,
        """
        attack N (a N): attack enemy N with the weapon in hand
        strike N, slash N, savage N, pent N: Power Strike, Slash, Savage Strike, Pent-up Strike
        royal N: a Beast King's Royal Strike
        bulwark [sacred]: Defense + Rank for the whole party, three rounds
        purify [name]: takes all their conditions from an ally, at the end of the round
        sweep N M: with a hammer or a club, two enemies in one swing (−4 Accuracy, half damage)
        bolt N [fire|water|wind|earth], storm [element]: attack spells, at the end of the round
        wall [element]: hurts whoever attacks in melee, until the end of the next round
        plating [name]: the next attack against this ally deals half damage
        element N: attack with the element of your weapon's card (2 MP)
        orb N: break a ruin orb, which kills whoever breaks it
        dead N: Dead or Alive, death on 1 to 3 of a d100
        heal [name], group heal: healing, at the end of the round
        (several spells of the party in the same round disturb each other: each asks for a Spirit check, or it is lost)
        item <medicine> [name]: use a medicine
        defend: +3 Evasion until the next turn
        front, back: change row (a move, the action remains)
        equip <item>, unequip <item>: change weapon, shield or accessory (a move, the action remains)
        help <name>: this companion's next attack is favorable
        demand: demand surrender (of people, once a fight); a person brought to 0 HP is down, mostly alive
        say <words>: speak without losing your turn (a whole sentence is enough)
        reset <options> [/ job <job>] [/ extra <jobs>] [/ shape <weapon>]: Character Reset of a hero from elsewhere, their action ("reset" alone: what they have)
        flee; yield (to people); pass; auto: play this turn automatically
        """);

    /// <summary>Runs a command of the hero, or of the member whose turn it is in formation (<see cref="Actor"/>); false when it only asked for help.</summary>
    public bool Act(string command)
    {
        if (IsOver)
            throw new LocalizedException("Le combat est terminé.", "The fight is over.");
        if (!AwaitsHero)
            throw new LocalizedException("Ce n'est pas votre tour.", "It is not your turn.");
        var words = command.Split([' ', ',', '-', '_', ':'], StringSplitOptions.RemoveEmptyEntries).Select(TextKeys.Normalize).Where(w => w.Length > 0).ToArray();
        if (words.Length == 0)
            return false;
        var rest = words.Skip(1).ToArray();
        bool turnOver = true;
        var actor = Actor;
        if (actor.Double == DoubleChant.SecondSpell && NotASpell(words))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{actor.Name[l]} a déjà agi : un second sort, ou « passer ».", $"{actor.Name[l]} has already acted: a second spell, or \"pass\".")));
        int spells = actor.Spells;
        switch (words[0])
        {
            case "a" or "attaquer" or "attaque" or "attack":
                Attack(actor, Target(rest));
                break;
            case "frappe" or "strike" or "power":
                Attack(actor, Target(rest), "power-strike");
                break;
            case "taillade" or "slash":
                Attack(actor, Target(rest), "slash");
                break;
            case "sauvage" or "savage":
                Attack(actor, Target(rest), "savage-strike");
                break;
            case "royale" or "royal":
                Attack(actor, Target(rest), "royal-strike");
                break;
            case "contenue" or "pent":
                Attack(actor, Target(rest), "pent-up-strike");
                break;
            case "balayer" or "sweep":
            {
                Refuse(CannotSweep(actor));
                var numbers = rest.Where(w => int.TryParse(w, out _)).ToArray();
                var (first, second) = (Target(numbers.Take(1).ToArray()), Target(numbers.Skip(1).Take(1).ToArray()));
                if (first == second)
                    throw new LocalizedException("Il faut deux ennemis différents.", "It takes two different enemies.");
                Refuse(CannotReach(actor, first) ?? CannotReach(actor, second));
                Sweep(actor, first, second);
                break;
            }
            case "element":
            {
                var struck = Target(rest);
                Refuse(CannotStrikeWithElement(actor) ?? CannotReach(actor, struck));
                StrikeWithElement(actor, struck);
                break;
            }
            case "orbe" or "orb":
                BreakOrb(actor, Target(rest));
                break;
            case "mur" or "wall":
                Cast(actor, "wall", null, ElementIn(rest), Greater(rest));
                break;
            case "placage" or "plating":
                Plate(actor, MemberIn(rest) is { Down: true } or null ? actor : MemberIn(rest)!);
                break;
            case "trait" or "bolt":
                Cast(actor, "bolt", Target(rest), ElementIn(rest), Greater(rest), Raw(rest));
                break;
            case "tempete" or "storm":
                Cast(actor, "storm", null, ElementIn(rest), Greater(rest), Raw(rest));
                break;
            case "rempart" or "bulwark":
                Bulwark(actor, rest.Any(w => w is "sacre" or "sacred"));
                break;
            case "purifier" or "purification" or "purify":
                Cast(actor, "purification", MemberIn(rest) ?? actor);
                break;
            case "soin" or "soigner" or "heal" when !(words[0] == "soin" && rest.Contains("groupe")):
                Cast(actor, "heal", MemberIn(rest) ?? actor);
                break;
            case "soin" or "group" or "groupheal":
                Cast(actor, "group-heal", greater: Greater(rest));
                break;
            case "objet" or "item" or "utiliser" or "use":
                UseItem(actor, MedicineIn(rest), MemberIn(rest) ?? actor);
                break;
            case "defendre" or "defend" or "defense":
                Defend(actor);
                break;
            case "avant" or "front":
                if (Formation && rest.Length > 0 && MemberIn(rest) is { } forward)
                    Swap(actor, forward);
                else
                    ChangeRow(actor, back: false);
                turnOver = false;
                break;
            case "arriere" or "back":
                if (Members.Count(m => m.Stands) < 2)
                    throw new LocalizedException("Seul, il n'y a pas d'arrière où se mettre.", "Alone, there is no back row to go to.");
                if (Formation && rest.Length > 0 && MemberIn(rest) is { } behind)
                    Swap(actor, behind);
                else
                    ChangeRow(actor, back: true);
                turnOver = false;
                break;
            case "equiper" or "equip" or "ranger" or "unequip" when rest.Length > 0:
                Handle(actor, command.Trim()[(command.Trim().IndexOf(' ') + 1)..], putOn: words[0] is "equiper" or "equip");
                turnOver = false;
                break;
            case "aider" or "help" when rest.Length > 0:
                var helped = MemberIn(rest) is { } m && m != actor && m.Stands ? m : throw new LocalizedException("Aider qui ? Nommez un compagnon debout.", "Help whom? Name a companion on their feet.");
                helped.Helped = true;
                Say(LocalizedText.Create(l => l.Pick($"{actor.Name[l]} aide {helped.Name[l]} : sa prochaine attaque est favorable.", $"{actor.Name[l]} helps {helped.Name[l]}: their next attack is favorable.")));
                break;
            case "fuir" or "flee":
                Flee();
                break;
            case "mort" or "dead":
                DeadOrAlive(actor, Target(rest));
                break;
            case "rendre" or "rends" or "serendre" or "se" or "ceder" or "yield" or "surrender":
                if (!AgainstPeople)
                    throw new LocalizedException("On ne se rend pas à un monstre.", "Nobody yields to a monster.");
                Say(LocalizedText.Create(l => l.Pick($"{Hero.Name[l]} se rend.", $"{Hero.Name[l]} yields.")), LocalizedText.Create(l => l.Pick($"{Hero.Name[l]} dépose les armes", $"{Hero.Name[l]} lays down their arms")));
                Finish(FightOutcome.Yielded);
                break;
            case "passer" or "pass" or "skip":
                break;
            case "exiger" or "sommer" or "demand":
                Refuse(CannotDemand);
                Demand(actor);
                break;
            case "dire" or "parler" or "say" or "talk" when rest.Length > 0:
                Speak(command.Trim()[(command.Trim().IndexOf(' ') + 1)..]);
                turnOver = false;
                break;
            case "ralentir" or "slow":
                Hasten(actor, overdrive: false);
                turnOver = false;
                break;
            case "surregime" or "overdrive":
                Hasten(actor, overdrive: true);
                turnOver = false;
                break;
            case "etoiles" or "starfall":
                CastBonus(actor, Isekai.Starfall, null);
                break;
            case "eclat" or "burst":
                CastBonus(actor, Isekai.StellarBurst, null);
                break;
            case "liberation" or "release":
                CastBonus(actor, Isekai.TotalRelease, Target(rest));
                break;
            case "loi" or "law":
                CastBonus(actor, Isekai.LawOf99, Target(rest));
                break;
            case "guigne" or "jinx":
                Jinx(actor, Target(rest));
                break;
            case "epargner" or "epargne" or "spare":
                Spare(actor, Target(rest));
                break;
            case "lier" or "bond":
                Bond(actor, Target(rest));
                break;
            case "appeler" or "appel" or "call":
                Call(actor);
                break;
            case "reset" or "reinitialiser" or "remise":
                turnOver = ResetPoints(actor, command);
                break;
            case "auto":
                Tactics.Play(this, actor, actor == Hero ? null : TacticsOf(actor));
                break;
            case "deleguer" or "delegate":
                Delegate(actor);
                Tactics.Play(this, actor, TacticsOf(actor));
                break;
            case "reprendre" or "resume":
                TakeBack(rest.Length > 0 ? MemberIn(rest) ?? throw new LocalizedException("Reprendre qui ? Nommez un compagnon.", "Take back whom? Name a companion.") : null);
                turnOver = false;
                break;
            case "aide" or "help":
                return false;
            // A whole sentence is something said, not a mistyped command.
            case var _ when words.Length >= SentenceWords:
                Speak(command.Trim());
                turnOver = false;
                break;
            default:
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Commande inconnue : « {command} » (aide : la liste).", $"Unknown command: \"{command}\" (help: the list).")));
        }
        if (turnOver && !IsOver && actor.Spells > spells && actor.Double == DoubleChant.None && CanChantAgain(actor))
        {
            actor.Double = DoubleChant.SecondSpell;
            Say(LocalizedText.Create(l => l.Pick($"{actor.Name[l]} peut lancer un second sort ce tour (ou « passer »).", $"{actor.Name[l]} may cast a second spell this turn (or \"pass\").")));
            return true;
        }
        if (actor.Double == DoubleChant.SecondSpell && turnOver)
            actor.Double = DoubleChant.Done;
        if (turnOver && actor.Spare > 0 && !IsOver)
        {
            actor.Spare--;
            turnOver = false;
        }
        if (turnOver)
        {
            if (!IsOver)
                EndTurn(actor);
            Advance();
        }
        return true;
    }

    /// <summary>From how many words an unknown command is a sentence of the hero.</summary>
    private const int SentenceWords = 4;

    /// <summary>Words cost nothing and decide nothing: the GM tells how they are taken.</summary>
    private void Speak(string words)
    {
        // The hero, or whoever plays when they no longer stand.
        var speaker = Hero.Stands ? Hero : Actor;
        Say(
            LocalizedText.Create(l => l.Pick($"{speaker.Name[l]} : {words} (paroles seulement, l'action reste)", $"{speaker.Name[l]}: {words} (words only, the action remains)")),
            LocalizedText.Create(l => l.Pick(
                $"{speaker.Name[l]} dit ou tente en plein combat : « {words} ». Raconte comment on lui répond en une ou deux phrases ; le combat continue, personne ne se rend, ne fuit ni n'est blessé pour autant (l'action « exiger » demande la reddition)",
                $"{speaker.Name[l]} says or tries in the middle of the fight: \"{words}\". Tell in a sentence or two how they are answered; the fight goes on, nobody surrenders, flees or is hurt by it (the \"demand\" command asks for surrender)")));
    }

    public static readonly LocalizedText DemandRule = new(
        "Esprit (intimidation) contre 12 + Rang, une fois par combat : tous déposent les armes, vivants. Favorable à deux contre un ou s'ils sont tous à moitié de leurs PV ; défavorable contre des adversaires indemnes aussi nombreux que vous",
        "Spirit (intimidation) against 12 + Rank, once a fight: they all lay down their arms, alive. Favorable at two against one or if they are all down to half their HP; unfavorable against unhurt opponents as many as you");

    /// <summary>Why the hero cannot demand surrender; null when they can.</summary>
    public LocalizedText? CannotDemand => !AgainstPeople ? new("Un monstre ne se rend pas.", "A monster does not surrender.")
        : _state.Demanded ? new("Ils ont déjà répondu : on n'exige la reddition qu'une fois par combat.", "They have already answered: surrender is demanded once a fight.") : null;

    private void Demand(Fighter member)
    {
        _state.Demanded = true;
        var (stats, against) = (StatsOf(member), Enemies);
        int standing = Members.Count(m => m.Stands);
        var bias = standing >= 2 * against.Count || against.All(e => e.HitPoints * 2 <= e.MaxHitPoints) ? RollBias.Favorable
            : against.Count >= standing && against.All(e => e.HitPoints == e.MaxHitPoints) ? RollBias.Unfavorable : RollBias.Normal;
        int difficulty = 12 + against.Max(e => StatsOf(e).Rank);
        var roll = CheckRoll.Roll(_random, stats[Stat.Spi] + stats.Aptitude("intimidation"), bias);
        bool yields = roll.Succeeds(difficulty);
        Say(LocalizedText.Create(l => l.Pick(
                $"{member.Name[l]} exige la reddition : Esprit {roll} contre {difficulty}, {(yields ? "ils déposent les armes" : "ils refusent")}.",
                $"{member.Name[l]} demands surrender: Spirit {roll} against {difficulty}, {(yields ? "they lay down their arms" : "they refuse")}.")),
            yields ? null : LocalizedText.Create(l => l.Pick($"{member.Name[l]} exige la reddition, les adversaires refusent et se battent encore", $"{member.Name[l]} demands surrender, the opponents refuse and fight on")));
        if (!yields)
            return;
        foreach (var foe in Remaining)
            (foe.Down, foe.Surrendered, foe.Chant) = (true, true, null);
    }

    private Fighter Target(string[] words)
    {
        var enemies = Enemies;
        var number = words.Select(w => int.TryParse(w, out int n) ? n : 0).FirstOrDefault(n => n > 0);
        if (number == 0 && enemies.Count == 1)
            return enemies[0];
        return number >= 1 && number <= enemies.Count ? enemies[number - 1]
            : throw new LocalizedException($"Quel ennemi ? Un numéro de 1 à {enemies.Count}.", $"Which enemy? A number from 1 to {enemies.Count}.");
    }

    private Fighter? MemberIn(string[] words) => Members.Where(m => m is { Dead: false, Reserve: false })
        .FirstOrDefault(m => $"{m.Name.French} {m.Name.English}".Split(' ', '-').Select(TextKeys.Normalize).Any(words.Contains));

    private static bool Greater(string[] words) => words.Any(w => w is "superieur" or "superieure" or "greater");

    private static bool Raw(string[] words) => words.Any(w => w is "brut" or "brute" or "raw");

    private static Element? ElementIn(string[] words) => words.Select(w => Terms.ParseElement(w)).FirstOrDefault(e => e is not null);

    private ItemDefinition MedicineIn(string[] words)
    {
        var text = string.Concat(words);
        return CharacterOf(Actor).Sheet.Items.Keys.Select(Catalog.Instance.Item).Where(i => i.Kind == ItemKind.Medicine)
            .OrderByDescending(i => i.Name.French.Length)
            .FirstOrDefault(i => new[] { i.Id, i.Name.French, i.Name.English }.Any(n => text.StartsWith(TextKeys.Normalize(n), StringComparison.Ordinal)))
            ?? throw new LocalizedException("Aucun médicament de ce nom sur vous.", "You carry no medicine of that name.");
    }

    // ───── The end ─────

    /// <summary>What the victory gave, for the report.</summary>
    public int ExperienceEach { get; private set; }
    public IReadOnlyList<(ItemDefinition Item, int Quantity)> Loot { get; private set; } = [];

    /// <summary>What nobody had room for.</summary>
    public IReadOnlyList<(ItemDefinition Item, int Quantity)> Left { get; private set; } = [];
    /// <summary>Members who became Outlaws for what they did in this fight.</summary>
    public IReadOnlyList<Fighter> Criminals { get; private set; } = [];

    /// <summary>The people killed: a crime of whoever brought them down, or what the law leaves to the victor.</summary>
    private void SettleDeaths(FightOutcome outcome)
    {
        var dead = Foes.Where(f => f is { IsMonster: false, Dead: true }).Select(f => (Fighter: f, Fate: Fallen(f))).ToList();
        if (_state.Cause == FightCause.Unlawful)
        {
            Criminals = [.. dead.Where(d => !d.Fate.Outlawed).Select(d => Members.FirstOrDefault(m => m.Id == d.Fighter.FelledBy && !m.IsMonster) ?? Hero).Distinct()];
            foreach (var criminal in Criminals)
            {
                var character = CharacterOf(criminal);
                character.Sheet = character.Sheet.With(Deeds.Crime).BecomeOutlaw();
                Say(LocalizedText.Create(l => l.Pick($"{criminal.Name[l]} a tué sans raison légitime : Hors-la-loi.", $"{criminal.Name[l]} killed without lawful reason: an Outlaw.")),
                    LocalizedText.Create(l => l.Pick($"La carte d'âme de {criminal.Name[l]} porte désormais le crime", $"{criminal.Name[l]}'s Soul Card now bears the crime")));
            }
        }
        if (outcome != FightOutcome.Victory || Members.FirstOrDefault(m => m is { Dead: false, Ally: false }) is not { } first)
            return;
        var bearer = CharacterOf(first);
        var taken = new List<string>();
        foreach (var (_, fate) in dead.Where(d => d.Fate.AtMercy))
            taken.AddRange(Spoils.Left(fate, killed: true));
        foreach (var item in taken)
            bearer.Receive(item, 1);
        Loot = [.. taken.GroupBy(i => i).Select(g => (Catalog.Instance.Item(g.Key), g.Count()))];
        CharacterOf(Hero).Sheet = CharacterOf(Hero).Sheet with { Fallen = [.. CharacterOf(Hero).Sheet.Fallen.Where(f => f.Found), .. Foes.Where(f => f is { IsMonster: false, Gone: false, Down: true }).Select(Fallen)] };
    }

    private FallenPerson Fallen(Fighter person) => new(person.Name, person.Creature!, _state.Cause ?? FightCause.SelfDefense, person.Npc);

    /// <summary>
    /// The fight is over: whoever is down is tended (or, when everybody is, makes their checks alone), the sheets follow, the
    /// monsters defeated give XP and loot.
    /// </summary>
    private void Finish(FightOutcome outcome)
    {
        _state.Outcome = outcome;
        if (outcome == FightOutcome.Defeat)
            foreach (var member in Members.Where(m => m.Down && !m.Dead))
                while (member.Successes < 2 && !member.Dead)
                    FallCheck(member);
        // Survivor: won with 1 to 3 HP left, against someone of their level or higher.
        var narrow = outcome == FightOutcome.Victory
            ? Members.Where(m => m is { Down: false, Dead: false, IsMonster: false, HitPoints: >= 1 and <= 3 } && Foes.Any(f => (Catalog.Instance.FindCreature(f.Creature ?? "")?.Level ?? 0) >= StatsOf(m).Sheet.Level)).ToHashSet()
            : [];
        foreach (var member in Members)
        {
            member.Chant = null;
            if (!member.Dead && member.HitPoints == 0)
                member.HitPoints = 1;
            if (_state.Labyrinth)
                member.Deeds.Add(Deeds.Labyrinth);
        }
        SaveMembers();
        if (Members.Any(m => m is { IsMonster: true, Called: false, Gone: true }) && !Members.Any(m => m is { IsMonster: true, Called: false, Gone: false }) && Tamer is { } tamer)
            tamer.Sheet = tamer.Sheet with { Beast = null };
        Count(narrow);
        SettleDeaths(outcome);

        // People give no XP: only monsters do (RULES.md, 5).
        var defeated = Foes.Where(m => m is { IsMonster: true, Dead: true }).ToList();
        // Those going along take their share of the XP, which nobody follows; the loot stays with the party.
        int sharers = Members.Count(m => !m.Dead);
        var living = Members.Where(m => m is { Dead: false, Ally: false }).ToList();
        // The GM does not give these XP again, nor those of monsters that beat the party (FightExperienceGuard).
        var guard = _members[0].Character.FightExperience;
        if (outcome != FightOutcome.Victory)
            guard.Lost([.. Remaining.Where(m => m.IsMonster).Select(m => m.Monster.Experience)]);
        // In their own labyrinth, what the party kills gives nothing, and the GM does not make up for it.
        if (_state.Domain && Foes.Any(f => f.IsMonster))
        {
            guard.Won([.. defeated.Select(f => f.Monster.Experience), defeated.Sum(f => f.Monster.Experience)]);
            if (defeated.Count > 0 && outcome is FightOutcome.Victory or FightOutcome.Fled)
                Say(new("Les monstres de ce labyrinthe ne laissent rien : ni PX, ni butin, ni charge.", "The monsters of this labyrinth leave nothing: neither XP, loot nor charges."));
            if (defeated.Any(m => m.Monster.Guardian))
            {
                Say(new("Le cœur du labyrinthe cesse de battre : il est mort, plus aucun monstre n'y naîtra.", "The heart of the labyrinth stops beating: it is dead, no monster will be born there again."), new("Le cœur du labyrinthe cesse de battre", "The heart of the labyrinth stops beating"));
                BreakDomain();
            }
            return;
        }
        if (defeated.Count == 0 && Loot.Count > 0)
            Say(LocalizedText.Create(l => l.Pick("Pris aux morts : ", "Taken from the dead: ") + LootText(l) + "."));
        if (defeated.Count == 0 || living.Count == 0 || outcome is FightOutcome.Defeat or FightOutcome.Yielded)
            return;
        foreach (var member in living)
        {
            var character = CharacterOf(member);
            int level = character.Sheet.Level;
            int share = Isekai.Gain(Grown(character.Sheet), Grown(CharacterOf(Hero).Sheet), Spoils.Share(level, defeated.Select(m => m.Monster), sharers));
            if (member == living[0])
                ExperienceEach = share;
            character.Sheet = Grown(character.Sheet).Earn(share) with { Bonus = character.Sheet.Bonus };
            Say(LocalizedText.Create(l => $"{member.Name[l]} : +{share} {l.Pick("PX", "XP")}" + (character.Sheet.Level > level ? l.Pick($", niveau {character.Sheet.Level} !", $", level {character.Sheet.Level}!") : ".")));
        }

        guard.Won(defeated.Sum(m => m.Monster.Experience), ExperienceEach, ExperienceEach * living.Count);
        if (defeated.Any(m => m.Monster.Guardian) && Members.Count() == 1)
            Say(LocalizedText.Create(l => l.Pick($"Le gardien tombe. Le cœur du labyrinthe bat encore, sans défense, à la merci de {living[0].Name[l]} : le détruire le tue, l'épargner le laisse battre.", $"The guardian falls. The heart of the labyrinth still beats, defenseless, at {living[0].Name[l]}'s mercy: destroying it kills it, sparing it lets it beat.")));
        else if (defeated.Any(m => m.Monster.Guardian))
            Say(new("Le cœur du labyrinthe cesse de battre : il est mort, plus aucun monstre n'y naîtra.", "The heart of the labyrinth stops beating: it is dead, no monster will be born there again."), new("Le cœur du labyrinthe cesse de battre", "The heart of the labyrinth stops beating"));

        // The bosses defeated in a labyrinth, once each: the first to beat one below the deepest floor reached earns the lord's bounty.
        if (_state.Area is { } area)
        {
            var hero = CharacterOf(Hero);
            var beaten = defeated.Where(m => m.Monster.Boss).Select(m => m.Monster.Level).Distinct()
                .Where(floor => !hero.Sheet.Bosses.Any(b => b.Area == area && b.Floor == floor)).Select(floor => new BossRecord(area, floor)).ToList();
            if (beaten.Count > 0)
                hero.Sheet = hero.Sheet with { Bosses = [.. hero.Sheet.Bosses, .. beaten] };
        }

        var monsters = defeated.Select(m => m.Monster).ToList();
        var bearer = CharacterOf(living[0]);
        bearer.Sheet = Spoils.Charge(bearer.Sheet, monsters);
        // Crystallization: more charges for the monsters the hero finished off.
        if (Isekai.CrystalFactor(Grown(CharacterOf(Hero).Sheet)) is > 1 and var crystal)
            bearer.Sheet = bearer.Sheet.ManaStone is { } stone ? bearer.Sheet with { ManaStone = stone + Hero.Charges * (crystal - 1) } : bearer.Sheet;
        var found = Spoils.Draw(monsters, _random, living.Any(m => StatsOf(m).Has("fine-butchery")));
        // Each picks up what their Item Box or bag still holds, the first standing first.
        Left = Spoils.Stow([.. living.Select(CharacterOf)], found);
        Loot = [.. Loot, .. found.Select(f => (f.Item, f.Quantity - Left.Where(x => x.Item == f.Item).Sum(x => x.Quantity))).Where(f => f.Item2 > 0)];
        if (Loot.Count > 0)
            Say(LocalizedText.Create(l => l.Pick("Butin : ", "Loot: ") + LootText(l) + "."));
        if (Left.Count > 0)
            Say(LocalizedText.Create(l => l.Pick("Laissé faute de place : ", "Left behind for lack of room: ") + Spoils.Text(Left, l) + "."));
    }

    public string LootText(Language l) => Spoils.Text(Loot, l);

    /// <summary>What the secret jobs count, silently (docs/SECRETS.md): fights, kills by species, narrow wins.</summary>
    private void Count(HashSet<Fighter> narrow)
    {
        foreach (var member in Members.Where(m => !m.IsMonster))
        {
            var character = CharacterOf(member);
            var kills = new Dictionary<string, int>(character.Sheet.Kills);
            foreach (var species in member.Deeds.Where(d => d.StartsWith(KillPrefix, StringComparison.Ordinal)).Select(d => d[KillPrefix.Length..]))
                kills[species] = kills.GetValueOrDefault(species) + 1;
            int wins = character.Sheet.NarrowWins + (narrow.Contains(member) ? 1 : 0);
            character.Sheet = character.Sheet with { Fights = character.Sheet.Fights + 1, Kills = kills, NarrowWins = wins };
            if (wins >= SurvivorWins)
                character.Sheet = character.Sheet.With(Deeds.ThreeNarrowWins);
        }
    }

    public const int SurvivorWins = 3;

    /// <summary>The sheets follow the fight: HP, poison, and once it is over deaths and deeds.</summary>
    internal void SaveMembers()
    {
        foreach (var member in Members.Where(m => !m.IsMonster))
        {
            var character = CharacterOf(member);
            character.Sheet = (character.Sheet with
            {
                MissingHitPoints = Math.Max(0, member.MaxHitPoints - member.HitPoints),
                Poison = member.Poison,
                Dead = IsOver ? member.Dead : character.Sheet.Dead,
            });
            foreach (var deed in IsOver ? member.Deeds.Where(d => !d.StartsWith(KillPrefix, StringComparison.Ordinal)).Distinct() : [])
                character.Sheet = character.Sheet.With(deed);
        }
    }
}

/// <summary>How a companion plays (and the hero's automatic turn): heal who is in danger, then the hardest blow MP allow.</summary>
public static class Tactics
{
    public const string Balanced = "balanced", Cautious = "cautious", Thrifty = "thrifty";

    internal static void Play(Fight fight, Fighter member, string? tactics)
    {
        if (member.Double != DoubleChant.SecondSpell)
        {
            int before = member.Spells;
            Act(fight, member, tactics);
            if (member.Spells == before || member.Double != DoubleChant.None || fight.IsOver || !member.Stands || !fight.CanChantAgain(member))
                return;
        }
        member.Double = DoubleChant.Done;
        SecondSpell(fight, member, tactics);
    }

    /// <summary>Double Chant: whoever is in danger first, else an attack spell, else nothing.</summary>
    private static void SecondSpell(Fight fight, Fighter member, string? tactics)
    {
        var stats = fight.StatsOf(member);
        bool Affords(string skill) => tactics != Thrifty && fight.CannotUse(member, skill) is null
            && stats.MagicPoints > Catalog.Instance.Skill(skill).CostAt(stats.Rank);
        var enemies = fight.OpponentsOf(member);
        var healed = member.Also.Prepend(member.Chant).OfType<Chant>().Where(c => c.Kind == ChantKind.Heal).Select(c => c.Target).ToList();
        if (fight.SideOf(member).Where(m => !m.Dead && (m.Down || m.HitPoints * 3 < m.MaxHitPoints) && !healed.Contains(m.Id)).MinBy(m => m.HitPoints) is { } patient && Affords("heal"))
            fight.Cast(member, "heal", patient);
        else if (enemies.Count > 0 && fight.Choose(member, enemies) is var weakest)
        {
            if (Affords("storm") && enemies.Count(e => e.IsMonster) >= 3)
                fight.Cast(member, "storm", null, BestElement(fight, member, weakest));
            else if (Affords("bolt"))
                fight.Cast(member, "bolt", weakest, BestElement(fight, member, weakest));
        }
    }

    private static void Act(Fight fight, Fighter member, string? tactics)
    {
        var stats = fight.StatsOf(member);
        // Never down to 0 MP by choice: despair costs more than the skill gives.
        bool Affords(string skill) => tactics != Thrifty && fight.CannotUse(member, skill) is null
            && stats.MagicPoints > Catalog.Instance.Skill(skill).CostAt(stats.Rank);

        var side = fight.SideOf(member).ToList();
        var inDanger = side.Where(m => m is { Dead: false, Stone: false } && (m.Down || m.HitPoints * 3 < m.MaxHitPoints)).OrderBy(m => !m.Down).ThenBy(m => m.HitPoints).ToList();
        if (inDanger.Count > 1 && Affords("group-heal"))
        {
            fight.Cast(member, "group-heal", greater: fight.CannotHealMore(member) is null && stats.MagicPoints > Fight.SpellCost(Catalog.Instance.Skill("group-heal"), stats.Rank, true));
            return;
        }
        if (inDanger.Count > 0)
        {
            bool Healed(Fighter target) => side.Any(m => m.Chant is { Kind: ChantKind.Heal } chant && chant.Target == target.Id);
            if (inDanger.FirstOrDefault(m => !Healed(m)) is { } patient && Affords("heal"))
            {
                fight.Cast(member, "heal", patient);
                return;
            }
            if (fight.CannotUseItem(member, Catalog.Instance.Item("healing-pill"), inDanger[0]) is null)
            {
                fight.UseItem(member, Catalog.Instance.Item("healing-pill"), inDanger[0]);
                return;
            }
        }
        // Someone out of play, or eaten by a poison no medicine at hand cures.
        if (side.Where(m => !m.Gone && (m.Stone || m.Helpless || m is { Poison: > 0, Down: false } && m.HitPoints * 2 < m.MaxHitPoints) && !side.Any(c => c.Chant is { Kind: ChantKind.Purification } chant && chant.Target == m.Id)).OrderBy(m => !m.Stone).ThenBy(m => !m.Helpless).FirstOrDefault() is { } sick && Affords("purification"))
        {
            fight.Cast(member, "purification", sick);
            return;
        }
        if (member.Poison > 0 && new[] { "antidote-leaf", "antidote" }.FirstOrDefault(i => stats.Sheet.Count(i) > 0) is { } cure)
        {
            fight.UseItem(member, Catalog.Instance.Item(cure), member);
            return;
        }
        if (tactics == Cautious && member.HitPoints * 2 < member.MaxHitPoints && side.Any(m => m != member && m.Stands && !m.Back) && fight.CannotMove(member, back: true) is null)
        {
            fight.ChangeRow(member, back: true);
            if (fight.CannotAttack(member) is not null)
            {
                fight.Defend(member);
                return;
            }
        }

        if (Affords("sacred-bulwark") && !fight.Sheltered(member) && fight.OpponentsOf(member).Count >= 2)
        {
            fight.Bulwark(member, sacred: true);
            return;
        }
        if (Affords("bulwark") && !fight.Sheltered(member) && fight.OpponentsOf(member).Count >= 2)
        {
            fight.Bulwark(member);
            return;
        }
        var enemies = fight.OpponentsOf(member);
        var weakest = fight.Choose(member, enemies);
        if (Affords("storm") && enemies.Count(e => e.IsMonster) >= 3)
        {
            fight.Cast(member, "storm", null, BestElement(fight, member, weakest));
            return;
        }
        if (Affords("bolt"))
        {
            fight.Cast(member, "bolt", weakest, BestElement(fight, member, weakest));
            return;
        }
        if (fight.CannotAttack(member) is not null)
        {
            // In formation, the front row may have no place left.
            if (fight.CannotMove(member, back: false) is not null)
            {
                fight.Defend(member);
                return;
            }
            fight.ChangeRow(member, back: false);
        }
        if (fight.CannotReach(member, weakest) is not null)
            weakest = fight.Choose(member, [.. enemies.Where(e => fight.CannotReach(member, e) is null)]);
        var skill = Fight.Strikes.FirstOrDefault(Affords);
        if (skill is null && tactics != Thrifty && fight.CannotStrikeWithElement(member) is null && stats.MagicPoints > Fight.ElementCost)
        {
            fight.StrikeWithElement(member, weakest);
            return;
        }
        fight.Attack(member, weakest, skill);
    }

    /// <summary>What everyone knows of common monsters: their weakness, or at least no resistance, among the elements the member knows.</summary>
    private static Element BestElement(Fight fight, Fighter member, Fighter target)
    {
        var known = Enum.GetValues<Element>().Where(e => fight.CannotChant(member, "bolt", e, false) is null).ToList();
        if (!target.IsMonster)
            return known[0];
        var species = target.Monster.Species;
        return known.FirstOrDefault(species.Weaknesses.Contains) is var weak && species.Weaknesses.Contains(weak) ? weak
            : known.Contains(Element.Thunder) ? Element.Thunder
            : known.Where(e => !species.Resistances.Contains(e)).DefaultIfEmpty(known[0]).First();
    }
}
