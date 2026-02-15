using System;

namespace StoryMaker.Players;

public abstract class Player
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Background { get; set; } = "";
}