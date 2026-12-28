using Rpg.AI;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;

namespace Rpg.Game;

/// <summary>How the engine runs a game, whatever the game: set by the application (command line, server settings, page), not saved.</summary>
public sealed record GameEngineOptions
{
    /// <summary>Correction attempts after an invalid GM answer, before falling back.</summary>
    public int MaxCorrections { get; init; } = 2;
    /// <summary>A scene is closed and summarized automatically past this many transcript entries.</summary>
    public int MaxSceneEntries { get; init; } = 40;
    /// <summary>Consecutive GM answers the engine may request without player input (actions needing a follow-up).</summary>
    public int MaxFollowUps { get; init; } = 2;
    public double GmTemperature { get; init; } = 0.8;
    public int GmMaxTokens { get; init; } = 2048;
    public double SummaryTemperature { get; init; } = 0.3;
    public int SummaryMaxTokens { get; init; } = 600;
    /// <summary>
    /// The GM narrates the decisive moments of an encounter (<see cref="EncounterLine.Highlight"/>) while it goes on,
    /// in a short answer without actions. One more model call per player command with a decisive moment.
    /// When false, only the outcome is narrated.
    /// </summary>
    public bool NarrateEncounterHighlights { get; init; } = true;
    /// <summary>
    /// The GM's answers end with 2 or 3 short actions the player could take next ("suggestions" field), offered as shortcuts.
    /// Costs a few output tokens per answer.
    /// </summary>
    public bool SuggestActions { get; init; } = true;
    /// <summary>
    /// When the character leaves a written adventure scene with planned rewards, a short extra call has the GM apply the
    /// rewards earned there and forgotten (small models narrate a success without its XP). Off by default: Qwen3-14B
    /// granted more unearned rewards this way than forgotten ones (2026-11-06 campaign test).
    /// </summary>
    public bool CheckSceneRewards { get; init; }
    /// <summary>
    /// Before the nets look at an answer to the player, a short extra call has the GM's model sort what the player attempts by kind
    /// (<see cref="Rules.GmIntent"/>): rests, items given or taken, spells, consumables, lights and departures, compared with what
    /// the answer does. Off here, for scripted answers; the applications turn it on with a real model. Off, or when that call
    /// fails, nothing is looked for: the verbs of the input are never read.
    /// </summary>
    public bool ReadIntents { get; init; }
    /// <summary>
    /// The GM's model reads an answer again before the player does, in short calls of its own (<see cref="Engine.AnswerReviewer"/>):
    /// what the player asked and the answer says nothing of, and the planned rewards it grants without the story showing them
    /// earned. Two or three short calls more per input. Off here, for scripted answers; the applications turn it on at the low
    /// quality (<see cref="GmQualities.Reviews"/>).
    /// </summary>
    public bool ReviewAnswers { get; init; }
    /// <summary>
    /// Read-only MCP servers over the game's world (e.g. <c>rpg mcp world &lt;game&gt;</c>) offered to the GM when its provider
    /// supports tools (Claude Code); the GM prompt then tells it how to use them. Empty: none.
    /// </summary>
    public IReadOnlyList<McpServerSpec> WorldTools { get; init; } = [];
    /// <summary>
    /// During a written adventure, the "scene" field also offers "out of the frame": when the player heads somewhere the
    /// adventure did not plan, the author model (<see cref="ModelRole.Author"/>) writes a scene for it
    /// (<see cref="Settings.SceneGenerator"/>), added to the game's copy of the adventure with its way back. On by default
    /// (one more, longer call when the player leaves the frame; tried per model with the bench's <c>offscript-*</c> cases).
    /// </summary>
    public bool GenerateScenes { get; init; } = true;
    /// <summary>
    /// Before the opening, the author model writes the people of the hero's introduction (the family of a native or a reincarnated
    /// hero, the summoner of a summoned one: <see cref="Settings.IntroductionGenerator"/>) as NPCs of the world. One more call
    /// at the start of the game; none for a character whose origin was never asked, or transported here.
    /// </summary>
    public bool WriteIntroduction { get; init; } = true;
    /// <summary>
    /// When the player accepts a generic quest of a free game, the author model fits its texts to the game (the town, what was
    /// already said and done: <see cref="Quests.QuestRewriter"/>), never its structure nor its brief. One more, longer call per quest.
    /// </summary>
    public bool RewriteQuests { get; init; } = true;
    /// <summary>
    /// When a fight on a map (<see cref="GameOptions.TacticalCombat"/>) breaks out in a place whose map nobody drew, the author model draws
    /// it from its description (<see cref="Settings.MapWriter"/>), once per place. The rule system draws one when it fails.
    /// </summary>
    public bool WriteMaps { get; init; } = true;
    /// <summary>Scenes <see cref="GenerateScenes"/> writes per adventure, at most.</summary>
    public int MaxGeneratedScenes { get; init; } = 3;
    /// <summary>
    /// How much the engine asks of the GM model (<see cref="GmQuality"/>): low by default (the small local models), medium for
    /// hosted ones (<see cref="GmQualities.Default"/>).
    /// </summary>
    public GmQuality Quality { get; init; } = GmQuality.Low;
    /// <summary>
    /// Tokens the GM model's context holds: its prompt is kept within it (<see cref="PromptBudget"/>). Null: asked of the model
    /// (<see cref="ILlmProvider.ContextTokensAsync"/>: set in its options, or found on LM Studio), else unknown.
    /// </summary>
    public int? ContextTokens { get; init; }
}
