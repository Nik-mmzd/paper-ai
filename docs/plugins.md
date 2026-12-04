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

The same plugin works in the Windows application and in the web mode on Linux and macOS, unless it uses code of one
platform (for example a WebView2 browser, which exists only on Windows). A new look of the issue often needs no plugin at
all: see [Templates](#templates).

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

1. Build the plugin and copy its output (your DLL and its dependencies) into `plugins/<Name>/` inside the data folder
   (`data` next to the program; "Settings" shows where it is). On Windows "Plugins → Open plugin folder" opens it; on
   Linux and macOS the "Plugins" screen shows its path.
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
  `Secret` go to the secret store of the application (encrypted for the user on Windows, a file only the user can read
  on Linux and macOS) and are read with `host.Secrets.GetAsync(key)`.
- `InitializeAsync(host)`: called once. Keep the host: it gives a data folder of your own, the secret store, the log
  (`host.Logger`; never write keys or cookies there), the shared `HttpClient` (it sends the User-Agent chosen in the
  settings unless your request sets its own) and a `TimeProvider`.
- `GetAuthStateAsync` and `ContinueAuthAsync`: step-by-step sign-in drawn by the application (prompt, answer,
  next prompt). The default implementations say no sign-in is needed.

The application calls plugin code off its interface thread, but never block on asynchronous work yourself
(`.Result`, `.Wait()`): use `await`.

### Settings forms

A `SettingsSchema` is a list of `SettingField(key, kind, label)`; the application draws the form, checks it and stores
the values. Kinds: `Text`, `Multiline`, `Url`, `Integer`, `Boolean` (`true`/`false`), `Choice` (from `Choices`) and
`Secret` (stored apart, never shown back). A field may have `Help`, `Placeholder`, `DefaultValue` and `Required`.
Values arrive as `SettingsValues`: `Get(key)` returns `null` for a missing or blank value, `GetInt` and `GetBool` parse
with a fallback.

Every text the user sees is a `LocalizedText`: `LocalizedText.EnRu("English", "Русский")`, or a plain string, which
converts to a text without translations. Translations are looked up by the interface language.

### Sign-in

For a service that needs an account, return `AuthStatus.Required` from `GetAuthStateAsync` until the user has signed
in, and `Authorized` (with the account name) afterwards. **Sign in** on the "Plugins" screen then calls
`ContinueAuthAsync`: first with `null`, then with each answer of the user. Every call returns the next step:
`AuthStep.Ask(prompt, isSecret)` asks for a value, `AuthStep.Done()` finishes, `AuthStep.Fail(message)` shows the error
and starts over.

```csharp
public async Task<AuthStep> ContinueAuthAsync(string? input, CancellationToken ct)
{
    if (input is null)
        return AuthStep.Ask(LocalizedText.EnRu("Access token", "Токен доступа"), isSecret: true);

    if (!await _service.IsValidTokenAsync(input, ct))
        return AuthStep.Fail(LocalizedText.EnRu("The service does not accept this token.", "Сервис не принимает этот токен."));

    await _host.Secrets.SetAsync("token", input, ct);
    return AuthStep.Done();
}
```

## Source plugins (`ISourcePlugin`)

- `SourceSettings`: fields of one source, for example a feed address.
- `SearchSourcesAsync(query)`: candidates for the "Find" box; return nothing if the plugin cannot search.
- `FetchAsync(source, request)`: items newer than `request.Cursor` and not older than `request.NotBefore`, at most
  `request.MaxItems` (the freshest ones), plus a new cursor (any string; `null` keeps the old one). Returning items
  Paper AI already has is harmless.
- `request.NotAfter` is set when the user collects the news of a period in the past: items published later are not
  needed. A source that can read its history from a given moment should start there, so that the freshest items of the
  period, not of today, fill `MaxItems`. The cursor is `null` then, and the returned one is not kept. A collection by
  day may ask for a large `MaxItems` (10 000): everything of the period, within the plugin's own limits. Plugins that
  ignore `NotAfter` still work, the core drops later items, but a period far in the past may then come out empty.
- Sources are shared by the editions of Paper AI, and the cursor belongs to the source. A collection of each edition
  that reads the source calls `FetchAsync`, so the plugin may be asked again soon after the previous call; with a cursor
  it only needs to return what is new since then. Paper AI stores every item once and gives it to each edition.
- `NewsItem`: `ExternalId` must be stable; `Links` lists every address in the post, hidden links and buttons included
  (ad filters look at them); set `NeedsFullText` when the text is only a preview and the core should download the
  article at `Url`.
- A source plugin whose items need full text may offer a `Multiline` field with the key
  `CoreSourceSettings.FullTextExclude`: XPath expressions of page parts the core drops before extracting the article.

### Example: a JSON news API

```csharp
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using PaperAi.Plugins;

public sealed class JsonNewsSource : ISourcePlugin
{
    private sealed record ApiItem(string Id, DateTimeOffset Published, string Url, string Title, string Lead);

    private IPluginHost _host = null!;

    public PluginInfo Info { get; } = new("json-news", LocalizedText.EnRu("JSON news API", "Новости в JSON"), "1.0.0");

    public SettingsSchema PluginSettings => SettingsSchema.Empty;

    public SettingsSchema SourceSettings { get; } = new(
    [
        new SettingField("endpoint", SettingKind.Url, LocalizedText.EnRu("Address of the API", "Адрес API"))
        {
            Required = true,
            Placeholder = "https://news.example.com/api/latest",
        },
    ]);

    public Task InitializeAsync(IPluginHost host, CancellationToken ct)
    {
        _host = host;
        return Task.CompletedTask;
    }

    public async IAsyncEnumerable<SourceCandidate> SearchSourcesAsync(string query, [EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask;
        yield break; // No search: the user fills in the form.
    }

    public async Task<FetchResult> FetchAsync(SourceConfig source, FetchRequest request, CancellationToken ct)
    {
        var endpoint = source.Settings.Get("endpoint") ?? throw new InvalidOperationException("No API address.");
        var items = await _host.HttpClient.GetFromJsonAsync<List<ApiItem>>(endpoint, ct) ?? [];
        var fresh = items
            .Where(i => i.Published >= request.NotBefore && (request.NotAfter is not { } end || i.Published <= end))
            .OrderByDescending(i => i.Published)
            .Take(request.MaxItems)
            .Select(i => new NewsItem(i.Id, i.Published, i.Url, i.Title, i.Lead, [i.Url],
                ReplyToExternalId: null, ContextOnly: false, NeedsFullText: true))
            .ToList();
        // The API has no paging, so no cursor is needed: items Paper AI already has are ignored.
        return new FetchResult(fresh, NewCursor: null);
    }
}
```

An exception from `FetchAsync` marks the source as failed for this collection; other sources go on, and the cursor of
the failed one stays where it was.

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

A new look often needs no code: a template is enough (see [Templates](#templates)). A presentation plugin is for
layouts built in code and for file formats.

Both parts are optional; a plugin offers either or both.

- **Page layouts.** `Layouts` lists them; `RenderAsync(issue, request)` writes the page into `request.OutputDirectory`
  (an empty folder of this issue and layout) and returns its file name. Put styles, fonts and pictures next to it and
  use relative paths; the page must not need the network. Paper AI offers the layout on the "Content" tab of every
  edition and in the preview switcher, and prints it and saves it as PDF like its own templates. `request.PaperSize` and
  `request.FontScalePercent` carry the user's choice.
- **File formats.** `FileFormats` lists them (name and extension, for example `.docx`); `ExportAsync(issue, request)`
  writes one file into `request.OutputDirectory` and returns its name. Paper AI moves it where the user wants it, under
  the name configured on the "Schedule and output" tab of the edition and with the format's extension. Formats appear
  under "Save as" on the "Issues" screen and as "Save as …" on the "Schedule and output" tab (after every collection,
  each into its folder).

`IssueDocument` holds the issue in plain text: escape it yourself for HTML or XML. Paragraphs of a note are separated
by blank lines; `Lead` is the top story and `Rubrics` hold the other notes, the most important first. `Number` counts
the issues of one edition. Layout and format
ids are stored in the settings as `<plugin id>:<id>`, so keep them stable. An exception or a file outside the given
folder counts as a failure and is shown to the user like a broken template.

## Templates

A template is a folder with a [Scriban](https://github.com/scriban/scriban) template and its files. The bundled ones
(`newspaper`, `digest`, `markdown`) lie in `templates/` next to the program; your own go into `templates/<name>/` in the
data folder, and a folder with the name of a bundled template replaces it. Start from a copy of `templates/digest`.

`template.json` describes the template:

```json
{
  "name": { "en": "Wide digest", "ru": "Широкий дайджест" },
  "format": "html",
  "entry": "template.html"
}
```

`format` is `html` (shown, printed and saved as PDF) or `markdown` (saved as a file); `entry` is the template file in
the folder. Everything else in the folder (styles, fonts, pictures) is copied next to the rendered page, so refer to it
by relative paths. The page must not need the network. Set the paper with `@page { size: {{ layout.page_size }}; }`.

Every text is already escaped for the format of the template (HTML or Markdown): print values as they are. Russian and
Ukrainian texts in HTML already carry soft hyphens. Templates run in a sandbox: no `include`, no access to .NET objects,
and limits on loops and recursion. The data a template sees:

- `issue`: `publication`, `language`, `number` (within the edition), `number_text`, `date`, `date_long`, `time`, `period`,
  `created_iso`, `period_from_iso`, `period_to_iso`, `lead` (the top note or null), `sections`, `note_count`, `is_empty`,
  `stats`.
- A section: `rubric`, `anchor`, `notes`, `note_count`.
- A note: `title`, `rubric`, `text`, `paragraphs`, `importance` (1–5), `is_lead`, `sources`, `source_count`.
- A source: `name`, `title`, `url` (http and https only, otherwise null), `host`, `time`, `datetime_iso`.
- `issue.stats`: the counters `collected`, `filtered_by_rules`, `ads_by_model`, `skipped_by_model`, `duplicates`,
  `skipped_by_limits`, `failed`, `failed_sources`, `notes`, `prompt_tokens`, `completion_tokens`; `items` (the non-zero
  counters with `key`, `label`, `value`, `value_text`) and `line` (the same as one sentence).
- `labels`: headings in the language of the issue: `language`, `lead`, `sources`, `source`, `period`, `contents`,
  `stats`, `empty`, `generated_by`.
- `layout`: `paper_size` (A4, A5, Letter), `page_size` (the CSS keyword), `page_width`, `page_height`, `columns`
  (suggested for multi-column layouts), `font_scale_percent`, `font_scale` (for example `1.15`).
- `split_paragraphs(text)` splits a text at blank lines.

A template with an error is reported on the "Issues" screen with the line of the error; the bundled templates are a
working example of every name above.
