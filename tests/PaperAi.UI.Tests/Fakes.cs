using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PaperAi.Core.Settings;
using PaperAi.UI.Resources;

namespace PaperAi.UI.Tests;

/// <summary>Settings in memory.</summary>
public sealed class FakeSettingsStore(AppSettings? settings = null) : ISettingsStore
{
    private AppSettings _settings = settings ?? WithEdition(new AppSettings());

    public event EventHandler? Changed;

    public AppSettings Get() => _settings;

    public Task SaveAsync(AppSettings settings, CancellationToken ct)
    {
        _settings = settings;
        Changed?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    /// <summary>Settings as the store keeps them: with at least one edition.</summary>
    public static AppSettings WithEdition(AppSettings settings)
    {
        if (settings.Editions.Count == 0)
            settings.Editions.Add(Edition.CreateDefault(Edition.MainId, "Main", "en"));
        return settings;
    }

    public static FakeSettingsStore WithLanguage(string language)
    {
        var settings = WithEdition(new AppSettings());
        settings.General.UiLanguage = language;
        return new FakeSettingsStore(settings);
    }
}

public static class Ui
{
    /// <summary>The interface services as the host registers them, over in-memory settings.</summary>
    public static ServiceProvider Services(ISettingsStore settings)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(settings);
        services.AddPaperAiUi();
        return services.BuildServiceProvider();
    }

    public static IStringLocalizer<Strings> Localizer(string language) =>
        Services(FakeSettingsStore.WithLanguage(language)).GetRequiredService<IStringLocalizer<Strings>>();
}
