using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Lih99.Characters;
using Rpg.Systems.Lih99.Definitions;

namespace Rpg.Systems.Lih99.Game;

/// <summary>A LIH99 character in a game: the hero or a companion.</summary>
public sealed partial class Lih99Character(CharacterSheet sheet) : IPlayerCharacter
{
    public CharacterSheet Sheet { get; set; } = sheet;

    /// <summary>The party whose effects this character gets; null when alone.</summary>
    internal Lih99Party? Group { get; set; }

    public CharacterStats Stats => new(Sheet, Group?.Living.Select(c => c.Sheet));

    public string Name => Sheet.Name;
    public bool IsDead => Sheet.Dead;
    public int? Level => Sheet.Level;

    private static Catalog Content => Catalog.Instance;

    public JsonElement Save() => JsonSerializer.SerializeToElement(Sheet, CharacterSheet.JsonOptions);

    // ───── Descriptions ─────

    public LocalizedText Summary => LocalizedText.Create(l => l.Pick(
        $"{Kind[l]} niveau {Sheet.Level}, {Stats.HitPoints}/{Stats.MaxHitPoints} PV", $"{Kind[l]} level {Sheet.Level}, {Stats.HitPoints}/{Stats.MaxHitPoints} HP"));

    /// <summary>"Catkin, Explorer".</summary>
    private LocalizedText Kind => LocalizedText.Create(l => $"{Content.FindSpecies(Sheet.Species).Name[l]}, {Sheet.Job.Name[l]}");

    /// <summary>What they are drawn from: a pregenerated character keeps the look of their shipped portrait.</summary>
    public LocalizedText Portrait => LocalizedText.Create(l => Kind[l] + (Pregenerated.Description(Sheet.Id) is { } description ? $". {description[l]}" : ""));

    public LocalizedText Describe() => LocalizedText.Create(l =>
    {
        var stats = Stats;
        var species = Content.FindSpecies(Sheet.Species);
        var lines = new List<string>
        {
            $"{Name} — {species.Name[l]}, {string.Join(" + ", Sheet.ActiveJobs.Select(j => j.Name[l]))} {l.Pick("niveau", "level")} {Sheet.Level} ({l.Pick("Rang", "Rank")} {stats.Rank}). {species.Trait[l]}.",
            l.Pick($"PV {stats.HitPoints}/{stats.MaxHitPoints}, PM {stats.MagicPoints}/{stats.MaxMagicPoints}, Précision {stats.Accuracy}, Esquive {stats.Evasion}, Défense {stats.Defense}",
                $"HP {stats.HitPoints}/{stats.MaxHitPoints}, MP {stats.MagicPoints}/{stats.MaxMagicPoints}, Accuracy {stats.Accuracy}, Evasion {stats.Evasion}, Defense {stats.Defense}"),
            string.Join(", ", Enum.GetValues<Stat>().Select(s => $"{Terms.Short(s)[l]} {stats[s]}")),
            l.Pick("Domaines d'aptitude : ", "Fields of aptitude: ") + string.Join(", ", Fields().Select(f => f.Name[l])),
        };
        if (Sheet.Jobs[Sheet.ActiveJob] is var job && job.Level < 99)
            lines.Insert(1, l.Pick($"PX {job.Experience}/{Ranks.ExperienceToNext(job.Level)} vers le niveau {job.Level + 1}", $"XP {job.Experience}/{Ranks.ExperienceToNext(job.Level)} to level {job.Level + 1}"));
        if (stats.Skills.Any())
            lines.Add(l.Pick("Compétences : ", "Skills: ") + string.Join(", ", stats.Skills.Select(s => Content.Skill(s).Name[l])));
        lines.Add(l.Pick("Équipé : ", "Equipped: ") + (Sheet.Equipped.Count == 0 ? l.Pick("rien", "nothing") : string.Join(", ", Sheet.Equipped.Values.Select(i => Content.Item(i).Name[l]))));
        var (boxes, perBox) = stats.ItemBox;
        var (bag, box) = stats.PlacesUsed;
        lines.Add(l.Pick($"Sac ({bag}/{CharacterStats.BagBoxes} sortes, {CharacterStats.BagPerBox} de chaque)", $"Bag ({bag}/{CharacterStats.BagBoxes} kinds, {CharacterStats.BagPerBox} of each)")
            + (boxes > 0 ? l.Pick($" et Coffre d'objets ({box}/{boxes} cases de {perBox})", $" and Item Box ({box}/{boxes} boxes of {perBox})") : "")
            + (bag > CharacterStats.BagBoxes ? l.Pick(", trop chargé pour ramasser du butin", ", too loaded to pick up loot") : "") + l.Pick(" : ", ": ")
            + string.Join(", ", Bag().Select(i => i.Quantity > 1 ? $"{i.Name[l]} × {i.Quantity}" : i.Name[l])));
        lines.Add(l.Pick("Argent : ", "Money: ") + Terms.Money(Sheet.Money)[l]
            + (Sheet.ManaStone is { } charges ? l.Pick($" ; pierre de mana {Terms.ManaStoneColor(charges).Name[l]}", $"; {Terms.ManaStoneColor(charges).Name[l]} mana stone")
                : l.Pick(" ; pas de pierre de mana", "; no mana stone")));
        if (Sheet.Outlaw)
            lines.Add(l.Pick("Hors-la-loi : sa carte d'âme le dit, aucune loi ne le protège, seul le pardon d'un noble ou du temple l'en lave", "Outlaw: their Soul Card says so, no law protects them, only the pardon of a noble or of the temple cleanses it"));
        if (Sheet.Resident)
            lines.Add(l.Pick("Résident : protégé par le seigneur du lieu et tenu de rester sur ses terres, sans droit au duel", "Resident: protected by the lord of the place and bound to stay on their land, without the right to a duel"));
        if (DescribeBeast() is { } beast)
            lines.Add(beast[l]);
        if (DescribeDomain() is { } domain)
            lines.Add(domain[l]);
        if (DescribeBond() is { } bond)
            lines.Add(bond[l]);
        if (DescribeIsekai() is { } isekai)
            lines.Add(isekai[l]);
        if (Sheet.Hungry)
            lines.Add(l.Pick("Affamé de viande de monstre à coquille : −2 en Force et en Vitalité jusqu'à ce qu'il en mange", "Starved of shell-monster meat: −2 STR and −2 VIT until they eat some"));
        if (stats.Has("pent-up-strike"))
            lines.Add(l.Pick($"Jours pleins sans aucun plaisir : {Sheet.Abstinence} (la Frappe contenue en tire sa force, {CharacterSheet.MaximumAbstinence} au plus)", $"Full days without any pleasure: {Sheet.Abstinence} (Pent-up Strike draws its strength from them, {CharacterSheet.MaximumAbstinence} at most)"));
        if (Sheet.Poison > 0)
            lines.Add(l.Pick("Empoisonné (antidote, ou un test de Vitalité chaque heure)", "Poisoned (antidote, or a Vitality check each hour)"));
        if (stats.Despairs)
            lines.Add(l.Pick("À 0 PM : désespoir noir, tous ses tests sont défavorables", "At 0 MP: black despair, all their checks are unfavorable"));
        if (OriginText is { } origin)
            lines.Add(l.Pick("Origine : ", "Origin: ") + origin[l]);
        return string.Join("\n", lines);
    });

    public HeroOrigin? Origin => Sheet.OriginKind is { } kind ? new(kind, Sheet.Origin) : null;

    /// <summary>The origin and the parents' trade; an older sheet has only the player's text.</summary>
    private LocalizedText? OriginText => Origin is not { } origin ? (Sheet.Origin is { } text ? LocalizedText.Invariant(text) : null)
        : LocalizedText.Create(l => origin.Text[l] + (Sheet.Trade is { } trade
            ? l.Pick(" ; métier de ses parents : ", "; their parents' trade: ") + Content.Fields.Single(f => f.Id == trade).Name[l] : ""));

    /// <summary>"a Warrior", "an Explorer".</summary>
    private static string Article(string name) => "AEIOU".Contains(char.ToUpperInvariant(name[0])) ? "an" : "a";

    private IEnumerable<FieldDefinition> Fields() => Content.Fields.Where(f => Stats.Aptitude(f.Id) > 0);

    private IEnumerable<(LocalizedText Name, int Quantity)> Bag() => Sheet.Items.Select(i => (Item: Content.Item(i.Key), Quantity: i.Value - Sheet.CountWorn(i.Key)))
        .Where(i => i.Quantity > 0).Select(i => (i.Item.Name, i.Quantity)).Concat(Sheet.StoryItems.Select(i => (LocalizedText.Invariant(i.Name), i.Quantity)));

    public CharacterView View()
    {
        var stats = Stats;
        var job = Sheet.Jobs[Sheet.ActiveJob];
        SheetEntry Tile(LocalizedText label, int value, LocalizedText hint) => new(label, LocalizedText.Invariant(value.ToString()), hint);
        var sections = new List<SheetSection>
        {
            new(new("Attributs", "Attributes"), [.. Enum.GetValues<Stat>().Select(s => Tile(Terms.Name(s), stats[s], SheetHelp.Attribute(stats, s)))], HintTips: true),
            new(new("Classe", "Job"),
            [
                .. Sheet.Jobs.OrderBy(j => j.Key != Sheet.ActiveJob).Select(j => new SheetEntry(Content.Job(j.Key).Name,
                    LocalizedText.Create(l => $"{l.Pick("niveau", "level")} {j.Value.Level}" + (j.Key == Sheet.ActiveJob ? $" ({j.Value.Experience}/{Ranks.ExperienceToNext(j.Value.Level)} {l.Pick("PX", "XP")})" : l.Pick(" (mise de côté)", " (set aside)"))))),
                .. stats.Skills.Select(Content.Skill).Select(s => new SheetEntry(s.Name, s.Cost is null ? new("compétence", "skill") : LocalizedText.Create(l => $"{s.CostAt(stats.Rank)} {l.Pick("PM", "MP")}"), s.Description)
                {
                    Commands = s.Id == "purification" && CannotPurify() is null ? [new(new("Purifier l'empoisonné", "Purify the poisoned"), "purify")] : [],
                }),
                .. Sheet.BeastBeside(stats) is { } beast ? [new SheetEntry(new("Allié monstre", "Monster ally"), LocalizedText.Create(l => $"{beast.Name[l]}, {l.Pick("niveau", "level")} {beast.LevelNow}"))] : Array.Empty<SheetEntry>(),
                .. DescribeDomain() is { } own ? [new SheetEntry(Content.Skill("domain").Name, own)] : Array.Empty<SheetEntry>(),
                new(new("Domaines", "Fields"), LocalizedText.Create(l => string.Join(", ", Fields().Select(f => f.Name[l])))),
                new(new("Trait", "Trait"), Content.FindSpecies(Sheet.Species).Trait),
            ]),
            new(new("Équipement", "Equipment"),
            [
                .. Slots.All.Where(s => Sheet.Worn(s.Id) is not null).Select(s => new SheetEntry(s.Name, Sheet.Worn(s.Id)!.Name, PowersOf(Sheet.Worn(s.Id)!))
                {
                    Commands = [new(new("Ranger", "Put away"), $"unequip {Sheet.Worn(s.Id)!.Id}")],
                }),
                .. Sheet.Items.Select(i => (Item: Content.Item(i.Key), Quantity: i.Value - Sheet.CountWorn(i.Key))).Where(i => i.Quantity > 0)
                    .Select(i => new SheetEntry(i.Item.Name, LocalizedText.Invariant($"× {i.Quantity}"), PowersOf(i.Item))
                    {
                        Commands =
                        [
                            .. i.Item.BodySlot is not null ? [new(new("Équiper", "Equip"), $"equip {i.Item.Id}")] : Array.Empty<SheetCommand>(),
                            .. i.Item.Kind == ItemKind.Medicine ? [new(new("Utiliser", "Use"), $"use {i.Item.Id}")] : Array.Empty<SheetCommand>(),
                            .. CannotPrepare(i.Item, 1) is null ? [new(new("Préparer le remède", "Prepare the remedy"), $"prepare {i.Item.Id}")] : Array.Empty<SheetCommand>(),
                        ],
                    }),
                .. Forgeable.Select(i => new SheetEntry(LocalizedText.Create(l => l.Pick("À forger : ", "To forge: ") + i.Name[l]), LocalizedText.Create(l => List(i.Recipe!, l))) { Commands = [new(new("Forger", "Forge"), $"forge {i.Id}")] }),
                .. Sheet.StoryItems.Select(i => new SheetEntry(LocalizedText.Invariant(i.Name), LocalizedText.Invariant($"× {i.Quantity}"))),
                new(new("Argent", "Money"), Terms.Money(Sheet.Money)),
                .. Sheet.ManaStone is { } charges ? new[] { new SheetEntry(new("Pierre de mana", "Mana stone"), Terms.ManaStoneColor(charges).Name) } : [],
            ]),
        };
        if (OriginText is { } origin)
            sections.Add(new(new("Origine", "Origin"), [new(LocalizedText.Empty, origin)]));
        var state = LocalizedText.Create(l => Sheet.Dead ? l.Pick(" — mort", " — dead") : Sheet.Poison > 0 ? l.Pick(" — Empoisonné", " — Poisoned") : "");
        return new CharacterView(LocalizedText.Create(l => $"{Kind[l]} {l.Pick("niveau", "level")} {Sheet.Level}{state[l]}"),
            [new(new("PV", "HP"), stats.HitPoints, stats.MaxHitPoints, SheetHelp.HitPoints(stats)), new(new("PM", "MP"), stats.MagicPoints, stats.MaxMagicPoints, SheetHelp.MagicPoints(stats)), new(new("PX", "XP"), job.Experience, Ranks.ExperienceToNext(job.Level), SheetHelp.Experience)],
            [Tile(new("Rang", "Rank"), stats.Rank, SheetHelp.Rank(stats)), Tile(new("Précision", "Accuracy"), stats.Accuracy, SheetHelp.Accuracy(stats)), Tile(new("Esquive", "Evasion"), stats.Evasion, SheetHelp.Evasion(stats)), Tile(new("Défense", "Defense"), stats.Defense, SheetHelp.Defense(stats))],
            sections);
    }

    /// <summary>What the cards in an item do, or a card named by an altar; null: nothing to say.</summary>
    private static LocalizedText? PowersOf(ItemDefinition item) =>
        (item.BlankCard ? [] : item.CardOf is { } species ? Content.Cards.Where(c => c.Id == species).ToList() : item.Powers.Select(p => p.Card).ToList()) is { Count: > 0 } cards
            ? LocalizedText.Create(l => string.Join(". ", cards.Select(c => c.Description[l]))) : null;

    // ───── Items ─────

    public IReadOnlyList<LocalizedText> CarriedItems => [.. Sheet.Items.Keys.Select(i => Content.Item(i).Name), .. Sheet.StoryItems.Select(i => LocalizedText.Invariant(i.Name))];

    /// <summary>The item and quantity meant by a name that may hold a count ("Healing pill (x3)").</summary>
    private (string Name, int Quantity) Counted(string item, int quantity) => CountedName.Resolve(item, quantity, n => Sheet.Find(n) is not null);

    public LocalizedText? CanRelease(string item, int quantity)
    {
        (item, quantity) = Counted(item, quantity);
        return Sheet.Count(item) >= quantity ? null
            : LocalizedText.Create(l => l.Pick($"{Name} n'a pas {quantity} × {ItemName(item)[l]}.", $"{Name} does not have {quantity} × {ItemName(item)[l]}."));
    }

    public LocalizedText Release(string item, int quantity)
    {
        var (counted, count) = Counted(item, quantity);
        var name = ItemName(counted);
        Sheet = Sheet.Remove(counted, count);
        return CountedName.InUnitOf(item, quantity, name, count);
    }

    public LocalizedText Receive(string item, int quantity)
    {
        var (counted, count) = Counted(item, quantity);
        Sheet = Sheet.Receive(counted, count);
        return CountedName.InUnitOf(item, quantity, ItemName(counted), count);
    }

    private LocalizedText ItemName(string item) => Sheet.Find(item)?.Name ?? LocalizedText.Invariant(item.Trim());

    public LocalizedText Command(string command) => Command(command, NoDice.Instance);

    /// <summary>"equip X", "unequip X", "use X", "prepare X", "forge X".</summary>
    public LocalizedText Command(string command, IRandomSource random)
    {
        var parts = command.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1 && TextKeys.Normalize(parts[0]) is "purify" or "purifier")
            return CannotPurify() is { } reason ? throw new LocalizedException(reason) : Purify();
        var item = parts.Length < 2 ? null : Sheet.Find(parts[1]);
        if (item is null)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Commande inconnue : « {command} » (équiper, ranger, utiliser, préparer, forger <objet>).", $"Unknown command: \"{command}\" (equip, unequip, use, prepare, forge <item>).")));
        switch (TextKeys.Normalize(parts[0]))
        {
            case "equip" or "equiper":
                Sheet = Sheet.Equip(item);
                return LocalizedText.Create(l => l.Pick($"{Name} s'équipe : {item.Name[l]}.", $"{Name} equips: {item.Name[l]}."));
            case "unequip" or "ranger":
                Sheet = Sheet.Unequip(item);
                return LocalizedText.Create(l => l.Pick($"{Name} range : {item.Name[l]}.", $"{Name} puts away: {item.Name[l]}."));
            case "prepare" or "preparer":
                return CannotPrepare(item, 1) is { } unable ? throw new LocalizedException(unable) : PrepareRemedy(item, 1);
            case "forge" or "forger":
                return CannotForge(item) is { } beyond ? throw new LocalizedException(beyond) : ForgeItem(item);
            case "use" or "utiliser":
                if (CannotUse(item, this) is { } useless)
                    throw new LocalizedException(useless);
                return UseMedicine(item, this, random);
            default:
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Commande inconnue : « {command} ».", $"Unknown command: \"{command}\".")));
        }
    }

    /// <summary>The member whom poison eats the most, outside a fight: the other conditions end with it.</summary>
    private Lih99Character? Poisoned => (Group?.Living ?? [this]).Where(m => m.Sheet.Poison > 0).MaxBy(m => m.Sheet.Poison);

    /// <summary>Why this character cannot purify anyone now; null when they can.</summary>
    private LocalizedText? CannotPurify() => CannotWork("purification") ?? (Poisoned is null ? new("Personne n'est empoisonné.", "Nobody is poisoned.") : null);

    private LocalizedText Purify()
    {
        var target = Poisoned!;
        Work("purification");
        target.Sheet = target.Sheet with { Poison = 0, PoisonMinutes = 0 };
        return new($"{Name} purifie {target.Name}, qui n'est plus Empoisonné.", $"{Name} purifies {target.Name}, who is no longer Poisoned.");
    }

    private LocalizedText? CannotUse(ItemDefinition item, Lih99Character target) =>
        item.Id == ShellMeat && target.Sheet.Species != "dragonkin" ? LocalizedText.Create(l => l.Pick($"{item.Name[l]} se mange comme toute viande ; seul un Drakéide en a besoin.", $"{item.Name[l]} is eaten like any meat; only a Dragonkin needs it."))
        : item.Kind != ItemKind.Medicine && item.Id != ShellMeat ? LocalizedText.Create(l => l.Pick($"{item.Name[l]} n'est pas un médicament.", $"{item.Name[l]} is not a medicine."))
        : Sheet.Count(item.Id) == 0 ? LocalizedText.Create(l => l.Pick($"{Name} n'a pas : {item.Name[l]}.", $"{Name} does not have: {item.Name[l]}."))
        : target.IsDead ? LocalizedText.Create(l => l.Pick($"{target.Name} est mort.", $"{target.Name} is dead.")) : null;

    /// <summary>Make Remedy: why these plants cannot be turned into medicines; null when they can.</summary>
    private LocalizedText? CannotPrepare(ItemDefinition plant, int quantity)
    {
        var skill = Content.Skill("make-remedy");
        int cost = quantity * skill.CostAt(Stats.Rank);
        return !Stats.Has(skill.Id) ? LocalizedText.Create(l => l.Pick($"{Name} n'a pas la compétence {skill.Name[l]}.", $"{Name} does not have the skill {skill.Name[l]}."))
            : plant.Remedy is null ? LocalizedText.Create(l => l.Pick($"{plant.Name[l]} : aucun remède n'en sort.", $"{plant.Name[l]}: no remedy comes out of it."))
            : Sheet.Count(plant.Id) < quantity ? LocalizedText.Create(l => l.Pick($"{Name} n'a pas {quantity} × {plant.Name[l]}.", $"{Name} does not have {quantity} × {plant.Name[l]}."))
            : Stats.MagicPoints < cost ? LocalizedText.Create(l => l.Pick($"{skill.Name[l]} coûte {cost} PM, il en reste {Stats.MagicPoints}.", $"{skill.Name[l]} costs {cost} MP, {Stats.MagicPoints} left.")) : null;
    }

    private LocalizedText PrepareRemedy(ItemDefinition plant, int quantity)
    {
        int cost = quantity * Content.Skill("make-remedy").CostAt(Stats.Rank);
        var medicine = Content.Item(plant.Remedy!);
        Sheet = Sheet.Remove(plant.Id, quantity).Receive(medicine.Id, quantity).With(Deeds.RemedyPlant);
        Sheet = Sheet with { MissingMagicPoints = Sheet.MissingMagicPoints + cost };
        return LocalizedText.Create(l => l.Pick($"{Name} prépare {quantity} × {medicine.Name[l]} ({plant.Name[l]}, {cost} PM).", $"{Name} prepares {quantity} × {medicine.Name[l]} ({plant.Name[l]}, {cost} MP)."));
    }

    private LocalizedText UseMedicine(ItemDefinition item, Lih99Character target, IRandomSource random)
    {
        Sheet = Sheet.Remove(item.Id, 1);
        if (item.Id == ShellMeat)
        {
            target.Sheet = target.Sheet with { ShellMealDay = Group?.Day ?? 0, Hungry = false };
            return LocalizedText.Create(l => l.Pick($"{target.Name} mange {item.Name[l]} : son sang de dragon est rassasié pour dix jours.", $"{target.Name} eats {item.Name[l]}: their dragon blood is sated for ten days."));
        }
        var gains = new List<LocalizedText>();
        if (item.Cures || (item.Remedies is { } from && target.Sheet.Poison > 0 && random.NextInt(1, 10) >= from))
        {
            target.Sheet = target.Sheet with { Poison = 0, PoisonMinutes = 0 };
            gains.Add(new("n'est plus Empoisonné", "is no longer Poisoned"));
        }
        if (item.Hp is { } hp)
        {
            int gain = random.Roll(hp);
            target.Sheet = target.Sheet with { MissingHitPoints = Math.Max(0, target.Sheet.MissingHitPoints - gain) };
            gains.Add(new($"récupère {gain} PV ({hp})", $"recovers {gain} HP ({hp})"));
        }
        if (item.Mp is { } mp)
        {
            int gain = random.Roll(mp);
            target.Sheet = target.Sheet with { MissingMagicPoints = Math.Max(0, target.Sheet.MissingMagicPoints - gain) };
            gains.Add(new($"récupère {gain} PM ({mp})", $"recovers {gain} MP ({mp})"));
        }
        if (item.Restores)
        {
            target.Sheet = target.Sheet with { MissingHitPoints = 0, MissingMagicPoints = 0, Poison = 0, PoisonMinutes = 0 };
            gains.Add(new("n'a plus ni blessure, ni fatigue, ni mal", "has no wound, weariness nor ill left"));
        }
        if (item.Grows)
        {
            int before = target.Sheet.Level;
            target.Sheet = target.Sheet.TakeDrug();
            gains.Add(target.Sheet.Level > before ? new($"passe au niveau {target.Sheet.Level}, sans la force qui va avec", $"reaches level {target.Sheet.Level}, without the strength that goes with it")
                : new("ne sent plus rien", "no longer feels anything"));
        }
        if (gains.Count == 0)
            gains.Add(new("ne sent aucun changement", "feels no change"));
        return LocalizedText.Create(l => $"{item.Name[l]} : {target.Name} {string.Join(", ", gains.Select(g => g[l]))}.");
    }

    /// <summary>For commands that roll nothing.</summary>
    private sealed class NoDice : IRandomSource
    {
        public static readonly NoDice Instance = new();
        public int NextInt(int minInclusive, int maxInclusive) => throw new InvalidOperationException("This command rolls dice: call it with a random source.");
    }

    // ───── GM actions ─────

    /// <summary>Refuses XP the engine already gave for the last fight.</summary>
    internal FightExperienceGuard FightExperience { get; } = new();

    /// <summary>The member the action's "target" names; the actor when it names none (or someone else: <see cref="UnknownTarget"/>).</summary>
    private Lih99Character Target(GmAction action) => action.GetText("target") is { } name && Group?.Party.Find(name)?.Character is Lih99Character target ? target : this;

    /// <summary>A "target" who is not in the party: nobody else must receive it in their place.</summary>
    private LocalizedText? UnknownTarget(GmAction action)
    {
        if (action.GetText("target") is not { } name || (Group is { } group ? group.Party.Find(name) is not null : TextKeys.Same(name, Name)))
            return null;
        var members = string.Join(", ", Group?.Living.Select(c => c.Name) ?? [Name]);
        return new($"« {name} » n'est pas du groupe ({members}).", $"\"{name}\" is not in the party ({members}).");
    }

    private static LocalizedText Missing(string parameter) => new($"Paramètre « {parameter} » manquant ou invalide.", $"Missing or invalid parameter \"{parameter}\".");

    public LocalizedText? Validate(GmAction action)
    {
        switch (action.Type)
        {
            case Lih99GameRules.RequestCheck:
                return Lih99GameRules.CheckRequest.Parse(action, out _);
            case Lih99GameRules.GiveItem:
                return action.GetText("item") is not { } given ? Missing("item") : action.GetInt("quantity") is < 1 or > 999 ? Missing("quantity")
                    : Content.FindItem(given) is null ? NotAnItem.Check(given, Lih99GameRules.CoinNames) : null;
            case Lih99GameRules.TakeItem:
                return action.GetText("item") is not { } taken ? Missing("item") : action.GetInt("quantity") is < 1 ? Missing("quantity")
                    : CanRelease(taken, action.GetInt("quantity") ?? 1) ?? (action.GetText(Lih99Trade.SaleMark) is not null ? CannotSell(taken, action.GetInt("quantity") ?? 1) : null);
            case Lih99GameRules.GiveMoney or Lih99GameRules.TakeMoney:
            {
                if (Lih99GameRules.ParseMoney(action) is not { } amount)
                    return Missing("amount");
                return action.Type == Lih99GameRules.TakeMoney && Sheet.Money < amount
                    ? LocalizedText.Create(l => l.Pick($"{Name} n'a que {Terms.Money(Sheet.Money)[l]}.", $"{Name} only has {Terms.Money(Sheet.Money)[l]}.")) : null;
            }
            case Lih99GameRules.AwardXp:
                return action.GetInt("amount") is >= 1 and <= 100_000 and var experience ? FightExperience.Refuses(experience, Name) : Missing("amount");
            case Lih99GameRules.RecordDeed:
                return Lih99GameRules.ParseDeed(action) is not { } deed ? Missing("deed")
                    : deed == Deeds.SparedHeart && !Sheet.Deeds.Contains(Deeds.GuardianAlone) ? new($"Aucun cœur de labyrinthe n'est à la merci de {Name}.", $"No labyrinth heart is at {Name}'s mercy.") : null;
            case Lih99GameRules.Rest:
                return Lih99GameRules.ParseRest(action.GetText("kind")) is not { } kind ? Missing("kind")
                    : kind == RestKind.Pause && Group is { CanPause: false }
                        ? new("Deux pauses par jour au plus : le groupe a déjà pris les siennes aujourd'hui.", "Two pauses a day at most: the party already took theirs today.") : null;
            case Lih99GameRules.UseItem:
                return Content.FindItem(action.GetText("item")) is { } item ? UnknownTarget(action) ?? CannotUse(item, Target(action)) : Missing("item");
            case Lih99GameRules.Explore or Lih99GameRules.Hunt when Group is null:
                return Lih99Party.NotInLabyrinth;
            case Lih99GameRules.Explore:
                return action.GetInt("floor") is >= MonsterStats.MinimumLevel and <= MonsterStats.DeepestFloor and var explored ? Group!.CannotExplore(explored) : Missing("floor");
            case Lih99GameRules.Hunt:
                return action.GetInt("floor") is not (>= MonsterStats.MinimumLevel and <= MonsterStats.DeepestFloor) ? Missing("floor")
                    : Content.FindMonster(action.GetText("monster")) is not { } prey ? Missing("monster") : Group!.CannotHunt(action.GetInt("floor")!.Value, prey);
            case Lih99GameRules.MakeRemedy:
                return Content.FindItem(action.GetText("plant")) is not { } plant ? Missing("plant") : action.GetInt("quantity") is < 1 or > 20 ? Missing("quantity")
                    : CannotPrepare(plant, action.GetInt("quantity") ?? 1);
            case Lih99GameRules.IdentifyCard:
                return CannotIdentify();
            case Lih99GameRules.FuseCard:
                return CannotFuse(action);
            case Lih99GameRules.ForgeItem:
                return Content.FindItem(action.GetText("item")) is { } piece ? CannotForge(piece) : Missing("item");
            case Lih99GameRules.Heal:
                return action.GetInt("hp") is not (>= 0 and <= 500) ? Missing("hp") : UnknownTarget(action)
                    ?? (Target(action) is { IsDead: true } dead ? new($"{dead.Name} est mort.", $"{dead.Name} is dead.") : null);
            case Lih99GameRules.TendWounded or Lih99GameRules.EndEscort:
                return ValidateWounded(action);
            case Lih99GameRules.Hazard:
                return Lih99GameRules.HazardRequest.Parse(action, out _);
            case Lih99GameRules.ChangeJob:
            {
                if (Content.FindJob(action.GetText("job")) is not { } job || !Lih99GameRules.Altars.Contains(job.Id))
                    return Missing("job");
                if (job.Id == Sheet.ActiveJob)
                    return LocalizedText.Create(l => l.Pick($"{Name} est déjà {job.Name[l]}.", $"{Name} is already {Article(job.Name[l])} {job.Name[l]}."));
                if (Lih99GameRules.ParseYesNo(action.GetText("warned")) != true && !Sheet.Jobs.ContainsKey(job.Id))
                    return LocalizedText.Create(l => l.Pick(
                        $"Prendre une classe nouvelle fait repartir de zéro ({Name} : niveau {Sheet.Level} → 1, PV et PM en baisse) et le joueur ne le sait pas. Ne prends pas l'offrande : fais-le dire par le gardien de l'autel (on redevient débutant, l'ancienne classe garde son acquis pour qui y revient), puis laisse le joueur décider.",
                        $"Taking a new job means starting over ({Name}: level {Sheet.Level} → 1, fewer HP and MP) and the player does not know. Do not take the fee: have the altar's keeper say it (one is a beginner again, the old job keeps what it learned for whoever comes back to it), then let the player decide."));
                if (Sheet.Outlaw)
                    return new($"{Name} est Hors-la-loi : aucune guilde ne laisse approcher son autel sans pardon.", $"{Name} is an Outlaw: no guild lets them near its altar without a pardon.");
                // Everyone knows it: the keeper turns the character away before the fee is paid.
                if (job.Unlock.Species is { } people && people != Sheet.Species)
                    return LocalizedText.Create(l => l.Pick($"La classe {job.Name[l]} est réservée à l'espèce {Content.FindSpecies(people).Name[l]} : le gardien de l'autel ne laisse pas {Name} payer pour rien.",
                        $"The {job.Name[l]} job belongs to one species, {Content.FindSpecies(people).Name[l]}: the altar's keeper does not let {Name} pay for nothing."));
                return Sheet.Money < AltarFee ? LocalizedText.Create(l => l.Pick(
                    $"L'offrande à l'autel est de {Terms.Money(AltarFee)[l]} ; {Name} n'a que {Terms.Money(Sheet.Money)[l]}.", $"The altar's fee is {Terms.Money(AltarFee)[l]}; {Name} only has {Terms.Money(Sheet.Money)[l]}.")) : null;
            }
            case Lih99GameRules.SellManaStone when Sheet.ManaStone is null:
                return Sheet.Money >= ManaStonePrice ? null : LocalizedText.Create(l => l.Pick(
                    $"Une pierre de mana noire coûte {Terms.Money(ManaStonePrice)[l]} ; {Name} n'a que {Terms.Money(Sheet.Money)[l]}.", $"A black mana stone costs {Terms.Money(ManaStonePrice)[l]}; {Name} only has {Terms.Money(Sheet.Money)[l]}."));
            case Lih99GameRules.SellManaStone:
                return Sheet.ManaStone is { } charges && Terms.ManaStoneColor(charges).Charges > ManaStonePrice ? null
                    : new("La pierre de mana n'a pas encore atteint une couleur qui vaille plus qu'une pierre neuve.", "The mana stone has not reached a color worth more than a new one yet.");
            case Lih99GameRules.StartCombat:
                return Lih99GameRules.ValidateFight(action);
            case Lih99GameRules.AuctionItem:
                return CannotAuction(action);
            case Lih99GameRules.PayTax:
                return CannotPayTax();
            case Lih99GameRules.ChangeStanding:
                return CannotChangeStanding(action);
            case Lih99GameRules.ChangeTrust or Lih99GameRules.WriteBond or Lih99GameRules.FreeSlave or Lih99GameRules.WriteWill:
                return ValidateBond(action);
            case Lih99GameRules.ConsultOracle or Lih99GameRules.ChooseSetting or Lih99GameRules.MonsterAlly:
                return ValidateSecret(action);
            case Lih99GameRules.OwnLabyrinth:
                return CannotTendHeart(action);
            case Lih99GameRules.BuyLabyrinthMap:
                return action.GetInt("to_floor") is null ? Missing("to_floor") : (Group ?? new Lih99Party(new Party(this))).CannotBuyMap(action, this);
            case Lih99GameRules.ClaimFloorReward:
                return (Group ?? new Lih99Party(new Party(this))).CannotClaimFloorReward();
            case Lih99GameRules.CharacterReset or Lih99GameRules.RaiseRumor or Lih99GameRules.SetPartyJob:
                return ValidateIsekai(action);
            case Lih99GameRules.SpendDowntime:
                return action.GetInt("days") is >= 1 and <= 10 * Calendar.DaysPerYear ? null : Missing("days");
            case Lih99GameRules.FightPeople or Lih99GameRules.DecideFate or Lih99GameRules.RecordCrime or Lih99GameRules.Pardon or Lih99GameRules.ClaimBounty:
                return ValidateLaw(action);
            default:
                return new($"Action inconnue : {action.Type}.", $"Unknown action: {action.Type}.");
        }
    }

    /// <summary>50 silver, whoever touches the altar.</summary>
    public const int AltarFee = 50 * Terms.CopperPerSilver;

    /// <summary>An empty mana stone.</summary>
    public const int ManaStonePrice = 10;

    public GmActionResult Apply(GmAction action)
    {
        if (Validate(action) is { } error)
            return new GmActionRejected(error);
        FightExperience.Clear();
        int quantity = action.GetInt("quantity") ?? 1;
        switch (action.Type)
        {
            case Lih99GameRules.RequestCheck:
                Lih99GameRules.CheckRequest.Parse(action, out var check);
                return new GmRollRequired(check!.Describe());
            case Lih99GameRules.GiveItem:
            {
                var given = action.GetText("item")!;
                var (counted, count) = Counted(given, quantity);
                var told = count == quantity ? null : new ItemCount(LocalizedText.Invariant(given), quantity);
                var name = Receive(counted, count);
                return new GmActionApplied(LocalizedText.Create(l => l.Pick("Obtenu : ", "Gained: ") + name[l] + (count > 1 ? $" × {count}" : ""))) { ItemsGained = [new ItemCount(name, count) { Told = told }] };
            }
            case Lih99GameRules.TakeItem:
            {
                var name = Release(action.GetText("item")!, quantity);
                return new GmActionApplied(LocalizedText.Create(l => l.Pick("Perdu : ", "Lost: ") + name[l] + (quantity > 1 ? $" × {quantity}" : "")));
            }
            case Lih99GameRules.GiveMoney or Lih99GameRules.TakeMoney:
            {
                long amount = Lih99GameRules.ParseMoney(action)!.Value;
                bool gain = action.Type == Lih99GameRules.GiveMoney;
                Sheet = Sheet with { Money = Sheet.Money + (gain ? amount : -amount) };
                if (gain && action.GetText(Lih99Trade.SaleMark) is not null)
                    Sheet = Sheet.With(Deeds.Sale);
                return new GmActionApplied(LocalizedText.Create(l => $"{(gain ? "+" : "−")}{Terms.Money(amount)[l]} ({l.Pick("bourse :", "purse:")} {Terms.Money(Sheet.Money)[l]})"));
            }
            case Lih99GameRules.AwardXp:
            {
                int amount = action.GetInt("amount")!.Value;
                if (Group is not null)
                    return new GmActionApplied(Group.Share(amount));
                Sheet = Sheet.Earn(amount);
                return new GmActionApplied(new LocalizedText($"+{amount} PX", $"+{amount} XP"));
            }
            case Lih99GameRules.RecordDeed:
                Sheet = Sheet.With(Lih99GameRules.ParseDeed(action)!);
                if (Lih99GameRules.ParseDeed(action) == Deeds.SparedHeart && Group?.SparedLabyrinth is var (area, floors) && Sheet.Domain?.Area != area)
                    Sheet = Sheet with { Domain = new Domain(area, floors) };
                // The Hero's condition: heroism in their very first real fight.
                if (Lih99GameRules.ParseDeed(action) == Deeds.HeroicRescue && Sheet.Fights <= 1)
                    Sheet = Sheet.With(Deeds.HeroicFirstFight);
                if (Lih99GameRules.ParseDeed(action) == Deeds.Pleasures)
                    Sheet = Sheet with { PleasureDay = Group?.Day, Abstinence = 0 };
                return new GmActionApplied(LocalizedText.Empty);
            case Lih99GameRules.Rest:
            {
                var kind = Lih99GameRules.ParseRest(action.GetText("kind"))!.Value;
                var group = Group ?? new Lih99Party(new Party(this));
                var gained = group.Rest(kind);
                return new GmActionApplied(LocalizedText.Create(l => $"{Lih99GameRules.RestName(kind)[l]} : {gained[l]}")) { Elapsed = kind == RestKind.Pause ? 60 : 480, UntilMorning = kind != RestKind.Pause };
            }
            case Lih99GameRules.UseItem:
                return new GmRollRequired(LocalizedText.Create(l => $"{Content.FindItem(action.GetText("item"))!.Name[l]} → {Target(action).Name}"));
            case Lih99GameRules.Explore:
                return new GmRollRequired(new LocalizedText($"Exploration de l'étage {action.GetInt("floor")} (Intelligence ou Agilité, labyrinthes)", $"Exploring floor {action.GetInt("floor")} (Intelligence or Agility, labyrinths)"));
            case Lih99GameRules.Hunt:
                return new GmRollRequired(new LocalizedText($"Chasse sur l'étage {action.GetInt("floor")} (Intelligence ou Agilité, labyrinthes)", $"Hunting on floor {action.GetInt("floor")} (Intelligence or Agility, labyrinths)"));
            case Lih99GameRules.MakeRemedy:
                return new GmActionApplied(PrepareRemedy(Content.FindItem(action.GetText("plant"))!, quantity));
            case Lih99GameRules.IdentifyCard:
                return new GmRollRequired(new LocalizedText("Une carte de monstre sur l'autel", "A monster card on the altar"));
            case Lih99GameRules.AuctionItem:
                return new GmRollRequired(new LocalizedText("Une vente aux enchères", "A sale at auction"));
            case Lih99GameRules.PayTax:
                return PayTheTax();
            case Lih99GameRules.ChangeStanding:
                return ChangeTheStanding(action);
            case Lih99GameRules.ChangeTrust or Lih99GameRules.WriteBond or Lih99GameRules.FreeSlave or Lih99GameRules.WriteWill:
                return ApplyBond(action);
            case Lih99GameRules.ConsultOracle or Lih99GameRules.ChooseSetting or Lih99GameRules.MonsterAlly:
                return ApplySecret(action);
            case Lih99GameRules.OwnLabyrinth:
                return TendHeart(action);
            case Lih99GameRules.BuyLabyrinthMap:
                return Group!.BuyMap(action, this);
            case Lih99GameRules.ClaimFloorReward:
                return Group!.ClaimFloorReward();
            case Lih99GameRules.TendWounded or Lih99GameRules.EndEscort:
                return ApplyWounded(action);
            case Lih99GameRules.CharacterReset or Lih99GameRules.RaiseRumor or Lih99GameRules.SetPartyJob:
                return ApplyIsekai(action);
            case Lih99GameRules.SpendDowntime:
                return LiveOrdinaryLife(action.GetInt("days")!.Value);
            case Lih99GameRules.FuseCard:
                return new GmRollRequired(LocalizedText.Create(l => $"{Content.Skill("card-fusion").Name[l]} : {Sheet.FindCard(action.GetText("card"))!.Name[l]} → {Sheet.Find(action.GetText("item"))!.Name[l]}"));
            case Lih99GameRules.ForgeItem:
                return new GmActionApplied(ForgeItem(Content.FindItem(action.GetText("item"))!));
            case Lih99GameRules.Heal:
            {
                var target = Target(action);
                int hp = action.GetInt("hp")!.Value;
                bool cures = target.Sheet.Poison > 0;
                target.Sheet = target.Sheet with { MissingHitPoints = Math.Max(0, target.Sheet.MissingHitPoints - hp), Poison = 0, PoisonMinutes = 0 };
                return new GmActionApplied(LocalizedText.Create(l => l.Pick($"{target.Name} est soigné : {target.Stats.HitPoints}/{target.Stats.MaxHitPoints} PV", $"{target.Name} is tended: {target.Stats.HitPoints}/{target.Stats.MaxHitPoints} HP")
                    + (cures ? l.Pick(", plus Empoisonné", ", no longer Poisoned") : "")));
            }
            case Lih99GameRules.Hazard:
                Lih99GameRules.HazardRequest.Parse(action, out var hazard);
                return new GmRollRequired(hazard!.Describe());
            case Lih99GameRules.ChangeJob:
            {
                var job = Content.FindJob(action.GetText("job"))!;
                Sheet = Sheet with { Money = Sheet.Money - AltarFee };
                if (!Sheet.HasUnlocked(job))
                    return new GmActionApplied(LocalizedText.Create(l => l.Pick($"L'autel reste muet : {Name} ne devient pas {job.Name[l]}. L'offrande est perdue.", $"The altar stays silent: {Name} does not become {Article(job.Name[l])} {job.Name[l]}. The fee is lost.")),
                        LocalizedText.Create(l => l.Pick($"L'autel ne répond pas à {Name}, l'offrande est perdue. Personne ne sait dire pourquoi : rapporte ce qu'on raconte (« {job.Hearsay[l]} »), sans rien affirmer.", $"The altar does not answer {Name}, the fee is lost. Nobody can say why: tell what people say (\"{job.Hearsay[l]}\"), without asserting anything.")), NeedsFollowUp: true);
                var (left, reached) = (Sheet.Job, Sheet.Level);
                Sheet = Sheet.ChangeJob(job);
                return new GmActionApplied(LocalizedText.Create(l => l.Pick(
                    $"{Name} devient {job.Name[l]}, niveau {Sheet.Level} : {Stats.HitPoints}/{Stats.MaxHitPoints} PV. Le niveau {reached} de {left.Name[l]} est gardé pour qui y revient.",
                    $"{Name} is now {Article(job.Name[l])} {job.Name[l]}, level {Sheet.Level}: {Stats.HitPoints}/{Stats.MaxHitPoints} HP. Level {reached} as {left.Name[l]} is kept for whoever comes back to it.")));
            }
            case Lih99GameRules.SellManaStone when Sheet.ManaStone is null:
                Sheet = Sheet with { ManaStone = 0, Money = Sheet.Money - ManaStonePrice };
                return new GmActionApplied(LocalizedText.Create(l => l.Pick($"{Name} achète une pierre de mana noire pour {Terms.Money(ManaStonePrice)[l]}.", $"{Name} buys a black mana stone for {Terms.Money(ManaStonePrice)[l]}.")));
            case Lih99GameRules.SellManaStone:
            {
                int worth = Terms.ManaStoneColor(Sheet.ManaStone!.Value).Charges;
                Sheet = Sheet with { ManaStone = 0, Money = Sheet.Money + worth - ManaStonePrice };
                return new GmActionApplied(LocalizedText.Create(l => l.Pick($"Pierre de mana vendue {Terms.Money(worth)[l]}, une noire rachetée {Terms.Money(ManaStonePrice)[l]}.", $"Mana stone sold for {Terms.Money(worth)[l]}, a black one bought for {Terms.Money(ManaStonePrice)[l]}.")));
            }
            case Lih99GameRules.FightPeople or Lih99GameRules.DecideFate or Lih99GameRules.RecordCrime or Lih99GameRules.Pardon or Lih99GameRules.ClaimBounty:
                return ApplyLaw(action);
            default:
                return new GmEncounterRequired(Lih99GameRules.DescribeFight(action));
        }
    }

    public GmRollResolution Roll(GmAction action, IRandomSource random)
    {
        switch (action.Type)
        {
            case Lih99GameRules.Explore:
                return Group!.Explore(this, action.GetInt("floor")!.Value, random);
            case Lih99GameRules.Hunt:
                return Group!.Hunt(this, action.GetInt("floor")!.Value, Content.FindMonster(action.GetText("monster"))!, random);
            case Lih99GameRules.TendWounded:
                return ValidateWounded(action) is { } untended ? new GmRollResolution(untended, untended, null) : GiveFirstAid(random);
            case Lih99GameRules.IdentifyCard:
                return CannotIdentify() is { } unread ? new GmRollResolution(unread, unread, null) : Identify(random);
            case Lih99GameRules.AuctionItem:
                return CannotAuction(action) is { } unsold ? new GmRollResolution(unsold, unsold, null) : Auction(action, random);
            case Lih99GameRules.FuseCard:
                return CannotFuse(action) is { } unable ? new GmRollResolution(unable, unable, null) : Fuse(action, random);
            case Lih99GameRules.UseItem:
            {
                var text = UseMedicine(Content.FindItem(action.GetText("item"))!, Target(action), random);
                return new GmRollResolution(text, text, null);
            }
            case Lih99GameRules.Hazard:
                Lih99GameRules.HazardRequest.Parse(action, out var hazard);
                return Suffer(hazard!, random);
            default:
                Lih99GameRules.CheckRequest.Parse(action, out var check);
                return Party.ByGroup(action) && Group is not null && Group.Living.Count() > 1 ? GroupCheck(check!, random) : Check(check!, random);
        }
    }

    /// <summary>The bonus and the bias of a check of this character.</summary>
    private (int Bonus, RollBias Bias) Weigh(Stat stat, string? field, RollBias asked)
    {
        var stats = Stats;
        // Keen eyes: an elf notices.
        var eyes = Sheet.Species == "elf" && field == "noticing" ? RollBias.Favorable : RollBias.Normal;
        // Cold blood: a Dragonkin is slow late at night and at dawn.
        var cold = Sheet.Species == "dragonkin" && Group?.MinuteOfDay < 7 * 60 ? RollBias.Unfavorable : RollBias.Normal;
        // Nobody sneaks in heavy armor.
        var clatter = field == "stealth" && Sheet.Worn(Slots.Body) is { Weight: ArmorWeight.Heavy } ? RollBias.Unfavorable : RollBias.Normal;
        return (stats[stat] + stats.Aptitude(field), CheckRoll.Bias(asked, eyes, clatter, cold, stats.Despairs ? RollBias.Unfavorable : RollBias.Normal));
    }

    /// <summary>Rolls a check of this character.</summary>
    public (CheckRoll Roll, bool Success) RollCheck(Stat stat, string? field, int difficulty, RollBias bias, IRandomSource random)
    {
        var (bonus, total) = Weigh(stat, field, bias);
        var roll = CheckRoll.Roll(random, bonus, total);
        return (roll, roll.Succeeds(difficulty));
    }

    /// <summary>The check of a stretch or a hunt: the better of INT and AGI, against 12 + Rank of the floor.</summary>
    /// <param name="mapped">The party has the guild's map of the floor: favorable.</param>
    internal (CheckRoll Roll, bool Success, int Difficulty) FindTheWay(int floor, IRandomSource random, bool mapped = false)
    {
        int difficulty = 12 + Ranks.Of(floor);
        var stat = Stats[Stat.Int] >= Stats[Stat.Agi] ? Stat.Int : Stat.Agi;
        var (roll, success) = RollCheck(stat, "labyrinths", difficulty, Stats.Has("kinship") || mapped ? RollBias.Favorable : RollBias.Normal, random);
        return (roll, success, difficulty);
    }

    private GmRollResolution Check(Lih99GameRules.CheckRequest check, IRandomSource random)
    {
        var (roll, success) = RollCheck(check.Stat, check.Field?.Id, check.Difficulty, check.Bias, random);
        var detail = LocalizedText.Create(l => $"{Name} — {check.Describe()[l]} : {roll}, {Result(roll, success)[l]}");
        return new GmRollResolution(detail, detail, success);
    }

    /// <summary>RULES.md, 1: at least half of the members must succeed.</summary>
    private GmRollResolution GroupCheck(Lih99GameRules.CheckRequest check, IRandomSource random)
    {
        var rolls = Group!.Living.Select(m => (m.Name, Result: m.RollCheck(check.Stat, check.Field?.Id, check.Difficulty, check.Bias, random))).ToList();
        bool success = rolls.Count(r => r.Result.Success) * 2 >= rolls.Count;
        var detail = LocalizedText.Create(l => l.Pick("Test de groupe — ", "Group check — ") + $"{check.Describe()[l]} : "
            + string.Join(" ; ", rolls.Select(r => $"{r.Name} {r.Result.Roll}, {Result(r.Result.Roll, r.Result.Success)[l]}")) + (success ? l.Pick(". Le groupe réussit", ". The party succeeds") : l.Pick(". Le groupe échoue", ". The party fails")));
        return new GmRollResolution(detail, detail, success);
    }

    internal static LocalizedText Result(CheckRoll roll, bool success) => roll.IsCriticalSuccess ? new("réussite critique", "critical success") : roll.IsCriticalFailure ? new("échec critique", "critical failure")
        : success ? new("réussite", "success") : new("échec", "failure");

    /// <summary>
    /// A danger outside a fight: the check halves the damage and spares the condition. At 0 HP the character makes their VIT
    /// checks at once (RULES.md, 6.5): two successes and they come round with 1 HP, three failures and they die.
    /// </summary>
    private GmRollResolution Suffer(Lih99GameRules.HazardRequest hazard, IRandomSource random)
    {
        CheckRoll? roll = null;
        bool resisted = false;
        if (hazard.Stat is { } stat)
            (roll, resisted) = RollCheck(stat, null, hazard.Difficulty, RollBias.Normal, random);
        int damage = hazard.Damage is null ? 0 : random.Roll(hazard.Damage);
        if (resisted)
            damage /= 2;
        // The sacrifice charm breaks in their place (RULES.md, 8.3).
        var charm = damage >= Stats.HitPoints ? Stats.SacrificeCharm : null;
        if (charm is not null)
        {
            Sheet = Sheet.Remove(charm.Id, 1);
            damage = 0;
        }
        bool falls = damage >= Stats.HitPoints, poisoned = hazard.Poison && !resisted;
        Sheet = Stats.WithHitPoints(Math.Max(1, Stats.HitPoints - damage));
        if (poisoned)
            Sheet = Sheet with { Poison = Math.Max(1, Sheet.Poison) };
        if (falls)
        {
            int successes = 0, failures = 0;
            while (successes < 2 && failures < 3)
                if (CheckRoll.Roll(random, Stats[Stat.Vit]).Succeeds(13))
                    successes++;
                else
                    failures++;
            Sheet = Sheet with { Dead = failures >= 3 };
        }
        var detail = LocalizedText.Create(l => $"{Name} — {hazard.Describe()[l]} : " + (roll is null ? "" : $"{roll}, {Result(roll, resisted)[l]} ; ")
            + l.Pick($"{damage} dégâts", $"{damage} damage") + (charm is null ? "" : l.Pick($" : {charm.Name[l]} se brise à sa place", $": {charm.Name[l]} breaks in their place")) + (poisoned ? l.Pick(", Empoisonné", ", Poisoned") : "")
            + (IsDead ? l.Pick(" — tombe et meurt", " — falls and dies") : falls ? l.Pick(" — s'effondre, puis revient à soi avec 1 PV", " — collapses, then comes round with 1 HP") : $" ({Stats.HitPoints}/{Stats.MaxHitPoints} {l.Pick("PV", "HP")})"));
        return new GmRollResolution(detail, detail, hazard.Stat is null ? null : resisted);
    }
}
