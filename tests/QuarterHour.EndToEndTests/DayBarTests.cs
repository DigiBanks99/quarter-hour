using Microsoft.Playwright;

namespace QuarterHour.EndToEndTests;

/// <summary>
/// The Day page's bar of sessions, meetings and gaps, across the top of the Activities tab, and how it links to the rows.
/// These tests only look and point: nothing they do is saved. They run one after another, so they add one browser at a
/// time to the load the other tests run under.
/// </summary>
[ClassDataSource<QuarterHourApp>(Shared = SharedType.PerTestSession)]
[NotInParallel(QuarterHourApp.BarTestsKey)]
public sealed class DayBarTests(QuarterHourApp app)
{
    [Test]
    public async Task ADayWithTwoSessionsAndAMeetingShowsThreeGroupsAndAGap()
    {
        IPage page = await OpenDayAsync(QuarterHourApp.SeededBarDay);
        List<string> errors = WatchConsole(page);
        await Assertions.Expect(Segments(page, "meeting")).ToHaveCountAsync(1);
        IReadOnlyList<string?> sessionLinks = await LinksOf(Segments(page, "session"));
        int manualSegments = await Segments(page, "manual").CountAsync();
        IReadOnlyList<string> segmentLabels = await AriaLabelsOf(page.Locator("[data-bar-segment]"));
        IReadOnlyList<string?> gaps = await TitlesOf(page.Locator("[data-bar-gap]"));
        IReadOnlyList<string> hourLabels = await page.Locator("[data-bar-label]").AllInnerTextsAsync();
        bool barIsAboveTheRows = await page.Locator("[data-day-bar]").EvaluateAsync<bool>(
            "bar => !!(bar.compareDocumentPosition(document.querySelector('.qh-activities')) & Node.DOCUMENT_POSITION_FOLLOWING)");
        bool crashed = await page.Locator("#blazor-error-ui").IsVisibleAsync();

        await page.Context.CloseAsync();

        ItShouldShowEachBlockOfTheSessionsAsASegment();
        ItShouldGroupTheBlocksOfASessionUnderOneRow();
        ItShouldShowTheMeeting();
        ItShouldShowTheTimedManualEntry();
        ItShouldLeaveTheUntimedManualEntryOff();
        ItShouldHatchTheGapWhereNothingHappened();
        ItShouldNotHatchWhereSomethingHappened();
        ItShouldLabelTheHoursEveryFewHours();
        ItShouldSitAboveTheRows();
        ItShouldNotCrash();

        void ItShouldShowEachBlockOfTheSessionsAsASegment() => sessionLinks.Count.ShouldBe(3);

        void ItShouldGroupTheBlocksOfASessionUnderOneRow() => sessionLinks.GroupBy(link => link).Select(group => group.Count()).ShouldBe([2, 1]);

        void ItShouldShowTheMeeting() => segmentLabels.ShouldContain(label => label.Contains(QuarterHourApp.BarMeeting));

        void ItShouldShowTheTimedManualEntry() => manualSegments.ShouldBe(1);

        void ItShouldLeaveTheUntimedManualEntryOff() => segmentLabels.ShouldNotContain(label => label.Contains(QuarterHourApp.BarUntimedManual));

        void ItShouldHatchTheGapWhereNothingHappened() => gaps.ShouldContain(gap => gap != null && gap.Contains("11:00–14:00"));

        void ItShouldNotHatchWhereSomethingHappened() => gaps.ShouldNotContain(gap => gap != null && (gap.Contains("10:00–") || gap.StartsWith("Nothing recorded 08:00")));

        void ItShouldLabelTheHoursEveryFewHours() => hourLabels.ShouldBe(["08:00", "10:00", "12:00", "14:00", "16:00"]);

        void ItShouldSitAboveTheRows() => barIsAboveTheRows.ShouldBeTrue();

        void ItShouldNotCrash() => (crashed, errors.Count).ShouldBe((false, 0));
    }

    [Test]
    public async Task HoveringASessionsSegmentHighlightsItsRowAndHoveringTheRowHighlightsAllItsSegments()
    {
        IPage page = await OpenDayAsync(QuarterHourApp.SeededBarDay);
        List<string> errors = WatchConsole(page);
        ILocator firstSegment = Segments(page, "session").First;
        string link = await firstSegment.GetAttributeAsync("data-link") ?? "";
        ILocator row = page.Locator($".qh-activities tbody tr[data-link='{link}']");

        await firstSegment.HoverAsync();
        await Assertions.Expect(row).ToHaveClassAsync(new System.Text.RegularExpressions.Regex(@"\bqh-linked\b"));
        int linkedRows = await page.Locator(".qh-activities tr.qh-linked").CountAsync();

        await page.Locator("h4.qh-title").HoverAsync();
        await Assertions.Expect(page.Locator(".qh-linked")).ToHaveCountAsync(0);

        await row.Locator(".qh-act-title").HoverAsync();
        await Assertions.Expect(page.Locator($"[data-bar-segment][data-link='{link}'].qh-linked")).ToHaveCountAsync(2);
        int linkedSegments = await page.Locator("[data-bar-segment].qh-linked").CountAsync();

        await page.Context.CloseAsync();

        ItShouldHighlightOnlyThatRow();
        ItShouldHighlightEveryBlockOfTheSessionAndNothingElse();
        ItShouldNotLogErrors();

        void ItShouldHighlightOnlyThatRow() => linkedRows.ShouldBe(1);

        void ItShouldHighlightEveryBlockOfTheSessionAndNothingElse() => linkedSegments.ShouldBe(2);

        void ItShouldNotLogErrors() => errors.ShouldBeEmpty();
    }

    [Test]
    public async Task HoveringARowWithNothingOnTheBarHighlightsNoSegment()
    {
        IPage page = await OpenDayAsync(QuarterHourApp.SeededBarDay);
        ILocator untimed = page.Locator(".qh-activities tbody tr").Filter(new LocatorFilterOptions { HasText = QuarterHourApp.BarUntimedManual });

        await untimed.Locator(".qh-act-title").HoverAsync();
        await page.WaitForTimeoutAsync(200);
        int linkedSegments = await page.Locator("[data-bar-segment].qh-linked").CountAsync();

        await page.Context.CloseAsync();

        ItShouldHighlightNothingOnTheBar();

        void ItShouldHighlightNothingOnTheBar() => linkedSegments.ShouldBe(0);
    }

    [Test]
    public async Task HoveringTheMeetingHighlightsNoSessionRow()
    {
        IPage page = await OpenDayAsync(QuarterHourApp.SeededBarDay);
        ILocator meeting = Segments(page, "meeting");
        string link = await meeting.GetAttributeAsync("data-link") ?? "";

        await meeting.HoverAsync();
        ILocator linked = page.Locator(".qh-activities tr.qh-linked");
        await Assertions.Expect(linked).ToHaveCountAsync(1);
        string? linkedRow = await linked.GetAttributeAsync("data-link");
        string linkedText = await linked.InnerTextAsync();

        await page.Context.CloseAsync();

        ItShouldHighlightTheMeetingsRowOnly();

        void ItShouldHighlightTheMeetingsRowOnly() => (linkedRow, linkedText.Contains(QuarterHourApp.BarMeeting)).ShouldBe((link, true));
    }

    [Test]
    public async Task HoveringASegmentScrollsItsRowIntoViewBelowTheBar()
    {
        IPage page = await OpenDayAsync(QuarterHourApp.SeededBarDay);
        await page.SetViewportSizeAsync(1280, 420);
        ILocator bar = page.Locator("[data-day-bar]");
        // Scroll the page down until the sticky bar is stuck under the app bar, as it is once you look down the list.
        await bar.EvaluateAsync("bar => window.scrollBy(0, bar.getBoundingClientRect().top - 64)");
        ILocator segment = Segments(page, "manual");
        string link = await segment.GetAttributeAsync("data-link") ?? "";
        ILocator row = page.Locator($".qh-activities tbody tr[data-link='{link}']");
        // The manual entry is the day's last row, but how far down it sits depends on the fonts the browser has: cut the
        // window off just above it, so it starts out of view wherever the tests run. Only the height changes, so the
        // layout and the stuck bar stay as they are.
        double rowTopBefore = await row.EvaluateAsync<double>("row => row.getBoundingClientRect().top");
        await page.SetViewportSizeAsync(1280, Math.Min(420, (int)Math.Floor(rowTopBefore) - 1));
        bool visibleBefore = await IsInViewportAsync(row);
        double barTopBefore = await bar.EvaluateAsync<double>("bar => bar.getBoundingClientRect().top");

        await segment.HoverAsync();
        await Assertions.Expect(row).ToHaveClassAsync(new System.Text.RegularExpressions.Regex(@"\bqh-linked\b"));
        await Assertions.Expect(row).ToBeInViewportAsync();
        bool visibleAfter = await IsInViewportAsync(row);
        double barTopAfter = await bar.EvaluateAsync<double>("bar => bar.getBoundingClientRect().top");
        double barBottom = await bar.EvaluateAsync<double>("bar => bar.getBoundingClientRect().bottom");
        double rowTop = await row.EvaluateAsync<double>("row => row.getBoundingClientRect().top");
        bool stillHighlighted = await segment.EvaluateAsync<bool>("segment => segment.matches(':hover')");

        await page.Context.CloseAsync();

        ItShouldHaveStartedOutOfView();
        ItShouldBringTheWholeRowIntoView();
        ItShouldKeepTheBarWhereItWas();
        ItShouldNotHideTheRowBehindTheBar();
        ItShouldKeepTheSegmentUnderThePointer();

        void ItShouldHaveStartedOutOfView() => visibleBefore.ShouldBeFalse();

        void ItShouldBringTheWholeRowIntoView() => visibleAfter.ShouldBeTrue();

        void ItShouldKeepTheBarWhereItWas() => barTopAfter.ShouldBe(barTopBefore, 1);

        void ItShouldNotHideTheRowBehindTheBar() => rowTop.ShouldBeGreaterThanOrEqualTo(barBottom);

        void ItShouldKeepTheSegmentUnderThePointer() => stillHighlighted.ShouldBeTrue();
    }

    [Test]
    public async Task HoveringASegmentWhoseRowIsInViewDoesNotScroll()
    {
        IPage page = await OpenDayAsync(QuarterHourApp.SeededBarDay);
        await page.SetViewportSizeAsync(1280, 1600);
        double before = await page.EvaluateAsync<double>("() => window.scrollY");

        await Segments(page, "meeting").HoverAsync();
        await Assertions.Expect(page.Locator(".qh-activities tr.qh-linked")).ToHaveCountAsync(1);
        double after = await page.EvaluateAsync<double>("() => window.scrollY");

        await page.Context.CloseAsync();

        ItShouldLeaveThePageWhereItWas();

        void ItShouldLeaveThePageWhereItWas() => after.ShouldBe(before);
    }

    [Test]
    public async Task ClickingAMeetingSegmentOpensThatMeetingsDialog()
    {
        IPage page = await OpenDayAsync(QuarterHourApp.SeededBarDay);

        await Segments(page, "meeting").ClickAsync();
        ILocator dialog = page.Locator(".mud-dialog");
        await Assertions.Expect(dialog).ToBeVisibleAsync();
        string title = await dialog.Locator(".mud-dialog-title").InnerTextAsync();
        int dialogs = await dialog.CountAsync();

        await page.Context.CloseAsync();

        ItShouldOpenOneDialog();
        ItShouldBeTheMeetings();

        void ItShouldOpenOneDialog() => dialogs.ShouldBe(1);

        void ItShouldBeTheMeetings() => title.ShouldContain(QuarterHourApp.BarMeeting);
    }

    [Test]
    public async Task ClickingAnyBlockOfASessionOpensTheDialogOfItsOneRow()
    {
        IPage page = await OpenDayAsync(QuarterHourApp.SeededBarDay);
        ILocator sessions = Segments(page, "session");
        string link = await sessions.First.GetAttributeAsync("data-link") ?? "";
        ILocator secondBlock = page.Locator($"[data-bar-segment='session'][data-link='{link}']").Nth(1);

        await secondBlock.ClickAsync();
        ILocator dialog = page.Locator(".mud-dialog");
        await Assertions.Expect(dialog).ToBeVisibleAsync();
        int listedBlocks = await dialog.Locator("[data-session-block]").CountAsync();

        await page.Context.CloseAsync();

        ItShouldListBothBlocksOfTheSession();

        void ItShouldListBothBlocksOfTheSession() => listedBlocks.ShouldBe(2);
    }

    [Test]
    public async Task ClickingAManualEntrysSegmentSelectsItsRowAndOpensNoDialog()
    {
        IPage page = await OpenDayAsync(QuarterHourApp.SeededBarDay);
        ILocator segment = Segments(page, "manual");
        string link = await segment.GetAttributeAsync("data-link") ?? "";
        ILocator row = page.Locator($".qh-activities tbody tr[data-link='{link}']");

        await segment.ClickAsync();
        await Assertions.Expect(row).ToHaveClassAsync(new System.Text.RegularExpressions.Regex(@"\bqh-row-selected\b"));
        int dialogs = await page.Locator(".mud-dialog").CountAsync();
        bool crashed = await page.Locator("#blazor-error-ui").IsVisibleAsync();

        await page.Context.CloseAsync();

        ItShouldOpenNoDialog();
        ItShouldNotCrash();

        void ItShouldOpenNoDialog() => dialogs.ShouldBe(0);

        void ItShouldNotCrash() => crashed.ShouldBeFalse();
    }

    [Test]
    public async Task TheCalendarColumnIsGoneAndTheListUsesTheFullWidth()
    {
        IPage page = await OpenDayAsync(QuarterHourApp.SeededBarDay);
        await Assertions.Expect(page.Locator("[data-day-bar]")).ToBeVisibleAsync();
        int oldTimelines = await page.Locator(".qh-timeline, .qh-tl-lanes, .qh-blk").CountAsync();
        int timelineHeadings = await page.Locator("h6").Filter(new LocatorFilterOptions { HasTextRegex = new System.Text.RegularExpressions.Regex("^Timeline$") }).CountAsync();
        LocatorBoundingBoxResult? list = await page.Locator(".qh-activities").BoundingBoxAsync();
        LocatorBoundingBoxResult? settings = await page.Locator(".qh-day-settings").BoundingBoxAsync();
        bool leftOutSwitch = await page.Locator(".qh-bar-head").GetByText("Show left-out").IsVisibleAsync();

        await page.Context.CloseAsync();

        ItShouldNotShowTheOldCalendarColumn();
        ItShouldGiveTheListTheFullWidth();
        ItShouldKeepTheLeftOutSwitchAboveTheBar();

        void ItShouldNotShowTheOldCalendarColumn() => (oldTimelines, timelineHeadings).ShouldBe((0, 0));

        void ItShouldGiveTheListTheFullWidth() => ((double)list!.Width).ShouldBeGreaterThan(settings!.Width * 0.9);

        void ItShouldKeepTheLeftOutSwitchAboveTheBar() => leftOutSwitch.ShouldBeTrue();
    }

    [Test]
    public async Task AnEmptyWorkingDayShowsOneGapAndNoSegments()
    {
        IPage page = await OpenDayAsync(QuarterHourApp.SeededEmptyBarDay);
        List<string> errors = WatchConsole(page);
        await Assertions.Expect(page.Locator("[data-day-bar]")).ToBeVisibleAsync();
        int segments = await page.Locator("[data-bar-segment]").CountAsync();
        IReadOnlyList<string?> gaps = await TitlesOf(page.Locator("[data-bar-gap]"));
        string list = await page.Locator(".mud-tabs").InnerTextAsync();
        bool crashed = await page.Locator("#blazor-error-ui").IsVisibleAsync();

        await page.Context.CloseAsync();

        ItShouldShowNoSegments();
        ItShouldHatchTheWholeWorkingDay();
        ItShouldStillSayThereAreNoActivities();
        ItShouldNotCrash();

        void ItShouldShowNoSegments() => segments.ShouldBe(0);

        void ItShouldHatchTheWholeWorkingDay() => gaps.ShouldBe(["Nothing recorded 08:00–17:00"]);

        void ItShouldStillSayThereAreNoActivities() => list.ShouldContain("No activities");

        void ItShouldNotCrash() => (crashed, errors.Count).ShouldBe((false, 0));
    }

    [Test]
    public async Task AnEmptyWeekendShowsNoGap()
    {
        IPage page = await OpenDayAsync(QuarterHourApp.SeededEmptyWeekend);
        await Assertions.Expect(page.Locator("[data-day-bar]")).ToBeVisibleAsync();
        int gaps = await page.Locator("[data-bar-gap]").CountAsync();
        int segments = await page.Locator("[data-bar-segment]").CountAsync();

        await page.Context.CloseAsync();

        ItShouldNotCallAWeekendEmpty();
        ItShouldShowNoSegments();

        void ItShouldNotCallAWeekendEmpty() => gaps.ShouldBe(0);

        void ItShouldShowNoSegments() => segments.ShouldBe(0);
    }

    [Test]
    [NotInParallel([QuarterHourApp.BarTestsKey, QuarterHourApp.SplitDayKey])]
    public async Task ASegmentOfWorkInAClosedEntryHighlightsTheEntrysRow()
    {
        IPage page = await OpenDayAsync(QuarterHourApp.SeededSplitDay);
        ILocator entryRow = page.Locator(".qh-entry-row");
        await Assertions.Expect(entryRow).ToHaveCountAsync(1);
        string entryLink = await entryRow.GetAttributeAsync("data-link") ?? "";
        IReadOnlyList<string?> sessionLinks = await LinksOf(Segments(page, "session"));

        await Segments(page, "session").First.HoverAsync();
        await Assertions.Expect(entryRow).ToHaveClassAsync(new System.Text.RegularExpressions.Regex(@"\bqh-linked\b"));

        await page.Context.CloseAsync();

        ItShouldLinkEveryBlockToTheEntry();

        void ItShouldLinkEveryBlockToTheEntry() => sessionLinks.ShouldAllBe(link => link == entryLink);
    }

    private static ILocator Segments(IPage page, string kind) => page.Locator($"[data-bar-segment='{kind}']");

    private static async Task<IReadOnlyList<string?>> LinksOf(ILocator locator) =>
        await locator.EvaluateAllAsync<string?[]>("elements => elements.map(element => element.dataset.link)");

    private static async Task<IReadOnlyList<string?>> TitlesOf(ILocator locator) =>
        await locator.EvaluateAllAsync<string?[]>("elements => elements.map(element => element.getAttribute('title'))");

    private static async Task<IReadOnlyList<string>> AriaLabelsOf(ILocator locator) =>
        await locator.EvaluateAllAsync<string[]>("elements => elements.map(element => element.getAttribute('aria-label') || '')");

    private static Task<bool> IsInViewportAsync(ILocator locator) =>
        locator.EvaluateAsync<bool>("element => { const box = element.getBoundingClientRect(); return box.top >= 0 && box.bottom <= window.innerHeight; }");

    private static List<string> WatchConsole(IPage page)
    {
        List<string> errors = [];
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
            {
                errors.Add(message.Text);
            }
        };
        page.PageError += (_, error) => errors.Add(error);
        return errors;
    }

    private async Task<IPage> OpenDayAsync(DateOnly day)
    {
        IPage page = await app.OpenPageAsync();
        await page.GotoAsync("/settings");
        await page.WaitForInteractiveAsync();
        await page.ShowPeriodAsync(day.Year, day.Month);
        await page.GotoAsync($"/day/{day:yyyy-MM-dd}");
        await page.WaitForInteractiveAsync();
        // The first look at a period builds its timesheet (agent sessions, git history), which can take a while when
        // the tests run side by side.
        await Assertions.Expect(page.Locator("[data-day-bar]")).ToBeVisibleAsync(new() { Timeout = 60_000 });
        if (day == QuarterHourApp.SeededBarDay)
        {
            await Assertions.Expect(page.Locator("[data-bar-segment]")).ToHaveCountAsync(5, new() { Timeout = 30_000 });
        }

        return page;
    }
}
