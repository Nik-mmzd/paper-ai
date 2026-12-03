namespace PaperAi.Core.Issues;

/// <summary>
/// A finished issue as structured data. Produced once by the model and stored; every template
/// (newspaper, digest, Markdown) renders from it without calling the model again.
/// </summary>
public sealed record IssueData
{
    /// <summary>
    /// Number of the issue within its edition; <c>null</c> for issues made before editions, whose number is their id.
    /// </summary>
    public long? Number { get; init; }

    /// <summary>Publication name for the masthead.</summary>
    public required string PublicationName { get; init; }

    /// <summary>Issue language, a two-letter code (<c>ru</c>, <c>en</c>).</summary>
    public required string Language { get; init; }

    /// <summary>When the issue was assembled.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Start of the covered period.</summary>
    public required DateTimeOffset PeriodFrom { get; init; }

    /// <summary>End of the covered period.</summary>
    public required DateTimeOffset PeriodTo { get; init; }

    /// <summary>The main story, shown above everything else. It is not repeated in <see cref="Sections"/>.</summary>
    public IssueNote? Lead { get; init; }

    /// <summary>Sections in rubric order; empty sections are omitted.</summary>
    public required IReadOnlyList<IssueSection> Sections { get; init; }

    /// <summary>Run statistics.</summary>
    public required IssueStats Stats { get; init; }

    /// <summary>Model that wrote the notes; credited as the editor-in-chief in the imprint.</summary>
    public string? EditorModel { get; init; }

    /// <summary>Model that selected and summarized posts, when it differs from <see cref="EditorModel"/>.</summary>
    public string? TriageModel { get; init; }
}

/// <summary>A rubric with its notes, most important first.</summary>
public sealed record IssueSection(string Rubric, IReadOnlyList<IssueNote> Notes);

/// <summary>One note of the issue; may merge several posts about the same event.</summary>
/// <param name="Rubric">Rubric the note belongs to.</param>
/// <param name="Title">Headline.</param>
/// <param name="Text">Body, plain text; paragraphs are separated by a blank line.</param>
/// <param name="Importance">1 (minor) to 5 (top story).</param>
/// <param name="Sources">Posts the note is based on.</param>
public sealed record IssueNote(string Rubric, string Title, string Text, int Importance, IReadOnlyList<IssueSource> Sources);

/// <summary>A post a note is based on.</summary>
/// <param name="SourceName">Display name of the source (feed or channel).</param>
/// <param name="Url">Link to the post or article, if any.</param>
/// <param name="Title">Original headline, if any.</param>
/// <param name="PublishedAt">Publication time of the post.</param>
public sealed record IssueSource(string SourceName, string? Url, string? Title, DateTimeOffset PublishedAt);

/// <summary>What happened during the run that produced the issue.</summary>
public sealed record IssueStats
{
    /// <summary>Posts in the window considered for this issue.</summary>
    public int Collected { get; init; }

    /// <summary>Posts dropped by free rules (erid, phrases, links).</summary>
    public int FilteredByRules { get; init; }

    /// <summary>Posts the model marked as ads.</summary>
    public int AdsByModel { get; init; }

    /// <summary>Posts the model found not worth including.</summary>
    public int SkippedByModel { get; init; }

    /// <summary>Posts merged into other notes as repeats.</summary>
    public int Duplicates { get; init; }

    /// <summary>Posts left out because of volume limits (the freshest are kept).</summary>
    public int SkippedByLimits { get; init; }

    /// <summary>Posts that failed processing and stay queued for the next run.</summary>
    public int Failed { get; init; }

    /// <summary>Notes in the issue, including the lead.</summary>
    public int Notes { get; init; }

    /// <summary>Sources that failed to fetch.</summary>
    public int FailedSources { get; init; }

    /// <summary>Prompt tokens spent.</summary>
    public long PromptTokens { get; init; }

    /// <summary>Completion tokens spent.</summary>
    public long CompletionTokens { get; init; }

    /// <summary>Money spent on the model, US dollars; <c>null</c> when some prices were unknown.</summary>
    public decimal? CostUsd { get; init; }
}
