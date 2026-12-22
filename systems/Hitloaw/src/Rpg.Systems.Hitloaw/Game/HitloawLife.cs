using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;

namespace Rpg.Systems.Hitloaw.Game;

/// <summary>The year of the world (ours: twelve months of thirty days, the game starting in spring), the winter tax and ordinary life.</summary>
public static class Calendar
{
    public const int DaysPerYear = 360, WinterStart = 270;

    /// <summary>Days of ordinary life worth a level: two years.</summary>
    public const int DaysPerLevel = 2 * DaysPerYear;

    /// <summary>Winters begun since the game started, on day <paramref name="day"/> (0 is the first).</summary>
    public static int WintersBegun(long day) => day < WinterStart ? 0 : (int)((day - WinterStart) / DaysPerYear) + 1;

    /// <summary>Winters over: their tax is late if unpaid.</summary>
    public static int WintersOver(long day) => day < DaysPerYear ? 0 : (int)((day - DaysPerYear) / DaysPerYear) + 1;

    /// <summary>The yearly tax of a Free person, in copper (RULES.md, 9.2).</summary>
    public const long FreeTax = 10L * Terms.CopperPerGold;

    /// <summary>The yearly tax of a Resident.</summary>
    public const long ResidentTax = 3L * Terms.CopperPerGold;

    /// <summary>Levels ordinary life still gives: up to 30 in a civilian job, 10 in another.</summary>
    public static int DowntimeCap(CharacterSheet sheet) => sheet.Job.Civilian ? 30 : 10;

    /// <summary>Dragonkin: days without shell-monster meat before they weaken.</summary>
    public const int ShellMealEvery = 10;
}

public sealed partial class HitloawGameRules
{
    public const string PayTax = "pay_tax", SpendDowntime = "spend_downtime", ChangeStanding = "change_standing";

    private static readonly LocalizedText Resident = new("résident", "Resident"), Free = new("libre", "Free");

    /// <summary>True: Resident; false: Free; null: unreadable.</summary>
    public static bool? ParseResident(string? text) => Terms.Same(text, Resident) ? true : Terms.Same(text, Free) ? false : null;

    private static IEnumerable<GmActionDefinition> LifeActions(Language l) =>
    [
        new(PayTax, new("Le personnage paie l'impôt d'hiver au seigneur du lieu (10 d'or pour une personne libre, 3 pour un résident) ; seulement quand le moteur le dit dû.", "The character pays the winter tax to the lord of the place (10 gold for a Free person, 3 for a Resident); only when the engine says it is due."), []),
        new(ChangeStanding, new("Le seigneur du lieu inscrit un nouveau statut légal pour le personnage, à sa demande : résident (attaché à un territoire ou membre de la maison d'une personne libre ; protégé, 3 d'or d'impôt, mais tenu d'y rester et sans droit au duel) ou libre (10 d'or, va où il veut).",
                "The lord of the place records a new legal standing for the character, at their request: Resident (bound to a territory, or member of a Free person's household; protected, 3 gold of tax, but bound to stay and without the right to a duel) or Free (10 gold, goes where they please)."),
            [new("standing", GmSchema.Enum([Resident[l], Free[l]]), new("Le nouveau statut", "The new standing"))]),
        new(SpendDowntime, new("Le groupe vit sa vie ordinaire des jours ou des années, sans combattre : le temps passe, et deux années pleines valent un niveau dans la classe active (jusqu'au niveau 30 pour une classe civile, 10 pour une autre).",
                "The party lives its ordinary life for days or years, without fighting: time passes, and every two full years are worth a level in the active job (up to level 30 for a civilian job, 10 for another)."),
            [new("days", GmSchema.Integer(1, 10 * Calendar.DaysPerYear), new("Combien de jours", "How many days"))]),
    ];
}

public sealed partial class HitloawCharacter
{
    /// <summary>
    /// Winters whose tax is due and unpaid, on the party's day; none for an Outlaw, whom no lord protects, nor for a slave, whose
    /// owner pays.
    /// </summary>
    public int TaxesOwed => Sheet.Outlaw || IsSlave ? 0 : Math.Max(0, Calendar.WintersBegun(Group?.Day ?? 0) - Sheet.TaxesPaid);

    /// <summary>A winter is over and its tax unpaid: the lord may have the debtor bound as a slave.</summary>
    public bool TaxLate => !Sheet.Outlaw && !IsSlave && Calendar.WintersOver(Group?.Day ?? 0) > Sheet.TaxesPaid;

    /// <summary>One winter's tax: the character's, and that of the slaves they own.</summary>
    public long TaxDue => (Sheet.Resident ? Calendar.ResidentTax : Calendar.FreeTax) + Slaves.Sum(s => SlaveTax(s.Sheet, Group?.Day ?? 0));

    private LocalizedText? CannotPayTax() => TaxesOwed == 0 ? new("Aucun impôt n'est dû pour l'instant : il tombe chaque hiver.", "No tax is due for now: it falls every winter.") : CannotPay(TaxDue);

    private LocalizedText? CannotChangeStanding(GmAction action) => HitloawGameRules.ParseResident(action.GetText("standing")) is not { } resident ? Missing("standing")
        : Sheet.Outlaw ? new($"{Name} est Hors-la-loi : aucun seigneur ne l'inscrit sans pardon.", $"{Name} is an Outlaw: no lord records them without a pardon.")
        : IsSlave ? new($"{Name} est esclave : seul un affranchissement change son statut.", $"{Name} is a slave: only being freed changes their standing.")
        : Sheet.Resident == resident ? new($"{Name} a déjà ce statut.", $"{Name} already has this standing.")
        : TaxesOwed > 0 ? new($"{Name} doit d'abord l'impôt de cet hiver (pay_tax).", $"{Name} owes this winter's tax first (pay_tax).") : null;

    private GmActionApplied ChangeTheStanding(GmAction action)
    {
        Sheet = Sheet with { Resident = HitloawGameRules.ParseResident(action.GetText("standing"))!.Value };
        return new(Sheet.Resident ? new($"{Name} est désormais résident : 3 d'or d'impôt par an, protégé par le seigneur, tenu de rester sur ses terres.", $"{Name} is now a Resident: 3 gold of tax a year, protected by the lord, bound to stay on their land.")
            : new($"{Name} est désormais libre : 10 d'or d'impôt par an.", $"{Name} is now Free: 10 gold of tax a year."));
    }

    private GmActionApplied PayTheTax()
    {
        long due = TaxDue;
        Sheet = Sheet with { Money = Sheet.Money - due, TaxesPaid = Sheet.TaxesPaid + 1 };
        return new(LocalizedText.Create(l => l.Pick($"{Name} paie l'impôt d'hiver : {Terms.Money(due)[l]}.", $"{Name} pays the winter tax: {Terms.Money(due)[l]}.")));
    }

    /// <summary>Ordinary life: time passes, and every two full years a level, for each member of the party.</summary>
    private GmActionApplied LiveOrdinaryLife(int days)
    {
        var lines = new List<LocalizedText>();
        foreach (var member in Group?.Living ?? [this])
        {
            var sheet = member.Sheet;
            int levels = (sheet.DowntimeDays + days) / Calendar.DaysPerLevel, gained = 0;
            sheet = sheet with { DowntimeDays = (sheet.DowntimeDays + days) % Calendar.DaysPerLevel };
            for (; gained < levels && sheet.EarnedLevel < Calendar.DowntimeCap(sheet); gained++)
                sheet = sheet with { Jobs = new Dictionary<string, JobLevel>(sheet.Jobs) { [sheet.ActiveJob] = sheet.Jobs[sheet.ActiveJob] with { Level = sheet.Level + 1 } } };
            member.Sheet = sheet;
            if (gained > 0)
                lines.Add(LocalizedText.Create(l => l.Pick($"{member.Name} gagne {gained} niveau(x) à vivre : niveau {sheet.Level}.", $"{member.Name} gains {gained} level(s) by living: level {sheet.Level}.")));
        }
        var note = LocalizedText.Create(l => l.Pick($"Le temps passe : {days} jour(s) de vie ordinaire.", $"Time passes: {days} day(s) of ordinary life.") + string.Concat(lines.Select(x => " " + x[l])));
        return new(note) { Elapsed = days * GameTime.MinutesPerDay };
    }

    /// <summary>Shell-monster meat, which a Dragonkin must eat every ten days.</summary>
    public const string ShellMeat = "shell-monster-meat";
}
