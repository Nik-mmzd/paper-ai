using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.HostFiltering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PaperAi.Core;
using PaperAi.Core.Paths;
using PaperAi.Core.Platform;
using PaperAi.Core.Secrets;
using PaperAi.Plugins;
using PaperAi.Sources.Rss;
using PaperAi.UI;
using PaperAi.Web.Components;
using PaperAi.Web.Platform;

namespace PaperAi.Web;

/// <summary>The built-in server of the web mode and the services it shares with <c>--run</c>.</summary>
internal static class WebServer
{
    /// <summary>Name of the secrets file in the data folder; shared with the Windows application.</summary>
    public const string SecretsFileName = "secrets.json";

    /// <summary>
    /// Registers the application with the platform services of the web mode. There is no printer, shell, tray or
    /// autostart here: the interface hides those features, and the browser prints issues.
    /// </summary>
    public static IServiceCollection AddPaperAiWeb(this IServiceCollection services, IAppPaths paths, ILoggerFactory loggerFactory)
    {
        services.AddSingleton(loggerFactory);
        services.AddSingleton<ISecretStore>(new PlainFileSecretStore(Path.Combine(paths.DataDirectory, SecretsFileName)));
        services.AddSingleton<IIssuePreviewHost>(new RenderFolderPreview(paths, RenderFolder.BaseUrl));
        services.AddSingleton<IPlugin, RssSourcePlugin>();
        services.AddPaperAiCore(paths);
        services.AddPaperAiUi();
        return services;
    }

    /// <summary>
    /// Builds the server. <paramref name="configureHost"/> runs last before building and chooses where the server
    /// listens: Kestrel on this computer for the program, an in-memory server for tests.
    /// </summary>
    public static WebApplication Build(IAppPaths paths, ILoggerFactory loggerFactory, Action<WebApplicationBuilder> configureHost)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            // Fixed rather than taken from the environment: the program is not configured with ASP.NET settings.
            ApplicationName = typeof(WebServer).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = Environments.Production,
        });
        builder.Logging.ClearProviders();
        // Interface files of a build that is not published come from the projects; a published copy has them in wwwroot.
        builder.WebHost.UseStaticWebAssets();

        builder.Services.Configure<HostFilteringOptions>(o => o.AllowedHosts = LocalPageGuard.AllowedHosts);
        // Keys of the interface's protected state live only as long as the process: a restart reloads open pages anyway.
        // Unencrypted on purpose: they never leave memory.
        builder.Services.AddDataProtection();
        builder.Services.Configure<KeyManagementOptions>(o =>
        {
            o.XmlRepository = new MemoryKeyRepository();
            o.XmlEncryptor = new NullXmlEncryptor();
        });
        builder.Services.AddRazorComponents()
            .AddInteractiveServerComponents()
            // Long texts (editorial instructions, lists of phrases) come in one message.
            .AddHubOptions(o => o.MaximumReceiveMessageSize = 1024 * 1024);
        builder.Services.AddPaperAiWeb(paths, loggerFactory);
        builder.Services.AddHostedService<BackgroundWork>();
        configureHost(builder);

        var app = builder.Build();
        app.UseMiddleware<LocalPageGuard>();
        app.UseMiddleware<InterfaceConnections>();
        app.UseRenderFolder(paths.RenderDirectory);
        app.UseAntiforgery();
        app.MapStaticAssets();
        app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode()
            .AddAdditionalAssemblies(typeof(Routes).Assembly);
        return app;
    }
}
