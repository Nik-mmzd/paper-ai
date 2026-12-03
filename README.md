# Paper AI

[Русская версия](README.ru.md)

Paper AI is a Windows desktop application that reads the news for you. It collects posts from news feeds and Telegram
channels, drops ads, retells the news with a language model of your choice and lays out an issue to read on screen or
print: a "newspaper" or a "digest" in PDF, plus Markdown.

- **Sources:** RSS, Atom and JSON Feed (full articles are downloaded when a feed gives only a preview) and Telegram
  channels through a plugin. Other kinds of sources can come as plugins.
- **Ads:** free rules first (the Russian `erid` ad marking, phrases, link addresses), then the model. The "Filters"
  screen shows what was dropped and why.
- **Model:** anything with an OpenAI-compatible API: Ollama on your own computer for free, or online services such as
  OpenRouter, OpenCode or Anthropic. Spending is counted and can be capped.
- **Issue:** repeats are merged, the most important news go first, rubrics and language are up to you.
- **In the background:** collection on a schedule from the tray, notifications, printing with a page limit.

## Download and run

You need Windows 10 (version 1809 or later) or Windows 11 and the Microsoft WebView2 Runtime. WebView2 comes with
Windows 11 and with an up-to-date Windows 10; if it is missing, Paper AI tells you where to get it.

1. Download `PaperAi-<version>-win-x64.zip` from [Releases](https://github.com/Nik-mmzd/paper-ai/releases).
2. Unpack it into a folder you can write to, for example `Documents` (not `Program Files`).
3. Start `PaperAi\PaperAi.exe`. A three-step setup asks for the language, the model and the first source.

There is no installer: the folder is the whole program. Paper AI keeps running in the tray when its window is closed;
to quit, choose "Exit" in the tray icon's menu (or turn this off on the "Schedule and output" screen).

### "Windows protected your PC"

Paper AI is not signed with a paid code-signing certificate, so Windows SmartScreen may stop the first start of a
downloaded copy. Click **More info**, then **Run anyway**. To avoid the warning, open the properties of the downloaded
zip before unpacking it and tick **Unblock**. Each release lists the SHA-256 checksum of the archive; you can compare it
with `Get-FileHash PaperAi-<version>-win-x64.zip` in PowerShell. The source code is open, and you can build the same
program yourself (see below).

## Telegram

Telegram channels are read through your own Telegram account, read-only: Paper AI does not send messages, join
channels or mark anything as read. Telegram requires every application to have its own `api_id` and `api_hash`; get
yours as described in [docs/telegram-keys.en.md](docs/telegram-keys.en.md), then enter them and sign in on the
"Plugins" screen. Some builds come with default keys, and then the fields may stay empty.

## Where things are kept

- `data\` next to `PaperAi.exe`: settings, the database, the log, your own plugins and templates. If that folder is not
  writable, `%APPDATA%\PaperAi` is used. "Settings" shows the exact place.
- Finished issues go to `Documents\Paper AI` unless you choose another folder.
- API keys and the Telegram session are encrypted with Windows for the current user. On another computer they have to
  be entered again.

## Updating

Once a day Paper AI asks GitHub for the number of the latest version; nothing about you or your news is sent, and
nothing is installed by itself. The check can be turned off in "Settings → About". To update, quit Paper AI, unpack the
new archive over the old folder and start it again: the `data\` folder is not in the archive, so settings, sources and
issues stay.

## Command line

```
PaperAi.exe [--data <folder>] [--run | --autostart]
```

- `--run` collects one issue with the current settings, saves it and exits. Use it with Windows Task Scheduler or
  another scheduler. Exit codes: 0 — the issue is ready or there was nothing new; 1 — the collection failed; 2 — the
  issue is ready, but some outputs were not written; 3 — Paper AI could not start (for example, no WebView2 Runtime);
  4 — another copy is running with the same data folder.
- `--data` uses another data folder.
- `--autostart` starts in the tray without a window; this is how Paper AI starts with Windows.

## Plugins

A plugin is a .NET library in its own folder under `plugins\` in the data folder. Source plugins bring news from new
kinds of sources; article plugins download articles that Paper AI cannot read itself, for example from sites that let
only browsers in (Paper AI does not bypass such protection on its own); presentation plugins add page layouts and file
formats, for example for a word processor. Plugins implement the contract from
`PaperAi.Plugin.Abstractions` (MIT license) and may name their GitHub repository, so that users hear about new
versions. See [docs/plugins.md](docs/plugins.md). Plugins run with full rights: install only those you trust.

## Building from source

You need the .NET SDK 10.0.404 or later on Windows.

```
dotnet build PaperAi.slnx
dotnet test --solution PaperAi.slnx
pwsh build/publish.ps1            # artifacts\PaperAi-<version>-win-x64.zip
```

The portable build is self-contained and not trimmed (trimming breaks plugin loading). To give a build default
Telegram keys, set `PAPERAI_TELEGRAM_API_ID` and `PAPERAI_TELEGRAM_API_HASH` before building. Anyone can read them from
the built plugin, so never commit them and only use keys you are prepared to publish; keys a user enters take
precedence. `src/PaperAi.Cli` is a console tool for developers that runs the same pipeline without the window.

## License

Paper AI is free software under the GNU Lesser General Public License 3.0 or later (`COPYING`, `COPYING.LESSER`).
The plugin contract is under the MIT license. Third-party components and their licenses are listed in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
