using Rpg.AI;
using Rpg.Contracts;
using Rpg.Game;
using Rpg.Game.Images;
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

    private static PortraitDto? View(PortraitStore.Saved? saved) => saved is null ? null : new PortraitDto(saved.MediaType, saved.Data, saved.Prompt);

    /// <summary>A portrait sent back by the interface (drawn during the creation), checked.</summary>
    private static PortraitStore.Saved Checked(PortraitDto portrait)
    {
        if (portrait.Data.Length > MaxPortraitLength)
            throw new LocalizedException("Portrait trop lourd.", "Portrait too large.");
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(portrait.Data);
        }
        catch (FormatException)
        {
            throw new LocalizedException("Portrait illisible.", "Unreadable portrait.");
        }
        return new PortraitStore.Saved(ImageProviders.MediaType(bytes), portrait.Data, portrait.Prompt is { Length: > 2000 } p ? p[..2000] : portrait.Prompt, DateTimeOffset.UtcNow);
    }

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
            IReadOnlyList<string> npcs = [.. store.GameNpcs(engine.Session.Id).Order(StringComparer.Ordinal)];
            return new GamePortraitsDto(hero, npcs, CanDrawPortraits,
            [
                .. hero ? [new PortraitOwnerDto(engine.Character.Name, null)] : Array.Empty<PortraitOwnerDto>(),
                .. engine.Session.World.Npcs.Where(n => npcs.Contains(n.Id)).Select(n => new PortraitOwnerDto(n.Name, n.Id)),
            ]);
        });

    /// <summary>The hero's portrait in a game (<paramref name="npc"/> null) or an NPC's; null: none.</summary>
    public Task<PortraitDto?> GamePortraitAsync(string systemId, string id, string? npc) =>
        ReadGameAsync(systemId, id, (engine, _) => View(PortraitsOf(systemId).Read(npc is null
            ? PortraitStore.GameHero(engine.Session.Id)
            : PortraitStore.GameNpc(engine.Session.Id, npc))));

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
}
