using System.Text;
using StoryMaker.Localization;
using StoryMaker.RawData;

namespace StoryMaker.Games;

// Composes the text blocks injected into narrator and character system prompts.
public static class PromptBuilder
{
    public static string CharacterSheet(CharacterData c, LocalizedStrings loc)
    {
        string traits = c.Traits.Count > 0
            ? string.Format(loc.CharacterSheetTraits, string.Join(loc.ListSeparator, c.Traits))
            : "";
        string description = string.IsNullOrWhiteSpace(c.Description)
            ? ""
            : string.Format(loc.CharacterSheetDescription, c.Description);
        return string.Format(loc.CharacterSheetFormat, c.Name, c.Occupation, c.Motivations, traits, description);
    }

    public static string CharacterSheets(IEnumerable<CharacterData> characters, LocalizedStrings loc) =>
        string.Join("\n", characters.Select(c => CharacterSheet(c, loc)));

    // Chapter summaries plus the summaries of the scenes already played in the open chapter.
    public static string PastSummary(StoryData story, LocalizedStrings loc)
    {
        var sb = new StringBuilder();

        var endedChapters = story.Chapters.Where(c => c.IsEnded && !string.IsNullOrEmpty(c.Summary)).ToList();
        if (endedChapters.Count > 0)
        {
            string chapterSummaries = string.Join("\n",
                endedChapters.Select(c => $"{c.Title} : {c.Summary}"));
            sb.AppendLine(string.Format(loc.SectionPastChapters, chapterSummaries));
        }

        var current = story.CurrentChapter;
        if (current is { IsEnded: false })
        {
            var sceneSummaries = current.Scenes
                .Where(s => s.IsEnded && !string.IsNullOrEmpty(s.Summary))
                .Select(s => $"({s.Type}) {s.Title} : {s.Summary}")
                .ToList();
            if (sceneSummaries.Count > 0)
                sb.AppendLine(string.Format(loc.SectionCurrentChapter, current.Title, string.Join("\n", sceneSummaries)));
        }

        return sb.ToString().TrimEnd();
    }

    public static string SceneTranscript(SceneData scene, LocalizedStrings loc) =>
        string.Join("\n", scene.Turns.Select(t =>
            t.IsNarration ? $"{loc.NarratorName} : {t.Content}" : string.Format(loc.ActionFormat, t.CharacterName, t.Content)));

    public static string NarratorSystemPrompt(StoryData story, LocalizedStrings loc, bool includeSceneTranscript)
    {
        var sb = new StringBuilder();
        sb.AppendLine(loc.NarratorRules);
        sb.AppendLine();
        sb.AppendLine(string.Format(loc.SectionWorld, story.World.Name, story.World.Description));

        if (story.Traits.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(string.Format(loc.SectionStoryTraits,
                string.Join("\n", story.Traits.Select(t => $"- {t}"))));
        }

        sb.AppendLine();
        sb.AppendLine(string.Format(loc.SectionHero, CharacterSheet(story.Protagonist, loc)));

        if (story.Companions.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(string.Format(loc.SectionCompanions, CharacterSheets(story.Companions, loc)));
        }

        if (story.SecondaryCharacters.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(string.Format(loc.SectionSecondary, CharacterSheets(story.SecondaryCharacters, loc)));
        }

        string past = PastSummary(story, loc);
        if (!string.IsNullOrEmpty(past))
        {
            sb.AppendLine();
            sb.AppendLine(past);
        }

        if (includeSceneTranscript && story.CurrentScene is { IsEnded: false, Turns.Count: > 0 } scene)
        {
            sb.AppendLine();
            sb.AppendLine(string.Format(loc.SectionSceneTranscript, SceneTranscript(scene, loc)));
        }

        return sb.ToString().TrimEnd();
    }

    public static string CharacterSystemPrompt(CharacterData character, StoryData story, LocalizedStrings loc, bool includeSceneTranscript)
    {
        string traits = character.Traits.Count > 0
            ? string.Format(loc.CharacterTraitsSection, string.Join(loc.ListSeparator, character.Traits))
            : "";

        var contextSb = new StringBuilder(PastSummary(story, loc));
        if (includeSceneTranscript && story.CurrentScene is { IsEnded: false, Turns.Count: > 0 } scene)
        {
            if (contextSb.Length > 0) contextSb.AppendLine();
            contextSb.Append(string.Format(loc.SectionSceneTranscript, SceneTranscript(scene, loc)));
        }
        string context = string.Format(loc.CharacterContextSection, story.World.Description, contextSb.ToString());

        return string.Format(loc.CharacterSystemPrompt,
            character.Name, character.Occupation, character.Motivations, traits, context);
    }
}
