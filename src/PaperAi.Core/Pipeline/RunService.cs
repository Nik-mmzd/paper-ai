using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using PaperAi.Core.Issues;
using PaperAi.Core.Llm;
using PaperAi.Core.Output;
using PaperAi.Core.Rules;
using PaperAi.Core.Settings;
using PaperAi.Core.Sources;
using PaperAi.Core.Storage;
using PaperAi.Plugins;

namespace PaperAi.Core.Pipeline;

/// <summary>Runs the whole pipeline: collect, filter, summarize, compose, publish.</summary>
public sealed class RunService(
    ISettingsStore settingsStore,
    SourceRepository sources,
    ItemRepository items,
    IssueRepository issues,
    RunRepository runs,
    ISourceCatalog catalog,
    IFullTextFetcher fullText,
    ILlmClientFactory llmFactory,
    IEnumerable<IIssueOutput> outputs,
    TimeProvider time,
    ILogger<RunService> logger)
{
    private const int SourceParallelism = 4;
    private const int FullTextParallelism = 4;
    private const int ConsecutiveFailuresToStop = 3;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile string? _runningEditionId;

    /// <summary>Whether a run is in progress.</summary>
    public bool IsRunning => _gate.CurrentCount == 0;

    /// <summary>The edition of the run in progress; <c>null</c> when none runs.</summary>
    public string? RunningEditionId => _runningEditionId;

    /// <summary>
    /// Runs once on the thread pool, so a caller on a UI thread stays responsive. Only one run may be active;
    /// a second call throws <see cref="InvalidOperationException"/>.
    /// </summary>
    public async Task<RunOutcome> RunAsync(RunOptions options, IProgress<RunProgress>? progress, CancellationToken ct)
    {
        if (!await _gate.WaitAsync(0, ct))
            throw new InvalidOperationException("A run is already in progress.");
        try
        {
            return await Task.Run(() => RunCoreAsync(options, progress, ct), ct);
        }
        finally
        {
            _runningEditionId = null;
            _gate.Release();
        }
    }

    private async Task<RunOutcome> RunCoreAsync(RunOptions options, IProgress<RunProgress>? progress, CancellationToken ct)
    {
        var settings = settingsStore.Get();
        var edition = options.EditionId is null
            ? settings.Editions[0]
            : settings.FindEdition(options.EditionId) ?? throw new KeyNotFoundException($"The edition '{options.EditionId}' does not exist.");
        _runningEditionId = edition.Id;
        var now = time.GetUtcNow();
        var (from, to) = options.Mode == RunMode.Period
            ? (options.From ?? throw new ArgumentException("Period mode needs a start.", nameof(options)), options.To ?? now)
            : (now.AddHours(-edition.Collection.LookbackHours), now);

        var counters = new RunCounters();
        var usage = new UsageMeter();
        var runId = await runs.StartAsync(edition.Id, options.Trigger, options.Mode, from, to, ct);
        logger.LogInformation("Run {RunId} of the edition {Edition} ({EditionId}) started: {Mode} {From:o} – {To:o}",
            runId, edition.Name, edition.Id, options.Mode, from, to);

        try
        {
            var result = await ExecuteAsync(runId, options, settings, edition, from, to, counters, usage, progress, ct);
            var spent = usage.Snapshot();
            await runs.FinishAsync(runId, result.Status, result.Error, counters.ToJson(), spent, result.IssueId);
            logger.LogInformation("Run {RunId} finished: {Status}, issue {IssueId}, counters {Counters}, tokens {Prompt}/{Completion}, cost ${Cost}{Partial}",
                runId, result.Status, result.IssueId, counters.ToJson(), spent.PromptTokens, spent.CompletionTokens, spent.CostUsd,
                spent.CostComplete ? "" : " (some prices unknown)");
            return result with { Usage = spent, StoppedByBudget = usage.BudgetExceeded, EditionId = edition.Id, EditionName = edition.Name };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await runs.FinishAsync(runId, RunStatus.Cancelled, null, counters.ToJson(), usage.Snapshot(), null);
            logger.LogInformation("Run {RunId} cancelled", runId);
            return new RunOutcome(runId, RunStatus.Cancelled, null, null, counters, null, [])
            {
                Usage = usage.Snapshot(), EditionId = edition.Id, EditionName = edition.Name,
            };
        }
        catch (Exception e)
        {
            logger.LogError(e, "Run {RunId} failed", runId);
            await runs.FinishAsync(runId, RunStatus.Failed, e.Message, counters.ToJson(), usage.Snapshot(), null);
            return new RunOutcome(runId, RunStatus.Failed, null, null, counters, e.Message, [])
            {
                Usage = usage.Snapshot(), EditionId = edition.Id, EditionName = edition.Name,
            };
        }
    }

    private async Task<RunOutcome> ExecuteAsync(
        long runId, RunOptions options, AppSettings settings, Edition edition, DateTimeOffset from, DateTimeOffset to,
        RunCounters counters, UsageMeter usage, IProgress<RunProgress>? progress, CancellationToken ct)
    {
        progress = progress is null ? null : new UsageReportingProgress(progress, usage);
        await catalog.InitializeAsync(ct);
        var sourceList = await sources.ListForEditionAsync(edition.Id, ct);
        var sourceNames = sourceList.ToDictionary(s => s.Id, s => s.Name);
        var limits = RunLimits.For(options, edition.Collection, from, to);
        if (options.Mode == RunMode.Period)
            logger.LogInformation("Period limits: {Selection}, ×{Multiplier}: read {ReadPerSource} per source and {ReadPerRun} per run, issue {IssuePerSource} per source and {IssueNews} news",
                options.Selection, limits.Multiplier, limits.ReadPerSource, limits.ReadPerRun, limits.IssuePerSource, limits.IssueNews);

        // 1–2. Window and collection.
        await CollectAsync(sourceList.Where(s => s.Enabled).ToList(), options.Mode, from, to, limits.FetchPerSource, edition, counters, progress, ct);

        // Posts of the window not yet consumed by an issue of the edition (all posts in period mode), freshest first
        // within limits. Posts of disabled sources fetched earlier still count.
        var window = await items.GetWindowAsync(edition.Id, from, to, includeIssued: options.Mode == RunMode.Period, ct);
        var selected = ApplyLimits(window, limits.ReadPerSource, limits.ReadPerRun, limits.Days);
        counters.Candidates = window.Count;
        counters.SkippedByLimits = window.Count - selected.Count;

        // 3. Threads.
        progress?.Report(new RunProgress(RunStage.Filtering, 0, selected.Count));
        var depth = edition.Collection.ThreadDepth;
        var context = depth > 0 ? await LoadAncestorsAsync(selected, depth, ct) : [];
        var stories = ThreadAssembler.Build(selected, context, depth).ToList();
        counters.Stories = stories.Count;

        var roles = new Dictionary<long, string>();
        void SetRole(Story story, string role)
        {
            foreach (var item in story.NewsItems)
                roles[item.Id] = role;
        }

        // 4. Free rules.
        var engine = new RuleEngine(settings.Filters);
        foreach (var error in engine.Errors)
            logger.LogWarning("Invalid filter pattern ignored: {Error}", error);
        var verdicts = engine.Evaluate(stories);
        await items.SaveRuleVerdictsAsync(
            verdicts.Select(kv => (kv.Key, kv.Value.IsAd ? RuleVerdict.AdValue : RuleVerdict.PassValue, kv.Value.Reason)).ToList(), ct);

        var passing = new List<Story>();
        foreach (var story in stories)
        {
            if (verdicts[story.Items[0].Id].IsAd || verdicts[story.Anchor.Id].IsAd)
            {
                SetRole(story, IssueItemRoles.AdByRule);
                counters.AdsByRules += story.NewsItems.Count();
                continue;
            }

            var adMembers = story.Items.Where(i => verdicts[i.Id].IsAd).Select(i => i.Id).ToHashSet();
            if (adMembers.Count > 0)
            {
                foreach (var id in adMembers.Where(id => !story.ContextIds.Contains(id)))
                {
                    roles[id] = IssueItemRoles.AdByRule;
                    counters.AdsByRules++;
                }

                story.Remove(adMembers);
            }

            passing.Add(story);
        }

        // 5. Full text.
        var exclusions = sourceList.ToDictionary(
            s => s.Id, s => FullTextFetcher.ParseExpressions(s.Settings.Get(CoreSourceSettings.FullTextExclude)));
        await FetchFullTextsAsync(passing, exclusions, counters, progress, ct);

        // 6. Per-story analysis with the cheap model.
        var analysisPreset = settings.AnalysisPreset(edition);
        var compositionPreset = settings.CompositionPreset(edition);
        var limiter = new AdaptiveLimiter(options.MaxParallelRequests ?? analysisPreset.MaxParallelRequests, time);
        var budget = await ComputeBudgetAsync(settings, ct);
        ILlmClient Limit(ILlmClient client) =>
            budget is { } b ? new BudgetedLlmClient(client, usage, b.Allowance, b.Description) : client;
        var cheap = Limit(await llmFactory.CreateAsync(analysisPreset, limiter, ct));
        var analyzer = new StoryAnalyzer(cheap, edition.Content.EditorialInstructions, edition.Content.IssueLanguage,
            edition.Content.Rubrics, edition.Collection.MaxTextChars, usage, logger);
        var cache = await items.GetAnalysesAsync(passing.Select(s => s.Anchor.Id).ToList(), ct);
        var (kept, llmError) = await AnalyzeAsync(passing, analyzer, cache, edition.Id, sourceNames, counters, roles, progress, ct);

        // 7. Issue limits by importance and obvious repeats. When the model step stopped early nothing is cut:
        // everything stays queued for the next run.
        void Cut(AnalyzedStory story)
        {
            SetRole(story.Story, IssueItemRoles.Cut);
            counters.CutByImportance += story.Story.NewsItems.Count();
        }

        if (llmError is null)
        {
            var (perSource, cutBySource) = ImportanceSelector.PerSource(kept, limits.IssuePerSource, limits.Days);
            cutBySource.ForEach(Cut);
            kept = perSource;
        }

        var groups = DuplicateDetector.Group(kept);
        if (llmError is null)
        {
            var (inIssue, cutByIssue) = ImportanceSelector.PerIssue(groups, limits.IssueNews, limits.Days);
            foreach (var g in cutByIssue)
            {
                Cut(g.Main);
                foreach (var repeat in g.Repeats)
                    Cut(repeat);
            }

            groups = inIssue;
        }

        foreach (var g in groups)
        {
            foreach (var repeat in g.Repeats)
            {
                SetRole(repeat.Story, IssueItemRoles.Duplicate);
                counters.Duplicates += repeat.Story.NewsItems.Count();
            }
        }

        // 8. Composition with the strong model, per rubric.
        var notesByRubric = new Dictionary<string, List<ComposedNote>>(StringComparer.Ordinal);
        var rubricTitles = new Dictionary<string, string>(StringComparer.Ordinal);
        if (groups.Count > 0 && llmError is null)
        {
            // Another preset gets its own limiter: its provider has its own limits.
            var strong = compositionPreset.Id == analysisPreset.Id
                ? cheap
                : Limit(await llmFactory.CreateAsync(compositionPreset,
                    new AdaptiveLimiter(options.MaxParallelRequests ?? compositionPreset.MaxParallelRequests, time), ct));
            var headlines = options.Mode == RunMode.SinceLastRun && edition.Collection.DedupMemoryDays > 0
                ? await issues.GetRecentHeadlinesAsync(edition.Id, time.GetUtcNow().AddDays(-edition.Collection.DedupMemoryDays), ct)
                : [];
            var composer = new RubricComposer(strong, edition.Content.EditorialInstructions, edition.Content.IssueLanguage,
                edition.Content.CompositionBudgetChars, usage, logger);
            llmError = await ComposeAsync(groups, edition.Content.Rubrics, headlines, composer, notesByRubric, rubricTitles, counters, roles, progress, ct);
        }
        else if (llmError is not null)
        {
            // Analysis stopped early; everything kept so far stays queued for the next run.
            foreach (var g in groups)
            {
                SetRole(g.Main.Story, "");
                foreach (var r in g.Repeats)
                    SetRole(r.Story, "");
            }
        }

        // 9. Issue.
        progress?.Report(new RunProgress(RunStage.Publishing, 0, 0));
        var notesCount = notesByRubric.Values.Sum(n => n.Count);
        counters.Notes = notesCount;
        counters.Purged = await items.PurgeAsync(time.GetUtcNow().AddDays(-settings.General.CacheTtlDays), ct);

        if (notesCount == 0)
        {
            var status = llmError is null ? RunStatus.Empty : RunStatus.Failed;
            return new RunOutcome(runId, status, null, null, counters, llmError, []);
        }

        // The edition may have been deleted while the run was starting; its issue would belong to nothing.
        if (settingsStore.Get().FindEdition(edition.Id) is null)
            throw new InvalidOperationException($"The edition '{edition.Name}' was deleted during the run.");

        var draft = BuildIssue(settings, edition, from, to, notesByRubric, rubricTitles, counters, usage);
        var consumed = roles.Where(kv => kv.Value.Length > 0).Select(kv => (kv.Key, kv.Value)).ToList();
        var (issueId, issue) = await issues.CreateAsync(runId, edition.Id, options.Mode, options.Trigger, draft, consumed, ct);
        logger.LogInformation("Issue {IssueId} (number {Number} of the edition) created with {Notes} notes", issueId, issue.Number, notesCount);

        var results = options.WriteOutputs ? await WriteOutputsAsync(issueId, issue, edition, options.Trigger, ct) : [];
        return new RunOutcome(runId, RunStatus.Succeeded, issueId, issue, counters, llmError, results);
    }

    private async Task CollectAsync(
        IReadOnlyList<SourceRecord> enabled, RunMode mode, DateTimeOffset notBefore, DateTimeOffset notAfter, int maxItems,
        Edition edition, RunCounters counters, IProgress<RunProgress>? progress, CancellationToken ct)
    {
        counters.Sources = enabled.Count;
        var done = 0;
        progress?.Report(new RunProgress(RunStage.Collecting, 0, enabled.Count));
        await Parallel.ForEachAsync(enabled, new ParallelOptions { MaxDegreeOfParallelism = SourceParallelism, CancellationToken = ct },
            async (source, token) =>
            {
                var plugin = catalog.Find(source.PluginId);
                try
                {
                    if (plugin is null)
                        throw new InvalidOperationException($"Plugin '{source.PluginId}' is not installed.");

                    var request = new FetchRequest(
                        mode == RunMode.SinceLastRun ? source.Cursor : null,
                        notBefore,
                        maxItems,
                        edition.Collection.ThreadDepth)
                    {
                        NotAfter = mode == RunMode.Period ? notAfter : null,
                    };
                    var result = await plugin.FetchAsync(source.ToConfig(), request, token);
                    var added = await items.UpsertAsync(source.Id, result.Items, token);

                    // The cursor moves right after the posts are saved; period runs do not move it. The cursor is
                    // the source's, shared by the editions: the posts are stored once and every edition takes them
                    // from the database.
                    if (mode == RunMode.SinceLastRun && result.NewCursor is not null)
                        await sources.UpdateCursorAsync(source.Id, result.NewCursor, token);
                    await sources.RecordFetchAsync(source.Id, true, null, result.Items.Count, token);
                    lock (counters)
                    {
                        counters.Fetched += result.Items.Count;
                        counters.NewItems += added;
                    }

                    logger.LogInformation("Source {SourceId} '{Name}': {Count} items, {New} new", source.Id, source.Name, result.Items.Count, added);
                }
                catch (Exception e) when (!token.IsCancellationRequested)
                {
                    // One source failing does not stop the run and does not touch its cursor.
                    logger.LogWarning(e, "Source {SourceId} '{Name}' failed", source.Id, source.Name);
                    lock (counters)
                        counters.FailedSources++;
                    await sources.RecordFetchAsync(source.Id, false, Shorten(e.Message), 0, CancellationToken.None);
                }

                progress?.Report(new RunProgress(RunStage.Collecting, Interlocked.Increment(ref done), enabled.Count, source.Name));
            });
    }

    /// <summary>
    /// How much this run may spend: the per-run limit, or what is left of the 30-day limit, whichever is smaller.
    /// <c>null</c> when no limit is set.
    /// </summary>
    private async Task<(decimal Allowance, string Description)?> ComputeBudgetAsync(AppSettings settings, CancellationToken ct)
    {
        var perRun = settings.Model.MaxCostPerRunUsd;
        var perMonth = settings.Model.MaxCostPer30DaysUsd;
        if (perRun is null && perMonth is null)
            return null;

        (decimal Allowance, string Description)? budget = perRun is { } r
            ? (r, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"${r:0.##} per run"))
            : null;
        if (perMonth is { } m)
        {
            var spent = (await runs.GetUsageSinceAsync(time.GetUtcNow().AddDays(-30), ct)).CostUsd;
            var left = Math.Max(0, m - spent);
            if (budget is null || left < budget.Value.Allowance)
                budget = (left, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"${m:0.##} per 30 days, ${spent:0.####} already spent"));
        }

        logger.LogInformation("Spending allowance for this run: ${Allowance} ({Limit})", budget!.Value.Allowance, budget.Value.Description);
        return budget;
    }

    /// <summary>
    /// Read limits: the freshest posts of each source, then of the run; with the days of a period, the freshest of
    /// every day in turns. The result is freshest first.
    /// </summary>
    internal static List<StoredItem> ApplyLimits(IReadOnlyList<StoredItem> window, int perSource, int perRun, PeriodDays? days = null)
    {
        static IEnumerable<StoredItem> Freshest(IEnumerable<StoredItem> items) =>
            items.OrderByDescending(i => i.PublishedAt).ThenByDescending(i => i.Id);
        IEnumerable<StoredItem> Pick(IEnumerable<StoredItem> items) =>
            days is null ? Freshest(items) : days.Spread(items, i => i.PublishedAt, Freshest);

        var perSourcePicked = window.GroupBy(i => i.SourceId).SelectMany(g => Pick(g).Take(perSource));
        return Freshest(Pick(perSourcePicked).Take(perRun)).ToList();
    }

    private async Task<List<StoredItem>> LoadAncestorsAsync(IReadOnlyList<StoredItem> selected, int depth, CancellationToken ct)
    {
        var known = selected.Select(i => (i.SourceId, i.ExternalId)).ToHashSet();
        var result = new List<StoredItem>();
        var frontier = selected.Where(i => i.ReplyToExternalId is not null).ToList();
        for (var level = 0; level < depth && frontier.Count > 0; level++)
        {
            var next = new List<StoredItem>();
            foreach (var group in frontier.GroupBy(i => i.SourceId))
            {
                var wanted = group.Select(i => i.ReplyToExternalId!).Where(id => !known.Contains((group.Key, id))).Distinct().ToList();
                foreach (var parent in await items.GetByExternalIdsAsync(group.Key, wanted, ct))
                {
                    if (known.Add((parent.SourceId, parent.ExternalId)))
                    {
                        result.Add(parent);
                        if (parent.ReplyToExternalId is not null)
                            next.Add(parent);
                    }
                }
            }

            frontier = next;
        }

        return result;
    }

    private async Task FetchFullTextsAsync(
        List<Story> stories, IReadOnlyDictionary<long, IReadOnlyList<string>> exclusions, RunCounters counters,
        IProgress<RunProgress>? progress, CancellationToken ct)
    {
        var todo = stories.Where(s => s.Anchor is { NeedsFullText: true, Url: not null, FullTextStatus: null }).ToList();
        if (todo.Count == 0)
            return;

        var done = 0;
        progress?.Report(new RunProgress(RunStage.FullText, 0, todo.Count));
        await Parallel.ForEachAsync(todo, new ParallelOptions { MaxDegreeOfParallelism = FullTextParallelism, CancellationToken = ct },
            async (story, token) =>
            {
                var anchor = story.Anchor;
                try
                {
                    var result = await fullText.FetchAsync(anchor.Url!, exclusions.GetValueOrDefault(anchor.SourceId, []), token);
                    var text = result.Text;
                    var status = result.Outcome switch
                    {
                        FullTextOutcome.Ok => FullTextStatuses.Ok,
                        FullTextOutcome.Blocked => FullTextStatuses.Blocked,
                        _ => FullTextStatuses.Failed,
                    };
                    await items.SaveFullTextAsync(anchor.Id, text, status, token);
                    lock (story)
                        story.Replace(anchor with { FullText = text, FullTextStatus = status });
                    lock (counters)
                    {
                        if (text is not null)
                            counters.FullTextFetched++;
                        else
                            counters.FullTextFailed++;
                        if (result.Outcome == FullTextOutcome.Blocked)
                            counters.FullTextBlocked++;
                    }
                }
                catch (Exception e) when (!token.IsCancellationRequested)
                {
                    // Network trouble is not recorded, so the next run tries again.
                    logger.LogInformation("Full text of item {ItemId} not downloaded: {Error}", anchor.Id, e.Message);
                    lock (counters)
                        counters.FullTextFailed++;
                }

                progress?.Report(new RunProgress(RunStage.FullText, Interlocked.Increment(ref done), todo.Count));
            });
    }

    private async Task<(List<AnalyzedStory> Kept, string? Error)> AnalyzeAsync(
        List<Story> stories, StoryAnalyzer analyzer, AnalysisCache cache, string editionId, IReadOnlyDictionary<long, string> sourceNames,
        RunCounters counters, Dictionary<long, string> roles, IProgress<RunProgress>? progress, CancellationToken ct)
    {
        var kept = new ConcurrentBag<AnalyzedStory>();
        var outcomes = new ConcurrentDictionary<long, string>();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        string? stopReason = null;
        var consecutiveFailures = 0;
        var done = 0;
        progress?.Report(new RunProgress(RunStage.Analyzing, 0, stories.Count));

        var tasks = stories.Select(async story =>
        {
            var sourceName = sourceNames.GetValueOrDefault(story.SourceId, "?");
            try
            {
                stop.Token.ThrowIfCancellationRequested();
                var outcome = await analyzer.AnalyzeAsync(story, sourceName, cache, stop.Token);
                Interlocked.Exchange(ref consecutiveFailures, 0);
                if (outcome.Analysis is null)
                {
                    lock (counters)
                        counters.Failed += story.NewsItems.Count();
                    return;
                }

                // An answer reused from another edition is stored for this one too: its "Left out" list reads it.
                if (!outcome.FromCache || !cache.IsStoredFor(story.Anchor.Id, editionId, outcome.Hash))
                    await items.SaveAnalysisAsync(story.Anchor.Id, editionId, outcome.Hash, outcome.Analysis.Verdict, outcome.Analysis.ToJson(), ct);

                lock (counters)
                {
                    if (outcome.FromCache)
                        counters.AnalysisCached++;
                    else
                        counters.Analyzed++;
                }

                switch (outcome.Analysis.Verdict)
                {
                    case Verdicts.Ad:
                        lock (counters)
                            counters.AdsByModel += story.NewsItems.Count();
                        foreach (var item in story.NewsItems)
                            outcomes[item.Id] = IssueItemRoles.AdByModel;
                        break;
                    case Verdicts.Skip:
                        lock (counters)
                            counters.SkippedByModel += story.NewsItems.Count();
                        foreach (var item in story.NewsItems)
                            outcomes[item.Id] = IssueItemRoles.Skip;
                        break;
                    default:
                        kept.Add(new AnalyzedStory(story, outcome.Analysis, sourceName));
                        break;
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                lock (counters)
                    counters.Failed += story.NewsItems.Count();
            }
            catch (LlmException e)
            {
                lock (counters)
                    counters.Failed += story.NewsItems.Count();
                var failures = Interlocked.Increment(ref consecutiveFailures);
                logger.LogWarning("Analysis of item {ItemId} failed: {Error}", story.Anchor.Id, e.Message);
                if (e is LlmRateLimitException or LlmBudgetExceededException || failures >= ConsecutiveFailuresToStop)
                {
                    Interlocked.CompareExchange(ref stopReason, e.Message, null);
                    await stop.CancelAsync();
                }
            }
            finally
            {
                progress?.Report(new RunProgress(RunStage.Analyzing, Interlocked.Increment(ref done), stories.Count));
            }
        });
        await Task.WhenAll(tasks);
        ct.ThrowIfCancellationRequested();

        foreach (var (id, role) in outcomes)
            roles[id] = role;
        return (kept.OrderByDescending(k => k.Story.Anchor.PublishedAt).ToList(), stopReason);
    }

    private async Task<string?> ComposeAsync(
        IReadOnlyList<DuplicateGroup> groups, IReadOnlyList<string> rubrics, IReadOnlyList<string> headlines,
        RubricComposer composer, Dictionary<string, List<ComposedNote>> notesByRubric, Dictionary<string, string> rubricTitles,
        RunCounters counters, Dictionary<long, string> roles, IProgress<RunProgress>? progress, CancellationToken ct)
    {
        var byRubric = groups.GroupBy(g => g.Main.Analysis.Rubric).ToDictionary(g => g.Key, g => g.ToList());
        var order = rubrics.Where(byRubric.ContainsKey).ToList();
        string? error = null;
        var done = 0;
        progress?.Report(new RunProgress(RunStage.Composing, 0, order.Count));

        foreach (var rubric in order)
        {
            var rubricGroups = byRubric[rubric];
            if (error is not null)
            {
                // Stopped by the provider: leave the rest queued.
                counters.RubricsFailed++;
                foreach (var g in rubricGroups)
                    ClearRoles(g, roles);
                continue;
            }

            try
            {
                var result = await composer.ComposeAsync(rubric, rubricGroups, headlines, ct);
                notesByRubric[rubric] = result.Notes.ToList();
                if (result.Title is not null)
                    rubricTitles[rubric] = result.Title;
                foreach (var note in result.Notes)
                {
                    foreach (var g in note.Groups)
                    {
                        foreach (var item in g.Main.Story.NewsItems)
                            roles[item.Id] = IssueItemRoles.Note;
                    }
                }

                foreach (var g in result.Dropped)
                {
                    foreach (var item in g.Main.Story.NewsItems)
                        roles[item.Id] = IssueItemRoles.Dropped;
                    counters.Dropped += g.Main.Story.NewsItems.Count();
                }

                if (result.Failed.Count > 0)
                {
                    counters.RubricsFailed++;
                    foreach (var g in result.Failed)
                    {
                        ClearRoles(g, roles);
                        counters.Failed += g.Main.Story.NewsItems.Count() + g.Repeats.Sum(r => r.Story.NewsItems.Count());
                    }
                }
            }
            catch (LlmException e)
            {
                logger.LogWarning("Composition of rubric {Rubric} failed: {Error}", rubric, e.Message);
                counters.RubricsFailed++;
                foreach (var g in rubricGroups)
                {
                    ClearRoles(g, roles);
                    counters.Failed += g.Main.Story.NewsItems.Count() + g.Repeats.Sum(r => r.Story.NewsItems.Count());
                }

                if (e is LlmRateLimitException or LlmBudgetExceededException)
                    error = e.Message;
            }

            progress?.Report(new RunProgress(RunStage.Composing, ++done, order.Count, rubric));
        }

        return error;
    }

    /// <summary>Posts of a group that could not be composed stay queued: no role means not consumed.</summary>
    private static void ClearRoles(DuplicateGroup g, Dictionary<long, string> roles)
    {
        foreach (var item in g.Main.Story.NewsItems.Concat(g.Repeats.SelectMany(r => r.Story.NewsItems)))
            roles[item.Id] = "";
    }

    private IssueData BuildIssue(
        AppSettings settings, Edition edition, DateTimeOffset from, DateTimeOffset to,
        Dictionary<string, List<ComposedNote>> notesByRubric, IReadOnlyDictionary<string, string> rubricTitles, RunCounters counters, UsageMeter usage)
    {
        var rubrics = edition.Content.Rubrics;
        var all = rubrics
            .Where(notesByRubric.ContainsKey)
            .SelectMany(r => notesByRubric[r].Select((n, index) => (Rubric: r, Note: n, Index: index)))
            .ToList();

        var lead = all
            .OrderByDescending(x => x.Note.Importance)
            .ThenByDescending(x => x.Note.Groups.Sum(g => 1 + g.Repeats.Count))
            .ThenBy(x => rubrics.IndexOf(x.Rubric))
            .ThenBy(x => x.Index)
            .First();

        // Rubrics stay keyed by the configured names; the issue shows them in its language when the model gave a title.
        string Display(string rubric) => rubricTitles.GetValueOrDefault(rubric, rubric);

        IssueNote ToIssueNote(string rubric, ComposedNote note) => new(
            Display(rubric), note.Title, note.Text, note.Importance,
            note.Groups
                .SelectMany(g => g.Repeats.Prepend(g.Main))
                .Select(s => new IssueSource(s.SourceName, s.Story.Anchor.Url, s.Story.Anchor.Title ?? s.Analysis.Title, s.Story.Anchor.PublishedAt))
                .GroupBy(s => s.Url ?? s.SourceName + "\u001f" + s.Title)
                .Select(g => g.First())
                .OrderBy(s => s.PublishedAt)
                .ToList());

        var sections = rubrics
            .Where(notesByRubric.ContainsKey)
            .Select(r => new IssueSection(Display(r), notesByRubric[r]
                .Select((n, index) => (Note: n, Index: index))
                .Where(x => !(r == lead.Rubric && x.Index == lead.Index))
                .OrderByDescending(x => x.Note.Importance).ThenBy(x => x.Index)
                .Select(x => ToIssueNote(r, x.Note))
                .ToList()))
            .Where(s => s.Notes.Count > 0)
            .ToList();

        return new IssueData
        {
            PublicationName = edition.Issue.PickPublicationName(Random.Shared),
            EditorModel = settings.CompositionPreset(edition).Model,
            TriageModel = settings.CompositionPreset(edition).Model == settings.AnalysisPreset(edition).Model ? null : settings.AnalysisPreset(edition).Model,
            Language = edition.Content.IssueLanguage,
            CreatedAt = time.GetUtcNow(),
            PeriodFrom = from,
            PeriodTo = to,
            Lead = ToIssueNote(lead.Rubric, lead.Note),
            Sections = sections,
            Stats = new IssueStats
            {
                Collected = counters.Candidates,
                FilteredByRules = counters.AdsByRules,
                AdsByModel = counters.AdsByModel,
                SkippedByModel = counters.SkippedByModel,
                Duplicates = counters.Duplicates + counters.Dropped,
                SkippedByLimits = counters.SkippedByLimits + counters.CutByImportance,
                Failed = counters.Failed,
                Notes = counters.Notes,
                FailedSources = counters.FailedSources,
                PromptTokens = usage.PromptTokens,
                CompletionTokens = usage.CompletionTokens,
                CostUsd = usage.CostComplete ? usage.CostUsd : null,
            },
        };
    }

    private async Task<List<OutputResult>> WriteOutputsAsync(long issueId, IssueData issue, Edition edition, RunTrigger trigger, CancellationToken ct)
    {
        var results = new List<OutputResult>();
        string? pdf = null, markdown = null;
        foreach (var output in outputs.Where(o => o.IsEnabled(edition, trigger)))
        {
            try
            {
                var path = await output.WriteAsync(issueId, issue, edition, ct);
                results.Add(new OutputResult(output.Id, path, null));
                if (output.Id == OutputIds.Pdf)
                    pdf = path;
                else if (output.Id == OutputIds.Markdown)
                    markdown = path;
                logger.LogInformation("Issue {IssueId} written to {Output}: {Path}", issueId, output.Id, path);
            }
            catch (PageLimitExceededException e)
            {
                // The safety limit did its job; not an error.
                logger.LogWarning("Issue {IssueId} was not printed: {Reason}", issueId, e.Message);
                results.Add(OutputResult.Failed(output.Id, e));
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(e, "Output {Output} failed for issue {IssueId}", output.Id, issueId);
                results.Add(OutputResult.Failed(output.Id, e));
            }
        }

        if (pdf is not null || markdown is not null)
            await issues.SetOutputPathsAsync(issueId, pdf, markdown, CancellationToken.None);
        return results;
    }

    private static string Shorten(string message) => message.Length <= 500 ? message : message[..497] + "...";
}
