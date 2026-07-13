using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;
using StoryMaker.Agents;
using StoryMaker.Games;
using StoryMaker.Localization;
using StoryMaker.RawData;

namespace StoryMakerTests;

// Full scene lifecycle against a real (small) model. Requires the Gemma GGUF file.
public class StoryEngineIntegrationTests
{
    private readonly ITestOutputHelper _output;

    public StoryEngineIntegrationTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task FullSceneLifecycle_WithGemma()
    {
        var localized = new FrenchLocalizedStrings();
        var story = new StoryData
        {
            Title = "Test d'intégration",
            World = new WorldData
            {
                Name = "Royaume Fantastique",
                Description = "Un monde médiéval fantastique rempli de magie et de ruines anciennes."
            },
            Protagonist = new CharacterData
            {
                Name = "Dan",
                Occupation = "Archer",
                Motivations = "Protéger les siens.",
                Traits = { "prudent" }
            },
            Companions =
            {
                new CharacterData
                {
                    Name = "Roxy",
                    Occupation = "Guerrière",
                    Motivations = "Trouver un adversaire à sa mesure.",
                    Traits = { "impulsive" }
                }
            },
            Traits = { "Ton léger et aventureux" },
            SceneTypes = localized.DefaultSceneTypes,
            ProtagonistControlledByHuman = true
        };

        var engine = new StoryEngine(story, LLMFactory.GetGemmaModel(), localized);

        // Opening narration
        var opening = await engine.StartStory();
        _output.WriteLine($"[Ouverture] {opening.Content}");
        Assert.True(opening.IsNarration);
        Assert.False(string.IsNullOrWhiteSpace(opening.Content));
        Assert.Equal(1, story.CurrentChapter!.Number);

        // Human protagonist turn
        Assert.True(engine.IsWaitingForHuman);
        engine.SubmitHumanAction("J'avance prudemment vers les ruines, arc bandé.");

        // AI companion turn
        Assert.False(engine.IsWaitingForHuman);
        var companionTurn = await engine.NextTurn();
        _output.WriteLine($"[{companionTurn.CharacterName}] {companionTurn.Content}");
        Assert.Equal("Roxy", companionTurn.CharacterName);
        Assert.False(string.IsNullOrWhiteSpace(companionTurn.Content));

        // Narrator reacts to the round
        Assert.True(engine.IsNarratorTurn);
        var narration = await engine.NextTurn();
        _output.WriteLine($"[Narration] {narration.Content}");
        Assert.True(narration.IsNarration);

        // Skip scene: conclusion + summary + NPC extraction + suggestion
        var end = await engine.SkipScene();
        _output.WriteLine($"[Conclusion] {end.Conclusion}");
        _output.WriteLine($"[Résumé] {end.SceneSummary}");
        _output.WriteLine($"[Suggestion] {end.Suggestion.Type} — {end.Suggestion.Title} : {end.Suggestion.Description}");
        _output.WriteLine($"[Nouveau chapitre ?] {end.ChapterEnded} | PNJ extraits : {end.NewCharacters.Count}");
        Assert.False(string.IsNullOrWhiteSpace(end.Conclusion));
        Assert.False(string.IsNullOrWhiteSpace(end.SceneSummary));
        Assert.True(story.CurrentScene!.IsEnded);
        Assert.Contains(end.Suggestion.Type, story.SceneTypes.ConvertAll(t => t.Name));
    }
}
