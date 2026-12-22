using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw.Game;

/// <summary>Monster cards read on an altar, Card Fusion and Forge (RULES.md, 8.3 and 4.6).</summary>
public sealed partial class HitloawCharacter
{
    /// <summary>In copper: reading a card on a guild's altar, and a fusion by a Blacksmith who is not of the party.</summary>
    public const int CardReadingFee = 10, FusionFee = 10 * Terms.CopperPerSilver;

    private LocalizedText Lacks(ItemDefinition item, int quantity = 1) => LocalizedText.Create(l => l.Pick(
        $"{Name} n'a pas : {item.Name[l]}{(quantity > 1 ? $" × {quantity}" : "")}.", $"{Name} does not have: {item.Name[l]}{(quantity > 1 ? $" × {quantity}" : "")}."));

    private LocalizedText? CannotPay(long price) => Sheet.Money >= price ? null
        : LocalizedText.Create(l => l.Pick($"Cela coûte {Terms.Money(price)[l]} ; {Name} n'a que {Terms.Money(Sheet.Money)[l]}.", $"It costs {Terms.Money(price)[l]}; {Name} only has {Terms.Money(Sheet.Money)[l]}."));

    /// <summary>Why this member cannot use a skill of the workshop; null when they can.</summary>
    private LocalizedText? CannotWork(string id)
    {
        var skill = Content.Skill(id);
        int cost = skill.CostAt(Stats.Rank);
        return !Stats.Has(id) ? LocalizedText.Create(l => l.Pick($"{Name} n'a pas la compétence {skill.Name[l]}.", $"{Name} does not have the skill {skill.Name[l]}."))
            : Stats.MagicPoints < cost ? LocalizedText.Create(l => l.Pick($"{skill.Name[l]} coûte {cost} PM, il en reste {Stats.MagicPoints}.", $"{skill.Name[l]} costs {cost} MP, {Stats.MagicPoints} left.")) : null;
    }

    private void Work(string id) => Sheet = Sheet with { MissingMagicPoints = Sheet.MissingMagicPoints + Content.Skill(id).CostAt(Stats.Rank) };

    // ───── Cards ─────

    private LocalizedText? CannotIdentify() => Sheet.HeldBlankCard is null ? Lacks(Content.Item(Catalog.BlankCard)) : CannotPay(CardReadingFee);

    /// <summary>The altar names a blank card. One the story gave without saying of which monster is drawn now.</summary>
    private GmRollResolution Identify(IRandomSource random)
    {
        var blank = Sheet.HeldBlankCard!;
        var species = blank.CardOf ?? Content.Monsters[random.NextInt(0, Content.Monsters.Count - 1)].Id;
        var card = Content.Item(Catalog.CardPrefix + species);
        Sheet = (Sheet with { Money = Sheet.Money - CardReadingFee }).Remove(blank.Id, 1).Receive(card.Id, 1);
        var text = LocalizedText.Create(l => l.Pick($"L'autel nomme la carte : {card.Name[l]} ({Terms.Money(CardReadingFee)[l]}).", $"The altar names the card: {card.Name[l]} ({Terms.Money(CardReadingFee)[l]})."));
        return new GmRollResolution(text, text, null);
    }

    /// <summary>The Blacksmith of the party who can fuse now: this member first; null: none.</summary>
    private HitloawCharacter? PartySmith => new[] { this }.Concat(Group?.Living ?? []).FirstOrDefault(m => !m.IsDead && m.CannotWork("card-fusion") is null);

    private LocalizedText? CannotFuse(GmAction action)
    {
        if (Sheet.Find(action.GetText("item")) is not { Host: not null } item)
            return new($"« {action.GetText("item")} » n'est pas une pièce d'équipement.", $"\"{action.GetText("item")}\" is not a piece of equipment.");
        if (Sheet.FindCard(action.GetText("card")) is not { } card)
            return new($"« {action.GetText("card")} » n'est pas une carte de monstre que {Name} possède.", $"\"{action.GetText("card")}\" is not a monster card {Name} has.");
        if (Sheet.Count(item.Id) == 0)
            return Lacks(item);
        if (HitloawGameRules.ParseYesNo(action.GetText("kobold")) is not { } kobold)
            return Missing("kobold");
        if (kobold && card.CardOf == Catalog.Kobold)
            return new("La carte de Kobold ne se fond qu'avec une autre carte.", "The Kobold card is only fused with another card.");
        if (kobold && Sheet.Items.GetValueOrDefault(Catalog.CardPrefix + Catalog.Kobold) == 0)
            return Lacks(Content.Item(Catalog.CardPrefix + Catalog.Kobold));
        return HitloawGameRules.ParseHiredSmith(action.GetText("smith")) switch
        {
            true => CannotPay(FusionFee),
            false => PartySmith is null ? CannotWork("card-fusion") : null,
            null => Missing("smith"),
        };
    }

    /// <summary>
    /// Card Fusion: works whenever the item has a free slot and the card a power for it; else the item falls back into raw
    /// materials and the card is lost, unless a Master Blacksmith of the party holds it (Sure Hand). The slots nobody sees are drawn now — the item keeps no trace of them, so that identical
    /// items stay identical —, knowing that an item with powers has at least as many.
    /// </summary>
    private GmRollResolution Fuse(GmAction action, IRandomSource random)
    {
        var item = Sheet.Find(action.GetText("item"))!;
        var card = Sheet.FindCard(action.GetText("card"))!;
        bool kobold = HitloawGameRules.ParseYesNo(action.GetText("kobold")) == true;
        // Sure Hand: a Master Blacksmith of the party saves the cards of a failed fusion.
        bool sure = false;
        if (HitloawGameRules.ParseHiredSmith(action.GetText("smith")) == true)
            Sheet = Sheet with { Money = Sheet.Money - FusionFee };
        else
        {
            var smith = PartySmith!;
            sure = smith.Stats.Has("sure-hand");
            smith.Work("card-fusion");
        }

        var species = card.CardOf ?? Content.Monsters[random.NextInt(0, Content.Monsters.Count - 1)].Id;
        var power = Content.Cards.FirstOrDefault(c => c.Id == species);
        int[] slots = [.. Enumerable.Range(1, 10).Select(item.SlotsOn).Where(s => s >= item.Powers.Count)];
        bool free = slots.Length > 0 && slots[random.NextInt(1, slots.Length) - 1] > item.Powers.Count;

        bool worn = Sheet.CountWorn(item.Id) == Sheet.Count(item.Id);
        // The hero's bonus item stays one with its power (never sold, gone with its points); it leaves no materials.
        var owner = Group?.Hero ?? this;
        bool bonus = owner.Sheet.BonusItems.Contains(item.Id) && CountOwn(item.Id) < 1;
        bool succeeds = free && power is not null && Catalog.Accepts(item, power);
        var sheet = Sheet.Remove(item.Id, 1);
        if (succeeds || !sure)
        {
            sheet = sheet.Remove(card.Id, 1);
            if (kobold)
                sheet = sheet.Remove(Catalog.CardPrefix + Catalog.Kobold, 1);
        }
        if (succeeds)
        {
            var fused = Content.Fused(item, power!, kobold);
            sheet = sheet.Receive(fused.Id, 1);
            Sheet = worn && sheet.CountWorn(fused.Id) == 0 ? sheet.Equip(fused) : sheet;
            if (bonus)
                owner.Sheet = owner.Sheet with { BonusItems = [.. owner.Sheet.BonusItems.Select(i => i == item.Id ? fused.Id : i)] };
            var done = LocalizedText.Create(l => l.Pick($"La carte se fond dans l'objet : {fused.Name[l]}. {power!.Description[l]}.", $"The card melts into the item: {fused.Name[l]}. {power!.Description[l]}."));
            return new GmRollResolution(done, done, true);
        }
        var materials = (bonus ? null : Content.Item(item.Id.Split(Catalog.PowerSeparator)[0]).Recipe) ?? new Dictionary<string, int>();
        foreach (var (material, quantity) in materials)
            sheet = sheet.Receive(material, quantity);
        Sheet = sheet;
        var lost = LocalizedText.Create(l => l.Pick($"La fusion échoue : {item.Name[l]} retombe en matériaux ({List(materials, l)}), {(sure ? "mais une main sûre a sauvé la carte" : "la carte est perdue")}.", $"The fusion fails: {item.Name[l]} falls back into raw materials ({List(materials, l)}), {(sure ? "but a sure hand saved the card" : "the card is lost")}."));
        return new GmRollResolution(lost, LocalizedText.Create(l => lost[l] + l.Pick(" Personne ne sait pourquoi : on dit que c'est la chance, ou que le Forgeron est un escroc.", " Nobody knows why: people say it is luck, or that the Blacksmith is a swindler.")), false);
    }

    private static string List(IReadOnlyDictionary<string, int> items, Language l) => items.Count == 0 ? l.Pick("rien d'utile", "nothing useful") : string.Join(", ", items.Select(i => $"{Content.Item(i.Key).Name[l]} × {i.Value}"));

    // ───── Forge ─────

    private LocalizedText? CannotForge(ItemDefinition item)
    {
        if (CannotWork("forge") is { } unable)
            return unable;
        if (item.Recipe is not { } recipe)
            return LocalizedText.Create(l => l.Pick($"{item.Name[l]} : cela ne se forge pas.", $"{item.Name[l]}: this is not forged."));
        if (item.Tier > Ranks.UsualTier(Stats.Rank))
            return LocalizedText.Create(l => l.Pick($"{item.Name[l]} : ce matériau dépasse encore le savoir de {Name}.", $"{item.Name[l]}: this material is still beyond {Name}'s craft."));
        return recipe.Any(m => Sheet.Count(m.Key) < m.Value) ? LocalizedText.Create(l => l.Pick($"{item.Name[l]} demande : {List(recipe, l)}.", $"{item.Name[l]} takes: {List(recipe, l)}.")) : null;
    }

    private LocalizedText ForgeItem(ItemDefinition item)
    {
        Work("forge");
        foreach (var (material, quantity) in item.Recipe!)
            Sheet = Sheet.Remove(material, quantity);
        Sheet = Sheet.Receive(item.Id, 1);
        return LocalizedText.Create(l => l.Pick($"{Name} forge : {item.Name[l]} ({List(item.Recipe, l)}).", $"{Name} forges: {item.Name[l]} ({List(item.Recipe, l)})."));
    }

    /// <summary>What this Blacksmith can forge now with what they carry: the buttons of the sheet.</summary>
    private IEnumerable<ItemDefinition> Forgeable => Stats.Has("forge") ? Content.Items.Where(i => i.Recipe is not null && CannotForge(i) is null) : [];
}
