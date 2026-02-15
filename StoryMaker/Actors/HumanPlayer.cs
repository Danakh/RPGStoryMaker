using System;
using System.Threading.Tasks;

namespace StoryMaker.Players;

public class HumanPlayer : Player
{
    public HumanPlayer(string name, string description, string background)
    {
        Name = name;
        Description = description;
        Background = background;
    }

    public override Task<string> RequestAction(string description)
    {
        // Human input needs to be handled via UI, placeholder for now
        throw new NotImplementedException("Human player action input not yet implemented.");
    }
}