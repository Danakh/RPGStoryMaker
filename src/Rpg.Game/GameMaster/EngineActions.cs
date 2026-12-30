namespace Rpg.Game.GameMaster;

/// <summary>
/// The names of the engine's own actions, common to every rule system like <see cref="WorldActions"/> but dependent on the party, the
/// options and the merchants here (their families are in <c>Engine/</c>), and of what the engine logs as applied by itself.
/// </summary>
public static class EngineActions
{
    /// <summary>A member hands items to another member (games with companions only).</summary>
    public const string PassItem = "pass_item";

    /// <summary>An NPC following the hero carries a light source lit, or puts it out (offered when the system has light sources).</summary>
    public const string NpcLight = "npc_light";

    /// <summary>An NPC of the world joins the party as a companion, with a sheet the rule system generates (offered when it can).</summary>
    public const string RecruitCompanion = "recruit_companion";

    /// <summary>A living companion leaves the party and stays in the world as an NPC (offered when the hero has companions).</summary>
    public const string CompanionLeaves = "companion_leaves";

    /// <summary>A faction starts pursuing a goal, with its clock (option <see cref="GameOptions.Threats"/>).</summary>
    public const string CreateThreat = "create_threat";

    /// <summary>The character's reputation with a faction moves a step (option <see cref="GameOptions.Threats"/>).</summary>
    public const string FactionReputation = "faction_reputation";

    /// <summary>A purchase, a sale or a service at the system's prices (offered while a merchant keeping a shop is here).</summary>
    public const string BuyItem = "buy_item", SellItem = "sell_item", BuyService = "buy_service";

    /// <summary>The player haggles over a quest's reward (offered while one may be: <see cref="Engine.QuestFamily"/>).</summary>
    public const string NegotiateReward = "negotiate_reward";

    /// <summary>How a step of a written event came out (offered while one is played, option <see cref="GameOptions.StoryEvents"/>).</summary>
    public const string EventOutcome = "event_outcome";

    // Logged as applied (ActionApplied) without an action of the GM.
    /// <summary>What the content's effects changed in the world (<see cref="Settings.WorldEffect"/>).</summary>
    public const string WorldChange = "world_change";
    /// <summary>A goal of the campaign reached, harder or lost (<see cref="Settings.CampaignGoal"/>), and the campaign's end.</summary>
    public const string CampaignGoal = "campaign_goal";
    /// <summary>Not a GM action: by when the adventure that begins must be done.</summary>
    public const string Deadline = "deadline";

    /// <summary>A task of the adventure done (<see cref="Adventures.AdventureTask"/>).</summary>
    public const string TaskDone = "task_done";

    /// <summary>The conditions an opening starts in (<see cref="OpeningConditions"/>).</summary>
    public const string Opening = "opening";

    /// <summary>Names that entered the campaign glossary (<see cref="World.CampaignGlossary.Learn"/>).</summary>
    public const string Glossary = "glossary";

    /// <summary>The recovery between two adventures.</summary>
    public const string Downtime = "downtime";

    /// <summary>An adventure concluded by the engine, its final scene having lasted <see cref="AdventureActions.FinalSceneLimit"/> inputs.</summary>
    public const string FinalScene = "final_scene";
}
