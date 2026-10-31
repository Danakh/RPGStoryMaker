using Rpg.Content;
using Rpg.Rules.Definitions;
using Rpg.Rules.Text;

namespace Rpg.Cli.Commands;

public static class ContentCommands
{
    public const string Kinds = "species, backgrounds, classes, feats, weapons, armor, gear, languages";

    public static int List(CliArgs cli)
    {
        var catalog = ContentLoader.LoadSrd();
        var kind = cli.Positional.ElementAtOrDefault(1) ?? throw new ArgumentException($"Type de contenu manquant : {Kinds}.");
        IEnumerable<string> lines = kind.ToLowerInvariant() switch
        {
            "species" => catalog.Species.Values.Select(s =>
                $"{s.Id,-12} {s.Name,-12} {string.Join("/", s.Sizes.Select(RulesText.Name))}, {RulesText.Distance(s.Speed)} — {string.Join(", ", s.Traits.Select(t => t.Name))}"),
            "backgrounds" => catalog.Backgrounds.Values.Select(b =>
                $"{b.Id,-12} {b.Name,-12} {string.Join(" ", b.Abilities.Select(RulesText.Abbreviation))}, don : {catalog.Feats[b.FeatId].Name}"),
            "classes" => catalog.Classes.Values.Select(c =>
                $"{c.Id,-12} {c.Name,-12} d{c.HitDie}, {string.Join(" ou ", c.PrimaryAbilities.Select(RulesText.Name))}"),
            "feats" => catalog.Feats.Values.Select(f => $"{f.Id,-38} {f.Name} ({f.Category}) — {f.Description}"),
            "weapons" => catalog.ItemsOf<WeaponDefinition>().Select(w =>
                $"{w.Id,-16} {w.Name,-22} {w.Damage,-4} {RulesText.Name(w.DamageType),-11} {w.Category.ToString().ToLowerInvariant(),-7} {w.Price,-8} {string.Join(", ", w.Properties)}{(w.Mastery is { } m ? $" — botte {m}" : "")}"),
            "armor" => catalog.ItemsOf<ArmorDefinition>().Select(a =>
                $"{a.Id,-22} {a.Name,-22} CA {a.ArmorClass}{(a.AddDexterity ? a.MaxDexterityBonus is { } cap ? $" + DEX (max {cap})" : " + DEX" : ""),-16} {a.Price,-8}{(a.StrengthRequirement is { } s ? $" FOR {s}" : "")}{(a.StealthDisadvantage ? " désavantage Discrétion" : "")}"),
            "gear" => catalog.Items.Values.Where(i => i is GearDefinition or ToolDefinition or PackDefinition).Select(i =>
                $"{i.Id,-24} {i.Name,-32} {i.Price,-8} {RulesText.Weight(i.Weight)}"),
            "languages" => catalog.Languages.Values.Select(l => $"{l.Id,-22} {l.Name}{(l.Rare ? " (rare)" : "")}"),
            _ => throw new ArgumentException($"Type de contenu inconnu : {kind}. Valeurs possibles : {Kinds}."),
        };
        foreach (var line in lines)
            Console.WriteLine(line);
        return 0;
    }
}
