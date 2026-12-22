using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Game;

/// <summary>The glossary terms the engine's texts may name (<see cref="CompendiumIndex"/>), from the catalog's names.</summary>
/// <remarks>
/// The rules terms the SRD leaves untagged are left out: they are ordinary words ("Dégâts", "Vitesse", "Objet"); the tagged
/// ones (actions, areas of effect, attitudes, conditions, hazards) are exactly what the engine's lines name.
/// </remarks>
public static class Srd521Compendium
{
    public static CompendiumIndex Index(RulesCatalog catalog) => new(
    [
        .. catalog.Rules.Values.Where(r => r.Tag is not null).Select(r => new CompendiumLink(Srd521Glossary.Rules, r.Id, r.Name)),
        .. catalog.Spells.Values.Select(s => new CompendiumLink(Srd521Glossary.Spells, s.Id, s.Name)),
        .. catalog.Monsters.Values.Where(m => !m.Summoned).Select(m => new CompendiumLink(Srd521Glossary.Monsters, m.Id, m.Name)),
        .. catalog.Items.Values.Where(i => i.Use is not ScrollItemUse).Select(i => new CompendiumLink(Srd521Glossary.Items, i.Id, i.Name)),
        .. catalog.Feats.Values.Select(f => new CompendiumLink(Srd521Glossary.Feats, f.Id, f.Name)),
        .. catalog.Species.Values.Select(s => new CompendiumLink(Srd521Glossary.Species, s.Id, s.Name)),
        .. catalog.Backgrounds.Values.Select(b => new CompendiumLink(Srd521Glossary.Backgrounds, b.Id, b.Name)),
        .. catalog.Classes.Values.Select(c => new CompendiumLink(Srd521Glossary.Classes, c.Id, c.Name)),
    ]);
}
