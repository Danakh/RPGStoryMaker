using System;
using System.Threading.Tasks;

namespace StoryMaker.Players;

public abstract class Player
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Background { get; set; } = "";

    public abstract Task<string> RequestAction(string description);
}