using Rpg.Game.Adventures;
using Rpg.Game.Quests;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// The goal the player sets their own character in a free game: typed by them (<see cref="SetAsync"/>), or heard in the story
/// when the GM asked for a quest (<see cref="QuestDirector"/>). The author model writes its brief, which waits for the player, out of
/// the story and unknown to the GM: confirmed, the quest is written in full and played like any other; corrected, the brief is
/// written again. Not to be confused with the goals of a campaign (<see cref="GoalDirector"/>).
/// </summary>
internal sealed class PersonalGoalDirector(GameEngine engine) : EnginePart(engine)
{
    /// <summary>Longest wish or correction the player may write (characters).</summary>
    public const int LongestText = 1000;

    private const string Prefix = "goal:";

    public const string ConfirmOption = Prefix + "confirm", DropOption = Prefix + "drop";

    private QuestState State => Session.Quests;

    /// <summary>The player may set a goal now: in free play, where the author model writes quests.</summary>
    public bool MaySet => Quests.MayWrite && Session.IsStarted && AwaitsPlayer && !IsOver;

    /// <summary>The goal waiting for the player's answer; null outside free play, where it waits for its return.</summary>
    public QuestBrief? Pending => MaySet ? State.Goal : null;

    public IReadOnlyList<ProgressOption> Answers() => Pending is not { } goal ? [] :
    [
        new(ConfirmOption, new($"Confirmer mon but : {goal.Title}", $"Confirm my goal: {goal.Title}"),
            new("La quête s'écrit en entier, puis commence là où est votre personnage.", "The quest is written in full, then begins where your character is.")),
        new(DropOption, new("Laisser tomber ce but", "Drop this goal"), new("Rien ne change dans l'histoire.", "Nothing changes in the story."), GivesUp: true),
    ];

    /// <summary>An option of <see cref="Answers"/>.</summary>
    public static bool Owns(ProgressOption option) => option.Id.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>The player sets a goal, or, while one waits for their answer, says what to change in it.</summary>
    /// <exception cref="LocalizedException">No goal can be set now, or the text is empty or too long.</exception>
    public async Task<TurnOutcome> SetAsync(string text, CancellationToken cancellationToken)
    {
        Fate.ThrowIfOver();
        if (!MaySet)
            throw new LocalizedException("Un but personnel se fixe en partie libre, entre deux quêtes, avec un modèle auteur.",
                "A personal goal is set in free play, between two quests, with an author model.");
        text = text.Trim();
        if (text.Length == 0)
            throw new LocalizedException("Dites quel est votre but.", "Say what your goal is.");
        if (text.Length > LongestText)
            throw new LocalizedException($"But trop long ({LongestText} caractères au plus).", $"Goal too long ({LongestText} characters at most).");
        var note = State.Goal is null ? new LocalizedText($"But que se fixe {Character.Name} : {text}", $"Goal {Character.Name} sets themselves: {text}")
            : new LocalizedText($"But à corriger : {text}", $"Goal to correct: {text}");
        Engine.OpenTurn(outOfStory: true);
        Log(new ProgressForced(Prefix, note));
        var outputs = new TurnOutputs(Observer);
        outputs.Note(note);
        await WriteAsync(outputs, text, cancellationToken);
        return Engine.Finish(outputs);
    }

    /// <summary>The quest the GM asked for is a goal of the character's own: its brief waits for the player, unless another one does already.</summary>
    public async Task HearAsync(TurnOutputs outputs, CancellationToken cancellationToken)
    {
        if (State.Goal is null)
            await WriteAsync(outputs, null, cancellationToken);
    }

    /// <param name="text">What the player typed: their wish, or what to change; null: the latest exchanges say it.</param>
    private async Task WriteAsync(TurnOutputs outputs, string? text, CancellationToken cancellationToken)
    {
        if (await Engine.QuestWriter.WriteGoalAsync(outputs, NextId, text, State.Goal, Quests.Known(), cancellationToken) is not { } brief)
            return;
        State.Goal = brief;
        outputs.Note(new($"Votre but est prêt : « {brief.Title} ». Relisez-le, puis confirmez-le, corrigez-le ou laissez-le tomber.",
            $"Your goal is ready: \"{brief.Title}\". Read it, then confirm it, correct it or drop it."));
    }

    private string NextId => QuestDirector.IdOf(TailoredQuest.GoalFrame, State.Filled + 1);

    /// <summary>The player answers with one of the <see cref="Answers"/>.</summary>
    public async Task<TurnOutcome> TakeOptionAsync(ProgressOption option, CancellationToken cancellationToken)
    {
        var goal = State.Goal!;
        Adventure? quest = null;
        if (option.Id == ConfirmOption)
        {
            // The character may have moved, or gained a level, since it was written: it begins where they are now, for the party as it stands.
            var here = Session.World.CurrentLocationId!;
            goal = goal with { Start = here, GiverPlace = here, Levels = [.. Party.Living.Select(m => m.Character.Level ?? 1)] };
            Session.Setting ??= new Settings.GameSetting();
            quest = QuestAuthor.Outline(NextId, goal, Rules, Settings.PlayedWorld.Of(Session), Session.World, Language)
                ?? throw new LocalizedException("Cette quête ne peut plus commencer ici : corrigez votre but.", "This quest can no longer begin here: correct your goal.");
        }
        Engine.OpenTurn(outOfStory: quest is null);
        var note = quest is null ? new LocalizedText($"But abandonné : « {goal.Title} »", $"Goal dropped: \"{goal.Title}\"")
            : new LocalizedText($"But confirmé : « {goal.Title} »", $"Goal confirmed: \"{goal.Title}\"");
        Log(new ProgressForced(option.Id, note));
        var outputs = new TurnOutputs(Observer);
        outputs.Note(note);
        State.Goal = null;
        if (quest is not null)
        {
            // Confirmed by the player, it is true for good, whatever becomes of the quest.
            foreach (var fact in goal.Goal!.Assumes.Where(a => !Session.World.Facts.Any(f => WorldState.SameName(f.Text, a))))
                Session.World.Facts.Add(new Fact(fact));
            State.Filled++;
            State.Briefs[quest.Id] = goal;
            Session.Setting!.Adventures.Add(quest);
            await Quests.BeginAsync(outputs, quest, cancellationToken);
        }
        return Engine.Finish(outputs);
    }
}
