using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw.Combat;

/// <summary>What a member does on their turn, the hero's commands, and the end of the fight.</summary>
public sealed partial class Fight
{
    // ───── Actions of a member (checked, then done) ─────

    /// <summary>Why a member cannot use a skill now; null when they can.</summary>
    public LocalizedText? CannotUse(Fighter member, string skillId)
    {
        var stats = StatsOf(member);
        var skill = Catalog.Instance.Skill(skillId);
        if (!stats.Has(skillId))
            return LocalizedText.Create(l => l.Pick($"{member.Name[l]} n'a pas la compétence {skill.Name[l]}.", $"{member.Name[l]} does not have the skill {skill.Name[l]}."));
        if (skill.Cost is null)
            return LocalizedText.Create(l => l.Pick($"{skill.Name[l]} ne sert pas en combat.", $"{skill.Name[l]} is of no use in a fight."));
        if (stats.MagicPoints < skill.CostAt(stats.Rank))
            return LocalizedText.Create(l => l.Pick($"{skill.Name[l]} coûte {skill.CostAt(stats.Rank)} PM, il en reste {stats.MagicPoints}.", $"{skill.Name[l]} costs {skill.CostAt(stats.Rank)} MP, {stats.MagicPoints} left."));
        if (skillId == "slash" && stats.Sheet.Weapon is not { Weapon: "sword" })
            return LocalizedText.Create(l => l.Pick($"{skill.Name[l]} demande une épée.", $"{skill.Name[l]} asks for a sword."));
        return skillId is "slash" or "power-strike" ? CannotAttack(member) : null;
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
        var kind = skillId switch { "bolt" => ChantKind.Bolt, "storm" => ChantKind.Storm, "heal" => ChantKind.Heal, _ => ChantKind.GroupHeal };
        Declare(member, kind, target, kind is ChantKind.Bolt or ChantKind.Storm ? element ?? Element.Fire : null, Catalog.Instance.Skill(skillId));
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
        frappe N, taillade N : Frappe puissante, Taillade
        trait N [feu|eau|vent|terre], tempête [élément] : sorts d'attaque, à la fin du round
        soin [nom], soin de groupe : soins, à la fin du round
        objet <médicament> [nom] : utiliser un médicament
        défendre : +3 en Esquive jusqu'au prochain tour
        avant, arrière : changer de rangée (déplacement, l'action reste)
        aider <nom> : la prochaine attaque de ce compagnon est favorable
        fuir ; passer ; auto : jouer ce tour automatiquement
        """,
        """
        attack N (a N): attack enemy N with the weapon in hand
        strike N, slash N: Power Strike, Slash
        bolt N [fire|water|wind|earth], storm [element]: attack spells, at the end of the round
        heal [name], group heal: healing, at the end of the round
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
            if (Monsters.Any(m => m.Monster.Level > 1))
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
            int share = defeated.Sum(m => level - m.Monster.Level >= 20 ? 0 : level - m.Monster.Level >= 10 ? m.Monster.Experience / 2 : m.Monster.Experience) / living.Count;
            if (member == living[0])
                ExperienceEach = share;
            character.Sheet = character.Sheet.Earn(share);
            Say(LocalizedText.Create(l => $"{member.Name[l]} : +{share} {l.Pick("PX", "XP")}" + (character.Sheet.Level > level ? l.Pick($", niveau {character.Sheet.Level} !", $", level {character.Sheet.Level}!") : ".")));
        }

        guard.Won(defeated.Sum(m => m.Monster.Experience), ExperienceEach, ExperienceEach * living.Count);

        var loot = new Dictionary<string, int>();
        foreach (var monster in defeated.Select(m => m.Monster))
        {
            if (monster.Drop is { } drop)
                loot[drop] = loot.GetValueOrDefault(drop) + 1;
            int luck = _random.NextInt(1, 100);
            if (luck == 1)
                loot["monster-card"] = loot.GetValueOrDefault("monster-card") + 1;
            else if (monster.Species.RareDrop is { } rare && luck <= monster.Species.RareUpTo)
                loot[rare] = loot.GetValueOrDefault(rare) + 1;
        }
        var bearer = CharacterOf(living[0]);
        foreach (var (item, quantity) in loot)
            bearer.Sheet = bearer.Sheet.Receive(item, quantity);
        if (bearer.Sheet.ManaStone is { } charges)
            bearer.Sheet = bearer.Sheet with { ManaStone = charges + defeated.Sum(m => m.Monster.Boss ? 10 : 1) };
        Loot = [.. loot.Select(i => (Catalog.Instance.Item(i.Key), i.Value))];
        if (Loot.Count > 0)
            Say(LocalizedText.Create(l => l.Pick("Butin : ", "Loot: ") + LootText(l) + "."));
    }

    public string LootText(Language l) => string.Join(", ", Loot.Select(i => $"{i.Item.Name[l]} × {i.Quantity}"));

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
        var skill = new[] { "slash", "power-strike" }.FirstOrDefault(Affords);
        fight.Attack(member, weakest, skill);
    }

    /// <summary>What everyone knows of common monsters: their weakness, or at least no resistance.</summary>
    private static Element BestElement(Fighter target)
    {
        var species = target.Monster.Species;
        return species.Weaknesses.Count > 0 ? species.Weaknesses[0] : Enum.GetValues<Element>().First(e => !species.Resistances.Contains(e));
    }
}
