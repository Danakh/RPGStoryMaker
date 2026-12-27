using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.Images;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Localization;

namespace Rpg.Hosting;

// The account's characters: list, creation, and the library's view and changes.
public sealed partial class GameHost
{
    public IReadOnlyList<CharacterSummaryDto> Characters(string systemId, Language language)
    {
        var store = Rules(systemId).Characters(Store(systemId));
        return store.List()
            .Select(c => new CharacterSummaryDto(c.Id, c.Name, c.Summary[language], c.Pregenerated, store.SuggestedCompanions(c.Id)))
            .ToList();
    }

    private ICharacterCreator Creator(string systemId) =>
        Rules(systemId).Characters(Store(systemId)).Creator
        ?? throw new LocalizedException($"Le système {systemId} ne propose pas de création de personnage dans l’interface web.",
            $"The {systemId} system has no character creation in the web interface.");

    public CreationStepDto CreationStep(string systemId, IReadOnlyList<IReadOnlyList<string>> answers, Language l) =>
        StepDto(Creator(systemId).Next(answers), l);

    private static CreationStepDto StepDto(CreationStep step, Language l)
    {
        var question = step.Question is { } q
            ? new CreationQuestionDto(q.Section[l], q.Prompt[l], q.Kind.ToString().ToLowerInvariant(),
                q.Options.Select(o => new CreationOptionDto(o.Id, o.Label[l], o.Description?[l], o.Tooltip?[l], o.Costs, o.Group?[l])).ToList(),
                q.Count, q.Values, q.Minimum, q.Maximum, q.Help?[l], q.Default,
                [.. q.Suggestions.Select(s => s[l])], q.Suggested, q.Budget)
            : null;
        return new CreationStepDto(step.AnswerIndex, question, step.Error?[l], step.Preview is { } preview ? Sheet(preview, l) : null,
            [.. step.Answered.Select(a => new AnsweredQuestionDto(a.Question.Section[l], a.Question.Prompt[l], a.Text[l]))]);
    }

    public CharacterSummaryDto CreateCharacter(string systemId, IReadOnlyList<IReadOnlyList<string>> answers, Language l)
    {
        if (Rules(systemId).Characters(Store(systemId)).List().Count >= Quotas.Characters)
            throw QuotaReached(Quotas.Characters, "personnages", "characters");
        var created = Creator(systemId).Create(answers);
        return new CharacterSummaryDto(created.Id, created.Name, created.Summary[l]);
    }

    /// <summary>A character of the player, or a pregenerated one, with its sheet.</summary>
    public CharacterDetailDto Character(string systemId, string id, Language l)
    {
        var rules = Rules(systemId);
        var store = rules.Characters(Store(systemId));
        var character = store.List().FirstOrDefault(c => c.Id == id)
            ?? throw new LocalizedException($"Personnage introuvable : « {id} ».", $"Character not found: \"{id}\".");
        return new CharacterDetailDto(id, character.Name, character.Summary[l], character.Pregenerated, Sheet(store.Load(id).View(), l, rules),
            store.Answers(id), !character.Pregenerated && store.Creator is not null);
    }

    /// <summary>
    /// Creates a character of the player again from other answers: it keeps its id and its portrait; the games it already plays
    /// in do not change.
    /// </summary>
    public CharacterDetailDto RecreateCharacter(string systemId, string id, IReadOnlyList<IReadOnlyList<string>> answers, Language l)
    {
        Creator(systemId).Replace(id, answers);
        return Character(systemId, id, l);
    }

    public CharacterDetailDto RenameCharacter(string systemId, string id, string? name, Language l)
    {
        var store = Rules(systemId).Characters(Store(systemId));
        name = name?.Trim() ?? "";
        // The name is the first question of a creation: the same rules.
        if (store.Creator?.Next([[name]]) is { AnswerIndex: 0, Error: { } refused })
            throw new LocalizedException(refused);
        store.Rename(id, name);
        return Character(systemId, id, l);
    }

    public void DeleteCharacter(string systemId, string id)
    {
        Rules(systemId).Characters(Store(systemId)).Delete(id);
        PortraitsOf(systemId).Delete(PortraitStore.Character(id));
    }
}
