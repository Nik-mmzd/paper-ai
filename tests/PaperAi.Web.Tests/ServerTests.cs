using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PaperAi.Core.Output;
using PaperAi.Core.Paths;
using PaperAi.Core.Platform;
using PaperAi.Core.Settings;
using PaperAi.Core.Storage;
using PaperAi.Plugins;
using PaperAi.Web.Platform;

namespace PaperAi.Web.Tests;

/// <summary>The built-in server on an in-memory host: what it serves and whom it refuses.</summary>
public sealed class ServerTests : IAsyncLifetime
{
    private readonly TempDirectory _temp = new();
    private WebApplication? _app;
    private HttpClient _client = null!;
    private PortableAppPaths _paths = null!;

    public async ValueTask InitializeAsync()
    {
        _paths = new PortableAppPaths(AppContext.BaseDirectory, _temp.Combine("data"), _temp.Combine("out"));
        _paths.EnsureCreated();
        _app = WebServer.Build(_paths, NullLoggerFactory.Instance, b =>
        {
            b.WebHost.UseTestServer();
            // The schedule and the update check are not part of these tests.
            b.Services.RemoveAll<IHostedService>();
        });
        await _app.StartAsync(TestContext.Current.CancellationToken);
        _client = _app.GetTestClient();
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        if (_app is not null)
            await _app.DisposeAsync();
        _temp.Dispose();
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/sources")]
    [InlineData("/welcome/1")]
    public async Task Serves_the_interface_page_on_its_routes(string path)
    {
        var page = await _client.GetStringAsync(path, TestContext.Current.CancellationToken);

        Assert.Contains("blazor.web", page);
        Assert.Contains("id=\"components-reconnect-modal\"", page);
        Assert.Contains("_content/PaperAi.UI/app", page);
        Assert.Contains("\"type\":\"server\"", page);
    }

    [Fact]
    public async Task Refuses_other_host_names()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Host = "attacker.example:7317";

        var response = await _client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("http://attacker.example", HttpStatusCode.Forbidden)]
    [InlineData("null", HttpStatusCode.Forbidden)]
    [InlineData("http://localhost:7317", HttpStatusCode.Forbidden)]
    [InlineData("http://localhost", HttpStatusCode.OK)]
    public async Task Refuses_requests_from_pages_of_other_origins(string origin, HttpStatusCode expected)
    {
        // The test server answers as http://localhost.
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Add("Origin", origin);

        var response = await _client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Forbids_embedding_the_interface_into_other_pages()
    {
        // The framing headers come from ASP.NET and Blazor, the referrer policy from LocalPageGuard.
        var response = await _client.GetAsync("/", TestContext.Current.CancellationToken);

        Assert.Equal("SAMEORIGIN", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("frame-ancestors 'self'", response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
    }

    [Fact]
    public async Task Serves_rendered_issues_with_links_opening_in_a_new_tab()
    {
        var folder = Path.Combine(_paths.RenderDirectory, "newspaper");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "issue-3.html"),
            "<!doctype html><html><head><meta charset=\"utf-8\"><link rel=\"stylesheet\" href=\"style.css\"></head><body><a href=\"https://example.org/\">Новость</a></body></html>",
            TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(folder, "style.css"), "body { margin: 0 }", TestContext.Current.CancellationToken);

        var page = await _client.GetAsync("/render/newspaper/issue-3.html?v=1", TestContext.Current.CancellationToken);
        var css = await _client.GetAsync("/render/newspaper/style.css", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal("text/html", page.Content.Headers.ContentType?.MediaType);
        var html = Encoding.UTF8.GetString(await page.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
        Assert.Contains("<base target=\"_blank\"></head>", html);
        Assert.Contains("Новость", html);
        Assert.Equal(HttpStatusCode.OK, css.StatusCode);
        Assert.Equal("text/css", css.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("/render/../settings.json")]
    [InlineData("/render/%2e%2e/settings.json")]
    [InlineData("/render/..%2fsettings.json")]
    [InlineData("/render/")]
    [InlineData("/render/missing.html")]
    public async Task Serves_nothing_outside_the_render_folder(string path)
    {
        await File.WriteAllTextAsync(_paths.SettingsFile, "{}", TestContext.Current.CancellationToken);

        var response = await _client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public void Has_no_pdf_or_printing_and_previews_through_the_server()
    {
        var services = _app!.Services;
        var edition = services.GetRequiredService<ISettingsStore>().Get().Editions[0];
        edition.Output.PdfEnabled = true;
        edition.Output.PrintEnabled = true;

        Assert.Null(services.GetService<IIssuePrinter>());
        Assert.Null(services.GetService<IShellLauncher>());
        Assert.Null(services.GetService<INotifier>());
        Assert.Null(services.GetService<IAutostart>());
        var enabled = services.GetServices<IIssueOutput>().Where(o => o.IsEnabled(edition, RunTrigger.Scheduled)).Select(o => o.Id);
        Assert.DoesNotContain(OutputIds.Pdf, enabled);
        Assert.DoesNotContain(OutputIds.Print, enabled);
        Assert.IsType<PaperAi.Core.Secrets.PlainFileSecretStore>(services.GetRequiredService<ISecretStore>());
        Assert.StartsWith("render/", services.GetRequiredService<IIssuePreviewHost>().GetPreviewUrl(Path.Combine(_paths.RenderDirectory, "x.html")));
    }

    [Fact]
    public async Task Refuses_interface_connections_once_the_program_is_stopping()
    {
        // Otherwise a page reconnecting right after Ctrl+C would hold the server until the shutdown timeout.
        _app!.Lifetime.StopApplication();

        var hub = await _client.PostAsync("/_blazor/negotiate?negotiateVersion=1", null, TestContext.Current.CancellationToken);
        var page = await _client.GetAsync("/render/missing.css", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, hub.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
    }

    [Fact]
    public void Keeps_data_protection_keys_in_memory()
    {
        // By default ASP.NET writes them into the home folder (~/.aspnet on Linux).
        var options = _app!.Services.GetRequiredService<IOptions<KeyManagementOptions>>().Value;

        Assert.IsType<MemoryKeyRepository>(options.XmlRepository);
        Assert.NotNull(options.XmlEncryptor);
    }
}
