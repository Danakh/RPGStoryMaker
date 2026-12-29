using Rpg.AI;
using Rpg.Contracts;
using Rpg.Game;
using Rpg.Game.Images;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Hosting;

/// <summary>
/// The portraits of the named characters, for one player and one rule system. In a game: the one drawn in it, else the one of the
/// character as their adventure, campaign or world writes them. In the content: the one the player had drawn or chose, else the one
/// shipped with the system. A creature's picture never stands for an NPC: it would tell what they hide.
/// </summary>
internal sealed class NpcPortraits(PortraitStore store, ShippedPictures shipped)
{
    // Read once per request: who has a portrait is asked for many people at a time, without reading the pictures.
    private readonly Lazy<IReadOnlySet<string>> _ids = new(store.Ids);

    public static PortraitDto? View(PortraitStore.Saved? saved) => saved is null ? null : new PortraitDto(saved.MediaType, saved.Data, saved.Prompt);

    private static PortraitDto? View(ShippedPicture? picture) => picture is null ? null : new PortraitDto("image/webp", "", picture.Prompt) { Address = picture.Address };

    public bool Has(WrittenIn person) => _ids.Value.Contains(PortraitStore.Written(person)) || shipped.Person(person.Content, person.Npc) is not null;

    public PortraitDto? Of(WrittenIn person) => View(store.Read(PortraitStore.Written(person))) ?? View(shipped.Person(person.Content, person.Npc));

    public bool Has(GameSession session, Npc npc) => _ids.Value.Contains(PortraitStore.GameNpc(session.Id, npc.Id)) || WrittenPeople.Origins(session, npc).Any(Has);

    public PortraitDto? Of(GameSession session, Npc npc) =>
        View(store.Read(PortraitStore.GameNpc(session.Id, npc.Id))) ?? WrittenPeople.Origins(session, npc).Select(Of).FirstOrDefault(p => p is not null);

    /// <summary>Where the library finds a character's portrait; null: they have none.</summary>
    public PortraitRefDto? Where(ContentKind kind, string content, string npc) =>
        _ids.Value.Contains(PortraitStore.Written(new(kind, content, npc))) ? new(null, kind.ToString().ToLowerInvariant(), content)
        : shipped.Person(content, npc) is { } picture ? new(picture.Address)
        : null;

    /// <summary>A portrait sent by the interface (drawn during a creation, a file of the player), checked.</summary>
    public static PortraitStore.Saved Checked(PortraitDto portrait)
    {
        if (portrait.Data.Length > GameHost.MaxPortraitLength)
            throw new LocalizedException("Portrait trop lourd.", "Portrait too large.");
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(portrait.Data);
        }
        catch (FormatException)
        {
            bytes = [];
        }
        if (bytes.Length == 0)
            throw new LocalizedException("Portrait illisible.", "Unreadable portrait.");
        return new PortraitStore.Saved(ImageProviders.MediaType(bytes), portrait.Data, portrait.Prompt is { Length: > 2000 } p ? p[..2000] : portrait.Prompt, DateTimeOffset.UtcNow);
    }
}
