using System.Diagnostics;
using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using QuarterHour.Core.Configuration;
using QuarterHour.Core.Model;
using QuarterHour.Infrastructure.Storage;
using TUnit.Core.Interfaces;

namespace QuarterHour.EndToEndTests;

/// <summary>
/// Starts the real AppHost once per test session, with the app's data in a temporary directory: a starter workspace in
/// South African time with the agent scanners off, so nothing on the machine running the tests leaks in. The one
/// exception is a made-up Claude Code session, git commit and entry in September 2026, which no other test looks at.
/// Also starts a headless Chromium for the browser tests.
/// </summary>
public sealed class QuarterHourApp : IAsyncInitializer, IAsyncDisposable
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(3);

    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), "quarter-hour-e2e", Guid.NewGuid().ToString("N"));
    private DistributedApplication? _app;
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    /// <summary>The day the seeded session, commit and entry are on (a Monday).</summary>
    public static readonly DateOnly SeededDay = new(2026, 9, 14);

    /// <summary>A Tuesday in October, with one session of three blocks (09:00, 11:00 and 14:00, ten minutes each).</summary>
    public static readonly DateOnly SeededSessionDay = new(2026, 10, 13);

    /// <summary>The Wednesday after it, with one session of two blocks, the first already in an entry with two manual entries.</summary>
    public static readonly DateOnly SeededSplitDay = new(2026, 10, 14);

    /// <summary>The first look at the split day writes its merge to the journal, so tests that open it run one at a time.</summary>
    public const string SplitDayKey = "seeded split day";

    /// <summary>The day bar's tests run one at a time.</summary>
    public const string BarTestsKey = "day bar";

    /// <summary>
    /// The Thursday after that, with a session that ran in "e2e-home" but whose only commit, attached to it by hand, is in
    /// "e2e-client", where another session of the day ran and made no commit.
    /// </summary>
    public static readonly DateOnly SeededAwayDay = new(2026, 10, 15);

    /// <summary>
    /// A Monday in September with two orphan commits (10:00 and 15:00 local), one more from 21:00 the evening before, and a manual
    /// entry to attach them to.
    /// </summary>
    public static readonly DateOnly SeededTrayDay = new(2026, 9, 21);

    /// <summary>A Thursday with one orphan commit, and a session (09:00 local) and a manual entry to attach it to.</summary>
    public static readonly DateOnly SeededPickerDay = new(2026, 9, 24);

    /// <summary>A Monday with one orphan commit and a manual entry to drag it onto.</summary>
    public static readonly DateOnly SeededDragDay = new(2026, 9, 28);

    /// <summary>A Monday with one orphan commit and nothing on the page to attach it to.</summary>
    public static readonly DateOnly SeededBareDay = new(2026, 9, 7);

    /// <summary>A Wednesday with no orphans on it or the day before.</summary>
    public static readonly DateOnly SeededQuietDay = new(2026, 9, 16);

    /// <summary>
    /// A Tuesday in October for the day's bar: a session of two blocks (08:00 and 08:40 local), a meeting (10:00–11:00),
    /// a second session (14:00), a manual entry at 16:00 and one with no start time. Nothing happens from 11:00 to 14:00.
    /// </summary>
    public static readonly DateOnly SeededBarDay = new(2026, 10, 20);

    /// <summary>
    /// A Tuesday in October with one Development session (09:00–10:00 local) in the "e2e-ticks" repository, which made
    /// the three commits <see cref="TickCommits"/> during it.
    /// </summary>
    public static readonly DateOnly SeededTickDay = new(2026, 10, 27);

    /// <summary>The tick day's commit subjects, as the timesheet words them.</summary>
    public static readonly string[] TickCommits = ["Add the totals", "Bump the version", "Fix the rounding"];

    /// <summary>The Wednesday after the bar's day, with nothing on it.</summary>
    public static readonly DateOnly SeededEmptyBarDay = new(2026, 10, 21);

    /// <summary>The Saturday after it, with nothing on it.</summary>
    public static readonly DateOnly SeededEmptyWeekend = new(2026, 10, 24);

    public const string BarMeeting = "Plan the bar";
    public const string BarTimedManual = "Pair on the bar";
    public const string BarUntimedManual = "Write the bar notes";

    /// <summary>The subjects of the orphan commits, as the timesheet words them.</summary>
    public const string MorningOrphan = "Tidy the footer";
    public const string AfternoonOrphan = "Add search filters";
    public const string EveningBeforeOrphan = "Late night cleanup";
    public const string PickerOrphan = "Handle empty carts";
    public const string DragOrphan = "Add dark mode";
    public const string BareOrphan = "Explain the tray";

    /// <summary>The subject of the seeded commit, as the timesheet words it.</summary>
    public const string SeededCommitText = "Add export";

    /// <summary>What the seeded entry says before any commit is attached to it.</summary>
    public static readonly string[] SeededEntryTitles = ["Review the design", "Plan the release"];

    public Uri BaseAddress { get; private set; } = default!;

    public string DataDirectory => _dataDirectory;

    public async Task InitializeAsync()
    {
        SeedWorkspace();

        using CancellationTokenSource timeout = new(StartupTimeout);
        IDistributedApplicationTestingBuilder builder = await DistributedApplicationTestingBuilder
            .CreateAsync<Projects.QuarterHour_AppHost>(timeout.Token);

        // The Entra parameters are optional, but Aspire counts an empty value as missing and won't start the app. The
        // app ignores whitespace-only Graph settings, so a space means "not configured".
        builder.Configuration["Parameters:entra-tenant-id"] = " ";
        builder.Configuration["Parameters:entra-client-id"] = " ";

        IResourceWithEnvironment app = builder.Resources.OfType<IResourceWithEnvironment>().Single(resource => resource.Name == "app");
        builder.CreateResourceBuilder(app).WithEnvironment("QuarterHour__DataDirectory", _dataDirectory);

        _app = await builder.BuildAsync(timeout.Token);
        await _app.StartAsync(timeout.Token);
        await _app.Services.GetRequiredService<ResourceNotificationService>().WaitForResourceHealthyAsync("app", timeout.Token);
        BaseAddress = _app.GetEndpoint("app", "https");

        // Every change in the app rebuilds the timesheets of every open page, one build at a time, and a period's first
        // build reads its sessions and git history: with the tests running side by side, a page can take well over
        // Playwright's five seconds to show the outcome of a click. Wait as long for an outcome as for an action.
        Assertions.SetDefaultExpectTimeout(30_000);
        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
    }

    /// <summary>An HTTP client for the app that accepts its development certificate.</summary>
    public HttpClient CreateHttpClient() => _app!.CreateHttpClient("app", "https");

    /// <summary>A fresh browser tab (and Blazor circuit) on the app.</summary>
    public async Task<IPage> OpenPageAsync()
    {
        IBrowserContext context = await _browser!.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = BaseAddress.ToString(),
            IgnoreHTTPSErrors = true,
            Locale = "en-ZA",
            TimezoneId = "Africa/Johannesburg",
        });
        context.SetDefaultTimeout(30_000);
        return await context.NewPageAsync();
    }

    private void SeedWorkspace()
    {
        WorkspaceConfig config = DefaultWorkspace.Create().Normalize();
        config.General.TimeZoneId = "South Africa Standard Time";
        foreach (AgentScannerSettings scanner in config.Agents.Scanners)
        {
            scanner.Enabled = false;
        }

        config.Agents.AgentsView.Enabled = false;
        WorkspaceStore store = new(new DataDirectory(_dataDirectory));
        SeedAgentWork(config, store);
        store.SaveConfig(config);
    }

    /// <summary>
    /// One Claude Code session in a git repository, with a commit made during it (11:30 local time), and an entry of two
    /// manual entries on the same day. The commit starts out described by the session, by time.
    /// </summary>
    private void SeedAgentWork(WorkspaceConfig config, WorkspaceStore store)
    {
        string repository = Path.Combine(_dataDirectory, "repositories", "e2e-portal");
        Directory.CreateDirectory(repository);
        string commitDate = "2026-09-14T09:30:00Z";
        Git(repository, [], "init", "--quiet");
        Git(repository, [], "config", "user.email", "e2e@example.com");
        Git(repository, [], "config", "user.name", "E2E");
        Git(repository, new() { ["GIT_AUTHOR_DATE"] = commitDate, ["GIT_COMMITTER_DATE"] = commitDate }, "commit", "--allow-empty", "--quiet", "-m", "feat: add export");

        foreach ((string date, string subject) in new[]
        {
            ("2026-09-21T08:00:00Z", "fix: tidy the footer"),
            ("2026-09-21T13:00:00Z", "feat: add search filters"),
            ("2026-09-20T19:00:00Z", "chore: late night cleanup"),
            ("2026-09-24T08:00:00Z", "fix: handle empty carts"),
            ("2026-09-28T08:00:00Z", "feat: add dark mode"),
            ("2026-09-07T08:00:00Z", "docs: explain the tray"),
        })
        {
            Git(repository, new() { ["GIT_AUTHOR_DATE"] = date, ["GIT_COMMITTER_DATE"] = date }, "commit", "--allow-empty", "--quiet", "-m", subject);
        }

        string sessions = Path.Combine(_dataDirectory, "sessions");
        string projectDirectory = Path.Combine(sessions, "projects", "e2e-portal");
        Directory.CreateDirectory(projectDirectory);
        File.WriteAllLines(Path.Combine(projectDirectory, "e2e-session.jsonl"), new[] { "09:00", "09:10", "09:20", "09:35", "09:50" }
            .Select((time, index) => JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["type"] = index % 2 == 0 ? "user" : "assistant",
                ["timestamp"] = $"2026-09-14T{time}:00.000Z",
                ["cwd"] = repository,
                ["gitBranch"] = "main",
            })));
        WriteSession(projectDirectory, "e2e-three", Path.Combine(_dataDirectory, "repositories", "e2e-search"),
            "2026-10-13T07:00", "2026-10-13T07:05", "2026-10-13T09:00", "2026-10-13T09:05", "2026-10-13T12:00", "2026-10-13T12:05");
        WriteSession(projectDirectory, "e2e-split", Path.Combine(_dataDirectory, "repositories", "e2e-search"),
            "2026-10-14T07:00", "2026-10-14T07:10", "2026-10-14T09:00", "2026-10-14T09:10", "2026-10-14T09:20");
        SeedAwaySession(projectDirectory);
        WriteSession(projectDirectory, "e2e-bar-one", Path.Combine(_dataDirectory, "repositories", "e2e-bar"),
            "2026-10-20T06:00", "2026-10-20T06:10", "2026-10-20T06:40", "2026-10-20T06:50");
        WriteSession(projectDirectory, "e2e-bar-two", Path.Combine(_dataDirectory, "repositories", "e2e-bar"), "2026-10-20T12:00", "2026-10-20T12:10");
        SeedBarMeeting();
        SeedTickSession(projectDirectory);

        // A session in a folder that isn't the portal repository: it can't take the portal's commits by time, so they stay orphans.
        WriteSession(projectDirectory, "e2e-notes", Path.Combine(_dataDirectory, "repositories", "e2e-notes"), "2026-09-24T07:00", "2026-09-24T07:10");
        AgentScannerSettings claude = config.Agents.Scanners.Single(scanner => scanner.Kind == AgentKind.ClaudeCode);
        claude.Enabled = true;
        claude.Paths = [sessions];

        Journal journal = store.LoadJournal();
        foreach ((string id, string description) in new[] { ("e2e-m1", SeededEntryTitles[0]), ("e2e-m2", SeededEntryTitles[1]) })
        {
            journal.ManualEntries.Add(new ManualEntry { Id = id, Date = SeededDay, Minutes = 30, CategoryId = DefaultWorkspace.ClientDevelopment, Description = description });
            journal.Overrides[$"manual:{id}"] = new ActivityOverride { Entry = "e2e-entry" };
        }

        foreach ((string id, string description) in new[] { ("e2e-m3", "Write the notes"), ("e2e-m4", "Tidy the board") })
        {
            journal.ManualEntries.Add(new ManualEntry { Id = id, Date = SeededSplitDay, Minutes = 30, CategoryId = DefaultWorkspace.ClientDevelopment, Description = description });
            journal.Overrides[$"manual:{id}"] = new ActivityOverride { Entry = "e2e-split-entry" };
        }

        foreach ((string id, DateOnly date, string description) in new[]
        {
            ("e2e-t1", SeededTrayDay, "Prepare the demo"),
            ("e2e-t2", SeededPickerDay, "Review the pull requests"),
            ("e2e-t3", SeededDragDay, "Plan the sprint"),
        })
        {
            journal.ManualEntries.Add(new ManualEntry { Id = id, Date = date, Minutes = 30, CategoryId = DefaultWorkspace.ClientDevelopment, Description = description });
        }

        journal.ManualEntries.Add(new ManualEntry { Id = "e2e-bar-timed", Date = SeededBarDay, Start = new TimeOnly(16, 0), Minutes = 30, CategoryId = DefaultWorkspace.ClientDevelopment, Description = BarTimedManual });
        journal.ManualEntries.Add(new ManualEntry { Id = "e2e-bar-untimed", Date = SeededBarDay, Minutes = 30, CategoryId = DefaultWorkspace.ClientDevelopment, Description = BarUntimedManual });

        // Only the morning block of the split session is in the entry; the day's page merges the rest in.
        journal.Overrides["agent:claude-code:e2e-split:20261014T090000"] = new ActivityOverride { Entry = "e2e-split-entry" };
        SeedAwayChoice(journal);
        // The tick session's messages are 20 minutes apart, more than the idle gap, so each is a block of its own: give
        // them all the category, as its dialog would, so the session is one line whatever test looks at it first.
        foreach (string block in new[] { "090000", "092000", "094000", "100000" })
        {
            journal.Overrides[$"agent:claude-code:e2e-ticks:20261027T{block}"] = new ActivityOverride { CategoryId = DefaultWorkspace.ClientDevelopment };
        }
        store.SaveJournal(journal);
    }

    private string? _awayCommit;

    /// <summary>October's calendar, as if imported: one meeting on the bar's day, 10:00 to 11:00 local.</summary>
    private void SeedBarMeeting() => new CalendarCache(new DataDirectory(_dataDirectory)).Save("2026-10", new CalendarSnapshot
    {
        FetchedAt = DateTimeOffset.UtcNow,
        Source = "Imported e2e.ics",
        Events =
        [
            new CalendarEvent
            {
                Id = "e2e-bar-meeting",
                Subject = BarMeeting,
                Start = new DateTimeOffset(2026, 10, 20, 10, 0, 0, TimeSpan.FromHours(2)),
                End = new DateTimeOffset(2026, 10, 20, 11, 0, 0, TimeSpan.FromHours(2)),
                Response = "accepted",
                AttendeeCount = 3,
            },
        ],
    });

    /// <summary>
    /// A session in a folder that isn't a repository ("e2e-home", 09:00 local), a second one in the "e2e-client" repository
    /// (14:00 local), and a commit in that repository made at 10:00 local.
    /// </summary>
    private void SeedAwaySession(string projectDirectory)
    {
        string client = Path.Combine(_dataDirectory, "repositories", "e2e-client");
        Directory.CreateDirectory(client);
        string commitDate = "2026-10-15T08:00:00Z";
        Git(client, [], "init", "--quiet");
        Git(client, [], "config", "user.email", "e2e@example.com");
        Git(client, [], "config", "user.name", "E2E");
        Git(client, new() { ["GIT_AUTHOR_DATE"] = commitDate, ["GIT_COMMITTER_DATE"] = commitDate }, "commit", "--allow-empty", "--quiet", "-m", "feat: ship away");
        _awayCommit = GitOutput(client, "rev-parse", "HEAD");
        WriteSession(projectDirectory, "e2e-away", Path.Combine(_dataDirectory, "repositories", "e2e-home"), "2026-10-15T07:00", "2026-10-15T07:05");
        WriteSession(projectDirectory, "e2e-client-session", client, "2026-10-15T12:00", "2026-10-15T12:05");
    }

    /// <summary>The tick day's session, in a repository where it made three commits.</summary>
    private void SeedTickSession(string projectDirectory)
    {
        string repository = Path.Combine(_dataDirectory, "repositories", "e2e-ticks");
        Directory.CreateDirectory(repository);
        Git(repository, [], "init", "--quiet");
        Git(repository, [], "config", "user.email", "e2e@example.com");
        Git(repository, [], "config", "user.name", "E2E");
        foreach ((string date, string subject) in new[]
        {
            ("2026-10-27T07:15:00Z", "feat: add the totals"),
            ("2026-10-27T07:30:00Z", "chore: bump the version"),
            ("2026-10-27T07:45:00Z", "fix: fix the rounding"),
        })
        {
            Git(repository, new() { ["GIT_AUTHOR_DATE"] = date, ["GIT_COMMITTER_DATE"] = date }, "commit", "--allow-empty", "--quiet", "-m", subject);
        }

        WriteSession(projectDirectory, "e2e-ticks", repository, "2026-10-27T07:00", "2026-10-27T07:20", "2026-10-27T07:40", "2026-10-27T08:00");
    }

    /// <summary>Attaches the away session's only commit to its block, which is what makes it count as "e2e-client".</summary>
    private void SeedAwayChoice(Journal journal) =>
        journal.Candidates[$"commit:{_awayCommit}"] = new CandidateOverride { BlockId = "agent:claude-code:e2e-away:20261015T090000" };

    /// <summary>A Claude Code session made of messages at the given UTC times, in a folder that isn't a git repository.</summary>
    private static void WriteSession(string projectDirectory, string sessionId, string folder, params string[] times)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllLines(Path.Combine(projectDirectory, $"{sessionId}.jsonl"), times
            .Select((time, index) => JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["type"] = index % 2 == 0 ? "user" : "assistant",
                ["timestamp"] = $"{time}:00.000Z",
                ["cwd"] = folder,
                ["gitBranch"] = "main",
            })));
    }

    private static void Git(string folder, Dictionary<string, string> environment, params string[] arguments)
    {
        ProcessStartInfo start = new("git") { WorkingDirectory = folder, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach ((string name, string value) in environment)
        {
            start.Environment[name] = value;
        }

        using Process process = Process.Start(start) ?? throw new InvalidOperationException("git didn't start.");
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {error}");
        }
    }

    private static string GitOutput(string folder, params string[] arguments)
    {
        ProcessStartInfo start = new("git") { WorkingDirectory = folder, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start) ?? throw new InvalidOperationException("git didn't start.");
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output.Trim().ToLowerInvariant();
    }

    public async ValueTask DisposeAsync()
    {
        if (_browser is not null)
        {
            await _browser.DisposeAsync();
        }

        _playwright?.Dispose();
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }

        try
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
