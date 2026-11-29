using Rpg.Cli.Abstractions;
using Rpg.Localization;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Cli.Commands;

public static class ContentCommands
{
    public const string Kinds = "species, backgrounds, classes, feats, weapons, armor, gear, magic-items, languages, monsters, rules";

    public static int List(CliContext context)
    {
        var (cli, language) = (context.Args, context.Language);
        var catalog = Srd521System.Instance.Catalog;
        string S(LocalizedText text) => text[language];
        string T(string french, string english) => language.Pick(french, english);

        var kind = cli.Positional.ElementAtOrDefault(1)
            ?? throw new LocalizedException($"Type de contenu manquant : {Kinds}.", $"Missing content type: {Kinds}.");
        IEnumerable<string> lines = kind.ToLowerInvariant() switch
        {
            "species" => catalog.Species.Values.Select(s =>
                $"{s.Id,-10} {S(s.Name),-10} {string.Join("/", s.Sizes.Select(z => S(RulesText.Name(z))))}, {RulesText.Distance(s.Speed, language)} — {string.Join(", ", s.Traits.Select(t => S(t.Name)))}"),
            "backgrounds" => catalog.Backgrounds.Values.Select(b =>
                $"{b.Id,-10} {S(b.Name),-10} {string.Join(" ", b.Abilities.Select(a => S(RulesText.Abbreviation(a))))} — {T("don", "feat")} {S(catalog.Feats[b.FeatId].Name)}"),
            "classes" => catalog.Classes.Values.Select(c =>
                $"{c.Id,-10} {S(c.Name),-10} d{c.HitDie}, {string.Join(T(" ou ", " or "), c.PrimaryAbilities.Select(a => S(RulesText.Name(a))))}"),
            "feats" => catalog.Feats.Values.Select(f => $"{f.Id,-38} {S(f.Name)} ({f.Category}) — {S(f.Description)}"),
            "weapons" => catalog.ItemsOf<WeaponDefinition>().Select(w =>
                $"{w.Id,-20} {S(w.Name),-30} {w.Damage} {S(RulesText.Name(w.DamageType)),-12} {S(RulesText.Name(w.Category)),-16} {w.Price.Format(language),-7} "
                + string.Join(", ", w.Properties.Select(p => S(RulesText.Name(p))))
                + (w.Mastery is { } m ? $" — {T("botte", "mastery")} {S(RulesText.Name(m))}" : "")),
            "armor" => catalog.ItemsOf<ArmorDefinition>().Select(a =>
                $"{a.Id,-22} {S(a.Name),-24} {T("CA", "AC")} {a.ArmorClass}"
                + (a.AddDexterity ? a.MaxDexterityBonus is { } cap ? $" + Dex (max {cap})" : " + Dex" : "")
                + $"  {a.Price.Format(language)}"
                + (a.StrengthRequirement is { } s ? $"  {S(RulesText.Abbreviation(Abilities.Ability.Strength))} {s}" : "")
                + (a.StealthDisadvantage ? T("  Discrétion : Désavantage", "  Stealth: Disadvantage") : "")),
            "gear" => catalog.Items.Values.Where(i => i is GearDefinition or ToolDefinition or PackDefinition).Select(i =>
                $"{i.Id,-24} {S(i.Name),-38} {i.Price.Format(language),-8} {RulesText.Weight(i.Weight, language)}"),
            // The magic items of "Magic Items A–Z", the per-spell Spell Scrolls aside (see `rpg content gear` for the mundane ones).
            "magic-items" => catalog.Items.Values.Where(i => i.Rarity is not null && i.Use is not ScrollItemUse)
                .OrderBy(i => (int)i.Rarity!.Value).ThenBy(i => i.Id, StringComparer.Ordinal).Select(i =>
                $"{i.Id,-40} {S(i.Name),-44} {S(RulesText.Name(i.Rarity!.Value)),-14} {i.Price.Format(language),-12}"
                + (i.Attunement ? T("harmonisation", "attunement") : "")),
            "languages" => catalog.Languages.Values.Select(l => $"{l.Id,-22} {S(l.Name)}{(l.Rare ? T(" (rare)", " (rare)") : "")}"),
            // The SRD's "Rules Glossary": the term, its family and the first sentence of its definition.
            "rules" => catalog.Rules.Values.OrderBy(r => r.Id, StringComparer.Ordinal).Select(r =>
                $"{r.Id,-28} {S(r.Name),-36} {(r.Tag is { } tag ? tag.ToString() : ""),-14} {Sentence(S(r.Description))}"),
            "monsters" => catalog.Monsters.Values.OrderBy(m => ChallengeRatings.ExperienceFor(m.ChallengeRating)).ThenBy(m => m.Id).Select(m =>
                $"{m.Id,-16} {S(m.Name),-20} {T("FP", "CR")} {m.ChallengeRating,-4} {m.Experience,4} {T("PX", "XP")}  {T("CA", "AC")} {m.ArmorClass,-2} {T("PV", "HP")} {m.HitPoints,-3} "
                + $"{RulesText.Distance(m.Speed, language),-6} — {string.Join(", ", m.Attacks.Select(a => $"{S(a.Name)} {RulesText.Signed(a.Bonus)} {a.Damage}{(a.ExtraDamage is { } x ? "+" + x : "")}"))}"),
            _ => throw new LocalizedException($"Type de contenu inconnu : {kind}. Valeurs possibles : {Kinds}.", $"Unknown content type: {kind}. Possible values: {Kinds}."),
        };
        foreach (var line in lines)
            Console.WriteLine(line);
        return 0;
    }

    /// <summary>The first sentence of a definition, cut to a line.</summary>
    private static string Sentence(string text)
    {
        var cut = text.IndexOf(". ", StringComparison.Ordinal);
        var first = cut > 0 ? text[..(cut + 1)] : text;
        return first.Length <= 110 ? first : first[..107].TrimEnd() + "…";
    }
}
