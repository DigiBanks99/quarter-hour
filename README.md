# QuarterHour

Builds the monthly Entelect timesheet from your calendar and your AI agent coding sessions, then writes the
upload file the Timesheet system imports, laid out like its `TimesheetUpload.xlsx` template: a `TimesheetUpload`
sheet with a `TimesheetEntry` table of Date, Project, Category, Hours, Minutes, Billable (Yes/No), Description,
TicketNumber, Sentiment (Neutral/Happy/Sad) and WorkedFrom (Home/Entelect/Client/Other).

## Install

Download the build for your machine from [Releases](https://github.com/DigiBanks99/quarter-hour/releases); it needs
no .NET install. Keep the folder together: the executable reads `appsettings.json` and `wwwroot` beside it.

- **Windows (x64)**: unzip `QuarterHour-<version>-win-x64.zip` and run `QuarterHour\QuarterHour.exe`. The build
  isn't signed, so SmartScreen may warn: **More info → Run anyway**.
- **macOS (Apple silicon)**: unpack `QuarterHour-<version>-osx-arm64.tar.gz`, then in Terminal:

  ```sh
  xattr -dr com.apple.quarantine QuarterHour   # it isn't notarized, so Gatekeeper would block it
  ./QuarterHour/QuarterHour
  ```

  Classic Outlook isn't available on a Mac: use Microsoft Graph or an .ics import for the calendar.

It opens `http://localhost:7711` in your browser and runs until you close its window (or press Ctrl+C).

Every push to `main` is released. [Nerdbank.GitVersioning](https://github.com/dotnet/Nerdbank.GitVersioning)
numbers it from `version.json` and the commits since that changed (`0.1.41`, `0.1.42`, …); `dotnet nbgv get-version`
shows the number locally. `.github/workflows/release.yml` runs the unit and integration tests, builds both downloads,
starts each once as a smoke test and publishes a GitHub release with checksums. Pushes that only touch Markdown or
`docs/` aren't released. To start a new minor or major version, change `version` in `version.json`.

## Run it from source

Needs the .NET 11 SDK.

```powershell
aspire start
```

To take it to a machine without the SDK, publish a self-contained build and copy the folder:

```powershell
dotnet publish src/QuarterHour.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o dist/QuarterHour
dist/QuarterHour/QuarterHour.exe                # opens http://localhost:7711 in the browser
```

It listens on `http://localhost:7711` (`--urls http://localhost:<port>` to change it). Starting it again while it runs
just opens the running one. Set `QuarterHour__OpenBrowser=false` to stop it opening the browser.

Data lives in `%LOCALAPPDATA%\QuarterHour` on Windows and `~/Library/Application Support/QuarterHour` on macOS (`config.json`, `journal.json`, cached calendars). Set
`QUARTERHOUR_DATA` to keep it elsewhere. **Settings → Data** downloads/imports the configuration to move it between machines.

## First-time setup

1. **Categories → Learn from a previous timesheet**: upload last month's `TimesheetExport.xlsx`. It renames the
   "Client project" placeholder to your real project, maps recurring meetings, learns your weekday locations,
   and turns on the daily top-up with the category your "what I worked on" rows used (e.g. Analysis).
2. **Settings → Calendar**: choose a source.
   - *Microsoft Graph*: register an app in Entra ID (Mobile and desktop platform, redirect URI `http://localhost`,
     allow public client flows, delegated **Calendars.Read**, ideally with admin consent), paste its client ID and
     tenant, sign in. Full steps are in the app. No client secret is needed: you sign in as yourself.
     To hand a team the registration once, put a `graph.json` in the data folder:
     `{ "TenantId": "contoso.onmicrosoft.com", "ClientId": "…" }`. Neither value is secret, and it survives upgrades;
     what Settings → Calendar saves still wins.
   - *Classic Outlook on this PC*: reads Outlook through COM — no registration needed (not the new Outlook).
   - *.ics import*: Outlook → File → Save Calendar, then import the file for the period.
3. **Settings → Agent sessions**: Claude Code, Copilot CLI, Codex, OpenCode (SQLite and older JSON) and Pi are
   read directly from their usual folders. Turn on **AgentsView** (`agentsview serve`) for everything else.
4. **Mapping**: drag each meeting series / project onto a category (or "Not relevant"), or pull a line from its
   handle. Pin meetings that always happen somewhere (e.g. coffee runs at Client).
5. **Overview → Day review → Export**: fix gaps and unmapped items, then download the .xlsx and upload it. On a day's page, a bar across the top of the Activities tab shows the day's sessions, meetings and gaps in your working hours (**Settings → Targets**); point at a segment to find its row, or click it to open the row. Each row lists the commits and pull requests that describe it, and a tray at the top holds those no session took: drag one onto a row, pick a row for it, or mark it not relevant.

## How time is counted

- **Rules**: relevance filters (cancelled, declined, free, all-day reminders) → your direct mappings → heuristic
  rules in order (regex, organiser, attendees, Outlook categories, show-as, project, branch…). First match wins.
- **Agent sessions** become blocks of activity; a pause longer than 15 min ends a block, and 5 min is added after each.
- **Overlaps**: manual entries beat meetings, meetings beat agent work; agents running side by side split the
  overlap evenly; double-booked meetings: the earlier one wins.
- **Rounding** to 15 min, rounding up from 7 min past the quarter (50m → 45m, 3h22m → 3h30m), per meeting and per
  day's agent work per category/location. Strict "nearest" is a setting (round up from 8).
- **Lines**: a day's agent work is written as one line per project, sharing the rounded time between them. A
  description the upload would reject (over 256 characters) is split over more lines the same way.
- **Location**: entry change → meeting pin → day setting → weekly/fortnightly/monthly schedule → default.
- **Targets**: warns below 160 billable hours (less leave); flags working days short of 8 h; SA public holidays built in.
- On a full leave day, meetings still in the calendar are left out.

## Develop

```powershell
dotnet build QuarterHour.slnx
dotnet test --solution QuarterHour.slnx       # TUnit + Shouldly
python samples/make-sample-calendar.py         # regenerates samples/november-2026.ics
```

`tests/QuarterHour.EndToEndTests` starts the AppHost with Aspire.Hosting.Testing (data in a temporary directory,
agent scanners off), imports `samples/november-2026.ics` through the UI with Playwright and checks the export. It
needs Chromium once, after a build:

```powershell
pwsh tests/QuarterHour.EndToEndTests/bin/Debug/net10.0/playwright.ps1 install chromium
dotnet test --project tests/QuarterHour.EndToEndTests
```

CI (`.github/workflows/ci.yml`) runs the unit and integration tests on Windows. On Linux it regenerates the sample
calendar (and fails if the committed one is stale), then runs the end-to-end tests.

`src/QuarterHour.Core` is the pure domain (rules, timeline, rounding, locations, export rows, learning),
`src/QuarterHour.Infrastructure` the readers/writers (Graph, Outlook, .ics, agent stores, AgentsView, ClosedXML),
`src/QuarterHour.App` the Blazor Server + MudBlazor UI (`wwwroot/js/mapping-board.js` draws the board's links).
