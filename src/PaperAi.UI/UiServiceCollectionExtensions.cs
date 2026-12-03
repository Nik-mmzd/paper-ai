using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using PaperAi.Core.Platform;
using PaperAi.Core.Scheduling;
using PaperAi.Core.Settings;
using PaperAi.UI.Components;
using PaperAi.UI.Resources;
using PaperAi.UI.Runs;

namespace PaperAi.UI;

/// <summary>Registration of interface services.</summary>
public static class UiServiceCollectionExtensions
{
    /// <summary>
    /// Registers localization and interface state. Needs the core services (<c>AddPaperAiCore</c>); platform services
    /// (<c>IShellLauncher</c>, <c>IIssuePreviewHost</c>, <c>INotifier</c>, <c>IAutostart</c>, <see cref="IAppWindow"/>)
    /// are optional and the related features are hidden without them.
    /// </summary>
    public static IServiceCollection AddPaperAiUi(this IServiceCollection services)
    {
        UiCulture.CaptureSystemCulture();
        services.AddLocalization();
        services.AddSingleton<UiLanguage>();
        services.AddSingleton<IStringLocalizer<Strings>, UiStringLocalizer>();
        services.AddSingleton<UiFormat>();
        services.AddSingleton<RunCoordinator>();
        services.AddSingleton<IssueNavigation>();
        services.AddSingleton<EditionSelection>();
        services.AddScoped<EditionContext>();
        services.AddSingleton(sp => new BackgroundRuns(
            sp.GetRequiredService<RunCoordinator>(),
            sp.GetRequiredService<RunScheduler>(),
            sp.GetRequiredService<ISettingsStore>(),
            sp.GetRequiredService<IStringLocalizer<Strings>>(),
            sp.GetRequiredService<ILogger<BackgroundRuns>>(),
            sp.GetService<INotifier>(),
            sp.GetService<IAppWindow>()));
        return services;
    }
}
