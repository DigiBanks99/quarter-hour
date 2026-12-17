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
    public async Task TheMappingPageHasNoCommitsBoard()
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

        await page.GotoAsync("/mapping?view=commits&day=2026-09-21");
        await page.WaitForInteractiveAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { NameRegex = new System.Text.RegularExpressions.Regex("^Meetings") })).ToBeVisibleAsync();
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        int commitsButtons = await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { NameRegex = new System.Text.RegularExpressions.Regex("Commits & PRs") }).CountAsync();
        int commitsBoards = await page.Locator(".qh-board-candidates, .qh-orphans").CountAsync();
        int categoryTargets = await page.Locator(".qh-target").CountAsync();
        bool crashed = await page.Locator("#blazor-error-ui").IsVisibleAsync();

        await page.Context.CloseAsync();

        ItShouldOfferNoCommitsView();
        ItShouldShowNoCommitsBoardEvenWhenAskedFor();
        ItShouldStillShowTheCategoriesBoard();
        ItShouldNotCrashOrLogErrors();

        void ItShouldOfferNoCommitsView() => commitsButtons.ShouldBe(0);

        void ItShouldShowNoCommitsBoardEvenWhenAskedFor() => commitsBoards.ShouldBe(0);

        void ItShouldStillShowTheCategoriesBoard() => categoryTargets.ShouldBeGreaterThan(0);

        void ItShouldNotCrashOrLogErrors()
        {
            crashed.ShouldBeFalse();
            consoleErrors.ShouldBeEmpty();
        }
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
        IPage page = await OpenDayAsync("2026-11-08");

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

        await ShowLinesAsync(page);
        await page.Locator(".qh-lines").GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Edit the entry's description" }).ClickAsync();
        ILocator dialog = page.GetByRole(AriaRole.Dialog);
        await dialog.GetByLabel("Keep Fix filters", new LocatorGetByLabelOptions { Exact = false }).UncheckAsync();
        await dialog.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Override description" }).ClickAsync();
        await dialog.GetByLabel("Override description").FillAsync("Search and docs for the portal");
        // The preview shows the words once the circuit has them; saving before then would save without them.
        await Assertions.Expect(dialog.Locator(".qh-entry-preview")).ToHaveTextAsync("Search and docs for the portal");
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
    public async Task ALinesDescriptionIsAMultiLineBoxEvenWhenItHoldsOneLine()
    {
        IPage page = await OpenDayAsync("2026-11-01");
        await page.AddManualEntryAsync("Development", "Wire up the export");
        await ShowLinesAsync(page);
        ILocator boxes = page.Locator(".qh-line-description textarea");
        await Assertions.Expect(boxes.First).ToBeVisibleAsync();
        int index = Array.IndexOf(await boxes.EvaluateAllAsync<string[]>("boxes => boxes.map(box => box.value)"), "Wire up the export");
        ILocator box = boxes.Nth(index);
        int singleLineInputs = await page.Locator(".qh-line-description input").CountAsync();
        await box.ClickAsync();
        await box.PressAsync("End");
        await box.PressAsync("Enter");
        await page.Keyboard.InsertTextAsync("Add the totals");
        string typed = await box.InputValueAsync();

        await page.Context.CloseAsync();

        ItShouldNotUseASingleLineInput();
        ItShouldBreakTheLineOnEnter();

        void ItShouldNotUseASingleLineInput() => singleLineInputs.ShouldBe(0);

        void ItShouldBreakTheLineOnEnter() => typed.ShouldBe("Wire up the export\nAdd the totals");
    }

    /// <summary>The tick day's session and line are changed by the tests on it, so they run one at a time.</summary>
    private const string TickDay = "seeded tick day";

    [Test]
    [NotInParallel(TickDay)]
    public async Task ACommitOfASessionIsUntickedInItsDialog()
    {
        IPage page = await OpenDayAsync($"{QuarterHourApp.SeededTickDay:yyyy-MM-dd}", 10);
        (List<string> errors, Action<IPage> watch) = ConsoleErrors();
        watch(page);
        ILocator row = RowWith(page, "e2e-ticks");
        await row.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Edit this activity" }).ClickAsync();
        ILocator dialog = page.Locator(".mud-dialog");
        ILocator messages = dialog.Locator("[data-session-message]");
        await Assertions.Expect(messages).ToHaveCountAsync(3);
        string[] listed = [.. (await messages.AllInnerTextsAsync()).Select(text => text.Trim())];

        ILocator bump = messages.Filter(new LocatorFilterOptions { HasText = "Bump the version" });
        await bump.ClickAsync();
        await Assertions.Expect(bump).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("qh-unticked"));
        string preview = await dialog.Locator("[data-session-preview]").InnerTextAsync();
        await dialog.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Override description" }).ClickAsync();
        ILocator description = dialog.GetByLabel("Description");
        await Assertions.Expect(description).ToBeVisibleAsync();
        string tag = await description.EvaluateAsync<string>("box => box.tagName");
        string seeded = await description.InputValueAsync();
        await dialog.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Use the ticked messages" }).ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Save" }).ClickAsync();
        await Assertions.Expect(dialog).ToHaveCountAsync(0);
        await ShowLinesAsync(page);
        ILocator line = page.Locator(".qh-line-description textarea").First;
        await Assertions.Expect(line).ToHaveValueAsync("e2e-ticks: Add the totals; Fix the rounding");
        string lineText = await line.InputValueAsync();

        // Put the day back as the other test on it expects to find it.
        await ShowActivitiesAsync(page);
        await row.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Edit this activity" }).ClickAsync();
        await messages.Filter(new LocatorFilterOptions { HasText = "Bump the version" }).ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Save" }).ClickAsync();
        await Assertions.Expect(dialog).ToHaveCountAsync(0);
        bool crashed = await page.Locator("#blazor-error-ui").IsVisibleAsync();

        await page.Context.CloseAsync();

        ItShouldListEachCommit();
        ItShouldPreviewTheTickedCommits();
        ItShouldStartTheOverrideFromTheTickedCommitsInAMultiLineBox();
        ItShouldLeaveTheUntickedCommitOffTheLine();
        ItShouldNotCrashOrLogErrors();

        void ItShouldListEachCommit() => listed.ShouldAllBe(text => QuarterHourApp.TickCommits.Any(commit => text.Contains(commit)));

        void ItShouldPreviewTheTickedCommits() => preview.Trim().ShouldBe("Add the totals; Fix the rounding");

        void ItShouldStartTheOverrideFromTheTickedCommitsInAMultiLineBox()
        {
            tag.ShouldBe("TEXTAREA");
            seeded.ShouldBe("Add the totals; Fix the rounding");
        }

        void ItShouldLeaveTheUntickedCommitOffTheLine() => lineText.ShouldBe("e2e-ticks: Add the totals; Fix the rounding");

        void ItShouldNotCrashOrLogErrors()
        {
            crashed.ShouldBeFalse();
            errors.ShouldBeEmpty();
        }
    }

    [Test]
    [NotInParallel(TickDay)]
    public async Task ALineBreakIsTypedAfterALinesOwnDescription()
    {
        IPage page = await OpenDayAsync($"{QuarterHourApp.SeededTickDay:yyyy-MM-dd}", 10);
        await ShowLinesAsync(page);
        ILocator box = page.Locator(".qh-line-description textarea").First;
        ILocator undo = page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Undo my changes to this line" });
        await Assertions.Expect(box).ToHaveValueAsync(new System.Text.RegularExpressions.Regex("^e2e-ticks: "));
        await box.ClickAsync();
        await box.PressAsync("Control+End");
        await page.Keyboard.InsertTextAsync(" (paired)");
        await page.Locator(".qh-line-category").First.ClickAsync();
        await Assertions.Expect(undo).ToHaveCountAsync(1);
        string own = await box.InputValueAsync();

        await box.ClickAsync();
        await box.PressAsync("Control+End");
        await box.PressAsync("Enter");
        // Watch the box while the pause saves it and the timesheet is rebuilt around it.
        string[] seen = await page.EvaluateAsync<string[]>(
            """
            async () => {
                const seen = new Set();
                for (let tick = 0; tick < 150; tick++) {
                    seen.add(document.querySelector('.qh-line-description textarea').value);
                    await new Promise(resolve => setTimeout(resolve, 20));
                }
                return [...seen];
            }
            """);
        await page.Keyboard.InsertTextAsync("Pair on the rounding");
        await page.Locator(".qh-line-category").First.ClickAsync();
        await Assertions.Expect(box).ToHaveValueAsync($"{own}\nPair on the rounding");
        string saved = await box.InputValueAsync();

        // Put the line back as the other test on the day expects to find it.
        await undo.ClickAsync();
        await Assertions.Expect(undo).ToHaveCountAsync(0);

        await page.Context.CloseAsync();

        ItShouldKeepTheLineBreakThroughThePause();
        ItShouldSaveBothLines();

        void ItShouldKeepTheLineBreakThroughThePause() => seen.ShouldBe([$"{own}\n"]);

        void ItShouldSaveBothLines() => saved.ShouldBe("e2e-ticks: Add the totals; Bump the version; Fix the rounding (paired)\nPair on the rounding");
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
        int timelineBlocks = await page.Locator("[data-bar-segment]").CountAsync();
        bool crashed = await page.Locator("#blazor-error-ui").IsVisibleAsync();

        await page.Context.CloseAsync();

        ItShouldShowOneRowForTheSession();
        ItShouldSayHowManyBlocksWereFolded();
        ItShouldAddUpTheTimeInsteadOfUsingTheSpan();
        ItShouldCountTheRowOnce();
        ItShouldKeepEveryBlockOnTheBar();
        ItShouldNotCrash();

        void ItShouldShowOneRowForTheSession() => row.ShouldContain("e2e-search");

        void ItShouldSayHowManyBlocksWereFolded() => row.ShouldContain("3 blocks");

        void ItShouldAddUpTheTimeInsteadOfUsingTheSpan()
        {
            row.ShouldContain("30m");
            row.ShouldNotContain("5h");
        }

        void ItShouldCountTheRowOnce() => tab.ShouldContain("(1)");

        void ItShouldKeepEveryBlockOnTheBar() => timelineBlocks.ShouldBe(3);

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

        // Type the minutes first and pick the category last: the select's list closes only once the circuit has handled
        // the pick, and so the minutes before it, so Save never reaches the app ahead of them.
        await dialog.GetByLabel("Minutes (before rounding)").FillAsync("60");
        await dialog.GetByLabel("Category").ClickAsync();
        ILocator development = page.GetByRole(AriaRole.Option, new PageGetByRoleOptions { Name = "Development" }).First;
        await development.ClickAsync();
        await Assertions.Expect(development).ToBeHiddenAsync();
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
    [NotInParallel(QuarterHourApp.SplitDayKey)]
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
        // The select shows the pick once the circuit has taken it; saving before then would save the old choice.
        await Assertions.Expect(dialog.GetByLabel("Counted as")).ToHaveValueAsync(option);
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
        await page.WaitForDayAsync();
        return page;
    }

    /// <summary>
    /// Switches to the Timesheet lines tab and waits for the circuit to show it: until then the Activities tab, with
    /// buttons of the same names, is still on the page, and a click on one of them can land as it goes.
    /// </summary>
    private static async Task ShowLinesAsync(IPage page)
    {
        await page.GetByRole(AriaRole.Tab, new PageGetByRoleOptions { NameRegex = new System.Text.RegularExpressions.Regex("Timesheet lines") }).ClickAsync();
        await Assertions.Expect(page.Locator(".qh-lines")).ToBeVisibleAsync();
    }

    /// <summary>Switches back to the Activities tab and waits for the circuit to show it.</summary>
    private static async Task ShowActivitiesAsync(IPage page)
    {
        await page.GetByRole(AriaRole.Tab, new PageGetByRoleOptions { NameRegex = new System.Text.RegularExpressions.Regex("Activities") }).ClickAsync();
        await Assertions.Expect(page.Locator(".qh-activities")).ToBeVisibleAsync();
    }


    /// <summary>The day the seeded session and its commit are on: the tests that change them run one at a time.</summary>
    private const string CommitDay = "seeded commit day";

    private static readonly System.Text.RegularExpressions.Regex OneCommit = new(@"^1 commit$");

    private static ILocator Tray(IPage page) => page.Locator("[data-tray]");

    private static ILocator TraySection(IPage page, string title) => page.Locator($"[data-tray-section='{title}'] .qh-tray-item");

    private static ILocator SessionRow(IPage page) =>
        page.Locator(".qh-activities tbody tr:not(.qh-entry-row)").Filter(new LocatorFilterOptions { HasText = "e2e-portal" });

    private static ILocator RowWith(IPage page, string text) =>
        page.Locator(".qh-activities tbody tr").Filter(new LocatorFilterOptions { HasText = text });

    private static (List<string> Errors, Action<IPage> Watch) ConsoleErrors()
    {
        List<string> errors = [];
        return (errors, page => page.Console += (_, message) =>
        {
            if (message.Type == "error")
            {
                errors.Add(message.Text);
            }
        });
    }

    [Test]
    public async Task TheTrayListsTheDaysOrphansAndTheEveningBefores()
    {
        IPage page = await OpenDayAsync($"{QuarterHourApp.SeededTrayDay:yyyy-MM-dd}", 9);
        (List<string> errors, Action<IPage> watch) = ConsoleErrors();
        watch(page);
        await Assertions.Expect(Tray(page)).ToBeVisibleAsync();
        string today = string.Join("\n", await TraySection(page, "Today").AllInnerTextsAsync());
        int todayCount = await TraySection(page, "Today").CountAsync();
        string before = string.Join("\n", await TraySection(page, "From the day before").AllInnerTextsAsync());
        int beforeCount = await TraySection(page, "From the day before").CountAsync();
        int dismissed = await page.Locator("[data-tray-dismissed]").CountAsync();
        int rowsWithCommits = await page.Locator(".qh-activities [data-candidates]").CountAsync();
        bool crashed = await page.Locator("#blazor-error-ui").IsVisibleAsync();

        await page.Context.CloseAsync();

        ItShouldListBothOfTheDaysOrphansUnderToday();
        ItShouldListTheEveningBeforeUnderFromTheDayBefore();
        ItShouldNotMixTheDaysUp();
        ItShouldHaveNoNotRelevantSectionYet();
        ItShouldListNothingOnTheRowsUntilSomethingIsAttached();
        ItShouldNotCrashOrLogErrors();

        void ItShouldListBothOfTheDaysOrphansUnderToday()
        {
            todayCount.ShouldBe(2);
            today.ShouldContain(QuarterHourApp.MorningOrphan);
            today.ShouldContain(QuarterHourApp.AfternoonOrphan);
        }

        void ItShouldListTheEveningBeforeUnderFromTheDayBefore()
        {
            beforeCount.ShouldBe(1);
            before.ShouldContain(QuarterHourApp.EveningBeforeOrphan);
        }

        void ItShouldNotMixTheDaysUp()
        {
            today.ShouldNotContain(QuarterHourApp.EveningBeforeOrphan);
            before.ShouldNotContain(QuarterHourApp.MorningOrphan);
            before.ShouldNotContain(QuarterHourApp.AfternoonOrphan);
        }

        void ItShouldHaveNoNotRelevantSectionYet() => dismissed.ShouldBe(0);

        void ItShouldListNothingOnTheRowsUntilSomethingIsAttached() => rowsWithCommits.ShouldBe(0);

        void ItShouldNotCrashOrLogErrors()
        {
            crashed.ShouldBeFalse();
            errors.ShouldBeEmpty();
        }
    }

    [Test]
    [Arguments("2026-09-16")]
    [Arguments("2026-09-23")]
    public async Task ADayWithoutOrphansOnItOrTheDayBeforeShowsNoTray(string day)
    {
        IPage page = await OpenDayAsync(day, 9);
        await Assertions.Expect(page.GetByRole(AriaRole.Tab, new PageGetByRoleOptions { NameRegex = new System.Text.RegularExpressions.Regex("Activities") })).ToBeVisibleAsync();
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        int trays = await Tray(page).CountAsync();
        int sections = await page.Locator("[data-tray-section], [data-tray-dismissed]").CountAsync();
        bool crashed = await page.Locator("#blazor-error-ui").IsVisibleAsync();

        await page.Context.CloseAsync();

        ItShouldShowNoTray();
        ItShouldNotCrash();

        void ItShouldShowNoTray()
        {
            trays.ShouldBe(0);
            sections.ShouldBe(0);
        }

        void ItShouldNotCrash() => crashed.ShouldBeFalse();
    }

    [Test]
    public async Task AnOrphanIsAttachedToASessionThroughThePicker()
    {
        IPage page = await OpenDayAsync($"{QuarterHourApp.SeededPickerDay:yyyy-MM-dd}", 9);
        (List<string> errors, Action<IPage> watch) = ConsoleErrors();
        watch(page);
        ILocator item = TraySection(page, "Today").Filter(new LocatorFilterOptions { HasText = QuarterHourApp.PickerOrphan });
        await Assertions.Expect(item).ToHaveCountAsync(1);
        ILocator session = RowWith(page, "e2e-notes");
        int sessionListBefore = await session.Locator("[data-candidates]").CountAsync();

        await item.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Attach to a row" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Menuitem).First).ToBeVisibleAsync();
        int pickerChoices = await page.GetByRole(AriaRole.Menuitem).CountAsync();
        await page.GetByRole(AriaRole.Menuitem).Filter(new LocatorFilterOptions { HasText = "e2e-notes" }).First.ClickAsync();
        await Assertions.Expect(Tray(page)).ToHaveCountAsync(0);
        int trayAfter = await Tray(page).CountAsync();
        await Assertions.Expect(session.Locator("[data-candidates-count]")).ToHaveTextAsync(OneCommit);
        int openedByDefault = await session.Locator(".qh-cand-list").CountAsync();
        string manualRow = await RowWith(page, "Review the pull requests").InnerTextAsync();
        await session.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { NameRegex = new System.Text.RegularExpressions.Regex("1 commit") }).ClickAsync();
        string expanded = await session.Locator(".qh-cand-list").InnerTextAsync();
        await ShowLinesAsync(page);
        string lines = await DescriptionsAsync(page);
        bool crashed = await page.Locator("#blazor-error-ui").IsVisibleAsync();

        await page.Context.CloseAsync();

        ItShouldNotListItOnTheSessionBeforehand();
        ItShouldOfferEveryRowThatTakesCommits();
        ItShouldTakeItOutOfTheTrayAtOnce();
        ItShouldCollapseTheSessionsListToACount();
        ItShouldListTheCommitWhenOpened();
        ItShouldLeaveTheOtherRowAlone();
        ItShouldAddItsSubjectToTheSessionsDescription();
        ItShouldNotCrashOrLogErrors();

        void ItShouldNotListItOnTheSessionBeforehand() => sessionListBefore.ShouldBe(0);

        void ItShouldOfferEveryRowThatTakesCommits() => pickerChoices.ShouldBe(2);

        void ItShouldTakeItOutOfTheTrayAtOnce() => trayAfter.ShouldBe(0);

        void ItShouldCollapseTheSessionsListToACount() => openedByDefault.ShouldBe(0);

        void ItShouldListTheCommitWhenOpened()
        {
            expanded.ShouldContain(QuarterHourApp.PickerOrphan);
            System.Text.RegularExpressions.Regex.IsMatch(expanded, @"\b[0-9a-f]{7}\b").ShouldBeTrue();
        }

        void ItShouldLeaveTheOtherRowAlone() => manualRow.ShouldNotContain("commit");

        void ItShouldAddItsSubjectToTheSessionsDescription() => lines.ShouldContain(QuarterHourApp.PickerOrphan);

        void ItShouldNotCrashOrLogErrors()
        {
            crashed.ShouldBeFalse();
            errors.ShouldBeEmpty();
        }
    }

    [Test]
    public async Task AnOrphanIsDraggedOntoARow()
    {
        IPage page = await OpenDayAsync($"{QuarterHourApp.SeededDragDay:yyyy-MM-dd}", 9);
        (List<string> errors, Action<IPage> watch) = ConsoleErrors();
        watch(page);
        ILocator item = TraySection(page, "Today").Filter(new LocatorFilterOptions { HasText = QuarterHourApp.DragOrphan });
        await Assertions.Expect(item).ToHaveCountAsync(1);
        ILocator row = RowWith(page, "Plan the sprint");
        string rowBefore = await row.InnerTextAsync();
        // The day's bar pushes the row to the bottom edge of the window; a drag that has to scroll to its target never starts.
        await row.ScrollIntoViewIfNeededAsync();

        await item.DragToAsync(row);
        await Assertions.Expect(Tray(page)).ToHaveCountAsync(0);
        await Assertions.Expect(row.Locator("[data-candidates-count]")).ToHaveTextAsync(OneCommit);
        await ShowLinesAsync(page);
        string lines = await DescriptionsAsync(page);
        bool crashed = await page.Locator("#blazor-error-ui").IsVisibleAsync();

        await page.Context.CloseAsync();

        ItShouldHaveShownNoCommitsOnTheRowBefore();
        ItShouldAddItsSubjectToTheRowsDescription();
        ItShouldNotCrashOrLogErrors();

        void ItShouldHaveShownNoCommitsOnTheRowBefore() => rowBefore.ShouldNotContain("commit");

        void ItShouldAddItsSubjectToTheRowsDescription() => lines.ShouldContain(QuarterHourApp.DragOrphan);

        void ItShouldNotCrashOrLogErrors()
        {
            crashed.ShouldBeFalse();
            errors.ShouldBeEmpty();
        }
    }

    [Test]
    public async Task AnOrphanIsMarkedNotRelevantAndRestoredFromACollapsedSection()
    {
        IPage page = await OpenDayAsync($"{QuarterHourApp.SeededBareDay:yyyy-MM-dd}", 9);
        (List<string> errors, Action<IPage> watch) = ConsoleErrors();
        watch(page);
        ILocator item = TraySection(page, "Today").Filter(new LocatorFilterOptions { HasText = QuarterHourApp.BareOrphan });
        await Assertions.Expect(item).ToHaveCountAsync(1);
        bool pickerDisabled = await item.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Attach to a row" }).IsDisabledAsync();
        int dismissedBefore = await page.Locator("[data-tray-dismissed]").CountAsync();

        await item.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Not relevant" }).ClickAsync();
        ILocator dismissed = page.Locator("[data-tray-dismissed]");
        await Assertions.Expect(dismissed).ToBeVisibleAsync();
        int waitingAfter = await page.Locator("[data-tray-section]").CountAsync();
        string summary = await dismissed.Locator("summary").InnerTextAsync();
        bool openedByDefault = await dismissed.EvaluateAsync<bool>("details => details.open");
        bool listedWhileCollapsed = await dismissed.Locator(".qh-tray-item").First.IsVisibleAsync();
        await dismissed.Locator("summary").ClickAsync();
        string listed = await dismissed.Locator(".qh-tray-item").InnerTextAsync();

        await dismissed.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Restore" }).ClickAsync();
        await Assertions.Expect(TraySection(page, "Today").Filter(new LocatorFilterOptions { HasText = QuarterHourApp.BareOrphan })).ToHaveCountAsync(1);
        int dismissedAfterRestore = await page.Locator("[data-tray-dismissed]").CountAsync();
        bool crashed = await page.Locator("#blazor-error-ui").IsVisibleAsync();

        await page.Context.CloseAsync();

        ItShouldNotOfferARowToAttachItToWhenThePageHasNone();
        ItShouldHaveNoNotRelevantSectionAtFirst();
        ItShouldTakeItOutOfTheWaitingListAtOnce();
        ItShouldCountWhatIsNotRelevant();
        ItShouldKeepTheSectionCollapsedAndItsItemsHidden();
        ItShouldListTheDismissedCommitWhenOpened();
        ItShouldPutTheRestoredCommitBackAndDropTheSection();
        ItShouldNotCrashOrLogErrors();

        void ItShouldNotOfferARowToAttachItToWhenThePageHasNone() => pickerDisabled.ShouldBeTrue();

        void ItShouldHaveNoNotRelevantSectionAtFirst() => dismissedBefore.ShouldBe(0);

        void ItShouldTakeItOutOfTheWaitingListAtOnce() => waitingAfter.ShouldBe(0);

        void ItShouldCountWhatIsNotRelevant() => summary.ShouldContain("Not relevant (1)");

        void ItShouldKeepTheSectionCollapsedAndItsItemsHidden()
        {
            openedByDefault.ShouldBeFalse();
            listedWhileCollapsed.ShouldBeFalse();
        }

        void ItShouldListTheDismissedCommitWhenOpened() => listed.ShouldContain(QuarterHourApp.BareOrphan);

        void ItShouldPutTheRestoredCommitBackAndDropTheSection() => dismissedAfterRestore.ShouldBe(0);

        void ItShouldNotCrashOrLogErrors()
        {
            crashed.ShouldBeFalse();
            errors.ShouldBeEmpty();
        }
    }

    [Test]
    [NotInParallel(CommitDay)]
    public async Task ACommitOnASessionRowIsMovedToAnEntryAndBack()
    {
        IPage page = await OpenDayAsync($"{QuarterHourApp.SeededDay:yyyy-MM-dd}", 9);
        (List<string> errors, Action<IPage> watch) = ConsoleErrors();
        watch(page);
        ILocator session = SessionRow(page);
        ILocator entry = page.Locator(".qh-entry-row");
        await Assertions.Expect(session.Locator("[data-candidates-count]")).ToHaveTextAsync(OneCommit);
        int openedByDefault = await session.Locator(".qh-cand-list").CountAsync();
        int entryListBefore = await entry.Locator("[data-candidates]").CountAsync();
        int trayBefore = await Tray(page).CountAsync();
        DayLine before = await ReadLineAsync(page);

        await session.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { NameRegex = new System.Text.RegularExpressions.Regex("1 commit") }).ClickAsync();
        string listed = await session.Locator(".qh-cand-list").InnerTextAsync();
        await session.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Move to another row" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Menuitem).First).ToBeVisibleAsync();
        int targetsOffered = await page.GetByRole(AriaRole.Menuitem).CountAsync();
        string ownRowOffered = string.Join("\n", await page.GetByRole(AriaRole.Menuitem).AllInnerTextsAsync());
        await page.GetByRole(AriaRole.Menuitem).Filter(new LocatorFilterOptions { HasText = "Entry:" }).First.ClickAsync();
        await Assertions.Expect(entry.Locator("[data-candidates-count]")).ToHaveTextAsync(OneCommit);
        int sessionListAfter = await session.Locator("[data-candidates]").CountAsync();
        DayLine moved = await ReadLineAsync(page);

        await entry.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { NameRegex = new System.Text.RegularExpressions.Regex("1 commit") }).ClickAsync();
        await entry.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Move to another row" }).ClickAsync();
        await page.GetByRole(AriaRole.Menuitem).Filter(new LocatorFilterOptions { HasText = "e2e-portal" }).First.ClickAsync();
        await Assertions.Expect(session.Locator("[data-candidates-count]")).ToHaveTextAsync(OneCommit);
        int entryListBack = await entry.Locator("[data-candidates]").CountAsync();
        DayLine back = await ReadLineAsync(page);
        bool crashed = await page.Locator("#blazor-error-ui").IsVisibleAsync();

        await page.Context.CloseAsync();

        ItShouldStartWithTheListCollapsedToACount();
        ItShouldListTheCommitsShortShaAndSubjectOnceOpened();
        ItShouldShowNoListOnARowWithoutCommits();
        ItShouldShowNoTrayForACommitThatIsOnARow();
        ItShouldOfferTheOtherRowsButNotItsOwn();
        ItShouldMoveTheCommitOffTheSessionAndOntoTheEntry();
        ItShouldAddTheSubjectToTheEntryAndKeepItsTitlesAndTime();
        ItShouldPutItBackOnTheSession();
        ItShouldNotCrashOrLogErrors();

        void ItShouldStartWithTheListCollapsedToACount() => openedByDefault.ShouldBe(0);

        void ItShouldListTheCommitsShortShaAndSubjectOnceOpened()
        {
            listed.ShouldContain(QuarterHourApp.SeededCommitText);
            System.Text.RegularExpressions.Regex.IsMatch(listed, @"\b[0-9a-f]{7}\b").ShouldBeTrue();
        }

        void ItShouldShowNoListOnARowWithoutCommits() => entryListBefore.ShouldBe(0);

        void ItShouldShowNoTrayForACommitThatIsOnARow() => trayBefore.ShouldBe(0);

        void ItShouldOfferTheOtherRowsButNotItsOwn()
        {
            targetsOffered.ShouldBe(1);
            ownRowOffered.ShouldNotContain("e2e-portal");
        }

        void ItShouldMoveTheCommitOffTheSessionAndOntoTheEntry() => sessionListAfter.ShouldBe(0);

        void ItShouldAddTheSubjectToTheEntryAndKeepItsTitlesAndTime()
        {
            before.Description.ShouldNotContain(QuarterHourApp.SeededCommitText);
            moved.Description.ShouldContain($"e2e-portal: {QuarterHourApp.SeededCommitText}");
            QuarterHourApp.SeededEntryTitles.ShouldAllBe(title => moved.Description.Contains(title));
            moved.Hours.ShouldBe(before.Hours);
        }

        void ItShouldPutItBackOnTheSession()
        {
            entryListBack.ShouldBe(0);
            back.Description.ShouldBe(before.Description);
            back.Hours.ShouldBe(before.Hours);
        }

        void ItShouldNotCrashOrLogErrors()
        {
            crashed.ShouldBeFalse();
            errors.ShouldBeEmpty();
        }
    }

    [Test]
    [NotInParallel(CommitDay)]
    public async Task ACommitOnARowIsMarkedNotRelevantAndRestoredFromTheTray()
    {
        IPage page = await OpenDayAsync($"{QuarterHourApp.SeededDay:yyyy-MM-dd}", 9);
        (List<string> errors, Action<IPage> watch) = ConsoleErrors();
        watch(page);
        ILocator session = SessionRow(page);
        await Assertions.Expect(session.Locator("[data-candidates-count]")).ToHaveTextAsync(OneCommit);

        await session.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { NameRegex = new System.Text.RegularExpressions.Regex("1 commit") }).ClickAsync();
        await session.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Mark not relevant" }).ClickAsync();
        ILocator dismissed = page.Locator("[data-tray-dismissed]");
        await Assertions.Expect(dismissed).ToBeVisibleAsync();
        int sessionList = await session.Locator("[data-candidates]").CountAsync();
        int waiting = await page.Locator("[data-tray-section]").CountAsync();
        string summary = await dismissed.Locator("summary").InnerTextAsync();
        await dismissed.Locator("summary").ClickAsync();
        string listed = await dismissed.Locator(".qh-tray-item").InnerTextAsync();

        await dismissed.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Restore" }).ClickAsync();
        await Assertions.Expect(session.Locator("[data-candidates-count]")).ToHaveTextAsync(OneCommit);
        int trayAfter = await Tray(page).CountAsync();
        bool crashed = await page.Locator("#blazor-error-ui").IsVisibleAsync();

        await page.Context.CloseAsync();

        ItShouldTakeTheCommitOffItsRow();
        ItShouldNotPutADismissedCommitInTheWaitingLists();
        ItShouldListItUnderNotRelevant();
        ItShouldGiveItBackToItsRowOnceRestored();
        ItShouldNotCrashOrLogErrors();

        void ItShouldTakeTheCommitOffItsRow() => sessionList.ShouldBe(0);

        void ItShouldNotPutADismissedCommitInTheWaitingLists() => waiting.ShouldBe(0);

        void ItShouldListItUnderNotRelevant()
        {
            summary.ShouldContain("Not relevant (1)");
            listed.ShouldContain(QuarterHourApp.SeededCommitText);
        }

        void ItShouldGiveItBackToItsRowOnceRestored() => trayAfter.ShouldBe(0);

        void ItShouldNotCrashOrLogErrors()
        {
            crashed.ShouldBeFalse();
            errors.ShouldBeEmpty();
        }
    }

    /// <summary>What the Timesheet lines tab says on every line: the descriptions are text boxes, except an entry's.</summary>
    private static async Task<string> DescriptionsAsync(IPage page)
    {
        ILocator fields = page.Locator(".qh-line-description input, .qh-line-description textarea");
        await Assertions.Expect(fields.First).ToBeVisibleAsync();
        IReadOnlyList<string> boxes = await fields.EvaluateAllAsync<string[]>("boxes => boxes.map(box => box.value)");
        return string.Join("\n", boxes.Concat(await page.Locator(".qh-line-entry-description").AllInnerTextsAsync()));
    }

    private sealed record DayLine(string Description, string Hours);

    /// <summary>The seeded entry as the day's Timesheet lines tab shows it, and back on the Activities tab.</summary>
    private static async Task<DayLine> ReadLineAsync(IPage page)
    {
        await ShowLinesAsync(page);
        ILocator description = page.Locator(".qh-line-entry-description");
        await Assertions.Expect(description).ToHaveCountAsync(1);
        string text = (await description.InnerTextAsync()).Trim();
        string hours = await page.Locator(".qh-lines tbody tr").Filter(new LocatorFilterOptions { Has = description }).Locator(".qh-col-hours input").InputValueAsync();
        await ShowActivitiesAsync(page);
        return new DayLine(text, hours);
    }
}
