using System.Globalization;
using Rpg.Localization;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>What the threshold of a Reaction measures.</summary>
public enum ReactionThreshold
{
    /// <summary>Taken or not, nothing to measure.</summary>
    None,
    /// <summary>From this much damage on.</summary>
    Damage,
    /// <summary>Against a spell of this level or higher.</summary>
    SpellLevel,
    /// <summary>With this share of their Hit Points left or less, in percent.</summary>
    HitPoints,
}

/// <summary>A Reaction the engine takes by itself for a member of the party, and what its owner calls it (null: they do not have it).</summary>
public sealed record ReactionKind(string Id, ReactionThreshold Threshold, IReadOnlyList<int> Steps, Func<CharacterStats, LocalizedText?> Name);

/// <summary>
/// The Reactions of a member of the party as the player wants them taken: set beforehand, on the
/// sheet (<see cref="CharacterSheet.Reactions"/>, command "reaction", in or out of fights). Without a setting the engine takes a
/// Reaction as soon as it is of use. <see cref="Ask"/> stops the fight at each. There is one Reaction per round: refusing one keeps it for another.
/// </summary>
public static class ReactionSettings
{
    public const string OpportunityAttack = "opportunity-attack", Shield = "shield", Counterspell = "counterspell", HellishRebuke = "hellish-rebuke",
        UncannyDodge = "uncanny-dodge", DeflectAttacks = "deflect-attacks", MissileSnaring = "missile-snaring", CuttingWords = "cutting-words",
        Countercharm = "countercharm", Retaliation = "retaliation", StonesEndurance = "stones-endurance", StormsThunder = "storms-thunder",
        HuntersDefense = "hunters-defense";

    /// <summary>The settings that are not a threshold (<see cref="CharacterSheet.Reactions"/>).</summary>
    public const int Always = 0, Never = -1, Ask = -2;

    private static readonly int[] DamageSteps = [5, 10, 20], LevelSteps = [2, 3, 5], ShareSteps = [75, 50, 25];

    private static Func<CharacterStats, LocalizedText?> Spell(string id) => stats => stats.Spells.FirstOrDefault(s => s.Spell.Id == id)?.Spell.Name;

    private static Func<CharacterStats, LocalizedText?> Boon(string boon, string fr, string en) => stats => stats.GiantBoon == boon ? new(fr, en) : null;

    public static IReadOnlyList<ReactionKind> All { get; } =
    [
        new(OpportunityAttack, ReactionThreshold.None, [], _ => new("Attaque d’Opportunité", "Opportunity Attack")),
        new(Shield, ReactionThreshold.HitPoints, ShareSteps, Spell("shield")),
        new(Counterspell, ReactionThreshold.SpellLevel, LevelSteps, Spell("counterspell")),
        new(HellishRebuke, ReactionThreshold.Damage, DamageSteps, Spell("hellish-rebuke")),
        new(UncannyDodge, ReactionThreshold.Damage, DamageSteps, s => s.UncannyDodgeSource),
        new(DeflectAttacks, ReactionThreshold.Damage, DamageSteps, s => s.DeflectAttacksSource),
        new(MissileSnaring, ReactionThreshold.Damage, DamageSteps, s => s.MissileSnaringSource),
        new(CuttingWords, ReactionThreshold.HitPoints, ShareSteps, s => s.CuttingWordsSource),
        new(Countercharm, ReactionThreshold.None, [], s => s.CountercharmSource),
        new(Retaliation, ReactionThreshold.None, [], s => s.RetaliationSource),
        new(StonesEndurance, ReactionThreshold.Damage, DamageSteps, Boon("stone", "Endurance de la pierre", "Stone’s Endurance")),
        new(StormsThunder, ReactionThreshold.Damage, DamageSteps, Boon("storm", "Tonnerre des cieux", "Storm’s Thunder")),
        new(HuntersDefense, ReactionThreshold.Damage, DamageSteps, s => s.SuperiorHuntersDefenseSource),
    ];

    /// <summary>The Reactions a character has, with the name they go by.</summary>
    public static IEnumerable<(ReactionKind Kind, LocalizedText Name)> Of(CharacterStats stats) =>
        All.Select(k => (k, Name: k.Name(stats))).Where(x => x.Name is not null).Select(x => (x.k, x.Name!));

    /// <summary>What the player chose for a Reaction; null: the engine judges.</summary>
    public static int? Setting(CharacterSheet sheet, string id) => sheet.Reactions?.TryGetValue(id, out int value) == true ? value : null;

    /// <summary>
    /// Whether the player's setting allows a Reaction now. <paramref name="measure"/>: what its threshold compares (the damage, the spell's
    /// level); Hit Points are given by <paramref name="hitPoints"/> out of <paramref name="maximum"/>.
    /// </summary>
    public static bool Allows(CharacterSheet sheet, string id, int measure, int hitPoints, int maximum) => Setting(sheet, id) switch
    {
        null or Always or Ask => true,
        Never => false,
        { } from => All.First(k => k.Id == id).Threshold switch
        {
            ReactionThreshold.HitPoints => hitPoints * 100 <= from * maximum,
            ReactionThreshold.None => true,
            _ => measure >= from,
        },
    };

    /// <summary>"never", "always", "from 10 damage", "from level 3", "at 50% HP or less", "automatic".</summary>
    public static LocalizedText Describe(ReactionKind kind, int? setting) => setting switch
    {
        null => new("automatique", "automatic"),
        Never => new("jamais", "never"),
        Always => new("toujours", "always"),
        Ask => new("me demander", "ask me"),
        { } n => kind.Threshold switch
        {
            ReactionThreshold.Damage => new($"dès {n} dégâts", $"from {n} damage"),
            ReactionThreshold.SpellLevel => new($"dès le niveau {n}", $"from level {n}"),
            _ => new($"à {n} % des PV ou moins", $"at {n}% HP or less"),
        },
    };

    /// <summary>The word of a setting in a command.</summary>
    private static string Word(int? setting) => setting switch { null => "auto", Never => "never", Always => "always", Ask => "ask", { } n => n.ToString(CultureInfo.InvariantCulture) };

    /// <summary>
    /// "[member] &lt;reaction&gt; &lt;setting&gt;": the member named first (empty: the player character), then the Reaction by its id or its name in
    /// either language, then auto, never, always, ask or a threshold.
    /// </summary>
    public static (string Member, ReactionKind Kind, int? Setting) Parse(IReadOnlyList<string> words)
    {
        if (words.Count >= 2)
            for (int start = 0; start < words.Count - 1; start++)
            {
                var key = RulesText.Normalize(string.Join(' ', words.Skip(start).Take(words.Count - 1 - start)));
                if (All.FirstOrDefault(k => RulesText.Normalize(k.Id) == key || Names[k.Id].Contains(key)) is not { } kind)
                    continue;
                var word = RulesText.Normalize(words[^1]);
                int? setting = word switch
                {
                    "auto" or "automatique" or "automatic" => null,
                    "never" or "jamais" or "non" or "off" => Never,
                    "ask" or "demander" or "?" => Ask,
                    "always" or "toujours" or "oui" or "on" => Always,
                    _ when kind.Threshold != ReactionThreshold.None && int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n is > 0 and <= 999 => n,
                    _ => throw Usage(),
                };
                return (string.Join(' ', words.Take(start)), kind, setting);
            }
        throw Usage();
    }

    /// <summary>What each may also be called: its name in both languages, normalized.</summary>
    private static readonly Dictionary<string, string[]> Names = new Dictionary<string, (string Fr, string En)>
    {
        [OpportunityAttack] = ("attaque d’Opportunité", "opportunity attack"), [Shield] = ("Bouclier", "Shield"), [Counterspell] = ("Contresort", "Counterspell"),
        [HellishRebuke] = ("Représailles infernales", "Hellish Rebuke"), [UncannyDodge] = ("Esquive instinctive", "Uncanny Dodge"),
        [DeflectAttacks] = ("Déviation d’assaut", "Deflect Attacks"), [MissileSnaring] = ("Gants piégeurs de projectiles", "Gloves of Missile Snaring"),
        [CuttingWords] = ("Mots cinglants", "Cutting Words"), [Countercharm] = ("Contre-charme", "Countercharm"), [Retaliation] = ("Représailles", "Retaliation"),
        [StonesEndurance] = ("Endurance de la pierre", "Stone’s Endurance"), [StormsThunder] = ("Tonnerre des cieux", "Storm’s Thunder"),
        [HuntersDefense] = ("Défense de chasseur supérieure", "Superior Hunter’s Defense"),
    }.ToDictionary(x => x.Key, x => new[] { RulesText.Normalize(x.Value.Fr), RulesText.Normalize(x.Value.En) });

    private static LocalizedException Usage() => new(
        $"réaction [membre] <réaction> <auto|jamais|toujours|demander|seuil> (ex. réaction bouclier 50). Réactions : {string.Join(", ", All.Select(k => k.Id))}.",
        $"reaction [member] <reaction> <auto|never|always|ask|threshold> (e.g. reaction shield 50). Reactions: {string.Join(", ", All.Select(k => k.Id))}.");

    /// <summary>The sheet with this setting; refuses a Reaction the character does not have.</summary>
    public static (CharacterSheet Sheet, LocalizedText Note) Set(CharacterSheet sheet, CharacterStats stats, ReactionKind kind, int? setting)
    {
        var name = kind.Name(stats) ?? throw new LocalizedException($"{sheet.Name} n’a pas cette Réaction : {Names[kind.Id][0]}.", $"{sheet.Name} does not have this Reaction: {kind.Id}.");
        var reactions = new SortedDictionary<string, int>((sheet.Reactions ?? new Dictionary<string, int>()).ToDictionary(), StringComparer.Ordinal);
        if (setting is { } value)
            reactions[kind.Id] = value;
        else
            reactions.Remove(kind.Id);
        return (sheet with { Reactions = reactions.Count == 0 ? null : reactions },
            LocalizedText.Create(l => l.Pick($"{sheet.Name} — {name[l]} (Réaction) : {Describe(kind, setting)[l]}.", $"{sheet.Name} — {name[l]} (Reaction): {Describe(kind, setting)[l]}.")));
    }

    /// <summary>The section of the sheet: each Reaction, how it is taken, and the other choices.</summary>
    /// <param name="member">The name a command starts with; empty for the player character.</param>
    public static Rpg.Game.Rules.SheetSection Section(CharacterSheet sheet, CharacterStats stats, string member) => new(new("Réactions en combat", "Reactions in fights"),
        [.. Of(stats).Select(reaction =>
        {
            var (kind, name) = reaction;
            int? now = Setting(sheet, kind.Id);
            var choices = new int?[] { null, Ask, Never }.Concat(kind.Steps.Select(n => (int?)n)).Where(c => c != now);
            return new Rpg.Game.Rules.SheetEntry(name, Describe(kind, now), kind.Threshold switch
            {
                ReactionThreshold.Damage => new("Une seule Réaction par round : la garder pour les coups qui comptent", "One Reaction per round: keep it for the blows that matter"),
                ReactionThreshold.SpellLevel => new("Une Réaction et un emplacement de sort : les garder pour les sorts qui comptent", "A Reaction and a spell slot: keep them for the spells that matter"),
                ReactionThreshold.HitPoints => new("Prise quand elle fait échouer une attaque ; la garder pour le moment où vous êtes blessé", "Taken when it makes an attack miss; keep it for when you are hurt"),
                _ => new("Prise dès que l’occasion se présente, ou jamais", "Taken as soon as the occasion comes, or never"),
            })
            {
                Commands = [.. choices.Select(c => new Rpg.Game.Rules.SheetCommand(Describe(kind, c), $"reaction {member}{(member.Length > 0 ? " " : "")}{kind.Id} {Word(c)}") { NamesMember = member.Length > 0 })],
            };
        })]);
}
