using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw.Game;

/// <summary>Part II, isekai mode (RULES.md, 12 to 14): Character Reset and Rumor. Offered only to a hero from our world.</summary>
public sealed partial class HitloawGameRules
{
    public const string CharacterReset = "character_reset", RaiseRumor = "raise_rumor", SetPartyJob = "set_party_job";

    private static readonly LocalizedText Witnesses = new("témoins", "witnesses"), Crowd = new("foule", "crowd");

    private static IEnumerable<GmActionDefinition> IsekaiActions(Language l, GmContext context) => !context.Isekai ? [] :
    [
        new(CharacterReset, new("Héros venu de notre monde seulement : il reprend ses points bonus et les redistribue comme le joueur le décide (une minute de concentration, hors combat). Ne restaure ni PV, ni PM. Avec Réglage de classe, il peut aussi changer de classe parmi celles qu'il voit.",
                "Hero from our world only: they take back their bonus points and distribute them again as the player decides (a minute of concentration, out of a fight). Restores no HP or MP. With Job Setting, they may also change job among those they see."),
            [
                new("options", GmSchema.String(), new("Toutes les options gardées, avec leur niveau : « greater-gain 4, appraisal, attribute-str 2, reserve-hp 3 » ; vide : aucune", "Every option kept, with its level: \"greater-gain 4, appraisal, attribute-str 2, reserve-hp 3\"; empty: none")),
                new("job", GmSchema.String(), new("Avec Réglage de classe : la classe prise", "With Job Setting: the job taken"), Optional: true),
                new("extra_jobs", GmSchema.String(), new("Avec Classes supplémentaires : les autres classes actives, séparées par des virgules ; la carte d'âme ne montre que la première", "With Additional Jobs: the other active jobs, separated by commas; the Soul Card shows only the first"), Optional: true),
                new("shape", GmSchema.String(), new("Avec une arme bonus : sa forme (dagger, short-sword, spear, long-sword, hammer, axe, two-handed-sword, bow, staff) ; vide : celle qu'il tient est gardée", "With a bonus weapon: its shape (dagger, short-sword, spear, long-sword, hammer, axe, two-handed-sword, bow, staff); empty: the one held is kept"), Optional: true),
            ]),
        new(SetPartyJob, new("Héros venu de notre monde, avec Réglage de classe du groupe : il change la classe d'un compagnon parmi celles que ce compagnon a débloquées, sans autel ni offrande, hors combat. Le compagnon ne le remarque pas de lui-même.",
                "Hero from our world, with Party Job Setting: they change a companion's job among those this companion unlocked, without altar or fee, out of a fight. The companion does not notice by themselves."),
            [
                new("companion", GmSchema.String(), new("Le compagnon", "The companion")),
                new("job", GmSchema.String(), new("La classe prise", "The job taken")),
            ]),
        new(RaiseRumor, new("Des témoins ont compris ce qu'ils ont vu du héros venu d'ailleurs (arme apparue, sort sans incantation, classe changée sans autel) : la Rumeur monte de 1, de 3 devant une foule. Un compagnon à qui le héros a confié la vérité ne compte pas.",
                "Witnesses understood what they saw of the hero from elsewhere (a weapon appearing, a spell without a chant, a job changed without an altar): Rumor rises by 1, by 3 before a crowd. A companion the hero told the truth does not count."),
            [new("seen_by", GmSchema.Enum([Witnesses[l], Crowd[l]]), new("Vu par quelques témoins ou par une foule", "Seen by a few witnesses or by a crowd"))]),
    ];

    public static bool IsCrowd(string? text) => Terms.Same(text, Crowd);
    public static bool IsWitnesses(string? text) => Terms.Same(text, Witnesses);
}

public sealed partial class HitloawCharacter
{
    private static readonly LocalizedText NotFromElsewhere = new("Seul un héros venu de notre monde a des points bonus.", "Only a hero from our world has bonus points.");

    private LocalizedText? ValidateIsekai(GmAction action)
    {
        if (!Sheet.Isekai || Group is { } group && group.Hero != this)
            return NotFromElsewhere;
        if (action.Type == HitloawGameRules.SetPartyJob)
            return Sheet.Level(Isekai.PartyJobSetting) == 0 ? new($"{Name} n'a pas pris le Réglage de classe du groupe.", $"{Name} did not take Party Job Setting.")
                : Member(action.GetText("companion")) is not { } companion ? NotAMember(action.GetText("companion"))
                : companion == this ? new("Sa propre classe se change par une Remise à zéro (character_reset).", "Their own job changes with a Character Reset (character_reset).")
                : companion.Sheet.Outlaw ? new($"{companion.Name} est Hors-la-loi : cette classe ne se retire que par un pardon.", $"{companion.Name} is an Outlaw: only a pardon takes this job away.")
                : companion.SeenJob(action.GetText("job") ?? "") is not { } taken ? new($"« {action.GetText("job")} » n'est pas une classe que {companion.Name} a débloquée.", $"\"{action.GetText("job")}\" is not a job {companion.Name} unlocked.")
                : taken.Id == companion.Sheet.ActiveJob ? new($"{companion.Name} a déjà cette classe.", $"{companion.Name} already has this job.") : null;
        if (action.Type == HitloawGameRules.RaiseRumor)
            return HitloawGameRules.IsCrowd(action.GetText("seen_by")) || HitloawGameRules.IsWitnesses(action.GetText("seen_by")) ? null : Missing("seen_by");
        var (options, error) = Isekai.Parse(action.GetText("options"), Isekai.Points(Sheet));
        if (error is not null)
            return error;
        foreach (var (slot, level) in Equipment(options!))
            if (Isekai.EquipmentItem(slot, level, action.GetText("shape")) is null)
                return LocalizedText.Create(l => l.Pick($"Aucun objet de Palier {level} pour cet emplacement, ou de cette forme.", $"No item of Tier {level} for this slot, or of this shape."));
        // Lent, lost or stolen, a bonus item keeps its points.
        foreach (var missing in Sheet.BonusItems.Where(i => !Holds(i)))
            if (Isekai.SlotOf(Isekai.EquipmentOption(Catalog.Instance.Item(missing).BodySlot ?? "")) is { } slot && options!.GetValueOrDefault(Isekai.EquipmentOption(slot)) != Sheet.Bonus.GetValueOrDefault(Isekai.EquipmentOption(slot)))
                return LocalizedText.Create(l => l.Pick($"{Name} ne tient plus {Catalog.Instance.Item(missing).Name[l]} : ses points y restent.", $"{Name} no longer holds {Catalog.Instance.Item(missing).Name[l]}: its points stay in it."));
        if (action.GetText("extra_jobs") is { Length: > 0 } extras)
        {
            var names = extras.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (names.Length > options!.GetValueOrDefault(Isekai.AdditionalJobs))
                return LocalizedText.Create(l => l.Pick($"Classes supplémentaires {options!.GetValueOrDefault(Isekai.AdditionalJobs)} : autant d'autres classes actives au plus.", $"Additional Jobs {options!.GetValueOrDefault(Isekai.AdditionalJobs)}: as many other active jobs at most."));
            if (names.FirstOrDefault(n => SeenJob(n) is null) is { } unknown)
                return new($"« {unknown} » n'est pas une classe que {Name} a débloquée.", $"\"{unknown}\" is not a job {Name} unlocked.");
        }
        if (action.GetText("job") is not { Length: > 0 } named)
            return CannotAfford(options!, Sheet.ActiveJob, action);
        if (Sheet.Level(Isekai.JobSetting) == 0 && !(Isekai.Parse(action.GetText("options"), Isekai.Points(Sheet)).Options?.ContainsKey(Isekai.JobSetting) ?? false))
            return new($"Sans Réglage de classe, {Name} ne change de classe qu'à un autel.", $"Without Job Setting, {Name} changes job only at an altar.");
        return SeenJob(named) is null ? new($"« {named} » n'est pas une classe que {Name} a débloquée.", $"\"{named}\" is not a job {Name} unlocked.") : CannotAfford(options!, SeenJob(named)!.Id, action);
    }

    /// <summary>The points follow the level of the jobs taken: those of a lower one may no longer pay for the options.</summary>
    private LocalizedText? CannotAfford(IReadOnlyDictionary<string, int> options, string job, GmAction action)
    {
        var jobs = (action.GetText("extra_jobs") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(n => SeenJob(n)?.Id).OfType<string>().Append(job);
        int level = jobs.Max(j => Sheet.Jobs.TryGetValue(j, out var held) ? held.Level : 1), points = Isekai.StartingPoints + level - 1, spent = Isekai.Spent(options);
        return spent <= points ? null : new($"{spent} points dépensés, mais au niveau {level} {Name} n'en aurait que {points}.", $"{spent} points spent, but at level {level} {Name} would only have {points}.");
    }

    private static IEnumerable<(string Slot, int Level)> Equipment(IReadOnlyDictionary<string, int> options) =>
        options.Where(o => Isekai.SlotOf(o.Key) is not null).Select(o => (Isekai.SlotOf(o.Key)!, o.Value));

    private bool Holds(string item) => Sheet.Items.GetValueOrDefault(item) > 0;

    /// <summary>
    /// How many of the item this member has beside the bonus ones: the hero's own, or those the hero lent them (the copies the
    /// hero no longer holds).
    /// </summary>
    private int CountOwn(string item)
    {
        var owner = Group?.Hero ?? this;
        int bonus = owner.Sheet.BonusItems.Count(i => i == item), elsewhere = owner == this ? 0 : owner.Sheet.Items.GetValueOrDefault(item);
        return Sheet.Items.GetValueOrDefault(item) - Math.Max(0, bonus - elsewhere);
    }

    /// <summary>A bonus item is never sold (decided on 2026-12-22): it is made of the hero's points.</summary>
    private LocalizedText? CannotSell(string item, int quantity) =>
        Sheet.Find(item) is not { } known || !(Group?.Hero ?? this).Sheet.BonusItems.Contains(known.Id) || CountOwn(known.Id) >= quantity ? null
            : LocalizedText.Create(l => l.Pick($"{known.Name[l]} vient des points bonus du héros : cet objet ne se vend pas.", $"{known.Name[l]} comes from the hero's bonus points: it cannot be sold."));

    /// <summary>The bonus items vanish (those still held), the new ones appear, worn.</summary>
    private void Reequip(IReadOnlyDictionary<string, int> options, string? shape)
    {
        var sheet = Sheet;
        var kept = new List<string>();
        foreach (var item in sheet.BonusItems)
        {
            var slot = Catalog.Instance.Item(item).BodySlot;
            if (!Holds(item) || slot is not null && options.GetValueOrDefault(Isekai.EquipmentOption(slot)) == sheet.Bonus.GetValueOrDefault(Isekai.EquipmentOption(slot)) && (slot != Slots.Weapon || string.IsNullOrWhiteSpace(shape)))
            {
                kept.Add(item);
                continue;
            }
            sheet = sheet.Remove(item, 1);
        }
        foreach (var (slot, level) in Equipment(options))
        {
            var item = Isekai.EquipmentItem(slot, level, shape)!;
            // Kept, with the power of a card or not.
            if (kept.Any(k => Isekai.EquipmentOption(Catalog.Instance.Item(k).BodySlot ?? "") == Isekai.EquipmentOption(slot)))
                continue;
            sheet = sheet.Receive(item.Id, 1);
            sheet = sheet.CountWorn(item.Id) > 0 ? sheet : sheet.Equip(item);
            kept.Add(item.Id);
        }
        Sheet = sheet with { BonusItems = kept };
    }

    /// <summary>With Job Setting the hero sees every job they unlocked, secret ones included.</summary>
    private JobDefinition? SeenJob(string name) => Catalog.Instance.Jobs.FirstOrDefault(j => (j.Id == name.Trim().ToLowerInvariant() || Terms.Same(name, j.Name)) && j.Id != "outlaw" && Sheet.HasUnlocked(j));

    /// <summary>A companion's job changed by the hero: as a reset, it gives back no HP nor MP.</summary>
    private static GmActionApplied SetJobOf(HitloawCharacter companion, JobDefinition job)
    {
        var before = companion.Stats;
        companion.Sheet = companion.Sheet.ChangeJob(job);
        var after = companion.Stats;
        companion.Sheet = companion.Sheet with
        {
            MissingHitPoints = after.MaxHitPoints - Math.Min(before.HitPoints, after.MaxHitPoints), MissingMagicPoints = after.MaxMagicPoints - Math.Min(before.MagicPoints, after.MaxMagicPoints),
        };
        var note = LocalizedText.Create(l => l.Pick($"Classe de {companion.Name} : {job.Name[l]}, niveau {companion.Sheet.Level}.", $"{companion.Name}'s job: {job.Name[l]}, level {companion.Sheet.Level}."));
        return new GmActionApplied(note, LocalizedText.Create(l => note[l] + l.Pick($" {companion.Name} ne le remarque pas de soi-même ; s'il l'apprend sans qu'on le lui ait dit : change_trust, baisse.", $" {companion.Name} does not notice by themselves; if they learn it without having been told: change_trust, fall.")));
    }

    private GmActionApplied ApplyIsekai(GmAction action)
    {
        if (action.Type == HitloawGameRules.SetPartyJob)
        {
            var companion = Member(action.GetText("companion"))!;
            return SetJobOf(companion, companion.SeenJob(action.GetText("job")!)!);
        }
        if (action.Type == HitloawGameRules.RaiseRumor)
        {
            int rumor = Sheet.Rumor;
            Sheet = Sheet with { Rumor = rumor + (HitloawGameRules.IsCrowd(action.GetText("seen_by")) ? 3 : 1) };
            return new GmActionApplied(new($"Rumeur {Sheet.Rumor}.", $"Rumor {Sheet.Rumor}."), RumorStep(rumor, Sheet.Rumor));
        }
        var options = Isekai.Parse(action.GetText("options"), Isekai.Points(Sheet)).Options!;
        // Nothing for free: the current HP and MP stay, down to a lower maximum.
        var before = Stats;
        int hp = before.HitPoints, mp = before.MagicPoints;
        Reequip(options, action.GetText("shape"));
        Sheet = Sheet with { Bonus = options };
        if (action.GetText("job") is { Length: > 0 } named && SeenJob(named) is { } job && job.Id != Sheet.ActiveJob)
            Sheet = Sheet.ChangeJob(job);
        var extra = (action.GetText("extra_jobs") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(SeenJob).OfType<JobDefinition>()
            .Where(j => j.Id != Sheet.ActiveJob).Select(j => j.Id).Distinct().ToList();
        Sheet = Sheet with
        {
            ExtraJobs = extra,
            Jobs = extra.Where(id => !Sheet.Jobs.ContainsKey(id)).Aggregate(new Dictionary<string, JobLevel>(Sheet.Jobs), (jobs, id) => { jobs[id] = new JobLevel(1); return jobs; }),
        };
        var after = Stats;
        Sheet = Sheet with { MissingHitPoints = after.MaxHitPoints - Math.Min(hp, after.MaxHitPoints), MissingMagicPoints = after.MaxMagicPoints - Math.Min(mp, after.MaxMagicPoints) };
        int points = Isekai.Points(Sheet), spent = Isekai.Spent(options);
        return new GmActionApplied(LocalizedText.Create(l => l.Pick($"Remise à zéro : {Isekai.Describe(options)[l]} ({spent}/{points} points), {string.Join(" + ", Sheet.ActiveJobs.Select(j => j.Name[l]))} niveau {Sheet.Level}.",
            $"Character Reset: {Isekai.Describe(options)[l]} ({spent}/{points} points), {string.Join(" + ", Sheet.ActiveJobs.Select(j => j.Name[l]))} level {Sheet.Level}.")));
    }

    private static LocalizedText? RumorStep(int before, int after) =>
        before < Isekai.RumorTemple && after >= Isekai.RumorTemple ? new("Rumeur 10 : le temple doit trancher, messager ou démon.", "Rumor 10: the temple must decide, messenger or demon.")
        : before < Isekai.RumorWanted && after >= Isekai.RumorWanted ? new("Rumeur 6 : quelqu'un veut le héros à son service, de gré ou de force.", "Rumor 6: someone wants the hero in their service, willing or not.")
        : before < Isekai.RumorQuestions && after >= Isekai.RumorQuestions ? new("Rumeur 3 : une guilde ou un noble pose des questions.", "Rumor 3: a guild or a noble asks questions.") : null;

    /// <summary>What the GM knows of a hero from our world: they see their own status.</summary>
    private LocalizedText? DescribeIsekai() => !Sheet.Isekai ? null : LocalizedText.Create(l =>
        l.Pick($"Venu de notre monde : {Name} voit son propre statut en y pensant (niveau, attributs, compétences, points), et lui seul. Points bonus : {Isekai.Points(Sheet) - Isekai.Spent(Sheet.Bonus)} libres sur {Isekai.Points(Sheet)} (la Réinitialisation elle-même en prend {Isekai.ResetCost}). Pris : {Isekai.Describe(Sheet.Bonus)[l]}. Rumeur {Sheet.Rumor}.",
            $"From our world: {Name} sees their own status by thinking of it (level, attributes, skills, points), and nobody else does. Bonus points: {Isekai.Points(Sheet) - Isekai.Spent(Sheet.Bonus)} free out of {Isekai.Points(Sheet)} (Character Reset itself takes {Isekai.ResetCost}). Taken: {Isekai.Describe(Sheet.Bonus)[l]}. Rumor {Sheet.Rumor}.")
        + (Isekai.Points(Sheet) > Isekai.Spent(Sheet.Bonus) ? l.Pick(" Prix, qu'il voit aussi. ", " Prices, which they see too. ") + Isekai.Prices[l] + "." : "")
        + (Sheet.BonusItems.Count > 0 ? l.Pick(" Objets nés de ces points, qui ne se vendent jamais : ", " Items born of these points, never sold: ") + string.Join(", ", Sheet.BonusItems.Select(i => Catalog.Instance.Item(i).Name[l])) + "." : "")
        // Without a word on it, the GM lets them pay altar after altar that cannot answer.
        + (Sheet.Level(Isekai.JobSetting) == 0 && Sheet.Announced.Count == 0 ? l.Pick(" Son statut ne montre aucune autre classe débloquée : il sait qu'aucun autel ne lui répondrait encore.", " Their status shows no other unlocked job: they know that no altar would answer them yet.") : "")
        + (Sheet.Level(Isekai.JobSetting) > 0 || Sheet.Announced.Count > 0 ? l.Pick(" Classes débloquées qu'il voit : ", " Unlocked jobs they see: ")
            + string.Join(", ", Catalog.Instance.Jobs.Where(j => j.Id != "outlaw" && Sheet.HasUnlocked(j) && (Sheet.Level(Isekai.JobSetting) > 0 || Sheet.Jobs.ContainsKey(j.Id) || Sheet.Announced.Contains(j.Id))).Select(j => j.Name[l]))
            + (Sheet.Level(Isekai.JobSetting) > 0 ? "." : l.Pick(" (en changer demande un autel, l'Oracle ou l'option Réglage de classe).", " (changing takes an altar, the Oracle or the Job Setting option).")) : "")
        + (Sheet.Level(Isekai.PartyJobSetting) > 0 && Group is { } party && party.Living.Any(m => m != this) ? l.Pick(" Classes débloquées de ses compagnons, qu'il voit aussi (set_party_job) : ", " Unlocked jobs of their companions, which they see too (set_party_job): ")
            + string.Join(" ; ", party.Living.Where(m => m != this).Select(m => $"{m.Name}, {string.Join(", ", Catalog.Instance.Jobs.Where(j => j.Id != "outlaw" && m.Sheet.HasUnlocked(j)).Select(j => j.Name[l]))}")) + "." : "")
        + (Isekai.Discount(Sheet) + Isekai.SellingPercent(Sheet) > 0 ? l.Pick($" Avec un marchand qui use de Calcul : {Isekai.Discount(Sheet)} % de remise à l'achat, {Isekai.SellingPercent(Sheet)} % de prime à la vente.", $" With a merchant who uses Reckoning: {Isekai.Discount(Sheet)}% off purchases, {Isekai.SellingPercent(Sheet)}% more for sales.")
            + (Isekai.SellingPercent(Sheet) > 0 && Group is { Renowned: true } ? l.Pick($" Le Renom du groupe, {HitloawParty.RenownPercent} %, est déjà dans les prix du moteur et ne s'y ajoute pas : seul le meilleur des deux compte.", $" The party's Renown, {HitloawParty.RenownPercent}%, is already in the engine's prices and does not add to it: only the better of the two counts.") : "") : ""));
}
