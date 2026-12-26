using System.Text.Json;
using Rpg.Contracts;
using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.Practice;
using Rpg.Game.Rules;
using Rpg.Game.Storage;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Hosting;

/// <summary>
/// The practice fight of a player for a rule system (<see cref="PracticeFight"/>): one at a time, kept in the player's space
/// between two commands. Its fighters are copied from the player's characters and games, which it never changes.
/// </summary>
public sealed class PracticeFights(IGameRules rules, IDocumentStore store)
{
    private const string DocumentId = "fight";

    public PracticeSetupDto Setup(Language l) => new(
        [.. PracticeFight.Modes(rules).Select(m => new PracticeModeDto(m.Id, m.Name[l], m.Description[l])),
            new PracticeModeDto("", l.Pick("Combat ordinaire du système", "The system's ordinary fight"),
                l.Pick("Sans carte ni formation : vous commandez le premier personnage, le moteur joue les autres.", "Without a map or a formation: you command the first character, the engine plays the others."))],
        [.. rules.Terrains.Select(t => new ContentReferenceDto(t.Id, t.Name[l]))],
        [.. rules.Creatures.Select(c => new ContentReferenceDto(c, rules.DescribeCreature(c)[l]))],
        PracticeFight.MaxParty, PracticeFight.MaxFoes);

    /// <summary>Who can fight in a game: the living members of the party, then the followers who have a creature.</summary>
    public IReadOnlyList<FighterDto> Fighters(string gameId, Language l)
    {
        var game = Game(gameId);
        return
        [
            .. game.Party.Select(m => (Member: m, Character: rules.LoadCharacter(m.Character))).Where(m => !m.Character.IsDead)
                .Select(m => new FighterDto(m.Member.Id, m.Character.Name, m.Character.Summary[l], m.Member.Id == Party.HeroId ? "hero" : "companion")),
            .. Followers(game).Select(n => new FighterDto(n.Id, n.Name, rules.DescribeCreature(n.Creature!)[l], "follower")),
        ];
    }

    /// <summary>The fight in progress, or ended, from its start; null: none was started.</summary>
    public PracticeFightDto? Current(Language l) =>
        Load() is { } state && PracticeFight.Resume(rules, state) is var fight ? View(fight, state.Lines, l) : null;

    public PracticeFightDto Start(PracticeFightRequest request, Language l)
    {
        var members = new List<PracticeMember>();
        var followers = new List<Npc>();
        var games = new Dictionary<string, GameSession>();
        foreach (var fighter in request.Party ?? [])
        {
            if (fighter.GameId is not { } gameId)
            {
                members.Add(new PracticeMember(fighter.Id, rules.Characters(store).Load(fighter.Id).Save()));
                continue;
            }
            if (!games.TryGetValue(gameId, out var game))
                games[gameId] = game = Game(gameId);
            if (game.Party.FirstOrDefault(m => m.Id == fighter.Id) is { } member)
                members.Add(new PracticeMember(member.Id, member.Character, member.Tactics));
            else
                followers.Add(Followers(game).FirstOrDefault(n => n.Id == fighter.Id)
                    ?? throw new LocalizedException($"Personne de ce nom dans la partie : {fighter.Id}.", $"Nobody by that name in the game: {fighter.Id}."));
        }
        var setup = new PracticeSetup(members, followers, [.. (request.Foes ?? []).Select(f => new AdventureFoe(f.Creature, f.Count))],
            NullIfEmpty(request.Mode), NullIfEmpty(request.Terrain), request.Rested);
        var fight = PracticeFight.Start(rules, setup, l, request.Seed ?? (ulong)Random.Shared.NextInt64());
        Save(fight.State);
        return View(fight, fight.State.Lines, l);
    }

    public PracticeFightDto Act(string command, Language l)
    {
        var fight = PracticeFight.Resume(rules, Load() ?? throw new LocalizedException("Aucun combat en cours.", "No fight in progress."));
        var lines = fight.Act(command);
        Save(fight.State);
        return View(fight, lines, l);
    }

    private PracticeFightDto View(PracticeFight fight, IReadOnlyList<LocalizedText> lines, Language l) => new(
        GameHost.Outputs(lines.Select(line => new GameOutput(GameOutputKind.Encounter, line)), l, rules),
        fight.Encounter is { } encounter ? GameHost.Encounter(encounter, l, rules) : null, fight.IsOver, fight.IsOver ? null : fight.Encounter?.AutoCommand);

    private GameSession Game(string id) => new GameRepository(store).Find(GameHost.CheckId(id));

    private static IEnumerable<Npc> Followers(GameSession game) => game.World.Party.Where(n => !n.Companion && n.Creature is not null);

    private static string? NullIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    private PracticeState? Load() =>
        store.Read(Collections.Practice, DocumentId) is { } json ? JsonSerializer.Deserialize<PracticeState>(json, GameRepository.JsonOptions) : null;

    private void Save(PracticeState state) => store.Write(Collections.Practice, DocumentId, JsonSerializer.Serialize(state, GameRepository.JsonOptions));
}
