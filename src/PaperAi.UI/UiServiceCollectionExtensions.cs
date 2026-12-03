using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using PaperAi.UI.Components;
using PaperAi.UI.Resources;
using PaperAi.UI.Runs;

namespace PaperAi.UI;

/// <summary>Registration of interface services.</summary>
public static class UiServiceCollectionExtensions
{
    /// <summary>
    /// Registers localization and interface state. Needs the core services (<c>AddPaperAiCore</c>); platform services
    /// (<c>IShellLauncher</c>, <c>IIssuePreviewHost</c>) are optional and the related buttons are hidden without them.
    /// </summary>
    public static IServiceCollection AddPaperAiUi(this IServiceCollection services)
    {
        UiCulture.CaptureSystemCulture();
        services.AddLocalization();
        services.AddSingleton<UiLanguage>();
        services.AddSingleton<IStringLocalizer<Strings>, UiStringLocalizer>();
        services.AddSingleton<UiFormat>();
        services.AddSingleton<RunCoordinator>();
        return services;
    }
}
