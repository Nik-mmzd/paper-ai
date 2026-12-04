# Paper AI user guide

[Русская версия](user-guide.ru.md)

This guide goes through Paper AI screen by screen. How to download and start it on Windows, Linux and macOS is in the
[README](../README.md).

## How a collection works

Every collection makes an issue of one edition (see "Editions" below), whether **Collect now** or the schedule starts
it, and goes the same way:

1. Paper AI reads the sources of the edition that are turned on and takes the posts that are new since the last
   collection, but not older than a day (the "How far back to look" limit on the **Content** tab of the edition).
2. The rules of the **Ad filters** screen drop marked ads. They cost nothing.
3. When a feed gives only the beginning of an article, Paper AI downloads the whole article from the site.
4. The main model reads every post: whether it is an ad, whether it is worth the issue, which section it belongs to, a
   short summary and an importance from 1 to 5.
5. Obvious repeats (the same link, the same Telegram post, nearly the same text) are grouped.
6. The model for writing the issue goes through each section: it merges reports of the same event, leaves out what was
   already in recent issues and writes the notes, the most important first.
7. The issue appears on the **Issues** screen and, if you set it up, is saved into files and printed.

A post that went into an issue does not come back in later issues of the same edition. If a collection stops halfway
(you pressed **Stop**, the model failed or a spending limit was reached), the posts not yet processed wait for the next
collection: nothing is lost.

## Editions

An edition is a newspaper of its own: its sources, language, sections, instructions for the editor, models, limits,
look, files, printing and schedule. For example, a morning news paper in Russian and a weekly technology digest in
English. The first edition ("Main") is made at the first start; after an update from version 1.0 it holds all the
earlier settings, sources and issues.

- **Shared by all editions**: the sources and the posts collected from them, the ad filters, the models and the spending
  limits, the plugins and the settings of the program. A source is read once, and every edition that reads it analyses
  its posts by its own instructions. When the instructions and the model are the same (say, in a copy of an edition),
  the answers of the model are reused and not paid for again.
- **Each edition's own**: its issues and their numbers (each edition starts at No. 1), what was left out of them, the
  folders for files.
- Everything an edition has of its own is set up on its page (**Editions** in the side panel). The **Issues** screen
  shows the issues of one edition, chosen in its title when there are several.
- One collection runs at a time. When several editions are scheduled for the same time, they run one after another,
  and a collection that waited for another is not counted as missed.

## First start

A short setup asks three things; each step can be skipped and changed later:

1. **Language** of the interface and of the issues of the first edition. The issue can be in any language, whatever the
   language of the sources.
2. **Model**: the service, the key and the model name; press **Check** to make sure it answers (see the next section).
   This becomes the first model in **Settings** → **Models**.
3. **First source**: paste the address of a news site, press **Find**, and Paper AI finds its feed. The source goes
   into the first edition.

## Choosing a model

Paper AI works with any service that has an OpenAI-compatible API. The **Service** list has ready settings:

- **Ollama** runs models on your own computer, for free and without sending your news anywhere. Install it from
  [ollama.com](https://ollama.com), download a model (for example `ollama pull qwen3.5:4b`) and choose it in Paper AI.
  On an ordinary computer a small model takes about half a minute per news item and writes simpler texts.
- **OpenRouter** gives access to many models, including free ones with strict limits on requests.
- **OpenCode** and **Anthropic** are online services with paid models.
- **Other (enter the address)** is for any other OpenAI-compatible service.

For an online service paste your **API key** (the "Get a key at …" link leads to the right page), press **Load list** and
choose a model, or type its name. **Check** sends one short request with the settings as entered. Keys are kept in the
data folder: encrypted for your Windows account on Windows, and in a file only you can read on Linux and macOS.

You can set up several models, each with its own name, service, key and number of requests at the same time
(**Settings** → **Models**, **Add a model**): say, a local `local-ollama-qwen3` and a paid `anthropic-haiku`. The
**model for analysis** reads every post, so a cheap or free one is enough. The **model for writing the issue** writes
the notes; by default it is the same one, and you can choose another, stronger one. These are the defaults of the
program; an edition can have its own (the **General** tab of the edition → **Models**).

## Screens

The side panel goes from the everyday to the rare: **Issues**, **Editions**, **Sources**, **Ad filters**, **Plugins**
and **Settings**.

### Issues

With several editions, the edition is chosen in the title of the screen ("Issues · Main"). The choice is kept while
Paper AI runs; the tray menu and notifications open the screen on the edition of their issue.

**Collect news** starts a collection of this edition:

- **What is new since the last collection** is the usual choice.
- **News for a chosen period** takes every post of the period (**From**, **To**), including posts that were already in
  issues, and does not hide repeats of earlier issues. The limits of the settings are meant for one collection, so for
  a period they are multiplied by the **Limit multiplier**: by default half the days of the period, at least 1 (3.5 for
  a week). The line under the fields shows how many posts the model reads with it. **Selection**:
  - **Evenly by day**: every day of the period gets its share; the model reads the freshest posts of the day, and the
    issue takes the most important news of the day;
  - **Most important of the period**: the model reads the freshest posts of the period as far as the limit goes, and
    the issue takes the most important news of the whole period. If the first days are left out, raise the multiplier.

  RSS feeds give only their latest entries, so older posts come from the database if they were collected before and
  are still kept (**Settings** → **Keep posts, days**). Telegram channels are read for any period, up to 2,000
  messages of a channel per collection, counted from the end of the period.

While a collection runs, its steps are shown here and at the bottom of the side panel on every screen; **Stop** ends it,
and the posts not yet processed wait for the next collection.

On the left is the list of issues of the edition, with the number, the period, the tokens spent and the cost. On the
right, the **Issue** tab shows the selected issue. The **Digest** / **Newspaper** switch changes its layout without
asking the model again. Above the issue:

- **Open PDF** (Windows) saves the issue as PDF into the folder set on the **Schedule and output** tab of the edition
  and opens it.
- **Print**: on Windows, choose the printer, the number of copies and two-sided printing. On Linux and macOS it opens the
  browser's print dialog, which can also save a PDF ("Save as PDF").
- **Open in a new tab** (Linux and macOS) shows the issue on a page of its own.
- **Save Markdown** saves the issue as plain text with simple formatting.
- **Save as** appears when a plugin adds file formats, for example for a word processor.

Links to the sources under each note open in your browser.

The **Left out** tab shows what did not make it into the issue, and why: the posts the collection of this issue took
but did not turn into notes. These are ads by rules (with the rule), ads by the model, not interesting, repeats, and
posts over the limits of the issue (less important than what went in); the buttons above the list narrow it to one
kind. Posts over the reading limits are never read by the model, so they are only counted under the list. **Day**,
**3 days**, **Week** and **30 days** show the posts of the edition's sources for a period instead, also from
collections that made no issue. The headline opens the original post. While an edition has no issues, **What did not
make it into issues** under "No issues yet" opens the same list.

### Editions

The list of editions shows the language of each, how many sources it reads and how many issues it has, and when it
is collected next. A click opens the page of the edition. **Make a copy** makes an edition with the same settings and
sources, but with the schedule turned off, so that two editions do not start collecting and printing at once; the
copy opens at once. **Delete** removes the edition's issues from the program; PDF and Markdown files on disk and the
sources stay. The only edition cannot be deleted.

**New edition** at the bottom asks for a name and a language. A new edition starts with the defaults of its language
and reads no sources, so its page opens on the **Sources** tab. With a single edition, **Editions** in the side panel
opens its page right away; the list, with the form for a new edition, is behind **New edition** at the top of the page
and the "Editions" link in its title.

The page of an edition has four tabs. The changes on **General**, **Content** and **Schedule and output** are saved
together with **Save**; a dot marks a tab with unsaved changes, and **Make a copy** waits until they are saved.

#### General

- **Name** of the edition. It is shown on the **Issues** screen, in the tray menu and notifications, and in `{edition}`
  of file names.
- **Language of the issue**: pick one or type any language as a code (`uk`) or a name. The headings of the printed issue
  are built in for English, Russian and Ukrainian; other languages get English headings. When you change the language,
  the sections, instructions and publication names you have not edited change to that language. If you have edited
  some of them, Paper AI offers to replace them with the defaults of the new language in one click.
- **Models**: the model for analysis and the model for writing the issue of this edition: the **Program default**
  (chosen in **Settings** → **Models**) or any of your models.

#### Sources

All sources, with a mark at each one this edition reads; a mark is saved at once. Sources are shared by all editions:
they are added, changed and turned off on the **Sources** screen. **Add source** here adds one that goes straight into
this edition.

#### Content

What goes into the issues of the edition and how they look.

- **Sections**, one per line. Each news item goes into one of them; the last one takes everything that fits nowhere
  else.
- **Instructions for the editor**: in your own words, what news interests you, what to drop, what tone to use and how
  long the summaries should be. For example: "Only technology and science; skip celebrity news; a sentence or two per
  note."
- Under the sections, the instructions and the publication names there is a link **Use the defaults for the issue
  language** whenever the field holds something else.
- **Look of the issue**: **Layout** (newspaper, digest or a layout of a plugin or your own), **Paper size** (A4, A5,
  Letter), **Text size**, **Publication names** (one per line) and **How issues get their name**: a new random name for
  every issue, or one name picked once (**Pick another** changes it).
- **Limits** keep the work fast and the cost low:

  | Limit | Default | What it does |
  |---|---|---|
  | How far back to look, hours | 24 | Older posts are not taken, even after a long break |
  | Read from one source | 100 | The newest posts the model reads from each source per collection |
  | Read per collection | 500 | The total for one collection; caps the spending |
  | Into the issue from one source | 0 (no limit) | After the model has rated the news, the most important ones of each source go in |
  | News in the issue | 0 (no limit) | The most important news go in; the rest is not carried over |
  | Text length for the model, characters | 6000 | Longer posts and articles are cut |
  | Depth of reply chains | 3 | Replies joined with the original post into one news item; 0 does not join |
  | Remember published news, days | 3 | News of these days is not repeated in a new issue |

#### Schedule and output

- **Schedule**: lines of "days of the week and time"; the next collection is shown under them. The schedule works only
  while Paper AI runs; a missed collection is caught up by **Run a missed collection later** (**Settings** → **Start
  and tray**).
- **Files after each collection**: **Save PDF** (Windows), **Save Markdown** and formats of plugins, each into its folder
  (empty means `Documents/Paper AI/<edition name>`). **File name** may use `{publication}` (the name in the masthead),
  `{edition}` (the edition), `{date}`, `{date:yyyy-MM-dd HH-mm}` (a date in your own format) and `{id}` (the issue number
  in the edition).
- **Printing** (Windows): issues collected on schedule, or with `--run`, can go straight to a printer, with copies and
  two-sided printing. **Print at most, pages** is a safety limit: a longer issue is not printed, and you get a
  notification instead. **Collect now** never prints by itself.

### Sources

The list shows every source; sources are shared by the editions. It shows whether a source is on, when it was last read
and how it went. The **On** switch turns a source off for all editions without deleting it; deleting a source removes
the posts collected from it, while finished issues stay. With several editions (or when the only one leaves some source
out), the **Editions** column shows which editions read each source; a click on one opens the sources of that edition.
The source form has a **Read by the editions** list. A source added here goes into the edition chosen on the **Issues**
screen; one added on the page of an edition goes into that edition.

**Add source** first asks what kind of source it is:

- **RSS and Atom feeds** (JSON Feed too). Paste the address of a site or of its feed into the search box and press
  **Find**, or fill in the form yourself.
  - **Download full articles**: *Automatically* downloads an article only when the feed gives just its beginning;
    *Always* and *Never* do what they say.
  - **Remove from articles (XPath)**: parts of downloaded pages to drop before the text is taken, one XPath expression
    per line. For example, reader comments after an anchor: `//a[@name='comments']/following::*`.
- **Telegram** reads channels through your own account. First get the keys and sign in on the **Plugins** screen, as
  described in [telegram-keys.en.md](telegram-keys.en.md). The **Channel** is an `@username`, a `t.me` link or an id from
  the search results; the search shows your subscriptions first, then public channels. If Telegram cannot be reached
  directly, set a SOCKS5 proxy (with a login if needed) or an MTProxy link in the Telegram card on **Plugins**.
- Other kinds come with plugins.

Some sites let only browsers in and show anything else a check page. Paper AI does not get around such protection: for
such a site the status says so, articles are not downloaded, and the model reads the text that the feed itself gives.
An article plugin can download such pages for you.

### Ad filters

**Ad rules** catch ads before the model sees them:

- **Treat posts with an erid marking as ads**: erid is the ad marking required in Russia. It is looked for in the text
  and in the addresses of all links, including hidden links and buttons. A reply with erid marks the post it answers too.
- **Phrases**, one per line: a post containing the phrase is an ad. Case does not matter and whole words are matched;
  put a regular expression between slashes: `/promo ?code/`.
- **Link addresses**, one part of an address per line (`ads.example.com`, `utm_medium=ads`): a post is an ad if any of
  its links contains it.

The rules are shared by all editions, and changed rules apply from the next collection. Whatever the rules miss, the
model drops by the instructions for the editor (the **Content** tab of the edition). What the rules and the model left
out of an issue is on the **Left out** tab of the **Issues** screen.

### Plugins

Each plugin has a card: its kind (sources, articles, layouts), where it comes from (built in, comes with Paper AI,
third-party), its version and a mark when a newer version is out. Shared settings of a plugin, such as the Telegram
keys, and the step-by-step **Sign in** are here too: **Set up** unfolds them (a plugin waiting for a sign-in is unfolded
already), and a folded card shows whether the plugin is signed in. New plugins go into the plugin folder (**Open plugin folder** on
Windows; its path is shown on Linux and macOS) and load after a restart; folders that failed to load are listed with the
reason. A plugin is a program with full access to your computer: install only plugins you trust. Writing plugins:
[plugins.md](plugins.md).

### Settings

Settings of the program itself.

- **Interface language**: as in the system, English or Russian.
- **Start and tray**: **Start Paper AI with Windows** (then it opens no window, only the tray icon; with the tray turned
  off the window opens minimized), **Keep running in the tray when the window is closed** and **Run a missed collection
  later**: if the computer was off or asleep at a scheduled time, Paper AI collects once, a minute after it starts or
  wakes up. The first two exist on Windows only; on Linux and macOS the section is called **Schedule**.
- **Models**: see "Choosing a model" above. The list of models (**Edit**, remove, **Add a model**), and the default
  **Model for analysis** and **Model for writing the issue** of all editions. Each model has its own **Requests at the
  same time**: use 1 for free models with strict limits. **Price per million tokens** is needed only for services that do
  not publish their prices (for example Anthropic); local models are free. **Spending** shows the cost of the last 30
  days and has two limits: **Limit per collection** and **Limit per 30 days**. When a limit is reached, the collection
  stops asking the model and the rest waits for the next collection. Limits apply to paid models with a known price.
- **Data and log**: **Keep posts, days** (30 by default; older posts are deleted, issues stay), the data folder and the
  log folder (a file per day, the last 14 days).
- **Network**: the User-Agent Paper AI shows to sites when it downloads feeds and articles.
- **About**: **Check for updates once a day** and **Check now**. Paper AI only asks GitHub for the number of the latest
  version; nothing is sent about you and nothing is installed by itself.

## The tray and quitting (Windows)

To quit Paper AI, click **Exit** at the bottom of the side panel.

Closing the window keeps Paper AI running in the tray, so the schedule keeps working. The icon's menu has **Open Paper
AI**, **Collect now** (a submenu of the editions when there are several), **Latest issue** (the latest of all editions)
and **Exit**. After a scheduled collection, and after any collection that ends while the window is closed, a
notification tells the result; clicking it opens the issue.

With **Keep running in the tray when the window is closed** turned off (**Settings** → **Start and tray**) there is no
tray icon at all, and closing the window quits Paper AI. Instead of a notification about a scheduled collection, the
window's taskbar button flashes when the window is in the background.

## Your own layout

A new look of the issue needs no programming: copy the `templates/digest` folder from the program folder into
`templates/<name>/` in the data folder, change `template.json` (the name), `template.html` and `style.css`, and choose
the layout on the **Content** tab of the edition. What a template can use is described in
[plugins.md](plugins.md#templates).

## When something goes wrong

- **Check** fails: look at the address, the key and the model name; the error from the service is shown under the
  button.
- The service answers "too many requests" (free models): set **Requests at the same time** to 1 and lower **Read per
  collection**.
- "Price unknown": the cost is not counted in dollars and spending limits do not apply; enter the price in the model
  settings.
- No new issue: there was nothing new since the last collection, the sources could not be read (the **Sources** screen
  shows the status of each), the edition reads no source that is turned on (the **Sources** tab of the edition), or
  everything was dropped (**Left out** on the **Issues** screen tells why).
- To report a problem, attach the latest log file (**Settings → Data and log**) to an issue on
  [GitHub](https://github.com/Nik-mmzd/paper-ai/issues). Keys never get into the log.
