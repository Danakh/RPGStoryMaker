using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using StoryMaker.Players;
using StoryMaker.Localization;

namespace StoryMaker.Games;

public class Coordinator
{
    public World World { get; set; }
    public Narrator Narrator { get; set; }
    public LocalizedStrings Localized { get; set; }

    private int currentIndex = -1;
    private List<string> currentActions = new();
    private string lastDescription = "";

    public Coordinator(World world, Narrator narrator, LocalizedStrings localized)
    {
        World = world;
        Narrator = narrator;
        Localized = localized;
    }

    public async Task<string> DescribeNext()
    {
        currentIndex++;
        if (currentIndex == 0)
        {
            lastDescription = await Narrator.DescribeFirst();
            return lastDescription;
        }
        else if (currentIndex <= Narrator.Players.Count)
        {
            int playerIdx = currentIndex - 1;
            string prompt = lastDescription + (currentActions.Any() ? Localized.CoordinatorPreviousActions + string.Join(", ", currentActions) : "");
            string action = await Narrator.Players[playerIdx].RequestAction(prompt);
            string fullAction = string.Format(Localized.ActionFormat, Narrator.Players[playerIdx].Name, action);
            currentActions.Add(fullAction);
            return fullAction;
        }
        else
        {
            // Narrator's turn
            string actionsSummary = string.Join(Localized.ActionsSeparator, currentActions);
            lastDescription = await Narrator.DescribeNext(actionsSummary);
            currentActions.Clear();
            currentIndex = 0;
            return lastDescription;
        }
    }
}