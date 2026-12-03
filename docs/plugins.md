# Writing a Paper AI plugin

Paper AI loads plugins from folders. A plugin is a .NET 10 class library that implements the contract in
`PaperAi.Plugin.Abstractions` (MIT license); it brings no user interface of its own: the application draws its
settings form from the schema the plugin describes. There are three kinds:

- **Source plugins** (`ISourcePlugin`) bring news items from somewhere: RSS and Telegram are built this way.
- **Article plugins** (`IArticlePlugin`) download article pages that Paper AI cannot read itself, for example
  from sites that let only browsers in, or that need your subscription.
- **Presentation plugins** (`IPresentationPlugin`) add page layouts besides the "newspaper" and the "digest", and
  file formats to save issues in, for example for a word processor.

Plugins run with the same rights as Paper AI. The application itself does not bypass the protection of sites; what
an article plugin does is up to its author and the user who installs it. Respect the terms of the sites you read.

## Project

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <!-- Copies the plugin's own dependencies next to it. -->
    <EnableDynamicLoading>true</EnableDynamicLoading>
  </PropertyGroup>
  <ItemGroup>
    <!-- The contract comes from the application: never ship your own copy. -->
    <Reference Include="PaperAi.Plugin.Abstractions">
      <HintPath>C:\Programs\PaperAi\PaperAi.Plugin.Abstractions.dll</HintPath>
      <Private>false</Private>
    </Reference>
  </ItemGroup>
</Project>
```

Inside this repository, reference `src/PaperAi.Plugin.Abstractions` as a project with `Private="false"` and
`ExcludeAssets="runtime"`, as `src/PaperAi.Sources.Telegram` does.

## Installing

1. Build the plugin and copy its output (your DLL and its dependencies) into `plugins\<Name>\` inside the data folder
   (`data\` next to `PaperAi.exe`; "Settings" shows where it is). "Plugins → Open plugin folder" opens it.
2. The main assembly is `<Name>.dll`, or name it in `plugin.json`: `{ "assembly": "My.Plugin.dll" }`.
3. Restart Paper AI. The plugin appears on the "Plugins" screen; a folder that fails to load is listed there with
   the reason.

Every public non-abstract class with a parameterless constructor that implements `ISourcePlugin`,
`IArticlePlugin` or `IPresentationPlugin` is created. Each plugin folder gets its own `AssemblyLoadContext`, so plugins may use different
versions of the same library; only the contract is shared with the application.

## What every plugin has (`IPlugin`)

- `Info`: a stable `Id` (stored with sources and settings, never change it), a display `Name` (`LocalizedText`, for
  example `LocalizedText.EnRu("…", "…")`), `Version`, an optional `Description`. Set `UpdateRepository` to your GitHub
  repository (`owner/name`) to have Paper AI tell users about newer releases: tags like `v1.2.3` are compared with
  `Version`.
- `PluginSettings`: fields shared by the whole plugin. Values are read with `host.GetPluginSettings()`; fields of kind
  `Secret` are encrypted by Windows and read with `host.Secrets.GetAsync(key)`.
- `InitializeAsync(host)`: called once. Keep the host: it gives a data folder of your own, the secret store, the log
  (`host.Logger`; never write keys or cookies there), the shared `HttpClient` (it sends the User-Agent chosen in the
  settings unless your request sets its own) and a `TimeProvider`.
- `GetAuthStateAsync` and `ContinueAuthAsync`: step-by-step sign-in drawn by the application (prompt, answer,
  next prompt). The default implementations say no sign-in is needed.

The application calls plugin code off its interface thread, but never block on asynchronous work yourself
(`.Result`, `.Wait()`): use `await`.

## Source plugins (`ISourcePlugin`)

- `SourceSettings`: fields of one source, for example a feed address.
- `SearchSourcesAsync(query)`: candidates for the "Find" box; return nothing if the plugin cannot search.
- `FetchAsync(source, request)`: items newer than `request.Cursor` and not older than `request.NotBefore`, at most
  `request.MaxItems`, plus a new cursor (any string; `null` keeps the old one). Returning items Paper AI already has
  is harmless.
- `NewsItem`: `ExternalId` must be stable; `Links` lists every address in the post, hidden links and buttons included
  (ad filters look at them); set `NeedsFullText` when the text is only a preview and the core should download the
  article at `Url`.
- A source plugin whose items need full text may offer a `Multiline` field with the key
  `CoreSourceSettings.FullTextExclude`: XPath expressions of page parts the core drops before extracting the article.

## Article plugins (`IArticlePlugin`)

`GetPageAsync(request)` is called only after the core's own download of an article failed. `request.Problem` says why:
`Blocked` (an anti-bot check page), `NoArticle` (the page has no readable article, for example it is built by scripts)
or `Refused` (HTTP 403, 429 or 503). Return the page markup, ideally as a browser has it after running the page's
scripts, or `null` to let the next article plugin try. The core then extracts the article exactly as for its own
downloads, including the exclusions of the source; a page that is still an anti-bot check does not count.

- The core may ask for several articles at once: if your plugin can load only one page at a time, queue the calls.
- A call is cancelled after two minutes. Exceptions are logged and treated as `null`.
- Articles are remembered: a page is asked for once per post, not on every collection.

### Example: a site you subscribe to

```csharp
using PaperAi.Plugins;

public sealed class SubscriptionPages : IArticlePlugin
{
    private IPluginHost _host = null!;

    public PluginInfo Info { get; } = new("subscription-pages", LocalizedText.EnRu("Subscription pages", "Страницы по подписке"), "1.0.0");

    public SettingsSchema PluginSettings { get; } = new(
    [
        new SettingField("host", SettingKind.Text, LocalizedText.EnRu("Site", "Сайт")) { Required = true, Placeholder = "news.example.com" },
        new SettingField("cookie", SettingKind.Secret, LocalizedText.EnRu("Cookie of your session", "Cookie вашей сессии")) { Required = true },
    ]);

    public Task InitializeAsync(IPluginHost host, CancellationToken ct)
    {
        _host = host;
        return Task.CompletedTask;
    }

    public async Task<ArticlePage?> GetPageAsync(ArticleRequest request, CancellationToken ct)
    {
        var site = _host.GetPluginSettings().Get("host");
        if (site is null || !request.Url.Host.EndsWith(site, StringComparison.OrdinalIgnoreCase))
            return null;

        using var message = new HttpRequestMessage(HttpMethod.Get, request.Url);
        message.Headers.Add("Cookie", await _host.Secrets.GetAsync("cookie", ct));
        using var response = await _host.HttpClient.SendAsync(message, ct);
        return response.IsSuccessStatusCode ? new ArticlePage(await response.Content.ReadAsStringAsync(ct), response.RequestMessage?.RequestUri) : null;
    }
}
```

A plugin that drives a browser (for example WebView2 or Playwright) fits the same method: open `request.Url`, wait
for the page to settle, return its HTML.

## Presentation plugins (`IPresentationPlugin`)

A new look often needs no code: copy `app\templates\digest` (or `templates\digest` next to the program) into
`templates\<name>\` in the data folder and edit its Scriban template and styles; `IIssueRenderer` in the source lists
what a template can use. A presentation plugin is for layouts built in code and for file formats.

Both parts are optional; a plugin offers either or both.

- **Page layouts.** `Layouts` lists them; `RenderAsync(issue, request)` writes the page into `request.OutputDirectory`
  (an empty folder of this issue and layout) and returns its file name. Put styles, fonts and pictures next to it and
  use relative paths; the page must not need the network. Paper AI shows the layout in "Settings" and in the preview
  switcher and prints it and saves it as PDF like its own templates. `request.PaperSize` and
  `request.FontScalePercent` carry the user's choice.
- **File formats.** `FileFormats` lists them (name and extension, for example `.docx`); `ExportAsync(issue, request)`
  writes one file into `request.OutputDirectory` and returns its name. Paper AI moves it where the user wants it, under
  the name configured on "Schedule and output" and with the format's extension. Formats appear under "Save as" on the
  "Issues" screen and as "Save as …" on "Schedule and output" (after every collection, each into its folder).

`IssueDocument` holds the issue in plain text: escape it yourself for HTML or XML. Paragraphs of a note are separated
by blank lines; `Lead` is the top story and `Rubrics` hold the other notes, the most important first. Layout and format
ids are stored in the settings as `<plugin id>:<id>`, so keep them stable. An exception or a file outside the given
folder counts as a failure and is shown to the user like a broken template.
