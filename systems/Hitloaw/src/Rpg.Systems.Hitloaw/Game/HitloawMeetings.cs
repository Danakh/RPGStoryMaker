using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw.Game;

/// <summary>Whom a stretch of exploration may meet, rarely, instead of monsters (RULES.md, 10.5).</summary>
public enum Meeting { Strangers, Wounded, Murderers }

/// <summary>The people met in labyrinths: the draw, and what each meeting asks of the GM.</summary>
public sealed partial class HitloawParty
{
    /// <summary>One chance in this many for each box gained: about 5% for a floor of six boxes, however many stretches it takes.</summary>
    public const int MeetingOdds = 120;

    /// <summary>Jobs of those who go down.</summary>
    private static readonly IReadOnlyList<string> DelverJobs = ["explorer", "warrior", "swordsman", "monk", "mage", "priest", "beast-warrior"];

    /// <summary>People who live off a floor are worth its monsters (RULES.md, 11).</summary>
    private static PersonFoe Delver(string job, int floor) => new(Catalog.Instance.Job(job), Math.Clamp(floor + 4, 5, PersonFoe.MaximumLevel));

    /// <summary>What they carry, for the GM to show the weapons the fight or the loot will have.</summary>
    private static string Gear(PersonFoe person, Language l) => string.Join(", ", CharacterBuilder.Equipment(person).Select(i => Catalog.Instance.Item(i).Name[l]));

    /// <summary>The meeting of a stretch that gained <paramref name="boxes"/>, or null. Nobody is met on a floor nobody ever reached.</summary>
    private Meeting? DrawMeeting(int floor, int boxes, IRandomSource random) =>
        boxes <= 0 || (Here is { } labyrinth && floor > labyrinth.Reached) || random.NextInt(1, MeetingOdds) > boxes ? null : (Meeting)(random.NextInt(1, 3) - 1);

    /// <summary>What the player sees of it, and what the GM is asked to do.</summary>
    private (LocalizedText Seen, LocalizedText Told) Meet(Meeting meeting, int floor, IRandomSource random) => meeting switch
    {
        Meeting.Strangers => MeetStrangers(floor, random),
        Meeting.Wounded => FindWounded(floor, random),
        _ => MeetMurderers(floor, random),
    };

    private (LocalizedText, LocalizedText) MeetStrangers(int floor, IRandomSource random)
    {
        var people = Enumerable.Range(0, random.NextInt(2, 5)).Select(_ => Delver(DelverJobs[random.NextInt(1, DelverJobs.Count) - 1], floor)).ToList();
        // What they have to trade: the floor below, when somebody has been there.
        var below = Here is { } labyrinth && floor < labyrinth.Reached ? labyrinth.SpeciesOf(floor + 1).Name : null;
        return (new("un autre groupe", "another party"), LocalizedText.Create(l =>
        {
            string jobs = string.Join(", ", people.GroupBy(p => p.Job).Select(g => $"{g.Count()} {g.Key.Name[l]} ({Gear(g.First(), l)})"));
            return l.Pick(
                $"Le groupe croise un autre groupe ({jobs} ; niveau {people[0].Level}, que personne ne voit), sans hostilité. Mais ici nul ne se fie à personne : pas de témoin, et le labyrinthe efface les corps dans l'heure. Montre-le : armes en main, distance gardée, dos au mur, personne ne dit combien il est blessé ni ce qu'il a trouvé. Ils ne veulent que passer ; bien abordés, ils échangent une nouvelle contre une autre"
                    + (below is null ? "." : $" (ils savent ce qui vit à l'étage {floor + 1} : {below[l]}).") + " Ils n'attaquent pas les premiers ; un combat ne vient que du joueur (fight_people, « sans raison légitime »). Laisse le joueur décider.",
                $"The party comes across another party ({jobs}; level {people[0].Level}, which nobody sees), without hostility. But down here nobody trusts anyone: no witness, and the labyrinth clears bodies away within the hour. Show it: weapons in hand, distance kept, backs to the wall, nobody says how badly they are hurt nor what they found. They only want to pass; well approached, they trade one piece of news for another"
                    + (below is null ? "." : $" (they know what lives on floor {floor + 1}: {below[l]}).") + " They do not attack first; a fight only comes from the player (fight_people, \"no lawful reason\"). Let the player decide.");
        }));
    }

    private (LocalizedText, LocalizedText) FindWounded(int floor, IRandomSource random)
    {
        var person = Delver(DelverJobs[random.NextInt(1, DelverJobs.Count) - 1], floor);
        Hero.Sheet = Hero.Sheet with { Fallen = [.. Hero.Sheet.Fallen, new FallenPerson(person.Name, person.Id, FightCause.Unlawful, Found: true)] };
        return (new("un blessé, seul", "a wounded person, alone"), LocalizedText.Create(l => l.Pick(
            $"Le groupe trouve une personne seule et gravement blessée ({person.Name[l]} ; sur elle : {Gear(person, l)}), incapable de marcher ni de se défendre, qui craint autant le groupe que les monstres. Crée ce PNJ, adulte. Le joueur décide : soigner (tend_wounded), puis l'aider à sortir ; passer son chemin ; ou achever ou dépouiller (decide_fate, un crime même sans témoin : dis-le s'il y pense). Ne choisis pas pour lui.",
            $"The party finds someone alone and badly wounded ({person.Name[l]}; on them: {Gear(person, l)}), unable to walk or defend themselves, who fears the party as much as the monsters. Create this NPC, an adult. The player decides: tend them (tend_wounded), then help them out; walk on; or kill or strip them (decide_fate, a crime even without a witness: say so if they consider it). Do not choose for them.")));
    }

    /// <summary>
    /// Outlaws who live off lone parties. Their number does not depend on the party, but they only strike when they are more; one
    /// member noticing them is enough.
    /// </summary>
    private (LocalizedText, LocalizedText) MeetMurderers(int floor, IRandomSource random)
    {
        int count = random.NextInt(2, 4), difficulty = 12 + Ranks.Of(floor);
        var rolls = Living.Select(m => (m.Name, Result: m.RollCheck(Stat.Int, "noticing", difficulty, RollBias.Normal, random))).ToList();
        bool noticed = rolls.Any(r => r.Result.Success), strike = count > Living.Count() + FightAllies.Count + (Beast is null ? 0 : 1);
        var foe = Delver("outlaw", floor);
        LocalizedText Seen(LocalizedText what) => LocalizedText.Create(l => what[l] + l.Pick(" (remarquer, contre ", " (noticing, against ") + $"{difficulty} : "
            + string.Join(" ; ", rolls.Select(r => $"{r.Name} {r.Result.Roll}, {HitloawCharacter.Result(r.Result.Roll, r.Result.Success)[l]}")) + ")");
        if (!strike)
            return noticed
                ? (Seen(new("des gens qui suivent le groupe", "people following the party")), LocalizedText.Create(l => l.Pick(
                    $"{count} Hors-la-loi ({Gear(foe, l)}) qui tuent les gens isolés suivaient le groupe ; il les a vus, et ils le jugent trop nombreux : ils se retirent. Si le joueur les poursuit : {HitloawGameRules.PeopleOrder(foe, count, null, l)}.",
                    $"{count} Outlaws ({Gear(foe, l)}) who kill lone people were following the party; it saw them, and they find it too numerous: they draw back. If the player goes after them: {HitloawGameRules.PeopleOrder(foe, count, null, l)}.")))
                : (Seen(new("l'impression d'être suivi", "a feeling of being followed")), new(
                    "Quelqu'un a suivi le groupe un moment, puis a renoncé : fais sentir un malaise (un pas de trop dans l'écho), sans dire qui c'était.",
                    "Someone followed the party for a while, then gave up: let an unease show (one step too many in the echo), without saying who it was."));
        return noticed
            ? (Seen(new("des tueurs à l'affût, repérés", "killers lying in wait, noticed")), LocalizedText.Create(l => l.Pick(
                $"{count} Hors-la-loi ({Gear(foe, l)}) qui tuent les gens isolés attendent le groupe ; il les a repérés avant et ils ne le savent pas. N'engage pas le combat : décris-les et demande au joueur s'il fuit ou s'il affronte. Il fuit ou les évite : request_check de groupe (Agilité, discrétion, Normal) ; réussi, ils perdent sa trace ; raté, {HitloawGameRules.PeopleOrder(foe, count, null, l)}. Il affronte : {HitloawGameRules.PeopleOrder(foe, count, Surprised.Foes, l)}.",
                $"{count} Outlaws ({Gear(foe, l)}) who kill lone people are waiting for the party; it noticed them first and they do not know. Do not start the fight: describe them and ask the player whether they flee or face them. They flee or avoid them: group request_check (Agility, stealth, Normal); passed, the killers lose the trail; failed, {HitloawGameRules.PeopleOrder(foe, count, null, l)}. They face them: {HitloawGameRules.PeopleOrder(foe, count, Surprised.Foes, l)}.")))
            : (Seen(new("des tueurs en embuscade", "killers in ambush")), LocalizedText.Create(l => l.Pick(
                $"{count} Hors-la-loi ({Gear(foe, l)}) qui tuent les gens isolés tombent sur le groupe, qui n'a rien vu venir. Maintenant : {HitloawGameRules.PeopleOrder(foe, count, Surprised.Character, l)}. On peut encore fuir pendant le combat.",
                $"{count} Outlaws ({Gear(foe, l)}) who kill lone people fall on the party, which saw nothing coming. Now: {HitloawGameRules.PeopleOrder(foe, count, Surprised.Character, l)}. One may still flee during the fight.")));
    }

    // ───── The wounded ─────

    /// <summary>The wounded person found here, not tended yet.</summary>
    internal FallenPerson? Wounded => Hero.Sheet.Fallen.FirstOrDefault(f => f.Found);

    /// <summary>Back on their feet: they are led out of the labyrinth.</summary>
    internal LocalizedText Raise(FallenPerson wounded)
    {
        Hero.Sheet = Hero.Sheet with { Fallen = [.. Hero.Sheet.Fallen.Where(f => f != wounded)], Escorted = [.. Hero.Sheet.Escorted, new EscortedPerson(wounded.Name, wounded.Person.Level - 4)] };
        return new("Le blessé tient debout, mais ne se battra pas. Si le groupe l'aide à sortir : npc_follow sans rôle au combat ; une fois dehors, ou s'il est perdu en route, end_escort.",
            "The wounded person can stand, but will not fight. If the party helps them out: npc_follow with no role in fights; once outside, or if they are lost on the way, end_escort.");
    }

    internal void BindBadly(FallenPerson wounded) =>
        Hero.Sheet = Hero.Sheet with { Fallen = [.. Hero.Sheet.Fallen.Select(f => f == wounded ? f with { FirstAidFailed = true } : f)] };

    internal LocalizedText? CannotEndEscort(bool safe) => Hero.Sheet.Escorted.Count == 0 ? new("Le groupe n'aide aucun blessé à sortir.", "The party is helping no wounded person out.")
        : safe && _area is not null ? new("Le groupe est encore dans le labyrinthe : le blessé n'est pas en sûreté.", "The party is still in the labyrinth: the wounded person is not safe.") : null;

    /// <summary>Outside, the feat is worth 50 XP × the floor (RULES.md, 5), once.</summary>
    internal GmActionApplied EndEscort(bool safe)
    {
        int experience = safe ? Hero.Sheet.Escorted.Sum(e => 50 * e.Floor) : 0;
        Hero.Sheet = Hero.Sheet with { Escorted = [] };
        if (!safe)
            return new GmActionApplied(new("Le blessé n'est pas sorti du labyrinthe.", "The wounded person did not make it out of the labyrinth."));
        var shared = Share(experience);
        return new GmActionApplied(LocalizedText.Create(l => l.Pick("Le blessé est sorti vivant. ", "The wounded person is out alive. ") + shared[l]), LocalizedText.Create(l => shared[l] + l.Pick(
            " Dans ce métier, presque personne ne l'aurait fait : sa reconnaissance vaut un service, une nouvelle ou un mot à la guilde, pas de l'or. PX déjà donnés par le moteur.",
            " In this trade, hardly anyone would have done it: their gratitude is worth a favor, a piece of news or a word at the guild, not gold. The engine already gave the XP.")));
    }

    private LocalizedText DescribeWounded() => LocalizedText.Create(l => string.Join("\n", new[]
    {
        Wounded is { } wounded ? l.Pick($"Blessé trouvé ici, seul et sans défense : {wounded.Name[l]} (tend_wounded, ou decide_fate : l'achever ou le dépouiller est un crime).", $"Wounded person found here, alone and defenseless: {wounded.Name[l]} (tend_wounded, or decide_fate: killing or stripping them is a crime).") : "",
        Hero.Sheet.Escorted.Count > 0 ? l.Pick("Blessé soigné par le groupe, à sortir du labyrinthe : ", "Wounded person tended by the party, to be led out of the labyrinth: ") + string.Join(", ", Hero.Sheet.Escorted.Select(e => e.Name[l]))
            + (_area is null ? l.Pick(" (dehors : end_escort maintenant).", " (outside: end_escort now).") : l.Pick(" (ne se bat pas ; end_escort une fois dehors, ou s'il est perdu).", " (does not fight; end_escort once outside, or if they are lost).")) : "",
    }.Where(t => t.Length > 0)));
}

public sealed partial class HitloawGameRules
{
    public const string TendWounded = "tend_wounded", EndEscort = "end_escort";

    private static readonly LocalizedText FirstAid = new("premiers secours", "first aid"), SafeOutside = new("sorti vivant", "out alive"), LostOnTheWay = new("mort ou abandonné", "dead or left behind");

    private static readonly LocalizedText HealingSpell = new("un sort de soin", "a healing spell");

    /// <summary>Medicines that close a wound.</summary>
    private static IEnumerable<ItemDefinition> WoundMedicines => Catalog.Instance.Items.Where(i => i.Kind == ItemKind.Medicine && (i.Hp is not null || i.Restores));

    public static bool IsFirstAid(string? means) => Terms.Same(means, FirstAid);
    public static bool IsHealingSpell(string? means) => Terms.Same(means, HealingSpell);
    public static ItemDefinition? WoundMedicine(string? means) => Catalog.Instance.FindItem(means) is { } item && WoundMedicines.Contains(item) ? item : null;

    /// <summary>Whether the wounded person came out alive; null: unreadable.</summary>
    public static bool? ParseEscort(string? text) => Terms.Same(text, SafeOutside) ? true : Terms.Same(text, LostOnTheWay) ? false : null;

    private static IEnumerable<GmActionDefinition> WoundedActions(Language l) =>
    [
        new(TendWounded, new("Le personnage soigne le blessé trouvé dans le labyrinthe (jamais un membre du groupe). Le moteur retire le médicament ou les PM, ou fait le test des premiers secours (une seule tentative) : jamais de request_check en plus.",
                "The character tends the wounded person found in the labyrinth (never a party member). The engine takes the medicine or the MP, or rolls the first aid check (one try only): never a request_check besides."),
            [new("means", GmSchema.Enum([FirstAid[l], HealingSpell[l], .. WoundMedicines.Select(i => i.Name[l])]), new("Avec quoi, selon ce que dit le joueur", "With what, as the player says"))], CompanionsMayAct: true),
        new(EndEscort, new("Ce que devient le blessé que le groupe aidait à sortir du labyrinthe. Dehors et vivant, le moteur donne les PX.", "What becomes of the wounded person the party was helping out of the labyrinth. Outside and alive, the engine gives the XP."),
            [new("outcome", GmSchema.Enum([SafeOutside[l], LostOnTheWay[l]]), new("Sorti vivant (une fois hors du labyrinthe seulement), ou mort ou abandonné en route", "Out alive (only once outside the labyrinth), or dead or left behind on the way"))]),
    ];

    /// <summary>The fight_people action against <paramref name="count"/> Outlaws, in words, for the GM to emit.</summary>
    internal static string PeopleOrder(PersonFoe foe, int count, Surprised? surprise, Language l) =>
        $"fight_people (job {foe.Job.Name[l]}, level {foe.Level}, count {count}, cause {l.Pick("«", "\"")}{l.Pick(" ", "")}{Causes.First(c => c.Cause == FightCause.Outlaws).Name[l]}{l.Pick(" »", "\"")}"
        + (surprise is null ? "" : $", surprise {l.Pick("« ", "\"")}{(surprise == Surprised.Foes ? FoesSurprised : PartySurprised)[l]}{l.Pick(" »", "\"")}") + ")";
}

/// <summary>Tending the wounded person found in a labyrinth.</summary>
public sealed partial class HitloawCharacter
{
    /// <summary>The healing spell of this character, Heal first (a Priest only has Group Heal).</summary>
    private SkillDefinition? HealingSkill => new[] { "heal", "group-heal" }.Where(Stats.Has).Select(Content.Skill).FirstOrDefault();

    private LocalizedText? ValidateWounded(GmAction action)
    {
        if (action.Type == HitloawGameRules.EndEscort)
            return HitloawGameRules.ParseEscort(action.GetText("outcome")) is not { } safe ? Missing("outcome") : (Group ?? new HitloawParty(new Party(this))).CannotEndEscort(safe);
        var means = action.GetText("means");
        if (Leader.Sheet.Fallen.FirstOrDefault(f => f.Found) is not { } wounded)
            return new("Il n'y a pas de blessé à soigner ici (un membre du groupe : use_item).", "There is no wounded person to tend here (a party member: use_item).");
        if (HitloawGameRules.IsFirstAid(means))
            return wounded.FirstAidFailed ? new("Les premiers secours ont déjà échoué : il faut un médicament ou la magie.", "First aid already failed: it takes a medicine or magic.") : null;
        if (HitloawGameRules.IsHealingSpell(means))
        {
            if (HealingSkill is not { } skill)
                return new($"{Name} ne connaît aucun sort de soin.", $"{Name} knows no healing spell.");
            int cost = skill.CostAt(Stats.Rank);
            return Stats.MagicPoints < cost ? LocalizedText.Create(l => l.Pick($"{skill.Name[l]} coûte {cost} PM, il en reste {Stats.MagicPoints}.", $"{skill.Name[l]} costs {cost} MP, {Stats.MagicPoints} left.")) : null;
        }
        return HitloawGameRules.WoundMedicine(means) is { } medicine ? CannotUse(medicine, this) : Missing("means");
    }

    private GmActionResult ApplyWounded(GmAction action)
    {
        var group = Group ?? new HitloawParty(new Party(this));
        if (action.Type == HitloawGameRules.EndEscort)
            return group.EndEscort(HitloawGameRules.ParseEscort(action.GetText("outcome"))!.Value);
        var means = action.GetText("means");
        if (HitloawGameRules.IsFirstAid(means))
            return new GmRollRequired(new LocalizedText("Premiers secours (Esprit, soins, Normal 13)", "First aid (Spirit, care, Normal 13)"));
        LocalizedText spent;
        if (HitloawGameRules.WoundMedicine(means) is { } medicine)
        {
            Sheet = Sheet.Remove(medicine.Id, 1);
            spent = LocalizedText.Create(l => $"{medicine.Name[l]} × 1");
        }
        else
        {
            var skill = HealingSkill!;
            int cost = skill.CostAt(Stats.Rank);
            Sheet = Sheet with { MissingMagicPoints = Sheet.MissingMagicPoints + cost };
            spent = LocalizedText.Create(l => $"{skill.Name[l]}, {cost} {l.Pick("PM", "MP")}");
        }
        var next = group.Raise(group.Wounded!);
        var note = LocalizedText.Create(l => l.Pick($"{Name} soigne le blessé ({spent[l]}).", $"{Name} tends the wounded person ({spent[l]})."));
        return new GmActionApplied(note, LocalizedText.Create(l => $"{note[l]} {next[l]}"));
    }

    /// <summary>First aid: one try; failed, only a medicine or magic will do.</summary>
    private GmRollResolution GiveFirstAid(IRandomSource random)
    {
        var group = Group ?? new HitloawParty(new Party(this));
        var (roll, success) = RollCheck(Stat.Spi, "care", 13, RollBias.Normal, random);
        LocalizedText next;
        if (success)
            next = group.Raise(group.Wounded!);
        else
        {
            group.BindBadly(group.Wounded!);
            next = new("La plaie ne se ferme pas : sans médicament ni magie, le blessé ne marchera pas, et mourra ici.", "The wound does not close: without a medicine or magic, the wounded person will not walk, and will die here.");
        }
        var detail = LocalizedText.Create(l => $"{Name} — {l.Pick("premiers secours", "first aid")} : {roll}, {Result(roll, success)[l]}");
        return new GmRollResolution(detail, LocalizedText.Create(l => $"{detail[l]}. {next[l]}"), success);
    }
}
