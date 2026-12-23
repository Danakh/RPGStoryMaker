using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;

namespace Rpg.Systems.Hitloaw.Game;

/// <summary>Trust, free companions and slave bonds (RULES.md, 7.2 and 7.3): the GM's actions. The GM decides how people behave; the engine keeps the figures and the law.</summary>
public sealed partial class HitloawGameRules
{
    public const string ChangeTrust = "change_trust", WriteBond = "write_bond", FreeSlave = "free_slave", WriteWill = "write_will";

    private static readonly LocalizedText TrustUp = new("hausse", "rise"), TrustDown = new("baisse", "fall");
    private static readonly LocalizedText FreeCompanion = new("libre", "free"), Bond = new("esclave", "slave");

    public static bool? ParseRise(string? text) => Terms.Same(text, TrustUp) ? true : Terms.Same(text, TrustDown) ? false : null;
    public static bool IsSlaveRecruit(Recruit recruit) => Terms.Same(recruit.Option("bond"), Bond);

    private static IEnumerable<GmActionDefinition> BondActions(Language l) =>
    [
        new(ChangeTrust, new("La confiance d'un compagnon envers le personnage change : +1 pour une promesse tenue, un sauvetage, un pas vers son but, un bon traitement inattendu (chacun une fois par aventure) ; −1 pour un danger caché, un partage injuste, une limite franchie.",
                "A companion's Trust in the character changes: +1 for a promise kept, a rescue, progress toward their goal, unexpected good treatment (each once per adventure); −1 for a danger hidden from them, an unfair share, a limit crossed."),
            [
                new("companion", GmSchema.String(), new("Le compagnon", "The companion")),
                new("change", GmSchema.Enum([TrustUp[l], TrustDown[l]]), new("Hausse ou baisse d'un point", "Rise or fall by one point")),
            ]),
        new(WriteBond, new("Un Marchand d'esclaves inscrit un lien d'esclavage sur une carte d'âme (vente consentie, condamnation, impôt impayé) : la personne, adulte, appartient désormais au maître nommé. Jamais sans inscription : retenir quelqu'un serait un enlèvement.",
                "A Slave Merchant writes a slave bond on a Soul Card (consented sale, sentence, unpaid tax): the person, an adult, belongs from now on to the owner named. Never without the inscription: holding someone would be a kidnapping."),
            [
                new("person", GmSchema.String(), new("Le personnage ou un compagnon", "The character or a companion")),
                new("owner", GmSchema.String(), new("Le maître : le nom du personnage, ou celui d'un PNJ", "The owner: the character's name, or an NPC's")),
            ]),
        new(FreeSlave, new("Un Marchand d'esclaves efface le lien d'un esclave à la demande de son maître (10 d'argent, payés par le personnage s'il est le maître).", "A Slave Merchant erases a slave's bond at their owner's request (10 silver, paid by the character if they are the owner)."),
            [new("person", GmSchema.String(), new("L'esclave affranchi", "The slave freed"))]),
        new(WriteWill, new("Chez un Marchand d'esclaves (3 d'argent), le personnage écrit ou change son testament, gardé sur sa carte d'âme : il dit si ses esclaves sont affranchis ou légués à sa mort ; sans testament, ils meurent avec lui.",
                "At a Slave Merchant's (3 silver), the character writes or changes their will, kept on their Soul Card: it says whether their slaves are freed or bequeathed at their death; without a will, they die with them."),
            [new("will", GmSchema.String(), new("« affranchir », le nom d'un héritier, ou « aucun »", "\"free\", the name of an heir, or \"none\""))]),
    ];
}

public sealed partial class HitloawCharacter
{
    /// <summary>In copper: freeing a slave, writing a will (RULES.md, 7.3).</summary>
    public const int FreeingFee = 10 * Terms.CopperPerSilver, WillFee = 3 * Terms.CopperPerSilver;

    /// <summary>The tax an owner pays for a slave: 3 gold the first year, 1 after (RULES.md, 9.2).</summary>
    public static long SlaveTax(CharacterSheet slave, long day) => (slave.BondDay is { } since && day - since < Calendar.DaysPerYear ? 3 : 1) * (long)Terms.CopperPerGold;

    public bool IsSlave => Sheet.Owner is not null;

    /// <summary>The hero's slaves among the party.</summary>
    internal IEnumerable<HitloawCharacter> Slaves => (Group?.Living ?? []).Where(m => m != this && m.Sheet.Owner == Party.HeroId);

    private IEnumerable<(string Name, HitloawCharacter Member)> Members => Group?.Members ?? [(Name, this)];

    private HitloawCharacter? Member(string? name) => Members.Where(m => TextKeys.Same(name, m.Name)).Select(m => m.Member).FirstOrDefault();

    private LocalizedText NotAMember(string? name) => new($"« {name} » n'est pas du groupe.", $"\"{name}\" is not in the party.");

    private LocalizedText? ValidateBond(GmAction action) => action.Type switch
    {
        HitloawGameRules.ChangeTrust => HitloawGameRules.ParseRise(action.GetText("change")) is null ? Missing("change")
            : Member(action.GetText("companion")) is not { } companion ? NotAMember(action.GetText("companion"))
            : companion == Leader ? new("La confiance est celle d'un compagnon envers le personnage.", "Trust is a companion's in the character.") : null,
        HitloawGameRules.WriteBond => Member(action.GetText("person")) is not { } person ? NotAMember(action.GetText("person"))
            : string.IsNullOrWhiteSpace(action.GetText("owner")) ? Missing("owner")
            : person.IsSlave ? new($"{person.Name} porte déjà un lien d'esclavage.", $"{person.Name} already bears a slave bond.")
            : TextKeys.Same(action.GetText("owner"), person.Name) ? new("Personne n'est son propre maître.", "Nobody is their own owner.") : null,
        HitloawGameRules.FreeSlave => Member(action.GetText("person")) is not { } slave ? NotAMember(action.GetText("person"))
            : !slave.IsSlave ? new($"{slave.Name} n'est pas esclave.", $"{slave.Name} is not a slave.")
            : slave.Sheet.Owner == Party.HeroId ? Leader.CannotPay(FreeingFee) : null,
        _ => string.IsNullOrWhiteSpace(action.GetText("will")) ? Missing("will") : Leader.CannotPay(WillFee),
    };

    private GmActionApplied ApplyBond(GmAction action)
    {
        switch (action.Type)
        {
            case HitloawGameRules.ChangeTrust:
            {
                var companion = Member(action.GetText("companion"))!;
                int trust = Math.Clamp(companion.Sheet.Trust + (HitloawGameRules.ParseRise(action.GetText("change"))!.Value ? 1 : -1), 0, 5);
                companion.Sheet = companion.Sheet with { Trust = trust };
                var note = LocalizedText.Create(l => l.Pick($"Confiance de {companion.Name} : {trust}/5.", $"{companion.Name}'s Trust: {trust}/5."));
                return new(note, LocalizedText.Create(l => note[l] + " " + TrustMeaning(companion)[l]));
            }
            case HitloawGameRules.WriteBond:
            {
                var person = Member(action.GetText("person"))!;
                bool ownedByHero = TextKeys.Same(action.GetText("owner"), Leader.Name);
                person.Sheet = person.Sheet with { Owner = ownedByHero ? Party.HeroId : action.GetText("owner")!.Trim(), Resident = false, BondDay = Group?.Day ?? 0 };
                return new(LocalizedText.Create(l => l.Pick($"La carte d'âme de {person.Name} nomme désormais son maître : {(ownedByHero ? Leader.Name : person.Sheet.Owner)}.", $"{person.Name}'s Soul Card now names their owner: {(ownedByHero ? Leader.Name : person.Sheet.Owner)}.")));
            }
            case HitloawGameRules.FreeSlave:
            {
                var slave = Member(action.GetText("person"))!;
                bool paid = slave.Sheet.Owner == Party.HeroId;
                if (paid)
                    Leader.Sheet = Leader.Sheet with { Money = Leader.Sheet.Money - FreeingFee };
                slave.Sheet = slave.Sheet with { Owner = null, BondDay = null };
                return new(LocalizedText.Create(l => l.Pick($"Le lien de {slave.Name} est effacé : {slave.Name} est libre{(paid ? $" ({Terms.Money(FreeingFee)[l]})" : "")}.", $"{slave.Name}'s bond is erased: {slave.Name} is free{(paid ? $" ({Terms.Money(FreeingFee)[l]})" : "")}.")));
            }
            default:
            {
                var text = action.GetText("will")!.Trim();
                string? will = TextKeys.Same(text, new LocalizedText("aucun", "none")) ? null : TextKeys.Same(text, new LocalizedText("affranchir", "free")) ? CharacterSheet.WillFrees : text;
                Leader.Sheet = Leader.Sheet with { Will = will, Money = Leader.Sheet.Money - WillFee };
                return new(LocalizedText.Create(l => l.Pick("Testament écrit : ", "Will written: ") + WillText(will)[l] + $" ({Terms.Money(WillFee)[l]})."));
            }
        }
    }

    private static LocalizedText WillText(string? will) => will switch
    {
        null => new("aucun, ses esclaves mourraient avec lui", "none, their slaves would die with them"),
        CharacterSheet.WillFrees => new("ses esclaves seront affranchis à sa mort", "their slaves will be freed at their death"),
        _ => LocalizedText.Create(l => l.Pick($"ses esclaves iront à {will}", $"their slaves will go to {will}")),
    };

    /// <summary>What a Trust means for the GM, who decides how the companion behaves.</summary>
    private static LocalizedText TrustMeaning(HitloawCharacter companion) => (companion.Sheet.Trust, companion.IsSlave) switch
    {
        (0, false) => LocalizedText.Create(l => l.Pick($"À 0, {companion.Name} quitte le groupe (companion_leaves).", $"At 0, {companion.Name} leaves the party (companion_leaves).")),
        (0, true) => new("À 0, un esclave obéit à la lettre, cache ce qu'il sait et peut songer à fuir ; le lien demeure.", "At 0, a slave obeys to the letter, hides what they know and may think of escape; the bond remains."),
        (<= 2, _) => new("Fait le travail, sans initiative ; veille à sa propre sécurité.", "Does the work, without initiative; keeps an eye on their own safety."),
        (3, _) => new("À 3, il confie un secret ; il conseille, prévient, prend des risques pour le groupe.", "At 3, they confide a secret; they give advice, warn, take risks for the party."),
        (4, _) => new("Conseille, prévient, prend des risques pour le groupe.", "Gives advice, warns, takes risks for the party."),
        _ => new("À 5, loyal : il resterait quoi qu'il arrive, même affranchi.", "At 5, loyal: they would stay whatever happens, even freed."),
    };

    /// <summary>What the Soul Card shows of the bonds and the will, for the description.</summary>
    internal LocalizedText? DescribeBond() => !IsSlave && Sheet.Will is null && Group?.Hero != this && Sheet.Trust == 1 ? null : LocalizedText.Create(l =>
    {
        var parts = new List<string>();
        if (Sheet.Owner is { } owner)
            parts.Add(l.Pick($"Esclave de {(owner == Party.HeroId ? Group?.Hero.Name ?? owner : owner)} (carte d'âme)", $"Slave of {(owner == Party.HeroId ? Group?.Hero.Name ?? owner : owner)} (Soul Card)"));
        if (Group?.Hero != this)
            parts.Add(l.Pick($"Confiance {Sheet.Trust}/5", $"Trust {Sheet.Trust}/5"));
        else if (Slaves.Any())
            parts.Add(l.Pick("Testament : ", "Will: ") + WillText(Sheet.Will)[l]);
        return string.Join(" ; ", parts);
    });
}
