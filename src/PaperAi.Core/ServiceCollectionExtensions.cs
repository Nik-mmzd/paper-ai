using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PaperAi.Core.Issues;
using PaperAi.Core.Llm;
using PaperAi.Core.Output;
using PaperAi.Core.Paths;
using PaperAi.Core.Pipeline;
using PaperAi.Core.Scheduling;
using PaperAi.Core.Settings;
using PaperAi.Core.Sources;
using PaperAi.Core.Storage;

namespace PaperAi.Core;

/// <summary>Registration of core services.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the core. The host must also register <see cref="ILoggerFactory"/>, a
    /// <see cref="PaperAi.Plugins.ISecretStore"/>, the built-in <see cref="PaperAi.Plugins.ISourcePlugin"/>s and,
    /// where available, an <see cref="IIssuePrinter"/>.
    /// </summary>
    public static IServiceCollection AddPaperAiCore(this IServiceCollection services, IAppPaths paths)
    {
        services.AddSingleton(paths);
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ISettingsStore>(sp => new JsonSettingsStore(paths.SettingsFile, sp.GetRequiredService<ILogger<JsonSettingsStore>>()));
        services.AddSingleton(sp => new Database(paths.DatabaseFile, sp.GetRequiredService<ILogger<Database>>()));
        services.AddSingleton<SourceRepository>();
        services.AddSingleton<ItemRepository>();
        services.AddSingleton<IssueRepository>();
        services.AddSingleton<RunRepository>();
        services.AddSingleton<EditionRepository>();
        services.AddSingleton<EditionService>();
        services.AddSingleton(sp =>
        {
            // The User-Agent from the settings applies to the next request after saving.
            var settings = sp.GetRequiredService<ISettingsStore>();
            var userAgent = settings.Get().General.UserAgent;
            settings.Changed += (_, _) => Volatile.Write(ref userAgent, settings.Get().General.UserAgent);
            return HttpClientFactory.Create(() => Volatile.Read(ref userAgent));
        });
        services.AddSingleton<ISourceCatalog, SourceCatalog>();
        services.AddSingleton<IFullTextFetcher, FullTextFetcher>();
        services.AddSingleton<ILlmClientFactory, LlmClientFactory>();
        services.AddSingleton<LlmModelLister>();
        services.AddSingleton<ILlmModelLister>(sp => sp.GetRequiredService<LlmModelLister>());
        services.AddSingleton<ModelPricing>();
        services.AddSingleton<ModelProbe>();
        services.AddSingleton<TemplateCatalog>();
        services.AddSingleton<IssueLayouts>();
        services.AddSingleton<IIssueRenderer, IssueRenderer>();
        // PDF and printing exist only where the host can print (not in the web mode); elsewhere their settings do not apply.
        services.AddSingleton<IIssueOutput>(sp => sp.GetService<IIssuePrinter>() is { } printer
            ? new PdfFolderOutput(sp.GetRequiredService<IIssueRenderer>(), printer, paths, sp.GetRequiredService<TimeProvider>())
            : new AbsentOutput(OutputIds.Pdf));
        services.AddSingleton<IIssueOutput, MarkdownFolderOutput>();
        services.AddSingleton<IIssueOutput, PluginFormatsOutput>();
        services.AddSingleton<IIssueOutput>(sp => sp.GetService<IIssuePrinter>() is { } printer
            ? new PrinterOutput(sp.GetRequiredService<IIssueRenderer>(), printer)
            : new AbsentOutput(OutputIds.Print));
        services.AddSingleton<RunService>();
        services.AddSingleton<AppStateRepository>();
        services.AddSingleton<RunScheduler>();
        services.AddSingleton<Updates.IReleaseSource>(sp => new Updates.GitHubReleaseSource(sp.GetRequiredService<HttpClient>()));
        services.AddSingleton<Updates.UpdateChecker>();
        services.AddSingleton(sp => new IssueExporter(
            sp.GetRequiredService<IssueRepository>(), sp.GetRequiredService<IIssueRenderer>(), sp.GetRequiredService<ISettingsStore>(),
            paths, sp.GetRequiredService<TimeProvider>(), sp.GetService<IIssuePrinter>(), sp.GetRequiredService<IssueLayouts>()));
        return services;
    }

    /// <summary>Prepares storage: data folders, database schema, interrupted runs.</summary>
    public static async Task InitializePaperAiAsync(this IServiceProvider services, CancellationToken ct)
    {
        if (services.GetRequiredService<IAppPaths>() is PortableAppPaths portable)
            portable.EnsureCreated();
        await services.GetRequiredService<Database>().MigrateAsync(ct);
        await services.GetRequiredService<RunRepository>().FailAbandonedAsync(ct);
    }
}

/// <summary>An output the host cannot provide (PDF and printing without a printer): always off.</summary>
internal sealed class AbsentOutput(string id) : IIssueOutput
{
    public string Id => id;

    public bool IsEnabled(Edition edition, Storage.RunTrigger trigger) => false;

    public Task<string> WriteAsync(long issueId, IssueData issue, Edition edition, CancellationToken ct) =>
        throw new NotSupportedException($"The output '{id}' is not available in this environment.");
}
