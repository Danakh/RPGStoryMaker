using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Localization;

namespace Rpg.Hosting;

// The account's characters: list and creation.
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
                q.Options.Select(o => new CreationOptionDto(o.Id, o.Label[l], o.Description?[l])).ToList(),
                q.Count, q.Values, q.Minimum, q.Maximum, q.Help?[l], q.Default)
            : null;
        return new CreationStepDto(step.AnswerIndex, question, step.Error?[l], step.Preview is { } preview ? Sheet(preview, l) : null);
    }

    public CharacterSummaryDto CreateCharacter(string systemId, IReadOnlyList<IReadOnlyList<string>> answers, Language l)
    {
        if (Rules(systemId).Characters(Store(systemId)).List().Count >= Quotas.Characters)
            throw QuotaReached(Quotas.Characters, "personnages", "characters");
        var created = Creator(systemId).Create(answers);
        return new CharacterSummaryDto(created.Id, created.Name, created.Summary[l]);
    }
}
