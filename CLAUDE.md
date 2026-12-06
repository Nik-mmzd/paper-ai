# Paper AI — notes for Claude

Paper AI collects news from RSS feeds and Telegram channels, drops ads, retells the news with a language model and lays
out an issue as a "newspaper" or a "digest" (PDF, Markdown, printing). It is a desktop application for Windows (WPF with
Blazor Hybrid) and, on Linux and macOS, a web mode: the same interface served on `localhost` and opened in the browser.
See `README.md` for what users see and `docs/` for user and plugin documentation.

## Layout

```
src/PaperAi.Plugin.Abstractions/  plugin contract (MIT), no dependencies
src/PaperAi.Core/                 pipeline, storage (SQLite), rules, model client, templates, schedule; no Windows APIs
src/PaperAi.Sources.Rss/          built-in RSS/Atom/JSON Feed source, through the plugin contract
src/PaperAi.Sources.Telegram/     external plugin, copied into plugins/Telegram by the hosts
src/PaperAi.UI/                   Razor components of the interface (shared by both hosts)
src/PaperAi.App/                  Windows host: WPF window with BlazorWebView, tray, notifications, PDF and printing (WebView2)
src/PaperAi.Web/                  web mode: ASP.NET Core and Blazor Server on localhost
src/PaperAi.Cli/                  developer tool that runs the pipeline from a console
templates/                        issue templates (Scriban): newspaper, digest, markdown
tests/                            xUnit v3 test projects
```

## Commands

```
dotnet build PaperAi.slnx
dotnet test --solution PaperAi.slnx
pwsh build/publish.ps1                        # artifacts/PaperAi-<version>-win-x64.zip
pwsh build/publish.ps1 -Runtime linux-x64     # tar.gz of the web mode; also linux-arm64, osx-x64, osx-arm64
build/publish.sh [--runtime osx-arm64]        # the same tar.gz on Linux and macOS without PowerShell
dotnet run --project src/PaperAi.Cli -- --data <folder> --help
```

The Windows application builds only on Windows; the web mode builds everywhere. Always give the programs and the CLI a
`--data <folder>` in a temporary directory when you try them, so that no real data folder is touched.

## Rules

- .NET 10 with `Nullable` on and warnings as errors. Shared settings live in `Directory.Build.props`, package versions
  in `Directory.Packages.props`. Take package versions from NuGet, not from memory, and check that the license fits
  LGPL-3.0 (MIT, BSD and Apache-2.0 do).
- `PaperAi.Core` and `PaperAi.UI` never call Windows APIs. Platform features sit behind interfaces (`ISecretStore`,
  `IIssuePrinter`, `INotifier`, `IAutostart`, `IShellLauncher`, `IIssuePreviewHost`, `IAppWindow`) implemented by the
  hosts; the interface hides a feature whose service is absent.
- Time comes from `TimeProvider`; asynchronous methods take a `CancellationToken`.
- Code, identifiers, comments and commit messages are in English.
- Interface strings are never written into components: they live in `src/PaperAi.UI/Resources/Strings.resx` (English)
  and `Strings.ru.resx` (Russian). A test checks that both have the same keys and placeholders and that every key used in
  code exists.
- Plugins are loaded into their own `AssemblyLoadContext` and share only the contract with the core. Do not trim
  published builds: trimming breaks plugin loading. The contract and how to write plugins: `docs/plugins.md`.
- The public home of the project is GitHub `Nik-mmzd/paper-ai`; update checks ask only its releases.

## Tests

- Unit tests do not use the network: feeds, pages and model answers come from sample files, and the model is a fake
  `ILlmClient`. Server tests of the web mode use an in-memory test server.
- A change is done when `dotnet build` passes without warnings and `dotnet test` passes.
- When you check against a real model, keep runs small (10–15 news, one or two parallel requests): free models have low
  limits, paid ones cost money.

## Secrets

- Never print API keys or the environment as a whole, never write keys into files of the repository, and do not turn on
  verbose HTTP output with headers. To check a key, say only whether it is set.
- In code, keys and the `Authorization` header never reach logs or error messages.

## Git

- Commit only what was asked for, and never push or add remotes unless asked.
- Commits made with Claude end with a trailer in the style of the Linux kernel: `Assisted-by: Claude:<model id>`,
  followed by special analysis tools if any were used. No `Co-Authored-By` line.
