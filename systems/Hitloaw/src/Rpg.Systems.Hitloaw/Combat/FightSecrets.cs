using System.Text.RegularExpressions;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Combat;

/// <summary>What only a few can do in a fight: a Sage's Double Chant, a Beast Tamer's Bond (docs/SECRETS.md), a Character Reset (RULES.md, 13).</summary>
public sealed partial class Fight
{
    // ───── Double Chant ─────

    /// <summary>Commands that are an action other than a spell: refused while a second spell is awaited.</summary>
    private static readonly IReadOnlySet<string> OtherActions = new HashSet<string>
    {
        "a", "attaquer", "attaque", "attack", "frappe", "strike", "power", "taillade", "slash", "sauvage", "savage", "royale", "royal", "contenue", "pent", "balayer", "sweep", "element", "orbe", "orb",
        "placage", "plating", "rempart", "bulwark", "objet", "item", "utiliser", "use", "defendre", "defend", "defense", "aider", "fuir", "flee", "mort", "dead", "exiger", "sommer", "demand",
        "guigne", "jinx", "epargner", "epargne", "spare", "lier", "bond", "appeler", "appel", "call", "reset", "reinitialiser", "remise",
    };

    /// <summary>Whether these words of a command (normalized) are an action that is not a spell.</summary>
    internal static bool NotASpell(IReadOnlyList<string> words) => OtherActions.Contains(words[0]) || (words[0] == "help" && words.Count > 1);

    /// <summary>Whether this one has Double Chant and the MP of another spell.</summary>
    internal bool CanChantAgain(Fighter member)
    {
        var stats = StatsOf(member);
        return stats.Has("double-chant") && (new[] { "bolt", "storm", "wall", "heal", "group-heal", "purification" }.Any(s => CannotUse(member, s) is null)
            || new[] { Isekai.Starfall, Isekai.StellarBurst, Isekai.TotalRelease, Isekai.LawOf99 }.Any(s => stats.Sheet.Level(s) > 0 && stats.MagicPoints >= Math.Max(1, Isekai.SpellCost(s, stats.Rank) ?? 1)));
    }

    // ───── Bond ─────

    /// <summary>As many as a party holds, those going along included (RULES.md, 7.1).</summary>
    private const int MaximumInParty = 6;

    /// <summary>The member whose monster ally fights here; null: none.</summary>
    private HitloawCharacter? Tamer => Members.Where(m => m is { IsMonster: false, Ally: false }).Select(CharacterOf).FirstOrDefault(c => c.Sheet.BeastBeside(c.Stats) is not null);

    /// <summary>Why a member cannot make this monster their ally; null when they can.</summary>
    public LocalizedText? CannotBond(Fighter member, Fighter target)
    {
        if (CannotUse(member, "bond") is { } reason)
            return reason;
        if (!target.IsMonster || target.Monster.Boss)
            return LocalizedText.Create(l => l.Pick($"{target.Name[l]} ne peut pas être lié : seul un monstre ordinaire le peut.", $"{target.Name[l]} cannot be bonded: only an ordinary monster can."));
        if (target.Monster.Level > StatsOf(member).Sheet.Level)
            return LocalizedText.Create(l => l.Pick($"{target.Name[l]} est plus fort que {member.Name[l]} : aucun lien ne tiendrait.", $"{target.Name[l]} is stronger than {member.Name[l]}: no bond would hold."));
        if (target.HitPoints > SparedAt)
            return LocalizedText.Create(l => l.Pick($"{target.Name[l]} n'est pas assez affaibli ({SparedAt} PV au plus).", $"{target.Name[l]} is not weak enough ({SparedAt} HP at most)."));
        if (Tamer is { } other && other != CharacterOf(member))
            return new($"{other.Name} a déjà un allié monstre dans le groupe.", $"{other.Name} already has a monster ally in the party.");
        return Members.Count(m => m is { Gone: false, IsMonster: false }) >= MaximumInParty ? new("Le groupe est complet : six membres.", "The party is full: six members.") : null;
    }

    /// <summary>The monster changes sides, with the HP it has left; the ally before it goes free.</summary>
    private void Bond(Fighter member, Fighter target)
    {
        Refuse(CannotBond(member, target));
        Pay(member, Catalog.Instance.Skill("bond"));
        foreach (var former in Members.Where(m => m is { IsMonster: true, Called: false, Gone: false }).ToList())
        {
            former.Fled = true;
            Say(LocalizedText.Create(l => l.Pick($"{former.Name[l]} est libéré de son lien et s'en va.", $"{former.Name[l]} is freed from its bond and goes away.")));
        }
        var stats = target.Monster;
        target.Fled = true;
        var beast = Tamed(stats.Species.Id, stats.Level, target.HitPoints, _state.Fighters.Count(f => f.Beast is not null) + 1);
        _state.Fighters.Add(beast);
        if (Formation)
            Place(beast, PrefersBack(beast));
        var character = CharacterOf(member);
        character.Sheet = character.Sheet with { Beast = new BondedBeast(stats.Species.Id, stats.Level, character.Sheet.Level) };
        Say(LocalizedText.Create(l => l.Pick($"{member.Name[l]} pose la main sur {target.Name[l]}, qui se range à ses côtés.", $"{member.Name[l]} lays a hand on {target.Name[l]}, which comes to their side.")),
            LocalizedText.Create(l => l.Pick($"{target.Name[l]} devient l'allié de {member.Name[l]}", $"{target.Name[l]} becomes {member.Name[l]}'s ally")));
    }

    // ───── Domain ─────

    /// <summary>Why a member cannot call a monster of their labyrinth; null when they can.</summary>
    public LocalizedText? CannotCall(Fighter member) => !StatsOf(member).Has("domain") || !_state.Domain ? new($"Rien ici ne répond à {member.Name.French}.", $"Nothing here answers {member.Name.English}.")
        : _state.Call is null ? new("Un monstre a déjà répondu aujourd'hui.", "A monster already answered today.")
        : Members.Count(m => !m.Gone) >= MaximumInParty ? new("Le groupe est complet : six membres.", "The party is full: six members.") : null;

    /// <summary>Call (docs/SECRETS.md, Domain): an ordinary monster of the labyrinth fights at its Lord's side, for this fight.</summary>
    private void Call(Fighter member)
    {
        Refuse(CannotCall(member));
        var call = _state.Call!;
        _state.Call = null;
        var character = CharacterOf(member);
        character.Sheet = character.Sheet with { Domain = character.Sheet.Domain! with { CallDay = call.Day } };
        var monster = Tamed(call.Species, call.Level, null, _state.Fighters.Count(f => f.Beast is not null) + 1, called: true);
        _state.Fighters.Add(monster);
        if (Formation)
            Place(monster, PrefersBack(monster));
        Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} sort d'un mur à l'appel de {member.Name[l]} et se range à ses côtés.", $"{monster.Name[l]} comes out of a wall at {member.Name[l]}'s call and stands at their side.")),
            LocalizedText.Create(l => l.Pick($"Le labyrinthe répond à {member.Name[l]} : {monster.Name[l]} se bat pour le groupe", $"The labyrinth answers {member.Name[l]}: {monster.Name[l]} fights for the party")));
    }

    /// <summary>The heart of this labyrinth dies: its Lord loses the Domain and falls to 1 HP.</summary>
    private void BreakDomain()
    {
        foreach (var lord in Members.Where(m => m is { IsMonster: false, Dead: false } && CharacterOf(m).Sheet.Domain is { } domain && domain.Area == _state.Area))
        {
            CharacterOf(lord).LoseDomain();
            lord.HitPoints = 1;
            Say(LocalizedText.Create(l => l.Pick($"{lord.Name[l]} s'effondre avec le cœur : 1 PV, et plus de Domaine.", $"{lord.Name[l]} collapses with the heart: 1 HP, and no Domain any more.")));
        }
    }

    // ───── Character Reset ─────

    /// <summary>What must be active from the start to the end of a fight to count (RULES.md, 13.5).</summary>
    private static readonly IReadOnlyList<string> GrowthOptions = [Isekai.GreaterGain, Isekai.LowerNeed, Isekai.Crystallization, Isekai.PartySharing];

    /// <summary>The sheet as the end of the fight counts it: growth options at the lowest level they had since it began.</summary>
    private CharacterSheet Grown(CharacterSheet sheet)
    {
        if (_state.Growth is not { } lowest || !sheet.Isekai)
            return sheet;
        var bonus = new Dictionary<string, int>(sheet.Bonus);
        foreach (var (option, level) in lowest)
            bonus[option] = level;
        return sheet with { Bonus = bonus };
    }

    /// <summary>
    /// Character Reset in a fight: the hero's action. "reset greater-gain 3, appraisal / job warrior / shape spear"; alone, it only
    /// shows what they hold. False: no action taken.
    /// </summary>
    private bool ResetPoints(Fighter member, string command)
    {
        var character = CharacterOf(member);
        if (member != Hero || !character.Sheet.Isekai)
            Refuse(new("Seul un héros venu de notre monde redistribue ses points bonus.", "Only a hero from our world distributes bonus points again."));
        var text = Regex.Replace(command.Trim(), @"^\S+\s*(?:[àa] z[ée]ro\b\s*)?:?\s*", "", RegexOptions.IgnoreCase);
        if (text.Length == 0)
        {
            var held = character.Sheet;
            Say(LocalizedText.Create(l => l.Pick(
                $"Points bonus de {member.Name[l]} : {Isekai.Spent(held.Bonus)}/{Isekai.Points(held)}, {Isekai.Describe(held.Bonus)[l]}. « remise <toutes les options gardées> » les redistribue et prend l'action (« remise aucune » : tout reprendre). Gain accru, Besoin réduit et Cristallisation ne comptent que gardés du début à la fin du combat. ",
                $"{member.Name[l]}'s bonus points: {Isekai.Spent(held.Bonus)}/{Isekai.Points(held)}, {Isekai.Describe(held.Bonus)[l]}. \"reset <every option kept>\" distributes them again and takes the action (\"reset none\": take everything back). Greater Gain, Lower Need and Crystallization only count when kept from the start to the end of the fight. ")
                + Isekai.Prices[l] + "."));
            return false;
        }
        var arguments = new Dictionary<string, string>();
        foreach (var part in text.Split('/', StringSplitOptions.TrimEntries))
        {
            var words = part.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            string? key = arguments.Count == 0 || words.Length < 2 ? null
                : TextKeys.Normalize(words[0]) switch { "classe" or "job" => "job", "autres" or "extra" => "extra_jobs", "forme" or "shape" => "shape", _ => null };
            if (arguments.Count == 0)
                arguments["options"] = TextKeys.Normalize(part) is "aucune" or "aucun" or "none" ? "" : part;
            else if (key is null)
                Refuse(new($"« {part} » : après « / », classe, autres ou forme.", $"\"{part}\": after \"/\", job, extra or shape."));
            else
                arguments[key] = words[1];
        }
        var action = GmAction.Create(HitloawGameRules.CharacterReset, arguments);
        // The sheet holds the HP of the last command: the reset starts from those of the fight.
        SaveMembers();
        Refuse(character.Validate(action));
        var before = GrowthOptions.ToDictionary(o => o, o => character.Sheet.Level(o));
        if (character.Apply(action) is not GmActionApplied applied)
            throw new InvalidOperationException("A validated reset was refused.");
        _state.Growth = GrowthOptions.ToDictionary(o => o, o => Math.Min(_state.Growth?.GetValueOrDefault(o) ?? before[o], character.Sheet.Level(o)));
        // Another job changes the effects the whole party gets. Nothing is given back.
        foreach (var fighter in Members.Where(m => m.Member is not null))
        {
            fighter.MaxHitPoints = StatsOf(fighter).MaxHitPoints;
            fighter.HitPoints = Math.Min(fighter.HitPoints, fighter.MaxHitPoints);
        }
        Say(applied.Note, LocalizedText.Create(l => l.Pick($"{member.Name[l]} change en plein combat, sans un geste ({Isekai.Describe(character.Sheet.Bonus)[l]})", $"{member.Name[l]} changes in the middle of the fight, without a gesture ({Isekai.Describe(character.Sheet.Bonus)[l]})")));
        return true;
    }
}
