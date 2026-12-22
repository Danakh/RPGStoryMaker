using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw.Game;

/// <summary>What is done with the defeated.</summary>
public enum Fate { Spare, Strip, Kill }

/// <summary>Fights against people and the law about them (RULES.md, 9.3 and 9.4): the GM's actions, and how they are read.</summary>
public sealed partial class HitloawGameRules
{
    public const string FightPeople = "fight_people", DecideFate = "decide_fate", RecordCrime = "record_crime", Pardon = "pardon", ClaimBounty = "claim_bounty";

    private static readonly IReadOnlyList<(FightCause Cause, LocalizedText Name)> Causes =
    [
        (FightCause.Outlaws, new("ce sont des Hors-la-loi", "they are Outlaws")),
        (FightCause.SelfDefense, new("légitime défense", "self-defense")),
        (FightCause.Duel, new("duel", "duel")),
        (FightCause.War, new("guerre", "war")),
        (FightCause.Unlawful, new("sans raison légitime", "no lawful reason")),
    ];

    private static readonly IReadOnlyList<(Fate Fate, LocalizedText Name)> Fates =
        [(Fate.Spare, new("épargner", "spare")), (Fate.Strip, new("dépouiller", "strip")), (Fate.Kill, new("achever", "kill"))];

    private static readonly LocalizedText Killing = new("meurtre", "killing"), Robbery = new("vol avec violence", "violent robbery");

    public static FightCause? ParseCause(string? text) => Causes.Where(c => Terms.Same(text, c.Name)).Select(c => (FightCause?)c.Cause).FirstOrDefault();
    public static Fate? ParseFate(string? text) => Fates.Where(f => Terms.Same(text, f.Name)).Select(f => (Fate?)f.Fate).FirstOrDefault();
    public static bool IsCrime(string? text) => Terms.Same(text, Killing) || Terms.Same(text, Robbery);

    private static IEnumerable<GmActionDefinition> LawActions(Language l)
    {
        GmActionParameter Choice(string name, IEnumerable<LocalizedText> values, LocalizedText description, bool optional = false) => new(name, GmSchema.Enum(values.Select(v => v[l])), description, optional);
        return
        [
            new(FightPeople, new("Commence un combat contre des personnes (une action par classe). Le moteur joue tout ; un vaincu est à terre, pas forcément mort. Jamais pour un monstre : start_combat.",
                    "Starts a fight against people (one action per job). The engine plays it all; the defeated are down, not necessarily dead. Never for a monster: start_combat."),
                [
                    Choice("job", Catalog.Instance.KnownJobs.Select(j => j.Name), new("Leur classe", "Their job")),
                    new("level", GmSchema.Integer(1, PersonFoe.MaximumLevel), new("Leur niveau, que personne ne voit : jeune adulte 5, garde ou bandit de métier 10, vétéran 20 à 30", "Their level, which nobody sees: young adult 5, guard or career bandit 10, veteran 20 to 30")),
                    new("count", GmSchema.Integer(1, PersonFoe.MaximumInFight), new("Combien : autant que le groupe pour un combat égal ; un seul pour un duel", "How many: as many as the party for an even fight; one for a duel")),
                    Choice("cause", Causes.Select(c => c.Name), new("Ce que dit la loi : contre des Hors-la-loi, en légitime défense (ils ont attaqué), en duel ou à la guerre, tuer est permis ; sans raison légitime, tuer fait du personnage un Hors-la-loi", "What the law says: against Outlaws, in self-defense (they attacked), in a duel or at war, killing is allowed; with no lawful reason, killing makes the character an Outlaw")),
                    new("champion", GmSchema.String(), new("Duel seulement : le compagnon (esclave compris) qui se bat à la place du personnage", "Duel only: the companion (slave included) who fights in the character's place"), true),
                    Choice("surprise", [None, FoesSurprised, PartySurprised], new("Qui est pris au dépourvu et perd son premier tour", "Who is caught unawares and loses their first turn"), optional: true),
                ]),
            new(DecideFate, new("Après un combat gagné contre des personnes, ou devant un blessé trouvé sans défense : ce que le joueur a clairement décidé de faire des vaincus à terre. Le moteur donne l'équipement pris et applique la loi.",
                    "After a fight won against people, or before a wounded person found defenseless: what the player clearly decided to do with them. The engine gives the equipment taken and applies the law."),
                [
                    Choice("fate", Fates.Select(f => f.Name), new("Épargner (laisser partir, remettre aux Chevaliers), dépouiller (prendre leur équipement, vivants) ou achever", "Spare (let go, hand over to the Knights), strip (take their equipment, alive) or kill")),
                    new("person", GmSchema.String(), new("Le nom d'un seul vaincu ; sans ce champ : tous", "The name of one of the defeated; without this field: all"), true),
                ], CompanionsMayAct: true),
            new(RecordCrime, new("Hors combat, le personnage vient de tuer ou de voler avec violence un habitant, sans raison légitime : il devient Hors-la-loi, témoin ou non. Jamais pour un simple vol, ni contre un Hors-la-loi.",
                    "Outside a fight, the character just killed or violently robbed an inhabitant without lawful reason: they become an Outlaw, witness or not. Never for a simple theft, nor against an Outlaw."),
                [Choice("crime", [Killing, Robbery], new("Le crime", "The crime"))], CompanionsMayAct: true),
            new(Pardon, new("Un noble ou le temple pardonne le personnage : il n'est plus Hors-la-loi et retrouve sa classe.", "A noble or the temple pardons the character: they are no longer an Outlaw and have their job back."), [], CompanionsMayAct: true),
            new(ClaimBounty, new("Aux Chevaliers : le personnage remet les cartes d'âme des Hors-la-loi morts, le moteur paie la prime (50 d'argent par Rang). Pour un criminel célèbre, ajoute give_money.",
                    "To the Knights: the character hands over the Soul Cards of dead Outlaws, the engine pays the bounty (50 silver per Rank). For a famous criminal, add give_money."), [], CompanionsMayAct: true),
        ];
    }

    private static LocalizedText? ValidatePeople(GmAction action)
    {
        if (Catalog.Instance.FindJob(action.GetText("job")) is null)
            return new($"Classe inconnue : « {action.GetText("job")} ».", $"Unknown job: \"{action.GetText("job")}\".");
        if (action.GetInt("level") is not (>= 1 and <= PersonFoe.MaximumLevel))
            return new($"« level » : de 1 à {PersonFoe.MaximumLevel}.", $"\"level\": from 1 to {PersonFoe.MaximumLevel}.");
        if (action.GetInt("count") is not >= 1)
            return new("« count » : 1 au moins.", "\"count\": at least 1.");
        if (action.GetInt("count") > PersonFoe.MaximumInFight)
            return TooManyPeople;
        if (ParseCause(action.GetText("cause")) is not { } cause)
            return new($"« cause » inconnue : « {action.GetText("cause")} ».", $"Unknown \"cause\": \"{action.GetText("cause")}\".");
        return cause == FightCause.Duel && action.GetInt("count") > 1 ? new("Un duel se fait toujours à un contre un.", "A duel is always one against one.") : null;
    }

    private static readonly LocalizedText TooManyPeople = new($"{PersonFoe.MaximumInFight} personnes au plus dans un combat.", $"{PersonFoe.MaximumInFight} people at most in a fight.");

    private static GmAction PeopleAction(PersonFoe person, int count, string? name, LocalizedText surprise, Language l)
    {
        var cause = Causes.First(c => c.Cause == (person.Job.Id == "outlaw" ? FightCause.Outlaws : FightCause.SelfDefense)).Name[l];
        return name is null ? GmAction.Create(FightPeople, new { job = person.Job.Name[l], level = person.Level, count, cause, surprise = surprise[l] })
            : GmAction.Create(FightPeople, new { job = person.Job.Name[l], level = person.Level, count = 1, cause, surprise = surprise[l], name });
    }
}

/// <summary>The law on one character: the defeated, crimes, pardon, bounties.</summary>
public sealed partial class HitloawCharacter
{
    /// <summary>In copper, for each Rank of a dead Outlaw.</summary>
    public const int BountyPerRank = 50 * Terms.CopperPerSilver;

    /// <summary>What may be done with the defeated, for the GM to say before the player chooses.</summary>
    internal static LocalizedText LawOn(FightCause? cause) => cause switch
    {
        FightCause.Outlaws => new("La loi ne protège pas un Hors-la-loi : l'achever ou le dépouiller est permis, et sa carte vaut une prime auprès des Chevaliers.", "The law does not protect an Outlaw: killing or stripping them is allowed, and their card is worth a bounty to the Knights."),
        FightCause.Duel => new("Le vainqueur peut tuer le vaincu ou garder son équipement ; s'il l'épargne, le duel compte comme un match nul.", "The winner may kill the loser or keep their equipment; if they are spared, the duel counts as a draw."),
        FightCause.War => new("À la guerre, l'achever ou le dépouiller est permis.", "At war, killing or stripping them is allowed."),
        _ => new("Achever ou dépouiller un habitant à terre est un crime, qui ferait du personnage un Hors-la-loi : préviens le joueur s'il y pense.", "Killing or stripping an inhabitant who is down is a crime, which would make the character an Outlaw: warn the player if they consider it."),
    };

    /// <summary>The hero's sheet holds the defeated, whoever acts.</summary>
    private HitloawCharacter Leader => Group?.Hero ?? this;

    /// <summary>Whose sheet holds the defeated: the first to fight, the hero or their champion.</summary>
    private HitloawCharacter Keeper => Group?.Living.FirstOrDefault(m => m.Sheet.Fallen.Count > 0) ?? Leader;

    private IReadOnlyList<FallenPerson> Concerned(GmAction action) => action.GetText("person") is not { } name
        // Without a name: the defeated of the last fight, before someone found wounded.
        ? Keeper.Sheet.Fallen.Any(f => !f.Found) ? [.. Keeper.Sheet.Fallen.Where(f => !f.Found)] : Keeper.Sheet.Fallen
        : [.. Keeper.Sheet.Fallen.Where(f => TextKeys.Same(name, f.Name))];

    private static LocalizedText OutlawAlready(string name) => new($"{name} est déjà Hors-la-loi.", $"{name} is already an Outlaw.");

    private LocalizedText? ValidateLaw(GmAction action) => action.Type switch
    {
        HitloawGameRules.DecideFate => HitloawGameRules.ParseFate(action.GetText("fate")) is null ? Missing("fate")
            : Keeper.Sheet.Fallen.Count == 0 ? new("Personne n'est à la merci du groupe.", "Nobody is at the party's mercy.")
            : Concerned(action).Count == 0 ? LocalizedText.Create(l => l.Pick("Vaincus à terre : ", "The defeated: ") + string.Join(", ", Keeper.Sheet.Fallen.Select(f => f.Name[l])) + ".") : null,
        HitloawGameRules.RecordCrime => !HitloawGameRules.IsCrime(action.GetText("crime")) ? Missing("crime") : Sheet.Outlaw ? OutlawAlready(Name) : null,
        HitloawGameRules.Pardon => Sheet.Outlaw ? null : new($"{Name} n'est pas Hors-la-loi.", $"{Name} is not an Outlaw."),
        HitloawGameRules.ClaimBounty => Sheet.Outlaw ? new($"{Name} est Hors-la-loi : les Chevaliers l'arrêteraient.", $"{Name} is an Outlaw: the Knights would arrest them.")
            : Bounties.Count == 0 ? new($"{Name} n'a aucune carte d'âme de Hors-la-loi à remettre.", $"{Name} has no Soul Card of an Outlaw to hand over.") : null,
        _ => HitloawGameRules.ValidateFight(action) ?? (HitloawGameRules.ParseCause(action.GetText("cause")) == FightCause.Duel ? ValidateDuel(action.GetText("champion")) : null),
    };

    /// <summary>Only Free people challenge and are challenged; a champion of the party may stand in (RULES.md, 9.4).</summary>
    private LocalizedText? ValidateDuel(string? champion) =>
        Leader.Sheet.Outlaw ? new($"{Leader.Name} est Hors-la-loi : personne ne lui doit un duel.", $"{Leader.Name} is an Outlaw: nobody owes them a duel.")
        : Leader.IsSlave ? new($"{Leader.Name} est esclave : on ne défie pas un esclave, mais son maître peut l'envoyer se battre pour lui.", $"{Leader.Name} is a slave: a slave is not challenged, but their owner may send them to fight in their place.")
        : Leader.Sheet.Resident ? new($"{Leader.Name} est résident : seules les personnes libres et les nobles se battent en duel.", $"{Leader.Name} is a Resident: only Free people and nobles fight duels.")
        : champion is not null && Member(champion) is null ? NotAMember(champion) : null;

    private IReadOnlyList<(ItemDefinition Card, int Quantity)> Bounties => [.. Sheet.Items.Select(i => (Card: Content.Item(i.Key), Quantity: i.Value)).Where(i => i.Card.BountyRank > 0)];

    private GmActionResult ApplyLaw(GmAction action)
    {
        switch (action.Type)
        {
            case HitloawGameRules.DecideFate:
                return Decide(HitloawGameRules.ParseFate(action.GetText("fate"))!.Value, Concerned(action));
            case HitloawGameRules.RecordCrime:
                Sheet = Sheet.With(Deeds.Crime).BecomeOutlaw();
                return new GmActionApplied(Condemned);
            case HitloawGameRules.Pardon:
                Sheet = Sheet.Pardoned();
                return new GmActionApplied(LocalizedText.Create(l => l.Pick($"{Name} est pardonné et redevient {Sheet.Job.Name[l]}.", $"{Name} is pardoned and is a {Sheet.Job.Name[l]} again.")));
            case HitloawGameRules.ClaimBounty:
            {
                long paid = Bounties.Sum(b => (long)b.Card.BountyRank * b.Quantity * BountyPerRank);
                foreach (var (card, quantity) in Bounties)
                    Sheet = Sheet.Remove(card.Id, quantity);
                Sheet = (Sheet with { Money = Sheet.Money + paid }).With(Deeds.Bounty);
                return new GmActionApplied(LocalizedText.Create(l => l.Pick($"Prime des Chevaliers : {Terms.Money(paid)[l]}.", $"The Knights' bounty: {Terms.Money(paid)[l]}.")));
            }
            default:
                return new GmEncounterRequired(HitloawGameRules.DescribeFight(action));
        }
    }

    private LocalizedText Condemned => LocalizedText.Create(l => l.Pick($"{Name} devient Hors-la-loi : sa carte d'âme le dit désormais.", $"{Name} becomes an Outlaw: their Soul Card says so from now on."));

    private GmActionApplied Decide(Fate fate, IReadOnlyList<FallenPerson> people)
    {
        Keeper.Sheet = Keeper.Sheet with { Fallen = [.. Keeper.Sheet.Fallen.Except(people)] };
        var taken = fate == Fate.Spare ? [] : people.SelectMany(p => Spoils.Left(p, killed: fate == Fate.Kill)).GroupBy(i => i).Select(g => (Item: Content.Item(g.Key), Quantity: g.Count())).ToList();
        foreach (var (item, quantity) in taken)
            Receive(item.Id, quantity);
        bool crime = fate != Fate.Spare && !Sheet.Outlaw && people.Any(p => !p.AtMercy);
        // A duel whose loser lives counts as a draw: their side may challenge again, and must be answered.
        var draws = fate == Fate.Kill ? [] : people.Where(p => p.Cause == FightCause.Duel).Select(p => p.Name.French).ToList();
        if (draws.Count > 0)
            Leader.Sheet = Leader.Sheet with { Draws = [.. Leader.Sheet.Draws.Except(draws), .. draws] };
        if (crime)
            Sheet = Sheet.With(Deeds.Crime).BecomeOutlaw();
        var text = LocalizedText.Create(l => string.Join(", ", people.Select(p => p.Name[l])) + " : " + (fate switch
        {
            Fate.Spare => l.Pick("épargné(s)", "spared"),
            Fate.Strip => l.Pick("dépouillé(s)", "stripped"),
            _ => l.Pick("achevé(s)", "killed"),
        }) + (taken.Count > 0 ? l.Pick(". Pris : ", ". Taken: ") + Spoils.Text(taken, l) : "") + "." + (crime ? " " + Condemned[l] : ""));
        var known = fate == Fate.Kill ? people.Select(p => p.Npc).OfType<string>().ToList() : [];
        return new GmActionApplied(text, known.Count == 0 ? null : LocalizedText.Create(l => text[l] + l.Pick($" Note-le dans le monde : update_npc, mort ({string.Join(", ", known)}).", $" Record it in the world: update_npc, dead ({string.Join(", ", known)}).")))
        {
            ItemsGained = [.. taken.Select(t => new ItemCount(t.Item.Name, t.Quantity))],
        };
    }
}
