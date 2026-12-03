using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using PaperAi.Core.Llm;
using PaperAi.Core.Text;

namespace PaperAi.Core.Pipeline;

/// <summary>A note written by the composer.</summary>
/// <param name="Title">Headline.</param>
/// <param name="Text">Body.</param>
/// <param name="Importance">1–5.</param>
/// <param name="Groups">Groups of stories the note is based on.</param>
public sealed record ComposedNote(string Title, string Text, int Importance, IReadOnlyList<DuplicateGroup> Groups);

/// <summary>Result of composing one rubric.</summary>
/// <param name="Notes">Notes in the composer's order.</param>
/// <param name="Dropped">Groups the composer left out (repeats of published news, excluded topics).</param>
/// <param name="Failed">Groups of chunks the model could not compose; they stay queued.</param>
/// <param name="Title">The rubric name in the issue language, as the model wrote it; <c>null</c> if it gave none.</param>
public sealed record RubricResult(
    IReadOnlyList<ComposedNote> Notes, IReadOnlyList<DuplicateGroup> Dropped, IReadOnlyList<DuplicateGroup> Failed, string? Title = null);

/// <summary>Composes the notes of a rubric with the strong model; large rubrics are split into chunks.</summary>
public sealed class RubricComposer(
    ILlmClient client,
    string editorial,
    string language,
    int budgetChars,
    UsageMeter usage,
    ILogger logger)
{
    private readonly string _schema = Prompts.CompositionSchema();

    /// <summary>Splits groups into chunks whose summaries fit the budget; the most important go first.</summary>
    public IReadOnlyList<IReadOnlyList<DuplicateGroup>> Chunk(IReadOnlyList<DuplicateGroup> groups)
    {
        var chunks = new List<IReadOnlyList<DuplicateGroup>>();
        var current = new List<DuplicateGroup>();
        var size = 0;
        foreach (var g in groups.OrderByDescending(g => g.Main.Analysis.Importance).ThenByDescending(g => g.Main.Story.Anchor.PublishedAt))
        {
            var length = Describe(0, g).Length;
            if (current.Count > 0 && size + length > budgetChars)
            {
                chunks.Add(current);
                current = [];
                size = 0;
            }

            current.Add(g);
            size += length;
        }

        if (current.Count > 0)
            chunks.Add(current);
        return chunks;
    }

    public async Task<RubricResult> ComposeAsync(
        string rubric, IReadOnlyList<DuplicateGroup> groups, IReadOnlyList<string> publishedHeadlines, CancellationToken ct)
    {
        var notes = new List<ComposedNote>();
        var dropped = new List<DuplicateGroup>();
        var failed = new List<DuplicateGroup>();
        string? title = null;
        var system = Prompts.CompositionSystem(editorial, language, rubric, publishedHeadlines.Count > 0);

        foreach (var chunk in Chunk(groups))
        {
            var user = BuildUserMessage(chunk, publishedHeadlines);
            ChunkResult? result = null;
            for (var attempt = 1; attempt <= 2 && result is null; attempt++)
            {
                var response = await client.CompleteAsync(new LlmRequest(system, user, "rubric_notes", _schema), ct);
                usage.Add(response);
                result = Parse(response.Content, chunk);
                if (result is null)
                {
                    logger.LogWarning("Unreadable composition answer for rubric {Rubric} (attempt {Attempt}): {Answer}",
                        rubric, attempt, TextTools.Truncate(response.Content, 300));
                }
            }

            if (result is null)
            {
                failed.AddRange(chunk);
                continue;
            }

            notes.AddRange(result.Notes);
            dropped.AddRange(result.Dropped);
            title ??= result.Title;
        }

        return new RubricResult(notes, dropped, failed, title);
    }

    internal string BuildUserMessage(IReadOnlyList<DuplicateGroup> chunk, IReadOnlyList<string> publishedHeadlines)
    {
        var sb = new StringBuilder();
        if (publishedHeadlines.Count > 0)
        {
            sb.AppendLine("Already published:");
            foreach (var h in publishedHeadlines.Take(200))
                sb.AppendLine("- " + h);
            sb.AppendLine();
        }

        sb.AppendLine("Posts:");
        for (var i = 0; i < chunk.Count; i++)
        {
            sb.AppendLine();
            sb.Append(Describe(i + 1, chunk[i]));
        }

        return sb.ToString().TrimEnd();
    }

    private static string Describe(int id, DuplicateGroup g)
    {
        var a = g.Main.Analysis;
        var sources = g.Repeats.Select(r => r.SourceName).Prepend(g.Main.SourceName).Distinct();
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture,
            $"[{id}] importance {a.Importance}; {string.Join(", ", sources)}; {g.Main.Story.Anchor.PublishedAt.UtcDateTime:yyyy-MM-dd HH:mm} UTC");
        sb.AppendLine("Title: " + a.Title);
        sb.AppendLine("Summary: " + a.Summary);
        foreach (var r in g.Repeats.Where(r => r.Analysis.Summary != a.Summary).Take(3))
            sb.AppendLine("Also reported: " + r.Analysis.Summary);
        return sb.ToString();
    }

    private sealed record ChunkResult(IReadOnlyList<ComposedNote> Notes, IReadOnlyList<DuplicateGroup> Dropped, string? Title);

    private static ChunkResult? Parse(string content, IReadOnlyList<DuplicateGroup> chunk)
    {
        var obj = JsonAnswer.TryParseObject(content);
        var array = obj is null ? null : JsonAnswer.GetArray(obj, "notes");
        if (array is null)
            return null;

        var used = new HashSet<int>();
        var notes = new List<ComposedNote>();
        foreach (var node in array)
        {
            if (node is not System.Text.Json.Nodes.JsonObject n)
                continue;
            var title = JsonAnswer.GetString(n, "title");
            var text = JsonAnswer.GetString(n, "text");
            var ids = (JsonAnswer.GetArray(n, "ids") ?? [])
                .Select(x => x is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<int>(out var i) ? i
                    : x is System.Text.Json.Nodes.JsonValue s && s.TryGetValue<string>(out var str) && int.TryParse(str, out var j) ? j : -1)
                .Where(i => i >= 1 && i <= chunk.Count && used.Add(i))
                .ToList();
            if (title is null || text is null || ids.Count == 0)
                continue;

            var importance = Math.Clamp(JsonAnswer.GetInt(n, "importance") ?? ids.Max(i => chunk[i - 1].Main.Analysis.Importance), 1, 5);
            notes.Add(new ComposedNote(title, text, importance, ids.Select(i => chunk[i - 1]).ToList()));
        }

        // An answer that keeps nothing from a non-empty chunk is legitimate only if it is an explicit empty list.
        var dropped = Enumerable.Range(1, chunk.Count).Where(i => !used.Contains(i)).Select(i => chunk[i - 1]).ToList();
        return new ChunkResult(notes, dropped, CleanTitle(JsonAnswer.GetString(obj!, "rubric_title")));
    }

    /// <summary>A rubric name must be one short line; anything else is ignored.</summary>
    internal static string? CleanTitle(string? value)
    {
        if (value is null)
            return null;
        var line = value.Trim().Trim('"', '«', '»').Trim();
        return line.Length is > 0 and <= 60 && !line.Contains('\n') ? line : null;
    }
}
