using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Rpg.Localization;

namespace Rpg.Game;

/// <summary>
/// A game told as a story (<see cref="PlayerKnowledge.Story"/>): what the player saw, in the game's language, rendered as
/// Markdown (<see cref="ToMarkdown"/>) or as a page to read and print (<see cref="ToHtml"/>). Built from the player's
/// knowledge only.
/// </summary>
/// <param name="Subtitle">With whom, in which campaign or adventure, at what point of the game's time.</param>
/// <param name="Attribution">The rule system's license statement, closing the story; null: none.</param>
public sealed record GameStory(Language Language, string Title, string Subtitle, IReadOnlyList<StoryBlock> Blocks, string? Attribution)
{
    /// <summary>The story in Markdown: narration as paragraphs, the player's words as quotes, rolls in italics, notes in small print.</summary>
    public string ToMarkdown()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# {Escape(Title)}").AppendLine();
        sb.AppendLine($"*{Escape(Subtitle)}*").AppendLine();
        foreach (var block in Blocks)
        {
            switch (block.Kind)
            {
                case StoryBlockKind.Narration:
                    sb.AppendLine(Escape(block.Text)).AppendLine();
                    break;
                case StoryBlockKind.Player:
                    sb.AppendLine($"> **{Escape(block.Speaker ?? "")}** — {Escape(block.Text).Replace("\n", "\n> ")}").AppendLine();
                    break;
                case StoryBlockKind.Roll:
                    sb.AppendLine($"*{Escape(block.Text).Replace("\n", "*  \n*")}*").AppendLine();
                    break;
                case StoryBlockKind.Note:
                    sb.AppendLine($"<small>{Escape(block.Text)}</small>").AppendLine();
                    break;
                case StoryBlockKind.SceneBreak:
                    sb.AppendLine("<p align=\"center\">⁂</p>").AppendLine();
                    break;
                case StoryBlockKind.Chapter:
                    sb.AppendLine("---").AppendLine();
                    sb.AppendLine($"## {Escape(block.Title ?? "")}").AppendLine();
                    sb.AppendLine($"*{Escape(block.Text)}*").AppendLine();
                    sb.AppendLine("---").AppendLine();
                    break;
            }
        }
        if (Attribution is { Length: > 0 } attribution)
        {
            if (Blocks.LastOrDefault()?.Kind != StoryBlockKind.Chapter)
                sb.AppendLine("---").AppendLine();
            sb.AppendLine($"<small>{Escape(attribution)}</small>").AppendLine();
        }
        return sb.ToString().TrimEnd() + Environment.NewLine;
    }

    /// <summary>The story as a whole HTML page (styles included, nothing loaded from elsewhere), to read in a browser or print.</summary>
    public string ToHtml()
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine($"<html lang=\"{Language.Code()}\">");
        sb.AppendLine("<head>");
        sb.AppendLine("<meta charset=\"utf-8\">");
        sb.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        sb.AppendLine($"<title>{Html(Title)}</title>");
        sb.AppendLine($"<style>{Styles}</style>");
        sb.AppendLine("</head>");
        sb.AppendLine("<body>");
        sb.AppendLine("<article>");
        sb.AppendLine("<header>");
        sb.AppendLine($"<h1>{Html(Title)}</h1>");
        sb.AppendLine($"<p class=\"subtitle\">{Html(Subtitle)}</p>");
        sb.AppendLine("</header>");
        foreach (var block in Blocks)
        {
            switch (block.Kind)
            {
                case StoryBlockKind.Narration:
                    foreach (var paragraph in Paragraphs(block.Text))
                        sb.AppendLine($"<p>{Lines(paragraph)}</p>");
                    break;
                case StoryBlockKind.Player:
                    sb.AppendLine($"<blockquote class=\"player\"><p><strong>{Html(block.Speaker ?? "")}</strong> — {Lines(block.Text)}</p></blockquote>");
                    break;
                case StoryBlockKind.Roll:
                    sb.AppendLine($"<p class=\"roll\">{Lines(block.Text)}</p>");
                    break;
                case StoryBlockKind.Note:
                    sb.AppendLine($"<p class=\"note\">{Lines(block.Text)}</p>");
                    break;
                case StoryBlockKind.SceneBreak:
                    sb.AppendLine("<p class=\"break\" aria-hidden=\"true\">⁂</p>");
                    break;
                case StoryBlockKind.Chapter:
                    sb.AppendLine("<section class=\"chapter\">");
                    sb.AppendLine($"<h2>{Html(block.Title ?? "")}</h2>");
                    foreach (var paragraph in Paragraphs(block.Text))
                        sb.AppendLine($"<p class=\"summary\">{Lines(paragraph)}</p>");
                    sb.AppendLine("</section>");
                    break;
            }
        }
        sb.AppendLine("</article>");
        if (Attribution is { Length: > 0 } attribution)
            sb.AppendLine($"<footer class=\"attribution\"><p>{Linked(attribution)}</p></footer>");
        sb.AppendLine("</body>");
        sb.AppendLine("</html>");
        return sb.ToString();
    }

    /// <summary>A book-like page: a serif column, the player's words set apart, rolls and notes discreet; plain for print.</summary>
    private const string Styles =
        "body{margin:0;padding:2rem 1rem;background:#fbf8f1;color:#222;font:1.08rem/1.65 Georgia,'Times New Roman',serif}" +
        "article,footer{max-width:40rem;margin:0 auto}" +
        "header{text-align:center;margin-bottom:2.5rem}h1{font-size:2rem;margin:0 0 .4rem}" +
        ".subtitle{font-style:italic;color:#555;margin:0}" +
        "p{margin:0 0 1em;text-align:justify;hyphens:auto}" +
        "blockquote.player{margin:0 0 1em;padding:.1em 0 .1em 1em;border-left:3px solid #b9a77a;color:#3a3a3a}blockquote.player p{margin:0;text-align:left}" +
        ".roll{font-style:italic;color:#555;font-size:.92em;text-align:left}" +
        ".note{color:#777;font-size:.82em;text-align:left}" +
        ".break{text-align:center;margin:1.6em 0;color:#888}" +
        ".chapter{border-top:1px solid #d8cfb8;border-bottom:1px solid #d8cfb8;margin:2em 0;padding:.6em 0}" +
        ".chapter h2{font-size:1.3rem;margin:.3em 0 .5em;text-align:center}.summary{font-style:italic}" +
        ".attribution{margin-top:3rem;padding-top:1rem;border-top:1px solid #d8cfb8;color:#777;font-size:.78em;line-height:1.5}" +
        ".attribution a{color:inherit}" +
        "@media print{body{background:none;padding:0;font-size:11pt}.chapter{break-inside:avoid}h2{break-after:avoid}}";

    private static IEnumerable<string> Paragraphs(string text) =>
        Regex.Split(text.ReplaceLineEndings("\n"), @"\n\s*\n").Select(p => p.Trim()).Where(p => p.Length > 0);

    private static string Html(string text) => WebUtility.HtmlEncode(text);

    /// <summary>Encoded text whose line breaks stay breaks.</summary>
    private static string Lines(string text) => string.Join("<br>", text.ReplaceLineEndings("\n").Split('\n').Select(Html));

    /// <summary>Encoded text whose web addresses become links (a final period stays out of the link).</summary>
    private static string Linked(string text)
    {
        var sb = new StringBuilder();
        int at = 0;
        foreach (Match match in Regex.Matches(text, @"https?://[^\s<>""]+?(?=[.,;:)]?(\s|$))"))
        {
            sb.Append(Html(text[at..match.Index]));
            var url = Html(match.Value);
            sb.Append($"<a href=\"{url}\">{url}</a>");
            at = match.Index + match.Length;
        }
        return sb.Append(Html(text[at..])).ToString();
    }

    /// <summary>Text with the characters Markdown would read as markup (at the start of a line, emphasis, HTML) made plain.</summary>
    private static string Escape(string text) =>
        Regex.Replace(text.Replace("\\", "\\\\").Replace("*", "\\*").Replace("_", "\\_").Replace("<", "&lt;"),
            @"(?m)^(\s*)([#>\-+]|\d+\.)", "$1\\$2");
}

/// <summary>What a part of a <see cref="GameStory"/> is.</summary>
public enum StoryBlockKind
{
    /// <summary>The GM's narration.</summary>
    Narration,
    /// <summary>The player's words (<see cref="StoryBlock.Speaker"/> = the hero).</summary>
    Player,
    /// <summary>A roll or a fight line.</summary>
    Roll,
    /// <summary>A note of the engine ("+50 XP", a new place).</summary>
    Note,
    /// <summary>The end of a scene.</summary>
    SceneBreak,
    /// <summary>The end of a chapter: <see cref="StoryBlock.Title"/> = its heading, the text = its summary.</summary>
    Chapter,
}

/// <param name="Speaker">Who speaks (the player's words).</param>
/// <param name="Title">A chapter's heading.</param>
public sealed record StoryBlock(StoryBlockKind Kind, string Text, string? Speaker = null, string? Title = null);
