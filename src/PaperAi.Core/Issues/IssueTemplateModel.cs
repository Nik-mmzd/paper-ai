using System.Globalization;
using System.Text;
using PaperAi.Core.Settings;
using Scriban.Runtime;

namespace PaperAi.Core.Issues;

/// <summary>
/// Builds the data a template sees. Every string is already escaped for the template format, so a template
/// can print values as they are; nothing but plain strings, numbers, booleans, arrays and objects is exposed.
/// </summary>
/// <remarks>The shape is documented on <see cref="IIssueRenderer"/>.</remarks>
internal static class IssueTemplateModel
{
    /// <summary>Paper sizes known to the templates.</summary>
    internal static readonly IReadOnlyDictionary<string, PaperSize> PaperSizes =
        new Dictionary<string, PaperSize>(StringComparer.OrdinalIgnoreCase)
        {
            ["A4"] = new("A4", "A4", "210mm", "297mm", 3),
            ["A5"] = new("A5", "A5", "148mm", "210mm", 2),
            ["Letter"] = new("Letter", "letter", "215.9mm", "279.4mm", 3),
        };

    internal sealed record PaperSize(string Name, string CssSize, string Width, string Height, int Columns);

    /// <summary>Creates the global object for one render.</summary>
    public static ScriptObject Build(
        IssueData issue, long issueId, IssueSettings layout, TemplateFormat format, IssueLabels labels, PaperSize paper)
    {
        var esc = Escaper.For(format);
        // Soft hyphens only for print-oriented HTML; Markdown stays clean for copying.
        Func<string, string> hyphenate = format == TemplateFormat.Html
            ? text => Text.SoftHyphenator.Hyphenate(text, issue.Language)
            : text => text;

        // The name was picked when the issue was made; re-rendering keeps it.
        var publication = string.IsNullOrWhiteSpace(issue.PublicationName) ? layout.PickPublicationName(Random.Shared) : issue.PublicationName;
        var reference = issue.PeriodTo;

        var sections = new ScriptArray();
        var index = 0;
        var noteCount = 0;
        foreach (var section in issue.Sections)
        {
            if (section.Notes.Count == 0)
                continue;
            index++;
            var notes = new ScriptArray();
            foreach (var note in section.Notes)
                notes.Add(Note(note, isLead: false, esc, hyphenate, labels, reference));
            noteCount += section.Notes.Count;
            sections.Add(new ScriptObject
            {
                ["rubric"] = esc.Text(section.Rubric),
                ["anchor"] = $"rubric-{index}",
                ["notes"] = notes,
                ["note_count"] = section.Notes.Count,
            });
        }

        var lead = issue.Lead is null ? null : Note(issue.Lead, isLead: true, esc, hyphenate, labels, reference);
        if (lead is not null)
            noteCount++;

        var language = SanitizeLanguage(issue.Language);
        var issueObject = new ScriptObject
        {
            ["publication"] = esc.Text(publication),
            ["language"] = language,
            ["number"] = issue.Number ?? issueId,
            ["number_text"] = esc.Text(labels.FormatIssueNumber(issue.Number ?? issueId)),
            ["date"] = esc.Text(labels.FormatDate(issue.CreatedAt)),
            ["date_long"] = esc.Text(labels.FormatLongDate(issue.CreatedAt)),
            ["time"] = esc.Text(labels.FormatTime(issue.CreatedAt)),
            ["period"] = esc.Text(labels.FormatPeriod(issue.PeriodFrom, issue.PeriodTo)),
            ["created_iso"] = Iso(labels.ToLocal(issue.CreatedAt)),
            ["period_from_iso"] = Iso(labels.ToLocal(issue.PeriodFrom)),
            ["period_to_iso"] = Iso(labels.ToLocal(issue.PeriodTo)),
            ["lead"] = lead,
            ["sections"] = sections,
            ["note_count"] = noteCount,
            ["is_empty"] = noteCount == 0,
            ["stats"] = Stats(issue.Stats, esc, labels),
            ["editor_model"] = string.IsNullOrWhiteSpace(issue.EditorModel) ? null : esc.Text(issue.EditorModel),
            ["triage_model"] = string.IsNullOrWhiteSpace(issue.TriageModel) ? null : esc.Text(issue.TriageModel),
        };

        var labelsObject = new ScriptObject
        {
            ["language"] = labels.Language,
            ["lead"] = esc.Text(labels.Lead),
            ["sources"] = esc.Text(labels.Sources),
            ["source"] = esc.Text(labels.Source),
            ["period"] = esc.Text(labels.Period),
            ["contents"] = esc.Text(labels.Contents),
            ["stats"] = esc.Text(labels.Stats),
            ["empty"] = esc.Text(labels.Empty),
            ["generated_by"] = esc.Text(labels.GeneratedBy),
            ["editor"] = esc.Text(labels.Editor),
            ["triage"] = esc.Text(labels.Triage),
        };

        var scale = Math.Clamp(layout.FontScalePercent, 50, 200);
        var layoutObject = new ScriptObject
        {
            ["paper_size"] = paper.Name,
            ["page_size"] = paper.CssSize,
            ["page_width"] = paper.Width,
            ["page_height"] = paper.Height,
            ["columns"] = paper.Columns,
            ["font_scale_percent"] = scale,
            ["font_scale"] = (scale / 100.0).ToString("0.##", CultureInfo.InvariantCulture),
        };

        var global = new ScriptObject();
        global.SetValue("issue", issueObject, readOnly: true);
        global.SetValue("labels", labelsObject, readOnly: true);
        global.SetValue("layout", layoutObject, readOnly: true);
        global.Import("split_paragraphs", new Func<string?, ScriptArray>(text => new ScriptArray(SplitParagraphs(text))));
        return global;
    }

    /// <summary>
    /// Splits plain text into paragraphs at blank lines; line breaks inside a paragraph become spaces.
    /// </summary>
    public static IReadOnlyList<string> SplitParagraphs(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];

        var result = new List<string>();
        var current = new StringBuilder();
        foreach (var rawLine in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                Flush();
                continue;
            }

            if (current.Length > 0)
                current.Append(' ');
            current.Append(line);
        }

        Flush();
        return result;

        void Flush()
        {
            if (current.Length > 0)
                result.Add(current.ToString());
            current.Clear();
        }
    }

    private static ScriptObject Note(
        IssueNote note, bool isLead, Escaper esc, Func<string, string> hyphenate, IssueLabels labels, DateTimeOffset reference)
    {
        var paragraphs = SplitParagraphs(note.Text).Select(p => esc.Paragraph(hyphenate(p))).ToList();
        var sources = new ScriptArray();
        foreach (var s in note.Sources)
            sources.Add(Source(s, esc, labels, reference));

        return new ScriptObject
        {
            // The lead headline spans the page; hyphenating it only hurts.
            ["title"] = esc.Text(isLead ? note.Title : hyphenate(note.Title)),
            ["rubric"] = esc.Text(note.Rubric),
            ["text"] = string.Join(esc.ParagraphSeparator, paragraphs),
            ["paragraphs"] = new ScriptArray(paragraphs),
            ["importance"] = Math.Clamp(note.Importance, 1, 5),
            ["is_lead"] = isLead,
            ["sources"] = sources,
            ["source_count"] = note.Sources.Count,
        };
    }

    private static ScriptObject Source(IssueSource source, Escaper esc, IssueLabels labels, DateTimeOffset reference)
    {
        var uri = SafeUri(source.Url);
        return new ScriptObject
        {
            ["name"] = esc.Text(source.SourceName),
            ["title"] = string.IsNullOrWhiteSpace(source.Title) ? null : esc.Text(source.Title),
            ["url"] = uri is null ? null : esc.Url(uri),
            ["host"] = uri is null ? null : esc.Text(DisplayHost(uri)),
            ["time"] = esc.Text(labels.FormatSourceTime(source.PublishedAt, reference)),
            ["datetime_iso"] = Iso(labels.ToLocal(source.PublishedAt)),
        };
    }

    private static ScriptObject Stats(IssueStats stats, Escaper esc, IssueLabels labels)
    {
        var items = new ScriptArray();
        var parts = new List<string>();
        Add("collected", labels.StatCollected, stats.Collected);
        Add("filtered_by_rules", labels.StatFilteredByRules, stats.FilteredByRules);
        Add("ads_by_model", labels.StatAdsByModel, stats.AdsByModel);
        Add("skipped_by_model", labels.StatSkippedByModel, stats.SkippedByModel);
        Add("duplicates", labels.StatDuplicates, stats.Duplicates);
        Add("skipped_by_limits", labels.StatSkippedByLimits, stats.SkippedByLimits);
        Add("failed", labels.StatFailed, stats.Failed);
        Add("failed_sources", labels.StatFailedSources, stats.FailedSources);

        var line = string.Join(" · ", parts);
        if (line.Length > 0)
            line = labels.Culture.TextInfo.ToUpper(line[0]) + line[1..];

        return new ScriptObject
        {
            ["collected"] = stats.Collected,
            ["filtered_by_rules"] = stats.FilteredByRules,
            ["ads_by_model"] = stats.AdsByModel,
            ["skipped_by_model"] = stats.SkippedByModel,
            ["duplicates"] = stats.Duplicates,
            ["skipped_by_limits"] = stats.SkippedByLimits,
            ["failed"] = stats.Failed,
            ["failed_sources"] = stats.FailedSources,
            ["notes"] = stats.Notes,
            ["prompt_tokens"] = stats.PromptTokens,
            ["completion_tokens"] = stats.CompletionTokens,
            ["items"] = items,
            ["line"] = esc.Text(line),
        };

        void Add(string key, string label, int value)
        {
            if (value == 0)
                return;
            var number = value.ToString("N0", labels.Culture);
            items.Add(new ScriptObject
            {
                ["key"] = key,
                ["label"] = esc.Text(label),
                ["value"] = value,
                ["value_text"] = esc.Text(number),
            });
            parts.Add($"{label}: {number}");
        }
    }

    /// <summary>Only absolute http and https links are kept; anything else (javascript:, file:) is dropped.</summary>
    internal static Uri? SafeUri(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return null;
        return uri;
    }

    private static string DisplayHost(Uri uri)
    {
        var host = uri.Host;
        return host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
    }

    /// <summary>Two-letter-ish language tag safe for a <c>lang</c> attribute; <c>en</c> when unusable.</summary>
    internal static string SanitizeLanguage(string? language)
    {
        var tag = (language ?? "").Trim();
        if (tag.Length is 0 or > 35 || !tag.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            return "en";
        return tag.ToLowerInvariant();
    }

    private static string Iso(DateTimeOffset value) => value.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    /// <summary>Escaping rules of one template format.</summary>
    private abstract class Escaper
    {
        private static readonly Escaper HtmlEscaper = new HtmlRules();
        private static readonly Escaper MarkdownEscaper = new MarkdownRules();

        public static Escaper For(TemplateFormat format) => format == TemplateFormat.Html ? HtmlEscaper : MarkdownEscaper;

        /// <summary>Joins escaped paragraphs in <c>text</c>.</summary>
        public abstract string ParagraphSeparator { get; }

        /// <summary>Escapes inline text.</summary>
        public abstract string Text(string? value);

        /// <summary>Escapes a whole paragraph.</summary>
        public virtual string Paragraph(string value) => Text(value);

        /// <summary>Escapes a link target.</summary>
        public abstract string Url(Uri uri);

        protected static string StripControl(string value)
        {
            if (!value.Any(char.IsControl))
                return value;
            var sb = new StringBuilder(value.Length);
            foreach (var c in value)
                sb.Append(c is '\n' or '\t' ? ' ' : char.IsControl(c) ? '\0' : c);
            return sb.Replace("\0", "").ToString();
        }

        private sealed class HtmlRules : Escaper
        {
            public override string ParagraphSeparator => "\n\n";

            public override string Text(string? value)
            {
                if (string.IsNullOrEmpty(value))
                    return "";
                var s = StripControl(value);
                var sb = new StringBuilder(s.Length + 16);
                foreach (var c in s)
                {
                    sb.Append(c switch
                    {
                        '&' => "&amp;",
                        '<' => "&lt;",
                        '>' => "&gt;",
                        '"' => "&quot;",
                        '\'' => "&#39;",
                        _ => c.ToString(),
                    });
                }

                return sb.ToString();
            }

            public override string Url(Uri uri) => Text(uri.AbsoluteUri);
        }

        private sealed class MarkdownRules : Escaper
        {
            public override string ParagraphSeparator => "\n\n";

            public override string Text(string? value)
            {
                if (string.IsNullOrEmpty(value))
                    return "";
                var s = StripControl(value);
                var sb = new StringBuilder(s.Length + 8);
                foreach (var c in s)
                {
                    if (c is '\\' or '`' or '*' or '_' or '[' or ']' or '<' or '>' or '|')
                        sb.Append('\\');
                    sb.Append(c);
                }

                return sb.ToString();
            }

            public override string Paragraph(string value)
            {
                var s = Text(value);
                // A paragraph must not turn into a heading, a list item or a numbered list.
                if (s.Length > 0 && s[0] is '#' or '-' or '+' or '=')
                    return "\\" + s;
                var digits = 0;
                while (digits < s.Length && char.IsAsciiDigit(s[digits]))
                    digits++;
                if (digits > 0 && digits < s.Length && s[digits] is '.' or ')')
                    return s[..digits] + "\\" + s[digits..];
                return s;
            }

            public override string Url(Uri uri) =>
                uri.AbsoluteUri.Replace("(", "%28").Replace(")", "%29").Replace(" ", "%20").Replace("<", "%3C").Replace(">", "%3E");
        }
    }
}
