using System.Runtime.CompilerServices;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Game;
using Rpg.Game.Images;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Hosting;

// Portraits: the hero's (while creating the character, then in each game) and the NPCs', drawn by the image model from a
// prompt the author model writes. Kept in the player's picture store (IPlayerSpace.Images), never in the saves.
public sealed partial class GameHost
{
    /// <summary>The largest portrait accepted from the interface (base64 characters, about 6 MB of picture).</summary>
    public const int MaxPortraitLength = 8_000_000;

    private PortraitStore PortraitsOf(string systemId) => new(space.Images(Rules(systemId).SystemId));

    /// <summary>An image model is set up: portraits can be drawn.</summary>
    public bool CanDrawPortraits => images?.Current is not null;

    private ImageModelChoice ImageModel() => images?.Current ?? throw new LocalizedException(
        "Aucun modèle d’image n’est branché : ajoutez-en un dans la page LLM (AUTOMATIC1111, Forge, stable-diffusion.cpp…).",
        "No image model is plugged in: add one on the LLM page (AUTOMATIC1111, Forge, stable-diffusion.cpp…).");

    private async Task<PortraitDto> DrawAsync(PortraitSubject subject, CancellationToken ct)
    {
        var model = ImageModel();
        var portrait = await Portraits.DrawAsync(subject, models.For(ModelRole.Author), model.Provider, model.Style, model.Width, model.Height, ct);
        return new PortraitDto(portrait.Image.MediaType, Convert.ToBase64String(portrait.Image.Bytes), portrait.Prompt);
    }

    private static PortraitDto? View(PortraitStore.Saved? saved) => NpcPortraits.View(saved);

    private static PortraitStore.Saved Checked(PortraitDto portrait) => NpcPortraits.Checked(portrait);

    private NpcPortraits NpcPortraitsOf(string systemId) => new(PortraitsOf(systemId), Rules(systemId).Pictures);

    // ---- Characters ----

    /// <summary>
    /// Draws the portrait of a character being created, from the answers given so far (its name and what the sheet says of it):
    /// nothing is kept until the character is created with it.
    /// </summary>
    public async Task<PortraitDto> DrawCreationPortraitAsync(string systemId, CreationPortraitRequest request, Language l, CancellationToken ct)
    {
        ImageModel();
        var step = Creator(systemId).Next(request.Answers);
        var name = request.Answers.FirstOrDefault()?.FirstOrDefault() is { Length: > 0 } first ? first.Trim() : "";
        var description = step.Preview?.Subtitle[l] is { Length: > 0 } subtitle ? subtitle : name;
        if (string.IsNullOrWhiteSpace(description) && Portraits.Clean(request.Appearance) is null)
            throw new LocalizedException("Avancez un peu dans la création, ou décrivez son apparence.", "Go a little further in the creation, or describe their appearance.");
        return await DrawAsync(new PortraitSubject(name, description, Portraits.Clean(request.Appearance)), ct);
    }

    /// <summary>Creates a character, with the portrait drawn during the creation when there is one.</summary>
    public CharacterSummaryDto CreateCharacter(string systemId, IReadOnlyList<IReadOnlyList<string>> answers, Language l, PortraitDto? portrait)
    {
        var saved = portrait is null ? null : Checked(portrait);
        var created = CreateCharacter(systemId, answers, l);
        if (saved is not null)
            PortraitsOf(systemId).Write(PortraitStore.Character(created.Id), saved);
        return created;
    }

    /// <summary>The portrait of a character: the player's, else the one shipped with a pregenerated character; null: none.</summary>
    public PortraitDto? CharacterPortrait(string systemId, string characterId) => View(CharacterPortraitOf(systemId, characterId));

    private PortraitStore.Saved? CharacterPortraitOf(string systemId, string characterId) =>
        PortraitsOf(systemId).Read(PortraitStore.Character(characterId))
        ?? (Rules(systemId).Characters(Store(systemId)).ShippedPortrait(characterId) is { } shipped
            ? new PortraitStore.Saved(shipped.MediaType, Convert.ToBase64String(shipped.Bytes), null, DateTimeOffset.UtcNow)
            : null);

    /// <summary>A new game gets the portraits of its hero and of the companions taken along (<see cref="CharacterPortraitOf"/>).</summary>
    private void CopyPortraits(string systemId, NewGameRequest request, GameSession session)
    {
        var store = PortraitsOf(systemId);
        if (CharacterPortraitOf(systemId, request.CharacterId) is { } hero)
            store.Write(PortraitStore.GameHero(session.Id), hero);
        foreach (var (companion, member) in (request.Companions ?? []).Zip(session.Companions))
            if (member.NpcId is { } npc && CharacterPortraitOf(systemId, companion.CharacterId) is { } portrait)
                store.Write(PortraitStore.GameNpc(session.Id, npc), portrait);
    }

    /// <summary>Draws the portrait of a character of the player again, and keeps it.</summary>
    public async Task<PortraitDto> DrawCharacterPortraitAsync(string systemId, string characterId, PortraitRequest request, Language l, CancellationToken ct)
    {
        ImageModel();
        var character = Rules(systemId).Characters(Store(systemId)).Load(characterId);
        var portrait = await DrawAsync(new PortraitSubject(character.Name, character.Portrait[l], Portraits.Clean(request.Appearance)), ct);
        PortraitsOf(systemId).Write(PortraitStore.Character(characterId), Checked(portrait));
        return portrait;
    }

    // ---- Games ----

    /// <summary>The portraits a game has.</summary>
    public Task<GamePortraitsDto> GamePortraitsAsync(string systemId, string id) =>
        ReadGameAsync(systemId, id, (engine, _) =>
        {
            var store = PortraitsOf(systemId);
            bool hero = store.Read(PortraitStore.GameHero(engine.Session.Id)) is not null;
            // Those the player knows of only: a name would tell who is still to come.
            var portraits = NpcPortraitsOf(systemId);
            var people = engine.Session.World.Npcs.Where(n => n.InGlossary && portraits.Has(engine.Session, n)).ToList();
            IReadOnlyList<string> npcs = [.. people.Select(n => n.Id).Order(StringComparer.Ordinal)];
            return new GamePortraitsDto(hero, npcs, CanDrawPortraits,
            [
                .. hero ? [new PortraitOwnerDto(engine.Character.Name, null)] : Array.Empty<PortraitOwnerDto>(),
                .. people.Select(n => new PortraitOwnerDto(n.Name, n.Id)),
            ]);
        });

    /// <summary>The hero's portrait in a game (<paramref name="npc"/> null) or an NPC's; null: none.</summary>
    public Task<PortraitDto?> GamePortraitAsync(string systemId, string id, string? npc) =>
        ReadGameAsync(systemId, id, (engine, _) => npc is null ? View(PortraitsOf(systemId).Read(PortraitStore.GameHero(engine.Session.Id)))
            : engine.Session.World.Npcs.FirstOrDefault(n => n.Id == npc && n.InGlossary) is { } known ? NpcPortraitsOf(systemId).Of(engine.Session, known)
            : null);

    /// <summary>
    /// Draws the hero's portrait in a game or an NPC's the player knows of, and keeps it. The game is read, not locked: a turn
    /// may go on meanwhile (the image model waits for its model calls to end when they share the graphics card).
    /// </summary>
    public async Task<PortraitDto> DrawGamePortraitAsync(string systemId, string id, PortraitRequest request, CancellationToken ct)
    {
        ImageModel();
        var appearance = Portraits.Clean(request.Appearance);
        var (gameId, subject) = await ReadGameAsync(systemId, id, (engine, _) => (engine.Session.Id, request.Npc is null
            ? Portraits.Hero(engine, appearance)
            : Portraits.Npc(engine, request.Npc, appearance) ?? throw new LocalizedException($"PNJ inconnu : {request.Npc}.", $"Unknown NPC: {request.Npc}.")));
        var portrait = await DrawAsync(subject, ct);
        PortraitsOf(systemId).Write(request.Npc is null ? PortraitStore.GameHero(gameId) : PortraitStore.GameNpc(gameId, request.Npc), Checked(portrait));
        return portrait;
    }

    // ---- Worlds, campaigns, adventures ----

    /// <summary>The characters a content writes, and who has a portrait.</summary>
    public ContentPortraitsDto ContentPortraits(string systemId, string kind, string id, Language l)
    {
        var (library, contentKind) = (Library(systemId), Kind(kind));
        var portraits = NpcPortraitsOf(systemId);
        return new ContentPortraitsDto(library.IsPlayerContent(contentKind, id), CanDrawPortraits,
            [.. WrittenPeople.Of(library, contentKind, id, l).Select(p => new ContentPersonDto(p.Id, p.Subject.Name, p.Subject.Description, portraits.Has(new WrittenIn(contentKind, id, p.Id))))]);
    }

    /// <summary>The portrait of a character of a content; null: none.</summary>
    public PortraitDto? ContentPortrait(string systemId, string kind, string id, string npc) => NpcPortraitsOf(systemId).Of(new WrittenIn(Kind(kind), id, npc));

    /// <summary>Someone the player's own content writes: the only portraits that can be changed.</summary>
    private (WrittenIn Where, WrittenPerson Person) OwnPerson(string systemId, string kind, string id, string npc, Language l)
    {
        var contentKind = Kind(kind);
        return (new WrittenIn(contentKind, id, npc), OwnPeople(systemId, contentKind, id, l).FirstOrDefault(p => p.Id == npc)
            ?? throw new LocalizedException($"PNJ inconnu : {npc}.", $"Unknown NPC: {npc}."));
    }

    private IReadOnlyList<WrittenPerson> OwnPeople(string systemId, ContentKind kind, string id, Language l)
    {
        var library = Library(systemId);
        if (!library.IsPlayerContent(kind, id))
            throw new LocalizedException($"Aucun contenu à vous avec l’id « {id} ».", $"No content of yours with the id \"{id}\".");
        return WrittenPeople.Of(library, kind, id, l);
    }

    /// <summary>Draws the portrait of a character of the player's content again, and keeps it.</summary>
    public async Task<PortraitDto> DrawContentPortraitAsync(string systemId, string kind, string id, string npc, PortraitRequest request, Language l, CancellationToken ct)
    {
        ImageModel();
        var (where, person) = OwnPerson(systemId, kind, id, npc, l);
        var portrait = await DrawAsync(person.Subject with { Appearance = Portraits.Clean(request.Appearance) }, ct);
        PortraitsOf(systemId).Write(PortraitStore.Written(where), Checked(portrait));
        return portrait;
    }

    /// <summary>Those of the player's content still without a portrait; refused when there is no image model.</summary>
    public IReadOnlyList<WrittenPerson> PeopleToDraw(string systemId, string kind, string id, Language l)
    {
        ImageModel();
        var contentKind = Kind(kind);
        var portraits = NpcPortraitsOf(systemId);
        return [.. OwnPeople(systemId, contentKind, id, l).Where(p => !portraits.Has(new WrittenIn(contentKind, id, p.Id)))];
    }

    /// <summary>Draws <paramref name="people"/> one after the other (<see cref="Portraits.DrawAllAsync"/>), each kept as soon as drawn.</summary>
    public async IAsyncEnumerable<ContentPortraitLineDto> StreamContentPortraitsAsync(string systemId, string kind, string id, IReadOnlyList<WrittenPerson> people,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var model = ImageModel();
        var (contentKind, store) = (Kind(kind), PortraitsOf(systemId));
        int drawn = 0;
        await foreach (var portrait in Portraits.DrawAllAsync([.. people.Select(p => p.Subject)], models.For(ModelRole.Author), model.Provider, model.Style, model.Width, model.Height, ct))
        {
            var npc = people[drawn++].Id;
            store.Write(PortraitStore.Written(new WrittenIn(contentKind, id, npc)), portrait.Image, portrait.Prompt);
            yield return new ContentPortraitLineDto(npc, new PortraitDto(portrait.Image.MediaType, Convert.ToBase64String(portrait.Image.Bytes), portrait.Prompt));
        }
    }

    /// <summary>Keeps a picture of the player as the portrait of a character of their content.</summary>
    public PortraitDto SetContentPortrait(string systemId, string kind, string id, string npc, PortraitDto portrait, Language l)
    {
        var (where, _) = OwnPerson(systemId, kind, id, npc, l);
        var saved = Checked(portrait);
        if (!ImageProviders.IsPicture(Convert.FromBase64String(saved.Data)))
            throw new LocalizedException("Ce fichier n’est pas une image PNG, JPEG ou WebP.", "This file is not a PNG, JPEG or WebP picture.");
        PortraitsOf(systemId).Write(PortraitStore.Written(where), saved);
        return View(saved)!;
    }

    public void DeleteContentPortrait(string systemId, string kind, string id, string npc) =>
        PortraitsOf(systemId).Delete(PortraitStore.Written(new WrittenIn(Kind(kind), id, npc)));
}
