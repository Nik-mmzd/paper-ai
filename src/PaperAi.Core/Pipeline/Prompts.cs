using System.Globalization;
using System.Text;
using System.Text.Json;

namespace PaperAi.Core.Pipeline;

/// <summary>
/// Fixed parts of the prompts. The user edits only the editorial instructions; the answer format,
/// the issue language and the rubric list are filled in here.
/// </summary>
public static class Prompts
{
    /// <summary>English name of a language code, for use inside prompts.</summary>
    public static string LanguageName(string code) =>
        Settings.IssueLanguages.IsKnown(code) ? CultureInfo.GetCultureInfo(code).EnglishName : code;

    public static string AnalysisSystem(string editorial, string language, IReadOnlyList<string> rubrics)
    {
        var lang = LanguageName(language);
        var sb = new StringBuilder();
        sb.AppendLine("You help the editor of a news digest. You receive one post from a news source and decide whether it belongs in the digest.");
        sb.AppendLine();
        sb.AppendLine("Editorial instructions from the editor (they take priority over your own taste):");
        sb.AppendLine("<<<");
        sb.AppendLine(string.IsNullOrWhiteSpace(editorial) ? "(none)" : editorial.Trim());
        sb.AppendLine(">>>");
        sb.AppendLine();
        sb.AppendLine("Answer with one JSON object with these fields:");
        sb.AppendLine("- \"verdict\": \"ad\" for advertising, sponsored or promotional content, sales pitches, referral or partner offers;");
        sb.AppendLine("  \"skip\" if the post has no news value or the editorial instructions exclude it; otherwise \"keep\".");
        sb.AppendLine($"- \"rubric\": exactly one of: {string.Join(", ", rubrics.Select(r => JsonSerializer.Serialize(r)))}. Use {JsonSerializer.Serialize(rubrics[^1])} if nothing else fits.");
        sb.AppendLine($"- \"title\": a short neutral headline in {lang}.");
        sb.AppendLine($"- \"summary\": one to three sentences in {lang} with the key facts only, no opinions.");
        sb.AppendLine("- \"importance\": 1 = minor, 3 = notable, 5 = major event of the day.");
        sb.AppendLine($"Write the title and summary in {lang} even if the post is in another language. Use only facts from the post.");
        sb.Append("Material marked as context is there only to understand the post; do not summarize it on its own.");
        return sb.ToString();
    }

    public static string AnalysisSchema(IReadOnlyList<string> rubrics) => JsonSerializer.Serialize(new
    {
        type = "object",
        properties = new
        {
            verdict = new { type = "string", @enum = new[] { "keep", "ad", "skip" } },
            rubric = new { type = "string", @enum = rubrics },
            title = new { type = "string" },
            summary = new { type = "string" },
            importance = new { type = "integer", @enum = new[] { 1, 2, 3, 4, 5 } },
        },
        required = new[] { "verdict", "rubric", "title", "summary", "importance" },
        additionalProperties = false,
    });

    public static string CompositionSystem(string editorial, string language, string rubric, bool suppressRepeats)
    {
        var lang = LanguageName(language);
        var sb = new StringBuilder();
        sb.AppendLine($"You are the editor of a news digest. Below are short summaries of posts for the rubric \"{rubric}\". Write the notes of this rubric in {lang}.");
        sb.AppendLine();
        sb.AppendLine("Editorial instructions:");
        sb.AppendLine("<<<");
        sb.AppendLine(string.IsNullOrWhiteSpace(editorial) ? "(none)" : editorial.Trim());
        sb.AppendLine(">>>");
        sb.AppendLine();
        sb.AppendLine("Rules:");
        sb.AppendLine("- Merge posts into one note only when they report the same event (the same incident, decision, release or statement) and list all their ids.");
        sb.AppendLine("  Posts on a related topic but about different events stay separate notes.");
        if (suppressRepeats)
        {
            sb.AppendLine("- The digest already published the headlines listed under \"Already published\". Leave out posts that only repeat them.");
            sb.AppendLine("  If a post adds substantial news to a published story, write a note about what is new.");
        }

        sb.AppendLine("- You may leave out posts that the editorial instructions exclude.");
        sb.AppendLine($"- Every note has a short headline and a text of two to four sentences in {lang}: neutral, factual, without facts that are not in the summaries.");
        sb.AppendLine("- \"importance\": 1 = minor, 3 = notable, 5 = major event of the day.");
        sb.AppendLine("- Order notes from the most to the least important.");
        sb.AppendLine($"- \"rubric_title\": the name of this rubric in {lang}; keep it as it is if it is already in {lang}.");
        sb.Append("Answer with one JSON object: {\"rubric_title\": \"...\", \"notes\": [{\"ids\": [1, 4], \"title\": \"...\", \"text\": \"...\", \"importance\": 3}]}.");
        return sb.ToString();
    }

    public static string CompositionSchema() => JsonSerializer.Serialize(new
    {
        type = "object",
        properties = new
        {
            rubric_title = new { type = "string" },
            notes = new
            {
                type = "array",
                items = new
                {
                    type = "object",
                    properties = new
                    {
                        ids = new { type = "array", items = new { type = "integer" } },
                        title = new { type = "string" },
                        text = new { type = "string" },
                        importance = new { type = "integer", @enum = new[] { 1, 2, 3, 4, 5 } },
                    },
                    required = new[] { "ids", "title", "text", "importance" },
                    additionalProperties = false,
                },
            },
        },
        required = new[] { "rubric_title", "notes" },
        additionalProperties = false,
    });
}
