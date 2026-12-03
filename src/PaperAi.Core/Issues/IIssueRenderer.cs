using PaperAi.Core.Settings;

namespace PaperAi.Core.Issues;

/// <summary>Renders a stored issue with a template. Never calls the model.</summary>
/// <remarks>
/// <para>
/// Templates are Scriban. Every string in the model is already escaped for the template format
/// (HTML or Markdown), so templates print values as they are. Names:
/// </para>
/// <list type="bullet">
/// <item><c>issue</c>: <c>publication</c>, <c>language</c>, <c>number</c>, <c>number_text</c>, <c>date</c>,
/// <c>date_long</c>, <c>time</c>, <c>period</c>, <c>created_iso</c>, <c>period_from_iso</c>, <c>period_to_iso</c>,
/// <c>lead</c> (a note or null), <c>sections</c>, <c>note_count</c>, <c>is_empty</c>, <c>stats</c>.</item>
/// <item>section: <c>rubric</c>, <c>anchor</c>, <c>notes</c>, <c>note_count</c>.</item>
/// <item>note: <c>title</c>, <c>rubric</c>, <c>text</c>, <c>paragraphs</c>, <c>importance</c> (1–5), <c>is_lead</c>,
/// <c>sources</c>, <c>source_count</c>.</item>
/// <item>source: <c>name</c>, <c>title</c>, <c>url</c> (http/https only, else null), <c>host</c>, <c>time</c>,
/// <c>datetime_iso</c>.</item>
/// <item><c>issue.stats</c>: raw counters (<c>collected</c>, <c>filtered_by_rules</c>, <c>ads_by_model</c>,
/// <c>skipped_by_model</c>, <c>duplicates</c>, <c>skipped_by_limits</c>, <c>failed</c>, <c>failed_sources</c>,
/// <c>notes</c>, <c>prompt_tokens</c>, <c>completion_tokens</c>), <c>items</c> (non-zero counters with
/// <c>key</c>, <c>label</c>, <c>value</c>, <c>value_text</c>) and <c>line</c> (the same as one sentence).</item>
/// <item><c>labels</c>: <c>language</c>, <c>lead</c>, <c>sources</c>, <c>source</c>, <c>period</c>, <c>contents</c>,
/// <c>stats</c>, <c>empty</c>, <c>generated_by</c>.</item>
/// <item><c>layout</c>: <c>paper_size</c> (A4, A5, Letter), <c>page_size</c> (CSS keyword), <c>page_width</c>,
/// <c>page_height</c>, <c>columns</c> (suggested for multi-column templates), <c>font_scale_percent</c>,
/// <c>font_scale</c> (invariant decimal, e.g. <c>1.15</c>).</item>
/// <item><c>split_paragraphs(text)</c>: splits text at blank lines.</item>
/// </list>
/// </remarks>
public interface IIssueRenderer
{
    /// <summary>Renders the issue with any template and returns the result.</summary>
    /// <param name="issue">Issue data.</param>
    /// <param name="issueId">Issue number shown in the masthead.</param>
    /// <param name="templateId">Template folder name.</param>
    /// <param name="layout">Paper size, font scale and publication name.</param>
    /// <param name="ct">Cancels rendering.</param>
    /// <exception cref="TemplateNotFoundException">No such template.</exception>
    /// <exception cref="TemplateRenderException">The template has syntax or runtime errors.</exception>
    Task<string> RenderTextAsync(IssueData issue, long issueId, string templateId, IssueSettings layout, CancellationToken ct);

    /// <summary>
    /// Renders an HTML template into <c>&lt;render folder&gt;/&lt;template&gt;/issue-&lt;id&gt;.html</c>, copies the
    /// template's assets next to it, and returns the full path of the HTML file.
    /// </summary>
    /// <exception cref="TemplateNotFoundException">No such template.</exception>
    /// <exception cref="TemplateRenderException">The template has errors.</exception>
    /// <exception cref="InvalidOperationException">The template does not produce HTML.</exception>
    Task<string> RenderHtmlFileAsync(IssueData issue, long issueId, string templateId, IssueSettings layout, CancellationToken ct);
}

/// <summary>A template could not be parsed or failed while rendering.</summary>
public sealed class TemplateRenderException(string templateId, string message, Exception? inner = null)
    : Exception(message, inner)
{
    /// <summary>The template that failed.</summary>
    public string TemplateId { get; } = templateId;
}
