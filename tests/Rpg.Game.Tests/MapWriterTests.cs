using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>The map of a place as the author model describes it, drawn by the engine.</summary>
public class MapWriterTests
{
    private static string Answer(string parts = "", string party = "b3:c8", string foes = "l3:n8", int width = 16, bool walled = true, string theme = "room") =>
        $$"""{ "theme": "{{theme}}", "width": {{width}}, "height": 12, "walled": {{(walled ? "true" : "false")}}, "parts": [{{parts}}], "party": "{{party}}", "foes": "{{foes}}" }""";

    private static string Part(string name, string ground, string squares, int light = 0) => $$"""{ "name": "{{name}}", "ground": "{{ground}}", "squares": "{{squares}}", "light": {{light}} }""";

    [Fact]
    public void ThePartsAreDrawnInOrder_AndCutAtTheEdge()
    {
        var (map, errors) = MapWriter.Read(Answer(Part("the pool", "water", "g5:i7") + "," + Part("the statue", "obstacle", "h6") + "," + Part("", "wall", "f1:f2, p10:z11") + "," + Part("the fire", "obstacle", "g10:h11", 4)), Language.English);
        Assert.Empty(errors);
        Assert.Equal("################", map!.Rows[0]);
        Assert.Equal("#.....~~~......#", map.Rows[4]);
        Assert.Equal("#.....~o~......#", map.Rows[5]);
        Assert.Equal(["the pool", "the statue", "the fire"], map.Features.Select(f => f.Name.English));
        var light = Assert.Single(map.Lights);
        Assert.Equal((4, 8), (light.Bright, light.Dim));
        Assert.Empty(map.Problems());
        Assert.NotEmpty(map.ToMap().PartyZone);
    }

    [Fact]
    public void WhatCannotBePlayed_IsSaidToTheModel()
    {
        string Error(string answer)
        {
            var (map, errors) = MapWriter.Read(answer, Language.English);
            Assert.Null(map);
            return string.Join("\n", errors);
        }
        Assert.Contains("unreadable JSON", Error("a map"));
        Assert.Contains("\"width\" goes from", Error(Answer(width: 60)));
        Assert.Contains("unknown ground \"lava\"", Error(Answer(Part("the lake", "lava", "g5"))));
        Assert.Contains("is not squares", Error(Answer(Part("the lake", "water", "the middle"))));
        Assert.Contains("off the map", Error(Answer(foes: "z3:z8")));
        Assert.Contains("at least 6 squares", Error(Answer(party: "b3:c4")));
        Assert.Contains("cannot be reached", Error(Answer(Part("", "wall", "h1:h12"))));
        Assert.Contains("unknown theme", Error(Answer(theme: "moon")));
    }
}
