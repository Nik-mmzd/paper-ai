using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PaperAi.Core;
using PaperAi.Core.Issues;
using PaperAi.Core.Llm;
using PaperAi.Core.Logging;
using PaperAi.Core.Paths;
using PaperAi.Core.Pipeline;
using PaperAi.Core.Secrets;
using PaperAi.Core.Settings;
using PaperAi.Core.Sources;
using PaperAi.Core.Storage;
using PaperAi.Plugins;
using PaperAi.Sources.Rss;
using Serilog;

namespace PaperAi.Cli;

/// <summary>Developer tool: runs the pipeline without the window.</summary>
internal static class Program
{
    private const string Usage = """
        paperai-cli [--data DIR] [--api-key-env VAR] [--verbose] <command>

          info                                  paths, schema, counts, editions
          sources list
          sources add <url> [--name NAME] [--plugin rss] [--set key=value]... [--edition NAME]
                                                the source is read by the edition (default: the first one)
          sources remove <id>
          model show
          model set [--provider ID] [--base-url URL] [--model ID] [--parallel N] [--language ru|en] [--edition NAME]
                                                edit the default analysis preset (created when there is none);
                                                --language sets the issue language of the edition (default: the first)
          models [--filter TEXT]                list models of the analysis preset's provider
          run [--edition NAME] [--period FROM TO [--selection even|important] [--multiplier X]] [--max-items N] [--parallel N]
                                                one pass of the edition (default: the first one); renders the issue into <data>/out
          render <issue-id>                     re-render an issue with every template (no model calls)
          issues | runs                         recent issues / run log of all editions

        An edition is named by its name or its id. The API key is read from the environment variable given by
        --api-key-env (default OPENROUTER_API_KEY).
        """;

    private static async Task<int> Main(string[] args)
    {
        var a = new Args(args);
        if (a.Flag("--help") || a.Flag("-h"))
        {
            Console.WriteLine(Usage);
            return 0;
        }

        var paths = PortableAppPaths.Resolve(AppContext.BaseDirectory, a.Option("--data"));
        paths.EnsureCreated();
        var verbose = a.Flag("--verbose");
        using var loggerFactory = LogSetup.CreateLoggerFactory(paths.LogsDirectory,
            configure: c => c.WriteTo.Console(
                restrictedToMinimumLevel: verbose ? Serilog.Events.LogEventLevel.Information : Serilog.Events.LogEventLevel.Warning,
                outputTemplate: "{Level:u3} {Message:lj}{NewLine}{Exception}",
                standardErrorFromLevel: Serilog.Events.LogEventLevel.Verbose));

        // Every model preset takes its key from the one environment variable.
        var keyVariable = a.Option("--api-key-env") ?? "OPENROUTER_API_KEY";
        var keyVariables = new Dictionary<string, string>();
        var services = new ServiceCollection()
            .AddSingleton(loggerFactory)
            .AddSingleton<ISecretStore>(new EnvironmentSecretStore(keyVariables, new MemorySecretStore()))
            .AddSingleton<IPlugin, RssSourcePlugin>()
            .AddPaperAiCore(paths)
            .BuildServiceProvider();
        foreach (var preset in services.GetRequiredService<ISettingsStore>().Get().Model.Presets)
            keyVariables[ModelSettings.ApiKeySecretName(preset.Id)] = keyVariable;

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        try
        {
            await services.InitializePaperAiAsync(cts.Token);
            var command = a.Positional(0) ?? "info";
            return command switch
            {
                "info" => await InfoAsync(services, paths, keyVariable, cts.Token),
                "sources" => await SourcesAsync(services, a, cts.Token),
                "model" => await ModelAsync(services, a, cts.Token),
                "models" => await ModelsAsync(services, a, keyVariable, cts.Token),
                "run" => await RunAsync(services, paths, a, cts.Token),
                "render" => await RenderAsync(services, paths, a, cts.Token),
                "issues" => await IssuesAsync(services, cts.Token),
                "runs" => await RunsAsync(services, cts.Token),
                _ => Fail($"Unknown command '{command}'.\n\n{Usage}"),
            };
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Cancelled.");
            return 130;
        }
        catch (Exception e) when (e is LlmException or InvalidOperationException or ArgumentException or FormatException)
        {
            return Fail(e.Message);
        }
    }

    private static async Task<int> InfoAsync(IServiceProvider sp, IAppPaths paths, string keyVariable, CancellationToken ct)
    {
        var s = sp.GetRequiredService<ISettingsStore>().Get();
        Console.WriteLine($"App folder:      {paths.AppDirectory}");
        Console.WriteLine($"Data folder:     {paths.DataDirectory}");
        Console.WriteLine($"Database:        {paths.DatabaseFile} (schema {Database.LatestVersion})");
        Console.WriteLine($"Logs:            {paths.LogsDirectory}");
        Console.WriteLine($"Output folder:   {paths.DefaultOutputDirectory}");
        var analysis = s.Model.AnalysisPreset();
        Console.WriteLine($"Model:           {analysis.Name} ({analysis.Provider} {analysis.BaseUrl} {analysis.Model})");
        Console.WriteLine($"API key:         {keyVariable} is {(string.IsNullOrEmpty(Environment.GetEnvironmentVariable(keyVariable)) ? "not set" : "set")}");
        Console.WriteLine($"Cached posts:    {await sp.GetRequiredService<ItemRepository>().CountAsync(ct)}");
        var sources = await sp.GetRequiredService<SourceRepository>().ListAsync(ct);
        foreach (var e in s.Editions)
        {
            Console.WriteLine($"Edition:         {e.Name} [{e.Id}] language {e.Content.IssueLanguage}, " +
                              $"{sources.Count(x => x.Editions.Contains(e.Id))} sources, model {s.AnalysisPreset(e).Name}");
        }

        return 0;
    }

    private static async Task<int> SourcesAsync(IServiceProvider sp, Args a, CancellationToken ct)
    {
        var repo = sp.GetRequiredService<SourceRepository>();
        switch (a.Positional(1) ?? "list")
        {
            case "list":
                foreach (var s in await repo.ListAsync(ct))
                {
                    Console.WriteLine($"{s.Id,3} {s.PluginId,-6} {(s.Enabled ? "on " : "off")} {s.Name} [{string.Join(", ", s.Editions)}]");
                    Console.WriteLine($"    {string.Join(", ", s.Settings.Select(kv => $"{kv.Key}={kv.Value}"))}");
                    Console.WriteLine($"    last: {s.LastFetchAt?.ToLocalTime():yyyy-MM-dd HH:mm} {s.LastStatus} {s.LastItemCount} {s.LastError}");
                }

                return 0;
            case "add":
            {
                var url = a.Positional(2) ?? throw new ArgumentException("sources add needs an address.");
                var pluginId = a.Option("--plugin") ?? "rss";
                var catalog = sp.GetRequiredService<ISourceCatalog>();
                await catalog.InitializeAsync(ct);
                var plugin = catalog.Find(pluginId) ?? throw new ArgumentException($"Unknown plugin '{pluginId}'.");
                var values = new Dictionary<string, string?> { ["url"] = url };
                foreach (var pair in a.Options("--set"))
                {
                    var eq = pair.IndexOf('=');
                    if (eq <= 0)
                        throw new ArgumentException($"--set expects key=value, got '{pair}'.");
                    values[pair[..eq]] = pair[(eq + 1)..];
                }

                foreach (var field in plugin.SourceSettings.Fields.Where(f => !values.ContainsKey(f.Key) && f.DefaultValue is not null))
                    values[field.Key] = field.DefaultValue;
                var edition = Edition(sp, a);
                var id = await repo.AddAsync(pluginId, a.Option("--name") ?? url, new SettingsValues(values), [edition.Id], ct);
                Console.WriteLine($"Added source {id}.");
                return 0;
            }
            case "remove":
                await repo.DeleteAsync(long.Parse(a.Positional(2) ?? throw new ArgumentException("sources remove needs an id."), CultureInfo.InvariantCulture), ct);
                return 0;
            default:
                return Fail(Usage);
        }
    }

    private static async Task<int> ModelAsync(IServiceProvider sp, Args a, CancellationToken ct)
    {
        var store = sp.GetRequiredService<ISettingsStore>();
        var s = store.Get();
        if (a.Positional(1) == "set")
        {
            var connection = new[] { "--provider", "--base-url", "--model", "--parallel" }.Any(o => a.Option(o) is not null);
            var preset = s.Model.FindPreset(s.Model.AnalysisPresetId);
            if (preset is null && connection)
            {
                preset = new ModelPreset { Id = ModelPreset.NewId() };
                s.Model.Presets.Add(preset);
                s.Model.AnalysisPresetId = preset.Id;
            }

            var autoName = preset is not null && (preset.Name.Length == 0 || preset.Name == ModelPreset.SuggestName(preset));
            if (preset is not null)
                EditPreset(preset, a);
            if (preset is not null && autoName)
                preset.Name = ModelPreset.SuggestName(preset);
            if (a.Option("--language") is { } language)
            {
                var edition = s.FindEdition(Edition(sp, a).Id)!;
                edition.Content.IssueLanguage = language;
                edition.Content.Rubrics = DefaultContent.Rubrics(language).ToList();
                edition.Content.EditorialInstructions = DefaultContent.EditorialInstructions(language);
            }

            await store.SaveAsync(s, ct);
        }

        foreach (var preset in s.Model.Presets)
        {
            var role = preset.Id == s.Model.AnalysisPresetId ? " [analysis]" : "";
            role += preset.Id == s.Model.CompositionPreset().Id ? " [composition]" : "";
            Console.WriteLine($"{preset.Name}{role}: {preset.Provider} {preset.BaseUrl} {preset.Model}, {preset.MaxParallelRequests} parallel");
        }

        if (s.Model.Presets.Count == 0)
            Console.WriteLine("No model presets.");
        foreach (var e in s.Editions)
            Console.WriteLine($"{e.Name}: language {e.Content.IssueLanguage}; rubrics: {string.Join(", ", e.Content.Rubrics)}");
        return 0;
    }

    private static void EditPreset(ModelPreset preset, Args a)
    {
        if (a.Option("--provider") is { } provider)
        {
            preset.Provider = provider;
            if (ProviderPresets.Find(provider) is { BaseUrl.Length: > 0 } known)
                preset.BaseUrl = known.BaseUrl;
        }

        if (a.Option("--base-url") is { } baseUrl)
            preset.BaseUrl = baseUrl;
        if (a.Option("--model") is { } model)
            preset.Model = model;
        if (a.IntOption("--parallel") is { } parallel)
            preset.MaxParallelRequests = parallel;
    }

    private static async Task<int> ModelsAsync(IServiceProvider sp, Args a, string keyVariable, CancellationToken ct)
    {
        var s = sp.GetRequiredService<ISettingsStore>().Get();
        var key = Environment.GetEnvironmentVariable(keyVariable);
        var list = await sp.GetRequiredService<ILlmModelLister>().ListModelsAsync(s.Model.AnalysisPreset().BaseUrl, key, ct);
        var filter = a.Option("--filter");
        foreach (var id in list.Where(id => filter is null || id.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            Console.WriteLine(id);
        return 0;
    }

    private static async Task<int> RunAsync(IServiceProvider sp, IAppPaths paths, Args a, CancellationToken ct)
    {
        var period = a.Options("--period", 2);
        var options = new RunOptions(
            RunTrigger.Cli,
            period.Count == 2 ? RunMode.Period : RunMode.SinceLastRun,
            period.Count == 2 ? DateTimeOffset.Parse(period[0], CultureInfo.InvariantCulture) : null,
            period.Count == 2 ? DateTimeOffset.Parse(period[1], CultureInfo.InvariantCulture) : null)
        {
            EditionId = Edition(sp, a).Id,
            MaxItemsPerRun = a.IntOption("--max-items"),
            MaxParallelRequests = a.IntOption("--parallel"),
            WriteOutputs = false,
            Selection = a.Option("--selection") is "important" ? PeriodSelection.MostImportant : PeriodSelection.EvenByDay,
            LimitMultiplier = a.Option("--multiplier") is { } m ? double.Parse(m, CultureInfo.InvariantCulture) : null,
        };

        var progress = new Progress<RunProgress>(p =>
            Console.Error.WriteLine($"  {p.Stage,-10} {p.Done}/{p.Total} {p.Detail}"));
        var outcome = await sp.GetRequiredService<RunService>().RunAsync(options, progress, ct);
        await Task.Delay(100, ct); // let the last progress lines flush

        Console.WriteLine($"Run {outcome.RunId}: {outcome.Status}{(outcome.Error is null ? "" : " — " + outcome.Error)}");
        Console.WriteLine($"Counters: {outcome.Counters.ToJson()}");
        if (outcome.IssueId is { } issueId && outcome.Issue is { } issue)
            await RenderAllAsync(sp, paths, issueId, issue, ct);

        return outcome.Status is RunStatus.Succeeded or RunStatus.Empty ? 0 : 1;
    }

    private static async Task<int> RenderAsync(IServiceProvider sp, IAppPaths paths, Args a, CancellationToken ct)
    {
        var id = long.Parse(a.Positional(1) ?? throw new ArgumentException("render needs an issue id."), CultureInfo.InvariantCulture);
        var issue = await sp.GetRequiredService<IssueRepository>().GetDataAsync(id, ct)
                    ?? throw new ArgumentException($"Issue {id} not found.");
        await RenderAllAsync(sp, paths, id, issue, ct);
        return 0;
    }

    private static async Task RenderAllAsync(IServiceProvider sp, IAppPaths paths, long issueId, IssueData issue, CancellationToken ct)
    {
        var renderer = sp.GetRequiredService<IIssueRenderer>();
        var summary = await sp.GetRequiredService<IssueRepository>().GetSummaryAsync(issueId, ct);
        var layout = sp.GetRequiredService<ISettingsStore>().Get().EditionOrFirst(summary?.EditionId).Issue;
        var outDir = Directory.CreateDirectory(Path.Combine(paths.DataDirectory, "out")).FullName;
        foreach (var template in new[] { "newspaper", "digest" })
            Console.WriteLine($"HTML ({template}): {await renderer.RenderHtmlFileAsync(issue, issueId, template, layout, ct)}");
        var md = Path.Combine(outDir, $"issue-{issueId}.md");
        await File.WriteAllTextAsync(md, await renderer.RenderTextAsync(issue, issueId, "markdown", layout, ct), ct);
        Console.WriteLine($"Markdown: {md}");
    }

    private static async Task<int> IssuesAsync(IServiceProvider sp, CancellationToken ct)
    {
        foreach (var i in await sp.GetRequiredService<IssueRepository>().ListAsync(null, 20, ct))
            Console.WriteLine($"{i.Id,4} {i.EditionId} No. {i.Number} {i.CreatedAt.ToLocalTime():yyyy-MM-dd HH:mm} {i.Mode} {i.Language} {i.PdfPath}");
        return 0;
    }

    private static async Task<int> RunsAsync(IServiceProvider sp, CancellationToken ct)
    {
        foreach (var r in await sp.GetRequiredService<RunRepository>().ListAsync(null, 20, ct))
        {
            Console.WriteLine($"{r.Id,4} {r.EditionId} {r.StartedAt.ToLocalTime():yyyy-MM-dd HH:mm} {r.Trigger} {r.Status} issue={r.IssueId} tokens={r.PromptTokens}/{r.CompletionTokens} cost=${r.CostUsd.ToString("0.######", CultureInfo.InvariantCulture)}{(r.CostComplete ? "" : "+")} {r.Error}");
            Console.WriteLine($"     {r.CountersJson}");
        }

        return 0;
    }

    /// <summary>The edition named by <c>--edition</c>, or the first one.</summary>
    private static Edition Edition(IServiceProvider sp, Args a)
    {
        var settings = sp.GetRequiredService<ISettingsStore>().Get();
        return a.Option("--edition") is { } name
            ? settings.FindEditionByIdOrName(name) ?? throw new ArgumentException($"There is no edition '{name}'.")
            : settings.Editions[0];
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 2;
    }

    /// <summary>Minimal argument parsing: options with values, repeated options, flags, positionals.</summary>
    private sealed class Args
    {
        private static readonly HashSet<string> Flags = ["--verbose", "--help", "-h"];
        private static readonly Dictionary<string, int> Arity = new() { ["--period"] = 2 };
        private readonly List<string> _positional = [];
        private readonly List<(string Name, string[] Values)> _options = [];
        private readonly HashSet<string> _flags = [];

        public Args(string[] args)
        {
            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                if (Flags.Contains(arg))
                {
                    _flags.Add(arg);
                }
                else if (arg.StartsWith("--", StringComparison.Ordinal))
                {
                    var count = Arity.GetValueOrDefault(arg, 1);
                    if (i + count >= args.Length)
                        throw new ArgumentException($"Option {arg} needs {count} value(s).");
                    _options.Add((arg, args[(i + 1)..(i + 1 + count)]));
                    i += count;
                }
                else
                {
                    _positional.Add(arg);
                }
            }
        }

        public string? Positional(int index) => index < _positional.Count ? _positional[index] : null;

        public bool Flag(string name) => _flags.Contains(name);

        public string? Option(string name) => _options.LastOrDefault(o => o.Name == name).Values?[0];

        public IReadOnlyList<string> Options(string name) => _options.Where(o => o.Name == name).SelectMany(o => o.Values).ToList();

        public IReadOnlyList<string> Options(string name, int arity) =>
            _options.LastOrDefault(o => o.Name == name).Values is { } v && v.Length == arity ? v : [];

        public int? IntOption(string name) =>
            Option(name) is { } v ? int.Parse(v, CultureInfo.InvariantCulture) : null;
    }
}
