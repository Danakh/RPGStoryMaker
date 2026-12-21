namespace Rpg.Game.Rules;

/// <summary>
/// Names of the actions that mean the same thing in every rule system. The engine's own texts name them (trade, planned checks
/// and fights, rewards): a system that has such an action must give it this name. Its other actions are its own.
/// </summary>
public static class GmActionNames
{
    public const string RequestCheck = "request_check", StartCombat = "start_combat", AwardXp = "award_xp", Rest = "rest",
        GiveItem = "give_item", TakeItem = "take_item", GiveMoney = "give_money", TakeMoney = "take_money";
}
