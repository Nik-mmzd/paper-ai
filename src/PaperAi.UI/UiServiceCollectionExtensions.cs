using Microsoft.Extensions.DependencyInjection;

namespace PaperAi.UI;

/// <summary>Registration of interface services.</summary>
public static class UiServiceCollectionExtensions
{
    /// <summary>Registers localization and interface state.</summary>
    public static IServiceCollection AddPaperAiUi(this IServiceCollection services)
    {
        services.AddLocalization();
        return services;
    }
}
