# Paper AI

[Русская версия](README.ru.md)

Paper AI is a desktop application for Windows that reads the news for you (on Linux and macOS it works in the
browser). It collects posts from news feeds and Telegram
channels, drops ads, retells the news with a language model of your choice and lays out an issue to read on screen or
print: a "newspaper" or a "digest" in PDF, plus Markdown.

- **Sources:** RSS, Atom and JSON Feed (full articles are downloaded when a feed gives only a preview) and Telegram
  channels through a plugin. Other kinds of sources can come as plugins.
- **Ads:** free rules first (the Russian `erid` ad marking, phrases, link addresses), then the model. Next to each
  issue you can see what was left out of it and why.
- **Model:** anything with an OpenAI-compatible API: Ollama on your own computer for free, or online services such as
  OpenRouter, OpenCode or Anthropic. Spending is counted and can be capped.
- **Issue:** repeats are merged, the most important news go first, rubrics and language are up to you.
- **Editions:** several newspapers from shared sources, each with its own sources, language, rubrics, models, look,
  output and schedule, all on the page of the edition.
- **In the background:** collection on a schedule, and on Windows the tray, notifications and printing with a page
  limit.

Documentation: [user guide](docs/user-guide.en.md) · [Telegram keys](docs/telegram-keys.en.md) ·
[plugins and templates](docs/plugins.md).

## Download and run

You need Windows 10 (version 1809 or later) or Windows 11 and the Microsoft WebView2 Runtime. WebView2 comes with
Windows 11 and with an up-to-date Windows 10; if it is missing, Paper AI tells you where to get it.

1. Download `PaperAi-<version>-win-x64.zip` from [Releases](https://github.com/Nik-mmzd/paper-ai/releases).
2. Unpack it into a folder you can write to, for example `Documents` (not `Program Files`).
3. Start `PaperAi\PaperAi.exe`. A three-step setup asks for the language, the model and the first source.

There is no installer: the folder is the whole program. Paper AI keeps running in the tray when its window is closed;
to quit, click "Exit" at the bottom of the side panel or in the tray icon's menu (or turn the tray off on the
"Settings" screen).

### "Windows protected your PC"

Paper AI is not signed with a paid code-signing certificate, so Windows SmartScreen may stop the first start of a
downloaded copy. Click **More info**, then **Run anyway**. To avoid the warning, open the properties of the downloaded
zip before unpacking it and tick **Unblock**. Each release lists the SHA-256 checksum of the archive; you can compare it
with `Get-FileHash PaperAi-<version>-win-x64.zip` in PowerShell. The source code is open, and you can build the same
program yourself (see below).

## Linux and macOS

On Linux and macOS Paper AI works in the browser: the program is a small server that only this computer can reach, and
it opens the same interface in your default browser.

1. Download `PaperAi-<version>-linux-x64.tar.gz` (`linux-arm64` for ARM computers) or
   `PaperAi-<version>-osx-arm64.tar.gz` (a Mac with Apple silicon; `osx-x64` for an Intel Mac) from
   [Releases](https://github.com/Nik-mmzd/paper-ai/releases).
2. Unpack it into a folder you can write to, for example your home folder.
3. Start `PaperAi/PaperAi` from a terminal (on a Mac you can also double-click it in Finder: it opens in Terminal).
   The browser opens `http://localhost:7317`; if it does not, open that address yourself.

Keep the terminal window open while you use Paper AI: it collects on schedule only while it runs. Ctrl+C or closing the
window stops it; an open page then waits and reconnects by itself when Paper AI starts again. Starting it a second time
opens the browser on the running copy.

What is different from Windows:

- There are no PDF files and no printing after each collection. Open an issue on the "Issues" screen and press
  **Print**: the browser's print dialog prints it or saves it as PDF. Markdown and plugin formats are saved as on Windows.
- There is no tray icon, no notifications and no start with the system. To collect on schedule without a terminal
  window, start `PaperAi --no-browser` when you log in (startup applications of your desktop, a systemd user service,
  or login items on a Mac).
- API keys and the Telegram session are kept in `data/secrets.json`, which only you can read (mode 600), but they are
  not encrypted: Linux and macOS offer no per-user encryption that every program can use, as Windows does. Keep the data
  folder as private as a password file. Keys entered on Windows have to be entered again.
- The interface answers only on this computer (`localhost`), not on the network.

### Linux: "Couldn't find a valid ICU package"

Paper AI needs the ICU library, which almost every desktop distribution has. On a minimal system install it: on Debian
and Ubuntu the package `libicu` with a version number (`sudo apt install libicu72` on Debian 12, `libicu74` on Ubuntu
24.04), on Fedora `sudo dnf install libicu`, on Arch `sudo pacman -S icu`.

### macOS: "cannot be opened because the developer cannot be verified"

Paper AI is not notarized by Apple, so macOS blocks a downloaded copy. Once after unpacking, remove the download mark in
Terminal: `xattr -dr com.apple.quarantine ~/PaperAi` (the folder you unpacked). Each release lists the SHA-256
checksum of the archive; compare it with `shasum -a 256 PaperAi-<version>-osx-arm64.tar.gz`.

## Telegram

Telegram channels are read through your own Telegram account, read-only: Paper AI does not send messages, join
channels or mark anything as read. Telegram requires every application to have its own `api_id` and `api_hash`; get
yours as described in [docs/telegram-keys.en.md](docs/telegram-keys.en.md), then enter them and sign in on the
"Plugins" screen. Some builds come with default keys, and then the fields may stay empty.

## Where things are kept

- `data\` next to `PaperAi.exe` (`data/` next to `PaperAi` on Linux and macOS): settings, the database, the log, your
  own plugins and templates. If that folder is not writable, `%APPDATA%\PaperAi` is used (`~/.config/PaperAi` on Linux).
  "Settings" shows the exact place.
- Finished issues go to `Documents\Paper AI\<edition name>` unless you choose another folder.
- API keys and the Telegram session are encrypted with Windows for the current user. On another computer they have to
  be entered again. On Linux and macOS see above.

## Updating

Once a day Paper AI asks GitHub for the number of the latest version; nothing about you or your news is sent, and
nothing is installed by itself. The check can be turned off in "Settings → About". To update, quit Paper AI, unpack the
new archive over the old folder and start it again: the `data\` folder is not in the archive, so settings, sources and
issues stay.

## Command line

```
PaperAi.exe [--data <folder>] [--run [--edition <name>] | --autostart]
```

- `--run` collects an issue of every edition, one after another, with the current settings, saves them and exits.
  With `--edition` only that edition (by name) is collected. Use it with Windows Task Scheduler or another scheduler.
  The exit code is the worst of the editions: 0 — the issue is ready or there was nothing new; 1 — the collection
  failed; 2 — the issue is ready, but some outputs were not written; 3 — Paper AI could not start (for example, no
  WebView2 Runtime, or no such edition); 4 — another copy is running with the same data folder.
- `--data` uses another data folder.
- `--autostart` starts in the tray without a window; this is how Paper AI starts with Windows.

On Linux and macOS:

```
PaperAi [--data <folder>] [--port <number>] [--no-browser] [--run [--edition <name>]]
```

- `--run`, `--edition` and `--data` work as on Windows, with the same exit codes, and print the result in the terminal.
- `--port` sets the port of the interface (7317 by default; when it is taken, Paper AI picks a free one and says so).
- `--no-browser` does not open the browser, for example when Paper AI starts with the system.

## Plugins

A plugin is a .NET library in its own folder under `plugins\` in the data folder. Source plugins bring news from new
kinds of sources; article plugins download articles that Paper AI cannot read itself, for example from sites that let
only browsers in (Paper AI does not bypass such protection on its own); presentation plugins add page layouts and file
formats, for example for a word processor. Plugins implement the contract from
`PaperAi.Plugin.Abstractions` (MIT license) and may name their GitHub repository, so that users hear about new
versions. See [docs/plugins.md](docs/plugins.md). Plugins run with full rights: install only those you trust.

## Building from source

You need any .NET 10 SDK (10.0.100 or later) on Windows. The web mode alone (`src/PaperAi.Web`) also builds on Linux
and macOS.

```
dotnet build PaperAi.slnx
dotnet test --solution PaperAi.slnx
pwsh build/publish.ps1                       # artifacts\PaperAi-<version>-win-x64.zip
pwsh build/publish.ps1 -Runtime linux-x64    # artifacts\PaperAi-<version>-linux-x64.tar.gz (also linux-arm64, osx-x64, osx-arm64)
build/publish.sh                             # the same tar.gz on Linux and macOS without PowerShell, for this machine
                                             # (or --runtime linux-x64, linux-arm64, osx-x64, osx-arm64)
```

The portable build is self-contained and not trimmed (trimming breaks plugin loading). To give a build default
Telegram keys, set `PAPERAI_TELEGRAM_API_ID` and `PAPERAI_TELEGRAM_API_HASH` before building. Anyone can read them from
the built plugin, so never commit them and only use keys you are prepared to publish; keys a user enters take
precedence. `src/PaperAi.Cli` is a console tool for developers that runs the same pipeline without the window.

## License

Paper AI is free software under the GNU Lesser General Public License 3.0 or later (`COPYING`, `COPYING.LESSER`).
The plugin contract is under the MIT license. Third-party components and their licenses are listed in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
