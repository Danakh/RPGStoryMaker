using Rpg.AI;
using Rpg.Contracts;
using Rpg.Game;
using Rpg.Game.Rules;
using Rpg.Hosting;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Game;
using Rpg.Tactics;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>A game with the tactical combat option: the GM starts a fight, it is played on a map.</summary>
public class TacticalGameTests
{
    private sealed class AmbushGm : ILlmProvider
    {
        private int _calls;

        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default) => Task.FromResult(new LlmResponse(_calls++ == 0
            ? """{ "narration": "Goblins spring out.", "actions": [ { "type": "start_combat", "monster": "Goblin Warrior", "count": 2, "distance": "near" } ] }"""
            : """{ "narration": "The dust settles.", "actions": [] }""", "stop", null));

        public IAsyncEnumerable<string> StreamAsync(LlmRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    private static async Task<GameEngine> Ambush(bool tactical, ulong seed, CharacterSheet? hero = null)
    {
        var rules = Srd521GameRules.Instance;
        var session = GameSession.Create("ambush", "Ambush", rules, rules.CreateCharacter(hero ?? Combat.FightTests.Thorin()), Language.English, seed);
        session.Options.TacticalCombat = tactical;
        var engine = new GameEngine(session, rules, new AmbushGm(), options: new GameEngineOptions { NarrateEncounterHighlights = false });
        await engine.PlayAsync("I walk on.");
        return engine;
    }

    [Fact]
    public async Task TheOption_PutsTheFightOnAMap_AndLeavesTheOthersOnZones()
    {
        Assert.Null((await Ambush(false, 1)).Encounter!.View.Map);

        var engine = await Ambush(true, 1);
        var map = engine.Encounter!.View.Map!;
        Assert.Equal(3, map.Tokens.Count);
        Assert.NotEmpty(map.Moves);
        var move = map.Moves.First(m => m.Warnings.Count == 0);
        await engine.ActAsync(move.Command);
        Assert.Equal(move.Cell, engine.Encounter!.View.Map!.Tokens.Single(t => t.IsPlayer).Cell);

        // Saved and read again in the middle of the fight, then turned back to zones for the next ones: this one stays on its map.
        engine.Session.Options.TacticalCombat = false;
        var restored = new GameEngine(GameRepository.Deserialize(GameRepository.Serialize(engine.Session)), engine.Rules, new AmbushGm());
        Assert.Equal(map.Rows, restored.Encounter!.View.Map!.Rows);
        Assert.Equal(move.Cell, restored.Encounter.View.Map!.Tokens.Single(t => t.IsPlayer).Cell);
    }

    [Fact]
    public async Task TheAutomaticPlayer_FinishesAFightOnAMap()
    {
        for (ulong seed = 1; seed <= 12; seed++)
        {
            var engine = await Ambush(true, seed);
            int commands = 0;
            while (engine.Encounter is { AutoCommand: { } auto })
            {
                Assert.True(++commands < 100, $"seed {seed}: endless fight");
                int before = engine.Session.Log.Count;
                await engine.ActAsync(auto);
                Assert.True(engine.Session.Log.Count > before, $"seed {seed}: the turn changed nothing");
            }
        }
    }

    [Fact]
    public async Task EveryButton_IsACommandTheFightAccepts()
    {
        for (ulong seed = 1; seed <= 6; seed++)
        {
            var engine = await Ambush(true, seed);
            for (int turn = 0; turn < 12 && engine.Encounter is { } encounter; turn++)
            {
                var view = encounter.View;
                var dto = GameHost.Encounter(encounter, Language.French, engine.Rules);
                Assert.Equal(view.Map!.Tokens.Count, dto.Map!.Tokens.Count);
                Assert.All(view.Commands.Where(g => g.Token is not null), g => Assert.Contains(view.Map.Tokens, t => t.Id == g.Token));
                var commands = view.Commands.SelectMany(g => g.Commands).Select(c => c.Command).ToList();
                var command = commands.FirstOrDefault(c => c.StartsWith("attack", StringComparison.Ordinal))
                    ?? commands.FirstOrDefault(c => c.StartsWith("approach", StringComparison.Ordinal)) ?? "end";
                await engine.ActAsync(command);
            }
        }
    }

    /// <summary>The interface draws from the button what the engine then does: any square it offers is accepted.</summary>
    [Theory]
    [InlineData("wizard", 9)]
    [InlineData("sorcerer", 5)]
    public async Task AnAreaButton_IsAimedAtAnySquareTheInterfaceOffers(string heroClass, int level)
    {
        var hero = Builds.AtLevel(Pregenerated.OfClass(heroClass)!, level, ContentLoader.LoadSrd());
        int aimed = 0;
        for (ulong seed = 1; seed <= 6; seed++)
        {
            var saved = GameRepository.Serialize((await Ambush(true, seed, hero)).Session);
            GameEngine Again() => new(GameRepository.Deserialize(saved), Srd521GameRules.Instance, new AmbushGm());
            if (Again().Encounter is not { } encounter)
                continue;
            var view = GameHost.Encounter(encounter, Language.English, Srd521GameRules.Instance);
            var map = new TacticalMap { Theme = "", Rows = view.Map!.Rows, Start = default };
            foreach (var command in view.Commands.SelectMany(g => g.Commands).Where(c => c.Area is not null))
            {
                var area = command.Area!;
                var shape = new GridArea(Enum.Parse<AreaShape>(area.Shape, ignoreCase: true), area.Size, area.Width, area.FromSelf);
                var squares = GridAims.Squares(map, shape, new(new(area.X, area.Y), area.Side), area.Range);
                Assert.NotEmpty(squares);
                foreach (var square in new[] { squares[0], squares[squares.Count / 2], squares[^1] })
                {
                    await Again().ActAsync($"{command.Command} {square}");
                    aimed++;
                }
            }
        }
        Assert.True(aimed > 20, $"{aimed} areas aimed");
    }

    [Theory]
    [InlineData("forest", MapThemes.Forest)]
    [InlineData("swamp", MapThemes.Marsh)]
    [InlineData("urban", MapThemes.Street)]
    [InlineData(null, MapThemes.Clearing)]
    public void TheMap_IsThatOfThePlace(string? terrain, string theme) =>
        Assert.Equal(theme, BattleMaps.ThemeOf(new("here", Rpg.Game.World.LightLevel.Bright, Terrain: terrain), new Rpg.Core.Dice.SeededRandomSource(1)));

    [Fact]
    public void ABuilding_IsARoomOrACorridor_WhateverTheTownAround() =>
        Assert.Contains(BattleMaps.ThemeOf(new("inn", Rpg.Game.World.LightLevel.Bright, Terrain: "urban", Kind: Rpg.Game.Settings.LocationKind.Building), new Rpg.Core.Dice.SeededRandomSource(1)),
            new[] { MapThemes.Room, MapThemes.Corridor });
}
