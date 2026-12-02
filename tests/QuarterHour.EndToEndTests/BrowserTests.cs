using System.Net;
using ClosedXML.Excel;
using Microsoft.Playwright;

namespace QuarterHour.EndToEndTests;

[ClassDataSource<QuarterHourApp>(Shared = SharedType.PerTestSession)]
public sealed class BrowserTests(QuarterHourApp app)
{
    /// <summary>Tests that read or change the seeded three-block session's day run one at a time.</summary>
    private const string SessionDay = "seeded session day";

    [Test]
    [Arguments("Overview", "Overview · QuarterHour")]
    [Arguments("Mapping", "Mapping · QuarterHour")]
    [Arguments("Projects", "Projects · QuarterHour")]
    [Arguments("Rules", "Rules · QuarterHour")]
    [Arguments("Categories", "Categories · QuarterHour")]
    [Arguments("Locations", "Locations · QuarterHour")]
    [Arguments("Export", "Export · QuarterHour")]
    [Arguments("Settings", "Settings · QuarterHour")]
    public async Task APageIsOpenedFromTheMenu(string link, string title)
    {
        IPage page = await app.OpenPageAsync();
        List<string> consoleErrors = [];
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
            {
                consoleErrors.Add(message.Text);
            }
        };

        await page.GotoAsync("/settings");
        await page.WaitForInteractiveAsync();
        await page.NavigateAsync(link);
        await Assertions.Expect(page).ToHaveTitleAsync(title);
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        bool crashed = await page.Locator("#blazor-error-ui").IsVisibleAsync();
        int failedTimesheets = await page.GetByText("Couldn't build the timesheet").CountAsync();

        ItShouldNotCrashTheCircuit();
        ItShouldBuildTheTimesheet();
        ItShouldNotLogErrorsInTheBrowser();

        await page.Context.CloseAsync();

        void ItShouldNotCrashTheCircuit() => crashed.ShouldBeFalse();

        void ItShouldBuildTheTimesheet() => failedTimesheets.ShouldBe(0);

        void ItShouldNotLogErrorsInTheBrowser() => consoleErrors.ShouldBeEmpty();
    }

    [Test]
    public async Task TheCommitsBoardIsOpenedWithoutAgentWork()
    {
        IPage page = await app.OpenPageAsync();
        List<string> consoleErrors = [];
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
            {
                consoleErrors.Add(message.Text);
            }
        };

        await page.GotoAsync("/mapping");
        await page.WaitForInteractiveAsync();
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { NameRegex = new System.Text.RegularExpressions.Regex("Commits & PRs") }).ClickAsync();
        await Assertions.Expect(page.Locator(".qh-board-candidates")).ToBeVisibleAsync();
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        bool crashed = await page.Locator("#blazor-error-ui").IsVisibleAsync();
        string unattributed = await page.Locator(".qh-orphans .qh-col-head").InnerTextAsync();

        ItShouldNotCrashTheCircuit();
        ItShouldShowAnEmptyUnattributedColumn();
        ItShouldNotLogErrorsInTheBrowser();

        await page.Context.CloseAsync();

        void ItShouldNotCrashTheCircuit() => crashed.ShouldBeFalse();

        void ItShouldShowAnEmptyUnattributedColumn() => unattributed.ShouldContain("Unattributed (0)");

        void ItShouldNotLogErrorsInTheBrowser() => consoleErrors.ShouldBeEmpty();
    }

    [Test]
    public async Task TheSampleCalendarIsImportedAndExported()
    {
        IPage page = await app.OpenPageAsync();
        await page.GotoAsync("/settings");
        await page.WaitForInteractiveAsync();
        await page.ShowPeriodAsync(2026, 11);
        ILocator upload = page.Locator("input[type=file][accept^='.ics']");
        // Blazor tags the input once its circuit is wired up; files set before that are silently dropped.
        await upload.EvaluateAsync("input => new Promise(resolve => { const check = () => input._blazorInputFileNextFileId !== undefined ? resolve() : setTimeout(check, 50); check(); })");
        await upload.SetInputFilesAsync(Pages.Sample("november-2026.ics"));
        ILocator imported = page.Locator(".mud-snackbar").Filter(new LocatorFilterOptions { HasText = "Imported" });
        await Assertions.Expect(imported).ToBeVisibleAsync();
        string importMessage = await imported.InnerTextAsync();

        await page.NavigateAsync("Overview");
        await Assertions.Expect(page.Locator("h4.qh-title")).ToHaveTextAsync("November 2026");
        string overview = await page.Locator(".qh-page-head").InnerTextAsync();

        using HttpClient client = app.CreateHttpClient();
        using HttpResponseMessage export = await client.GetAsync("/api/export/2026-11");
        using XLWorkbook workbook = new(await export.Content.ReadAsStreamAsync());
        IXLTable entries = workbook.Worksheet("TimesheetUpload").Table("TimesheetEntry");
        List<DateTime> dates = [.. entries.DataRange.Rows().Select(row => row.Field("Date").GetDateTime())];

        await page.Context.CloseAsync();

        ItShouldImportNovembersMeetings();
        ItShouldShowTheCalendarAsSynced();
        ItShouldDownloadTheUploadFile();
        ItShouldOnlyExportNovember();

        void ItShouldImportNovembersMeetings() => importMessage.ShouldBe("Imported 77 events for November 2026.");

        void ItShouldShowTheCalendarAsSynced() => overview.ShouldContain("calendar synced");

        void ItShouldDownloadTheUploadFile() => export.StatusCode.ShouldBe(HttpStatusCode.OK);

        void ItShouldOnlyExportNovember() => dates.ShouldSatisfyAllConditions(
            () => dates.ShouldNotBeEmpty(),
            () => dates.ShouldAllBe(date => date.Year == 2026 && date.Month == 11));
    }

    [Test]
    public async Task PartOfTheMonthIsPickedForTheExport()
    {
        IPage page = await app.OpenPageAsync();
        await page.GotoAsync("/settings");
        await page.WaitForInteractiveAsync();
        await page.ShowPeriodAsync(2026, 11);
        await page.NavigateAsync("Export");
        ILocator head = page.Locator(".qh-page-head");
        await Assertions.Expect(head).ToContainTextAsync("TimesheetUpload 2026-11.xlsx");

        ILocator range = page.Locator(".qh-export-range");
        ILocator from = range.GetByRole(AriaRole.Textbox, new LocatorGetByRoleOptions { Name = "From", Exact = true });
        ILocator to = range.GetByRole(AriaRole.Textbox, new LocatorGetByRoleOptions { Name = "To", Exact = true });
        await from.FillAsync("3 Nov 2026");
        await from.PressAsync("Tab");
        await to.FillAsync("14 Nov 2026");
        await to.PressAsync("Tab");
        await Assertions.Expect(head).ToContainTextAsync("TimesheetUpload 2026-11 (03–14).xlsx");
        string note = await page.Locator(".qh-checklist").InnerTextAsync();

        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Whole month" }).ClickAsync();
        await Assertions.Expect(head).ToContainTextAsync("TimesheetUpload 2026-11.xlsx");
        string wholeMonth = await head.InnerTextAsync();

        await page.Context.CloseAsync();

        ItShouldSayHowManyDaysTheUploadHolds();
        ItShouldGoBackToTheWholeMonth();

        void ItShouldSayHowManyDaysTheUploadHolds() => note.ShouldContain("The upload holds 12 days (3–14 Nov) of November 2026");

        void ItShouldGoBackToTheWholeMonth() => wholeMonth.ShouldNotContain("(03–14)");
    }

    [Test]
    public async Task AnEntrysDescriptionIsOverriddenWithATitleUnticked()
    {
        IPage page = await app.OpenPageAsync();
        await page.GotoAsync("/settings");
        await page.WaitForInteractiveAsync();
        await page.ShowPeriodAsync(2026, 11);
        await page.GotoAsync("/day/2026-11-08");
        await page.WaitForInteractiveAsync();

        foreach (string title in new[] { "Wire up search", "Fix filters", "Write the docs" })
        {
            await page.AddManualEntryAsync("Development", title);
        }

        ILocator rows = page.Locator(".qh-activities tbody tr");
        await Assertions.Expect(rows).ToHaveCountAsync(3);
        await page.GroupWithAsync("Fix filters", "Wire up search");
        await page.GroupWithAsync("Write the docs", "Entry:");
        ILocator entryRow = page.Locator(".qh-entry-row");
        await Assertions.Expect(entryRow).ToHaveCountAsync(1);
        await Assertions.Expect(entryRow).ToContainTextAsync("Entry of 3 activities");

        await page.GetByRole(AriaRole.Tab, new PageGetByRoleOptions { NameRegex = new System.Text.RegularExpressions.Regex("Timesheet lines") }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Edit the entry's description" }).ClickAsync();
        ILocator dialog = page.GetByRole(AriaRole.Dialog);
        await dialog.GetByLabel("Keep Fix filters", new LocatorGetByLabelOptions { Exact = false }).UncheckAsync();
        await dialog.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Override description" }).ClickAsync();
        await dialog.GetByLabel("Override description").FillAsync("Search and docs for the portal");
        await dialog.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Save", Exact = true }).ClickAsync();
        await Assertions.Expect(dialog).ToHaveCountAsync(0);

        ILocator line = page.Locator(".qh-line-entry-description");
        await Assertions.Expect(line).ToHaveTextAsync(new System.Text.RegularExpressions.Regex(@"^\s*Search and docs for the portal\s*$"));
        string text = (await line.InnerTextAsync()).Trim();
        string hours = await page.Locator(".qh-lines tbody tr").Filter(new LocatorFilterOptions { Has = line }).Locator(".qh-col-hours input").InputValueAsync();

        await page.Context.CloseAsync();

        ItShouldSayExactlyTheOverride();
        ItShouldStillCountTheUntickedTime();

        void ItShouldSayExactlyTheOverride() => text.ShouldBe("Search and docs for the portal");

        void ItShouldStillCountTheUntickedTime() => hours.ShouldBe("3.00");
    }

    [Test]
    public async Task ADevelopmentBlockIsGroupedWithAnAnalysisBlockAndTheWarningIsDismissed()
    {
        IPage page = await OpenDayAsync("2026-11-15");
        foreach ((string category, string title) in new[] { ("Development", "Build the dashboard"), ("Analysis", "Review the pull request"), ("Analysis", "Write it up") })
        {
            await page.AddManualEntryAsync(category, title);
        }

        int warningsBefore = await page.Locator("[data-entry-warning]").CountAsync();
        await page.GroupWithAsync("Build the dashboard", "Review the pull request");
        ILocator entryRow = page.Locator(".qh-entry-row");
        await Assertions.Expect(entryRow).ToHaveCountAsync(1);
        await Assertions.Expect(entryRow).ToContainTextAsync("Entry of 2 activities");
        ILocator rowWarning = entryRow.Locator("[data-entry-warning]");
        await Assertions.Expect(rowWarning).ToHaveCountAsync(1);
        string rowReason = await rowWarning.Locator(".qh-entry-warning-icon").GetAttributeAsync("aria-label") ?? "";
        string rowCategory = await entryRow.Locator(".qh-col-category").InnerTextAsync();

        await ShowLinesAsync(page);
        ILocator lineWarning = page.Locator(".qh-line-entry-description [data-entry-warning]");
        await Assertions.Expect(lineWarning).ToHaveCountAsync(1);
        string lineReason = await lineWarning.Locator(".qh-entry-warning-icon").GetAttributeAsync("aria-label") ?? "";
        string lineCategory = await page.Locator(".qh-lines tbody tr").Filter(new LocatorFilterOptions { Has = page.Locator(".qh-line-entry-description") }).Locator(".qh-line-category").InnerTextAsync();

        await lineWarning.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Dismiss the warning" }).ClickAsync();
        await Assertions.Expect(page.Locator("[data-entry-warning]")).ToHaveCountAsync(0);
        await ShowActivitiesAsync(page);
        int warningsAfterDismissing = await page.Locator("[data-entry-warning]").CountAsync();

        await page.GroupWithAsync("Write it up", "Entry:");
        await Assertions.Expect(entryRow).ToContainTextAsync("Entry of 3 activities");
        int warningsAfterAnotherBlockOfTheSameKind = await page.Locator("[data-entry-warning]").CountAsync();

        await page.Context.CloseAsync();

        ItShouldHaveShownNoWarningBeforeAnythingWasGrouped();
        ItShouldExplainTheMixOnTheRow();
        ItShouldExplainTheMixOnTheLine();
        ItShouldLogTheEntryUnderTheTargetsCategory();
        ItShouldHideTheWarningOnceDismissed();
        ItShouldKeepItHiddenForTheSameKindsOfMix();

        void ItShouldHaveShownNoWarningBeforeAnythingWasGrouped() => warningsBefore.ShouldBe(0);

        void ItShouldExplainTheMixOnTheRow() => rowReason.ShouldContain("Mixes categories");

        void ItShouldExplainTheMixOnTheLine() => lineReason.ShouldBe(rowReason);

        void ItShouldLogTheEntryUnderTheTargetsCategory() => (rowCategory, lineCategory).ShouldSatisfyAllConditions(
            () => rowCategory.ShouldContain("Analysis"),
            () => lineCategory.ShouldContain("Analysis"));

        void ItShouldHideTheWarningOnceDismissed() => warningsAfterDismissing.ShouldBe(0);

        void ItShouldKeepItHiddenForTheSameKindsOfMix() => warningsAfterAnotherBlockOfTheSameKind.ShouldBe(0);
    }

    [Test]
    public async Task TwoActivitiesOfOneCategoryAreGroupedWithoutAWarning()
    {
        IPage page = await OpenDayAsync("2026-11-22");
        foreach (string title in new[] { "Wire up search", "Fix filters" })
        {
            await page.AddManualEntryAsync("Development", title);
        }

        await page.GroupWithAsync("Fix filters", "Wire up search");
        ILocator entryRow = page.Locator(".qh-entry-row");
        await Assertions.Expect(entryRow).ToHaveCountAsync(1);
        int rowWarnings = await page.Locator("[data-entry-warning]").CountAsync();
        await ShowLinesAsync(page);
        await Assertions.Expect(page.Locator(".qh-line-entry-description")).ToHaveCountAsync(1);
        int lineWarnings = await page.Locator("[data-entry-warning]").CountAsync();
        int dismissButtons = await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Dismiss the warning" }).CountAsync();

        await page.Context.CloseAsync();

        ItShouldShowNoMarkerOnTheRow();
        ItShouldShowNoMarkerOnTheLine();
        ItShouldOfferNothingToDismiss();

        void ItShouldShowNoMarkerOnTheRow() => rowWarnings.ShouldBe(0);

        void ItShouldShowNoMarkerOnTheLine() => lineWarnings.ShouldBe(0);

        void ItShouldOfferNothingToDismiss() => dismissButtons.ShouldBe(0);
    }

    [Test]
    public async Task AnUngroupedActivityShowsNoWarning()
    {
        IPage page = await OpenDayAsync("2026-11-29");
        await page.AddManualEntryAsync("Development", "Wire up search");
        await page.AddManualEntryAsync("Analysis", "Review the pull request");
        int rowWarnings = await page.Locator("[data-entry-warning]").CountAsync();
        int entryRows = await page.Locator(".qh-entry-row").CountAsync();
        await ShowLinesAsync(page);
        int lineWarnings = await page.Locator("[data-entry-warning]").CountAsync();

        await page.Context.CloseAsync();

        ItShouldMakeNoEntry();
        ItShouldShowNoMarkerAnywhere();

        void ItShouldMakeNoEntry() => entryRows.ShouldBe(0);

        void ItShouldShowNoMarkerAnywhere() => (rowWarnings + lineWarnings).ShouldBe(0);
    }

    [Test]
    [NotInParallel(SessionDay)]
    public async Task AThreeBlockSessionShowsAsOneRowWithItsTimeAddedUp()
    {
        IPage page = await OpenDayAsync($"{QuarterHourApp.SeededSessionDay:yyyy-MM-dd}", 10);
        ILocator rows = page.Locator(".qh-activities tbody tr");
        await Assertions.Expect(rows).ToHaveCountAsync(1);
        string row = await rows.InnerTextAsync();
        string tab = await page.GetByRole(AriaRole.Tab, new PageGetByRoleOptions { NameRegex = new System.Text.RegularExpressions.Regex("Activities") }).InnerTextAsync();
        int timelineBlocks = await page.Locator(".qh-timeline .qh-blk").CountAsync();
        bool crashed = await page.Locator("#blazor-error-ui").IsVisibleAsync();

        await page.Context.CloseAsync();

        ItShouldShowOneRowForTheSession();
        ItShouldSayHowManyBlocksWereFolded();
        ItShouldAddUpTheTimeInsteadOfUsingTheSpan();
        ItShouldCountTheRowOnce();
        ItShouldKeepEveryBlockOnTheTimeline();
        ItShouldNotCrash();

        void ItShouldShowOneRowForTheSession() => row.ShouldContain("e2e-search");

        void ItShouldSayHowManyBlocksWereFolded() => row.ShouldContain("3 blocks");

        void ItShouldAddUpTheTimeInsteadOfUsingTheSpan()
        {
            row.ShouldContain("30m");
            row.ShouldNotContain("5h");
        }

        void ItShouldCountTheRowOnce() => tab.ShouldContain("(1)");

        void ItShouldKeepEveryBlockOnTheTimeline() => timelineBlocks.ShouldBe(3);

        void ItShouldNotCrash() => crashed.ShouldBeFalse();
    }

    [Test]
    public async Task ASingleBlockSessionShowsNoBlockCount()
    {
        IPage page = await OpenDayAsync($"{QuarterHourApp.SeededDay:yyyy-MM-dd}", 9);
        ILocator rows = page.Locator(".qh-activities tbody tr");
        ILocator session = rows.Filter(new LocatorFilterOptions { HasText = "e2e-portal" });
        await Assertions.Expect(session).ToHaveCountAsync(1);
        string text = string.Join("\n", await rows.AllInnerTextsAsync());

        await session.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Edit this activity" }).ClickAsync();
        ILocator dialog = page.Locator(".mud-dialog");
        await Assertions.Expect(dialog).ToBeVisibleAsync();
        int listedBlocks = await dialog.Locator("[data-session-block]").CountAsync();

        await page.Context.CloseAsync();

        ItShouldNotTalkOfBlocks();
        ItShouldListNoBlocksInTheDialog();

        void ItShouldNotTalkOfBlocks() => text.ShouldNotContain("block");

        void ItShouldListNoBlocksInTheDialog() => listedBlocks.ShouldBe(0);
    }

    [Test]
    [NotInParallel(SessionDay)]
    public async Task TheDialogOfASessionRowListsItsBlocksAndSharesTheMinutesAcrossThem()
    {
        IPage page = await OpenDayAsync($"{QuarterHourApp.SeededSessionDay:yyyy-MM-dd}", 10);
        ILocator row = page.Locator(".qh-activities tbody tr").First;
        await row.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Edit this activity" }).ClickAsync();
        ILocator dialog = page.Locator(".mud-dialog");
        await Assertions.Expect(dialog).ToBeVisibleAsync();
        int listedBlocks = await dialog.Locator("[data-session-block]").CountAsync();
        int editableInBlocks = await dialog.Locator("[data-session-blocks] input").CountAsync();

        await dialog.GetByLabel("Category").ClickAsync();
        await page.GetByRole(AriaRole.Option, new PageGetByRoleOptions { Name = "Development" }).First.ClickAsync();
        await dialog.GetByLabel("Minutes (before rounding)").FillAsync("60");
        await dialog.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Save" }).ClickAsync();
        await Assertions.Expect(dialog).ToHaveCountAsync(0);
        await Assertions.Expect(row.Locator(".qh-num")).ToContainTextAsync("1h");
        string timeAfter = await row.Locator(".qh-num").InnerTextAsync();
        await ShowLinesAsync(page);
        ILocator lines = page.Locator(".qh-lines tbody tr");
        await Assertions.Expect(lines.First).ToBeVisibleAsync();
        int lineCount = await lines.Filter(new LocatorFilterOptions { Has = page.Locator(".qh-col-hours input") }).CountAsync();
        string categoryAfter = await lines.First.Locator(".qh-line-category").InnerTextAsync();
        string hours = await lines.First.Locator(".qh-col-hours input").InputValueAsync();

        // Put the day back as the next test expects to find it.
        await ShowActivitiesAsync(page);
        await row.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Edit this activity" }).ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Reset" }).ClickAsync();
        await Assertions.Expect(dialog).ToHaveCountAsync(0);

        await page.Context.CloseAsync();

        ItShouldListEachBlockReadOnly();
        ItShouldSetTheCategoryOnEveryBlock();
        ItShouldShowTheTypedTimeOnTheRow();
        ItShouldLogOneLineWithTheTypedTime();

        void ItShouldListEachBlockReadOnly()
        {
            listedBlocks.ShouldBe(3);
            editableInBlocks.ShouldBe(0);
        }

        void ItShouldSetTheCategoryOnEveryBlock() => categoryAfter.ShouldContain("Development");

        void ItShouldShowTheTypedTimeOnTheRow() => timeAfter.ShouldContain("1h");

        void ItShouldLogOneLineWithTheTypedTime()
        {
            lineCount.ShouldBe(1);
            hours.ShouldBe("1.00");
        }
    }

    [Test]
    public async Task ASessionSplitAcrossAnEntryAndTheRestOfTheDayIsMergedIntoTheEntry()
    {
        IPage page = await OpenDayAsync($"{QuarterHourApp.SeededSplitDay:yyyy-MM-dd}", 10);
        ILocator entryRow = page.Locator(".qh-entry-row");
        await Assertions.Expect(entryRow).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator(".qh-activities tbody tr")).ToHaveCountAsync(1);
        string entryText = await entryRow.InnerTextAsync();
        int rowsOutsideTheEntry = await page.Locator(".qh-activities tbody tr:not(.qh-entry-row)").CountAsync();

        // The merge was written to the journal, so a fresh circuit finds the same.
        IPage again = await OpenDayAsync($"{QuarterHourApp.SeededSplitDay:yyyy-MM-dd}", 10);
        await Assertions.Expect(again.Locator(".qh-entry-row")).ToHaveCountAsync(1);
        int entryRowsAgain = await again.Locator(".qh-entry-row").CountAsync();
        int rowsOutsideAgain = await again.Locator(".qh-activities tbody tr:not(.qh-entry-row)").CountAsync();
        await again.GetByRole(AriaRole.Tab, new PageGetByRoleOptions { NameRegex = new System.Text.RegularExpressions.Regex("Timesheet lines") }).ClickAsync();
        await Assertions.Expect(again.Locator(".qh-lines tbody tr").First).ToBeVisibleAsync();
        string linesText = string.Join(" | ", await again.Locator(".qh-lines tbody tr").AllInnerTextsAsync());
        int lineCount = await again.Locator(".qh-lines tbody tr").Filter(new LocatorFilterOptions { Has = again.Locator(".qh-col-hours input") }).CountAsync();
        string hours = await again.Locator(".qh-lines tbody tr").Locator(".qh-col-hours input").First.InputValueAsync();

        await page.Context.CloseAsync();
        await again.Context.CloseAsync();

        ItShouldHaveTheSessionInTheEntry();
        ItShouldLeaveNoSessionRowOutsideTheEntry();
        ItShouldKeepItThereOnceWritten();
        ItShouldLogOneLineWithAllTheTime();

        void ItShouldHaveTheSessionInTheEntry() => entryText.ShouldContain("Entry of 3 activities");

        void ItShouldLeaveNoSessionRowOutsideTheEntry() => rowsOutsideTheEntry.ShouldBe(0);

        void ItShouldKeepItThereOnceWritten() => (entryRowsAgain, rowsOutsideAgain).ShouldBe((1, 0));

        void ItShouldLogOneLineWithAllTheTime()
        {
            lineCount.ShouldBe(1, linesText);
            hours.ShouldBe("1.75");
        }
    }

    [Test]
    public async Task ASessionThatCommittedElsewhereShowsWhatItCountsAsAndTheChoiceIsChangedAndCleared()
    {
        IPage page = await OpenDayAsync($"{QuarterHourApp.SeededAwayDay:yyyy-MM-dd}", 10);
        ILocator rows = page.Locator(".qh-activities tbody tr");
        ILocator labelled = page.Locator("[data-counted-as]");
        ILocator dialog = page.Locator(".mud-dialog");
        await Assertions.Expect(rows).ToHaveCountAsync(2);
        await Assertions.Expect(labelled).ToHaveCountAsync(1);
        string initial = await labelled.InnerTextAsync();
        string otherRow = await rows.Filter(new LocatorFilterOptions { HasNot = labelled }).InnerTextAsync();

        await rows.Filter(new LocatorFilterOptions { Has = labelled }).GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Edit this activity" }).ClickAsync();
        await Assertions.Expect(dialog).ToBeVisibleAsync();
        string offered = await dialog.GetByLabel("Counted as").InputValueAsync();
        await ChooseCountedAsAsync(page, dialog, "e2e-home");
        await Assertions.Expect(labelled).ToHaveCountAsync(0);
        string afterChoosing = string.Join("\n", await rows.AllInnerTextsAsync());

        await rows.Filter(new LocatorFilterOptions { HasText = "e2e-home" }).GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Edit this activity" }).ClickAsync();
        await Assertions.Expect(dialog).ToBeVisibleAsync();
        string kept = await dialog.GetByLabel("Counted as").InputValueAsync();
        await ChooseCountedAsAsync(page, dialog, "Automatic");
        await Assertions.Expect(labelled).ToHaveCountAsync(1);
        string afterClearing = await labelled.InnerTextAsync();
        bool crashed = await page.Locator("#blazor-error-ui").IsVisibleAsync();

        await page.Context.CloseAsync();

        ItShouldSayWhereItRanAndWhatItCountsAs();
        ItShouldNotLabelASessionThatCountsAsWhereItRan();
        ItShouldStartOnAutomatic();
        ItShouldDropTheLabelWhenTheSessionIsCountedWhereItRan();
        ItShouldKeepTheChoiceWhenTheDialogIsOpenedAgain();
        ItShouldBringTheLabelBackWhenCleared();
        ItShouldNotCrash();

        void ItShouldSayWhereItRanAndWhatItCountsAs() => initial.ShouldBe("ran in e2e-home · counted as e2e-client");

        void ItShouldNotLabelASessionThatCountsAsWhereItRan()
        {
            otherRow.ShouldNotContain("counted as");
            otherRow.ShouldNotContain("ran in");
        }

        void ItShouldStartOnAutomatic() => offered.ShouldBe("Automatic");

        void ItShouldDropTheLabelWhenTheSessionIsCountedWhereItRan() => afterChoosing.ShouldNotContain("counted as");

        void ItShouldKeepTheChoiceWhenTheDialogIsOpenedAgain() => kept.ShouldBe("e2e-home");

        void ItShouldBringTheLabelBackWhenCleared() => afterClearing.ShouldBe("ran in e2e-home · counted as e2e-client");

        void ItShouldNotCrash() => crashed.ShouldBeFalse();
    }

    [Test]
    public async Task ASessionThatCommittedNowhereShowsNoLabelAndStillOffersTheChoice()
    {
        IPage page = await OpenDayAsync($"{QuarterHourApp.SeededAwayDay:yyyy-MM-dd}", 10);
        ILocator row = page.Locator(".qh-activities tbody tr").Filter(new LocatorFilterOptions { HasText = "e2e-client" }).Filter(new LocatorFilterOptions { HasNotText = "e2e-home" });
        await Assertions.Expect(row).ToHaveCountAsync(1);
        string text = await row.InnerTextAsync();
        int labels = await row.Locator("[data-counted-as]").CountAsync();
        await row.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Edit this activity" }).ClickAsync();
        ILocator dialog = page.Locator(".mud-dialog");
        await Assertions.Expect(dialog).ToBeVisibleAsync();
        string offered = await dialog.GetByLabel("Counted as").InputValueAsync();

        await page.Context.CloseAsync();

        ItShouldShowNoLabel();
        ItShouldStartOnAutomatic();

        void ItShouldShowNoLabel()
        {
            text.ShouldNotContain("counted as");
            labels.ShouldBe(0);
        }

        void ItShouldStartOnAutomatic() => offered.ShouldBe("Automatic");
    }

    private static async Task ChooseCountedAsAsync(IPage page, ILocator dialog, string option)
    {
        await dialog.GetByLabel("Counted as").ClickAsync();
        await page.GetByRole(AriaRole.Option, new PageGetByRoleOptions { Name = option, Exact = true }).ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Save" }).ClickAsync();
        await Assertions.Expect(dialog).ToHaveCountAsync(0);
    }

    private async Task<IPage> OpenDayAsync(string day, int month = 11)
    {
        IPage page = await app.OpenPageAsync();
        await page.GotoAsync("/settings");
        await page.WaitForInteractiveAsync();
        await page.ShowPeriodAsync(2026, month);
        await page.GotoAsync($"/day/{day}");
        await page.WaitForInteractiveAsync();
        return page;
    }

    private static Task ShowLinesAsync(IPage page) =>
        page.GetByRole(AriaRole.Tab, new PageGetByRoleOptions { NameRegex = new System.Text.RegularExpressions.Regex("Timesheet lines") }).ClickAsync();

    private static Task ShowActivitiesAsync(IPage page) =>
        page.GetByRole(AriaRole.Tab, new PageGetByRoleOptions { NameRegex = new System.Text.RegularExpressions.Regex("Activities") }).ClickAsync();

    [Test]
    public async Task ACommitIsMovedToAnEntryAndPutBack()
    {
        IPage page = await app.OpenPageAsync();
        List<string> consoleErrors = [];
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
            {
                consoleErrors.Add(message.Text);
            }
        };

        // Tall enough to show the card and every target at once: the mouse can only reach what is on screen.
        await page.SetViewportSizeAsync(1280, 1400);
        await page.GotoAsync("/settings");
        await page.WaitForInteractiveAsync();
        await page.ShowPeriodAsync(2026, 9);
        await page.NavigateAsync("Mapping");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { NameRegex = new System.Text.RegularExpressions.Regex("Commits & PRs") }).ClickAsync();
        ILocator card = page.Locator(".qh-cand-card").Filter(new LocatorFilterOptions { HasText = QuarterHourApp.SeededCommitText });
        await Assertions.Expect(card).ToBeVisibleAsync();
        await card.ClickAsync();
        string before = await page.Locator(".qh-detail-mapping").InnerTextAsync();
        DayEntry entryBefore = await ReadEntryAsync();

        await DragAsync(page, card.Locator(".qh-port-source"), page.Locator(".qh-target-entry"));
        await Assertions.Expect(page.Locator(".qh-detail-mapping")).ToContainTextAsync("the entry on");
        string moved = await page.Locator(".qh-detail-mapping").InnerTextAsync();
        DayEntry entryAfter = await ReadEntryAsync();

        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Undo my change" }).ClickAsync();
        await Assertions.Expect(page.Locator(".qh-detail-mapping")).Not.ToContainTextAsync("the entry on");
        DayEntry entryReset = await ReadEntryAsync();
        bool crashed = await page.Locator("#blazor-error-ui").IsVisibleAsync();

        await page.Context.CloseAsync();

        ItShouldStartDescribedByTheSession();
        ItShouldSayTheCommitOnTheEntryOnceMoved();
        ItShouldKeepTheEntrysOwnTitles();
        ItShouldNotChangeTheEntrysTime();
        ItShouldShowTheCommitOnTheEntry();
        ItShouldSayNothingOfTheCommitOncePutBack();
        ItShouldNotCrashOrLogErrors();

        void ItShouldStartDescribedByTheSession()
        {
            before.ShouldContain("by time");
            before.ShouldNotContain("the entry");
            entryBefore.Description.ShouldNotContain(QuarterHourApp.SeededCommitText);
            entryBefore.Chips.ShouldBe(0);
        }

        void ItShouldSayTheCommitOnTheEntryOnceMoved()
        {
            moved.ShouldContain("moved here by you");
            entryAfter.Description.ShouldContain($"e2e-portal: {QuarterHourApp.SeededCommitText}");
        }

        void ItShouldKeepTheEntrysOwnTitles() => QuarterHourApp.SeededEntryTitles.ShouldAllBe(title => entryAfter.Description.Contains(title));

        void ItShouldNotChangeTheEntrysTime() => entryAfter.Hours.ShouldBe(entryBefore.Hours);

        void ItShouldShowTheCommitOnTheEntry() => entryAfter.Chips.ShouldBe(1);

        void ItShouldSayNothingOfTheCommitOncePutBack()
        {
            entryReset.Description.ShouldBe(entryBefore.Description);
            entryReset.Chips.ShouldBe(0);
        }

        void ItShouldNotCrashOrLogErrors()
        {
            crashed.ShouldBeFalse();
            consoleErrors.ShouldBeEmpty();
        }
    }

    /// <summary>Pulls a line from a card's port to a target, as a person does with the mouse.</summary>
    private static async Task DragAsync(IPage page, ILocator port, ILocator target)
    {
        LocatorBoundingBoxResult from = await port.BoundingBoxAsync() ?? throw new InvalidOperationException("The card has no port to pull from.");
        LocatorBoundingBoxResult to = await target.BoundingBoxAsync() ?? throw new InvalidOperationException("The target isn't on show.");
        await page.Mouse.MoveAsync(from.X + from.Width / 2, from.Y + from.Height / 2);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync(to.X + to.Width / 2, to.Y + to.Height / 2, new MouseMoveOptions { Steps = 12 });
        await page.Mouse.UpAsync();
    }

    private sealed record DayEntry(string Description, string Hours, int Chips);

    /// <summary>The seeded entry as the seeded day's page shows it: its timesheet line, and the commits attached to it.</summary>
    private async Task<DayEntry> ReadEntryAsync()
    {
        IPage day = await app.OpenPageAsync();
        await day.GotoAsync($"/day/{QuarterHourApp.SeededDay:yyyy-MM-dd}");
        await day.WaitForInteractiveAsync();
        await Assertions.Expect(day.Locator(".qh-entry-row")).ToHaveCountAsync(1);
        int chips = await day.Locator(".qh-entry-row .qh-cand").CountAsync();
        await day.GetByRole(AriaRole.Tab, new PageGetByRoleOptions { NameRegex = new System.Text.RegularExpressions.Regex("Timesheet lines") }).ClickAsync();
        ILocator description = day.Locator(".qh-line-entry-description");
        string text = (await description.InnerTextAsync()).Trim();
        string hours = await day.Locator(".qh-lines tbody tr").Filter(new LocatorFilterOptions { Has = description }).Locator(".qh-col-hours input").InputValueAsync();
        await day.Context.CloseAsync();
        return new DayEntry(text, hours, chips);
    }
}
