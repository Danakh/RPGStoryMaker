using Rpg.AI;
using Rpg.Contracts;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Hosting;

// Open campaigns written step by step (CampaignAssistant).
public sealed partial class GameHost
{
    private CampaignDrafts Drafts(string systemId) => new(Store(systemId));

    private static CampaignStep Step(string? id) => CampaignSteps.TryParse(id, out var step) ? step
        : throw new LocalizedException($"Étape inconnue : {id}.", $"Unknown step: {id}.");

    public IReadOnlyList<CampaignDraftDto> CampaignDrafts(string systemId, Language l)
    {
        var library = Library(systemId);
        // A draft whose world was deleted since cannot go on.
        return [.. Drafts(systemId).List().Where(d => library.Worlds.Any(w => w.Id == d.World)).Select(d => DraftDto(systemId, d, library, l))];
    }

    public CampaignDraftDto NewCampaignDraft(string systemId, NewCampaignDraftRequest request, Language l)
    {
        var library = Library(systemId);
        return DraftDto(systemId, Drafts(systemId).Create(request.WorldId, ContentLanguage(request.Language, l), library), library, l);
    }

    /// <param name="reveal">Id of a step the model wrote, that the player asks to read all the same.</param>
    public CampaignDraftDto CampaignDraft(string systemId, string id, string? reveal, Language l) =>
        DraftDto(systemId, Drafts(systemId).Find(id), Library(systemId), l, reveal is { Length: > 0 } ? Step(reveal) : null);

    public void DeleteCampaignDraft(string systemId, string id) => Drafts(systemId).Delete(id);

    public string CampaignStepSchema(string systemId, string step) => CampaignAssistant.Schema(Step(step), Rules(systemId)).ToJsonString();

    public async Task<IReadOnlyList<StepIdeaDto>> CampaignStepIdeasAsync(string systemId, string id, DraftStepRequest request, Language l, CancellationToken ct)
    {
        CheckContentSize(request.Wish);
        var ideas = await CampaignAssistant.IdeasAsync(models.For(ModelRole.Author), Drafts(systemId).Find(id), Step(request.Step), request.Wish, Rules(systemId), Library(systemId), ct);
        return ideas.Count > 0 ? [.. ideas.Select(i => new StepIdeaDto(i.Title, i.Pitch))]
            : throw new LocalizedException("Le modèle auteur n'a pas donné d'idée lisible : réessayez.", "The author model gave no readable idea: try again.");
    }

    /// <summary>Writes a step, by the player or by the author model; the draft keeps it once it is accepted.</summary>
    public async Task<DraftStepResultDto> WriteCampaignStepAsync(string systemId, string id, DraftStepRequest request, Language l, CancellationToken ct)
    {
        CheckContentSize(request.Json);
        CheckContentSize(request.Wish);
        var (rules, library, drafts, step) = (Rules(systemId), Library(systemId), Drafts(systemId), Step(request.Step));
        var draft = drafts.Find(id);
        var byModel = request.Json is null;
        var result = byModel ? await CampaignAssistant.GenerateAsync(models.For(ModelRole.Author), draft, step, request.Wish, rules, library, cancellationToken: ct)
            : CampaignAssistant.Write(draft, step, request.Json!, rules, library);
        if (result.Accepted)
            drafts.Save(result.Draft);
        IReadOnlyList<string> errors = result.Accepted ? []
            : byModel ? [l.Pick($"Le modèle auteur n'a pas réussi cette étape en {result.Attempts} essais ({result.Errors.Count} erreur(s)). Réessayez, ou précisez vos souhaits.",
                $"The author model did not manage this step in {result.Attempts} attempts ({result.Errors.Count} error(s)). Try again, or say more of what you want.")]
            : result.Errors;
        return new DraftStepResultDto(DraftDto(systemId, result.Draft, library, l), result.Accepted, errors);
    }

    /// <summary>Saves the finished campaign among the player's content, and drops its draft.</summary>
    public ContentImportDto FinishCampaignDraft(string systemId, string id, Language l)
    {
        var library = Library(systemId);
        var import = CampaignAssistant.Finish(Drafts(systemId).Find(id), Rules(systemId), library);
        if (import.IsValid)
        {
            CheckContentQuota(library, 1);
            ContentAuthoring.Save(import, library);
            Drafts(systemId).Delete(id);
        }
        return ImportDto(import, import.IsValid, l);
    }

    private CampaignDraftDto DraftDto(string systemId, CampaignDraft draft, SettingLibrary library, Language l, CampaignStep? reveal = null)
    {
        var rules = Rules(systemId);
        var world = library.FindWorld(draft.World);
        var campaign = CampaignSteps.Assemble(draft, rules, library);
        var setting = new ResolvedSetting(world, campaign);
        var steps = CampaignSteps.All.Select(step =>
        {
            var written = draft.Find(step);
            var status = written is null ? "missing" : CampaignSteps.Problems(draft, step, rules, library).Count > 0 ? "review" : "done";
            return new DraftStepDto(StepId(step), CampaignSteps.Name(step)[l], CampaignSteps.Description(step)[l], status, written?.Author == StepAuthor.Model,
                written is null ? [] : [.. CampaignSteps.Outline(campaign!, step, setting).Select(t => t[l])],
                written is not null && (written.Author == StepAuthor.Player || reveal == step) ? written.Json : null);
        }).ToList();
        return new CampaignDraftDto(draft.Id, draft.Written.Code(), world.Id, world.Title[draft.Written], campaign?.Title[draft.Written], steps, steps.FirstOrDefault(s => s.Status != "done")?.Id);
    }

    private static string StepId(CampaignStep step) => step.ToString().ToLowerInvariant();
}
