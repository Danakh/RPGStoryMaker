using Rpg.Game.Storage;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>The player's SRD characters, then the <see cref="Pregenerated"/> ones.</summary>
public sealed class CharacterRepository(IDocumentStore store) : SheetRepository<CharacterSheet>(store, CharacterSheetJson.Options)
{
    protected override string IdOf(CharacterSheet sheet) => sheet.Id;
    protected override string NameOf(CharacterSheet sheet) => sheet.Name;
    protected override CharacterSheet WithIdentity(CharacterSheet sheet, string id, string name) => sheet with { Id = id, Name = name };
    protected override IReadOnlyList<CharacterSheet> Shipped => Pregenerated.All;
}
