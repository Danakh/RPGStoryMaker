using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw.Combat;

/// <summary>What a member does on their turn, the hero's commands, and the end of the fight.</summary>
public sealed partial class Fight
{
    /// <summary>The skills that are a weapon attack, the hardest first.</summary>
    internal static readonly IReadOnlyList<string> Strikes = ["savage-strike", "slash", "power-strike"];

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
        return Strikes.Contains(skillId) ? CannotAttack(member) : null;
    }

    internal void Attack(Fighter member, Fighter target, string? skillId = null)
    {
        Refuse(CannotAttack(member));
        if (skillId is not null)
            Refuse(CannotUse(member, skillId));
        Strike(member, target, skillId is null ? null : Catalog.Instance.Skill(skillId));
    }

    internal void Cast(Fighter member, string skillId, Fighter? target = null, Element? element = null)
    {
        Refuse(CannotUse(member, skillId));
        var kind = skillId switch { "bolt" => ChantKind.Bolt, "storm" => ChantKind.Storm, "heal" => ChantKind.Heal, "wall" => ChantKind.Wall, _ => ChantKind.GroupHeal };
        Declare(member, kind, target, kind is ChantKind.Bolt or ChantKind.Storm or ChantKind.Wall ? element ?? Element.Fire : null, Catalog.Instance.Skill(skillId));
    }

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
        : Enemies.Count < 2 ? new("Il faut deux ennemis à balayer.", "It takes two enemies to sweep.") : CannotAttack(member);

    /// <summary>Why a member cannot strike with the element of their weapon's card; null when they can.</summary>
    public LocalizedText? CannotStrikeWithElement(Fighter member) => StatsOf(member) is var stats && stats.WeaponElement is null ? new("L'arme n'a pas de carte d'élément.", "The weapon has no elemental card.")
        : stats.MagicPoints < ElementCost ? new($"Il faut {ElementCost} PM.", $"It takes {ElementCost} MP.") : CannotAttack(member);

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
        if (item.Cures)
            target.Poison = 0;
        if (item.Hp is { } hp)
            Restore(target, _random.Roll(hp));
        if (item.Mp is { } mp)
        {
            var receiver = CharacterOf(target);
            receiver.Sheet = receiver.Sheet with { MissingMagicPoints = Math.Max(0, receiver.Sheet.MissingMagicPoints - _random.Roll(mp)) };
        }
    }

    internal void Defend(Fighter member)
    {
        member.Defending = true;
        Say(LocalizedText.Create(l => l.Pick($"{member.Name[l]} se défend (+3 en Esquive).", $"{member.Name[l]} defends (+3 Evasion).")));
    }

    internal void ChangeRow(Fighter member, bool back)
    {
        if (member.Back == back)
            return;
        member.Back = back;
        Say(LocalizedText.Create(l => l.Pick($"{member.Name[l]} passe à {(back ? "l'arrière" : "l'avant")}.", $"{member.Name[l]} moves to the {(back ? "back" : "front")} row.")));
    }

    /// <summary>Fleeing: the party's whole turn, on its slowest member's legs.</summary>
    private void Flee()
    {
        if (HasBoss)
            throw new LocalizedException("On ne fuit pas une salle du boss : la porte est close.", "Nobody flees a boss room: the door is shut.");
        int agility = Members.Where(m => !m.Gone).Min(m => StatsOf(m)[Stat.Agi]), difficulty = 10 + Enemies.Max(e => e.Monster.Accuracy);
        var roll = CheckRoll.Roll(_random, agility, StatsOf(Hero).Despairs ? RollBias.Unfavorable : RollBias.Normal);
        bool away = roll.Total >= difficulty;
        Say(LocalizedText.Create(l => l.Pick($"Le groupe tente de fuir : {roll} contre {difficulty}, {(away ? "il s'échappe" : "l'ennemi lui coupe la route")}.", $"The party tries to flee: {roll} against {difficulty}, {(away ? "it gets away" : "the enemy cuts it off")}.")),
            away ? new("Le groupe prend la fuite", "The party runs away") : null);
        if (away)
            Finish(FightOutcome.Fled);
        else
            _state.Queue.RemoveAll(id => id != Hero.Id && Members.Any(m => m.Id == id && !m.Down));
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
        frappe N, taillade N, sauvage N : Frappe puissante, Taillade, Frappe sauvage
        balayer N M : au marteau ou au gourdin, deux ennemis d'un coup (−4 en Précision, moitié des dégâts)
        trait N [feu|eau|vent|terre], tempête [élément] : sorts d'attaque, à la fin du round
        mur [élément] : blesse qui attaque en mêlée, jusqu'à la fin du round suivant
        placage [nom] : la prochaine attaque contre cet allié fait moitié moins de dégâts
        élément N : attaque de l'élément de la carte de votre arme (2 PM)
        orbe N : briser un orbe de ruine, ce qui tue qui le brise
        soin [nom], soin de groupe : soins, à la fin du round
        (plusieurs sorts du groupe dans le même round se gênent : chacun demande un test d'Esprit, ou il est perdu)
        objet <médicament> [nom] : utiliser un médicament
        défendre : +3 en Esquive jusqu'au prochain tour
        avant, arrière : changer de rangée (déplacement, l'action reste)
        aider <nom> : la prochaine attaque de ce compagnon est favorable
        fuir ; passer ; auto : jouer ce tour automatiquement
        """,
        """
        attack N (a N): attack enemy N with the weapon in hand
        strike N, slash N, savage N: Power Strike, Slash, Savage Strike
        sweep N M: with a hammer or a club, two enemies in one swing (−4 Accuracy, half damage)
        bolt N [fire|water|wind|earth], storm [element]: attack spells, at the end of the round
        wall [element]: hurts whoever attacks in melee, until the end of the next round
        plating [name]: the next attack against this ally deals half damage
        element N: attack with the element of your weapon's card (2 MP)
        orb N: break a ruin orb, which kills whoever breaks it
        heal [name], group heal: healing, at the end of the round
        (several spells of the party in the same round disturb each other: each asks for a Spirit check, or it is lost)
        item <medicine> [name]: use a medicine
        defend: +3 Evasion until the next turn
        front, back: change row (a move, the action remains)
        help <name>: this companion's next attack is favorable
        flee; pass; auto: play this turn automatically
        """);

    /// <summary>Runs a command of the hero; false when it only asked for help.</summary>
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
        switch (words[0])
        {
            case "a" or "attaquer" or "attaque" or "attack":
                Attack(Hero, Target(rest));
                break;
            case "frappe" or "strike" or "power":
                Attack(Hero, Target(rest), "power-strike");
                break;
            case "taillade" or "slash":
                Attack(Hero, Target(rest), "slash");
                break;
            case "sauvage" or "savage":
                Attack(Hero, Target(rest), "savage-strike");
                break;
            case "balayer" or "sweep":
            {
                Refuse(CannotSweep(Hero));
                var numbers = rest.Where(w => int.TryParse(w, out _)).ToArray();
                var (first, second) = (Target(numbers.Take(1).ToArray()), Target(numbers.Skip(1).Take(1).ToArray()));
                if (first == second)
                    throw new LocalizedException("Il faut deux ennemis différents.", "It takes two different enemies.");
                Sweep(Hero, first, second);
                break;
            }
            case "element":
            {
                var struck = Target(rest);
                Refuse(CannotStrikeWithElement(Hero));
                StrikeWithElement(Hero, struck);
                break;
            }
            case "orbe" or "orb":
                BreakOrb(Hero, Target(rest));
                break;
            case "mur" or "wall":
                Cast(Hero, "wall", null, ElementIn(rest));
                break;
            case "placage" or "plating":
                Plate(Hero, MemberIn(rest) is { Down: true } or null ? Hero : MemberIn(rest)!);
                break;
            case "trait" or "bolt":
                Cast(Hero, "bolt", Target(rest), ElementIn(rest));
                break;
            case "tempete" or "storm":
                Cast(Hero, "storm", null, ElementIn(rest));
                break;
            case "soin" or "soigner" or "heal" when !(words[0] == "soin" && rest.Contains("groupe")):
                Cast(Hero, "heal", MemberIn(rest) ?? Hero);
                break;
            case "soin" or "group" or "groupheal":
                Cast(Hero, "group-heal");
                break;
            case "objet" or "item" or "utiliser" or "use":
                UseItem(Hero, MedicineIn(rest), MemberIn(rest) ?? Hero);
                break;
            case "defendre" or "defend" or "defense":
                Defend(Hero);
                break;
            case "avant" or "front":
                ChangeRow(Hero, back: false);
                turnOver = false;
                break;
            case "arriere" or "back":
                if (Members.Count(m => m.Stands) < 2)
                    throw new LocalizedException("Seul, il n'y a pas d'arrière où se mettre.", "Alone, there is no back row to go to.");
                ChangeRow(Hero, back: true);
                turnOver = false;
                break;
            case "aider" or "help" when rest.Length > 0:
                var helped = MemberIn(rest) is { } m && m != Hero && m.Stands ? m : throw new LocalizedException("Aider qui ? Nommez un compagnon debout.", "Help whom? Name a companion on their feet.");
                helped.Helped = true;
                Say(LocalizedText.Create(l => l.Pick($"{Hero.Name[l]} aide {helped.Name[l]} : sa prochaine attaque est favorable.", $"{Hero.Name[l]} helps {helped.Name[l]}: their next attack is favorable.")));
                break;
            case "fuir" or "flee":
                Flee();
                break;
            case "passer" or "pass" or "skip":
                break;
            case "auto":
                Tactics.Play(this, Hero, null);
                break;
            case "aide" or "help":
                return false;
            default:
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Commande inconnue : « {command} » (aide : la liste).", $"Unknown command: \"{command}\" (help: the list).")));
        }
        if (turnOver)
        {
            if (!IsOver)
                EndTurn(Hero);
            Advance();
        }
        return true;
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

    private Fighter? MemberIn(string[] words) => Members.Where(m => !m.Dead)
        .FirstOrDefault(m => m.Name.French.Split(' ', '-').Select(TextKeys.Normalize).Any(words.Contains));

    private static Element? ElementIn(string[] words) => words.Select(w => Terms.ParseElement(w)).FirstOrDefault(e => e is not null);

    private ItemDefinition MedicineIn(string[] words)
    {
        var text = string.Concat(words);
        return CharacterOf(Hero).Sheet.Items.Keys.Select(Catalog.Instance.Item).Where(i => i.Kind == ItemKind.Medicine)
            .OrderByDescending(i => i.Name.French.Length)
            .FirstOrDefault(i => new[] { i.Id, i.Name.French, i.Name.English }.Any(n => text.StartsWith(TextKeys.Normalize(n), StringComparison.Ordinal)))
            ?? throw new LocalizedException("Aucun médicament de ce nom sur vous.", "You carry no medicine of that name.");
    }

    // ───── The end ─────

    /// <summary>What the victory gave, for the report.</summary>
    public int ExperienceEach { get; private set; }
    public IReadOnlyList<(ItemDefinition Item, int Quantity)> Loot { get; private set; } = [];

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
        foreach (var member in Members)
        {
            member.Chant = null;
            if (!member.Dead && member.HitPoints == 0)
                member.HitPoints = 1;
            if (_state.Labyrinth)
                member.Deeds.Add(Deeds.Labyrinth);
        }
        SaveMembers();

        var defeated = Monsters.Where(m => m.Dead).ToList();
        var living = Members.Where(m => !m.Dead).ToList();
        // The GM does not give these XP again, nor those of monsters that beat the party (FightExperienceGuard).
        var guard = _members[0].Character.FightExperience;
        if (outcome != FightOutcome.Victory)
            guard.Lost([.. Enemies.Select(m => m.Monster.Experience)]);
        if (defeated.Count == 0 || living.Count == 0 || outcome == FightOutcome.Defeat)
            return;
        foreach (var member in living)
        {
            var character = CharacterOf(member);
            int level = character.Sheet.Level;
            int share = Spoils.Share(level, defeated.Select(m => m.Monster), living.Count);
            if (member == living[0])
                ExperienceEach = share;
            character.Sheet = character.Sheet.Earn(share);
            Say(LocalizedText.Create(l => $"{member.Name[l]} : +{share} {l.Pick("PX", "XP")}" + (character.Sheet.Level > level ? l.Pick($", niveau {character.Sheet.Level} !", $", level {character.Sheet.Level}!") : ".")));
        }

        guard.Won(defeated.Sum(m => m.Monster.Experience), ExperienceEach, ExperienceEach * living.Count);

        var bearer = CharacterOf(living[0]);
        (bearer.Sheet, Loot) = Spoils.Collect(bearer.Sheet, [.. defeated.Select(m => m.Monster)], _random);
        if (Loot.Count > 0)
            Say(LocalizedText.Create(l => l.Pick("Butin : ", "Loot: ") + LootText(l) + "."));
    }

    public string LootText(Language l) => Spoils.Text(Loot, l);

    /// <summary>The sheets follow the fight: HP, poison, and once it is over deaths and deeds.</summary>
    internal void SaveMembers()
    {
        foreach (var member in Members)
        {
            var character = CharacterOf(member);
            character.Sheet = (character.Sheet with
            {
                MissingHitPoints = Math.Max(0, member.MaxHitPoints - member.HitPoints),
                Poison = member.Poison,
                Dead = IsOver ? member.Dead : character.Sheet.Dead,
            });
            foreach (var deed in IsOver ? member.Deeds.Distinct() : [])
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
        var stats = fight.StatsOf(member);
        // Never down to 0 MP by choice: despair costs more than the skill gives.
        bool Affords(string skill) => tactics != Thrifty && fight.CannotUse(member, skill) is null
            && stats.MagicPoints > Catalog.Instance.Skill(skill).CostAt(stats.Rank);

        var inDanger = fight.Members.Where(m => !m.Dead && (m.Down || m.HitPoints * 3 < m.MaxHitPoints)).OrderBy(m => !m.Down).ThenBy(m => m.HitPoints).ToList();
        if (inDanger.Count > 1 && Affords("group-heal"))
        {
            fight.Cast(member, "group-heal");
            return;
        }
        if (inDanger.Count > 0)
        {
            bool Healed(Fighter target) => fight.Members.Any(m => m.Chant is { Kind: ChantKind.Heal } chant && chant.Target == target.Id);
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
        if (member.Poison > 0 && new[] { "antidote-leaf", "antidote" }.FirstOrDefault(i => stats.Sheet.Count(i) > 0) is { } cure)
        {
            fight.UseItem(member, Catalog.Instance.Item(cure), member);
            return;
        }
        if (tactics == Cautious && member.HitPoints * 2 < member.MaxHitPoints && fight.Members.Any(m => m != member && m.Stands && !m.Back))
        {
            fight.ChangeRow(member, back: true);
            if (fight.CannotAttack(member) is not null)
            {
                fight.Defend(member);
                return;
            }
        }

        var enemies = fight.Enemies;
        var weakest = enemies.OrderBy(e => e.HitPoints).First();
        if (Affords("storm") && enemies.Count >= 3)
        {
            fight.Cast(member, "storm", null, BestElement(weakest));
            return;
        }
        if (Affords("bolt"))
        {
            fight.Cast(member, "bolt", weakest, BestElement(weakest));
            return;
        }
        if (fight.CannotAttack(member) is not null)
            fight.ChangeRow(member, back: false);
        var skill = Fight.Strikes.FirstOrDefault(Affords);
        if (skill is null && tactics != Thrifty && fight.CannotStrikeWithElement(member) is null && stats.MagicPoints > Fight.ElementCost)
        {
            fight.StrikeWithElement(member, weakest);
            return;
        }
        fight.Attack(member, weakest, skill);
    }

    /// <summary>What everyone knows of common monsters: their weakness, or at least no resistance.</summary>
    private static Element BestElement(Fighter target)
    {
        var species = target.Monster.Species;
        return species.Weaknesses.Count > 0 ? species.Weaknesses[0] : Enum.GetValues<Element>().First(e => !species.Resistances.Contains(e));
    }
}
