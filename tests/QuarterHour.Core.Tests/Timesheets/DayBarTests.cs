using QuarterHour.Core.Configuration;
using QuarterHour.Core.Model;
using QuarterHour.Core.Time;
using QuarterHour.Core.Timesheets;

namespace QuarterHour.Core.Tests.Timesheets;

/// <summary>The Day page's bar: the day's sessions, meetings and gaps across the working day.</summary>
public sealed class DayBarTests
{
    private static readonly TimesheetPeriod November = new(2026, 11);
    private static readonly DateOnly Tuesday = new(2026, 11, 10);
    private static readonly DateOnly Saturday = new(2026, 11, 14);

    private readonly WorkspaceConfig _config = TestData.Workspace();
    private readonly Journal _journal = new();

    public DayBarTests()
    {
        _config.Rules.Add(TestData.Direct("agent:portal", DefaultWorkspace.ClientDevelopment));
        _config.Rules.Add(TestData.Direct("agent:wiki", DefaultWorkspace.KnowledgeSharing));
    }

    [Test]
    public void TwoSessionsAndAMeetingShowAsThreeGroupsWithAGapBetween()
    {
        Activity[] activities =
        [
            Block("s1", "portal", At(9), 30), Block("s1", "portal", At(10), 15),
            TestData.Meeting("m1", "Stand-up", At(11), 30),
            Block("s2", "wiki", At(14), 60),
        ];

        DayBar bar = Bar(Build(activities));
        List<IGrouping<string, BarSegment>> groups = [.. bar.Segments.GroupBy(segment => segment.Item.Activity.SessionId ?? segment.Item.Activity.Id)];

        ItShouldShowThreeGroups();
        ItShouldShowEachBlockOfASessionAsASegmentOfItsOwn();
        ItShouldTellMeetingsFromSessions();
        ItShouldLeaveAGapWhereNothingHappened();
        ItShouldSpanTheWorkingDay();

        void ItShouldShowThreeGroups() => groups.Count.ShouldBe(3);

        void ItShouldShowEachBlockOfASessionAsASegmentOfItsOwn() => groups.Select(group => group.Count()).ShouldBe([2, 1, 1]);

        void ItShouldTellMeetingsFromSessions() => bar.Segments.Select(segment => segment.Kind)
            .ShouldBe([BarSegmentKind.Session, BarSegmentKind.Session, BarSegmentKind.Meeting, BarSegmentKind.Session]);

        void ItShouldLeaveAGapWhereNothingHappened() => bar.Gaps.ShouldContain(new BarGap(At(11).AddMinutes(30), At(14)));

        void ItShouldSpanTheWorkingDay() => (bar.Start, bar.End).ShouldBe((At(8), At(17)));
    }

    [Test]
    public void AnEmptyWorkingDayIsOneGap()
    {
        DayBar bar = Bar(Build());

        ItShouldHaveNoSegments();
        ItShouldBeOneGapAcrossTheWorkingDay();
        ItShouldStillHaveOneLane();

        void ItShouldHaveNoSegments() => bar.Segments.ShouldBeEmpty();

        void ItShouldBeOneGapAcrossTheWorkingDay() => bar.Gaps.ShouldBe([new BarGap(At(8), At(17))]);

        void ItShouldStillHaveOneLane() => bar.Lanes.ShouldBe(1);
    }

    [Test]
    public void AWeekendHasNoGaps()
    {
        DateTime nine = Saturday.ToDateTime(new TimeOnly(9, 0));
        PeriodTimesheet sheet = Build(Block("s1", "portal", nine, 30));

        DayBar bar = DayBars.Build(Saturday, sheet.Activities.Where(item => item.Date == Saturday), _config.Targets, isWorkDay: false);

        ItShouldShowTheWork();
        ItShouldNotCallTheRestOfTheDayAGap();

        void ItShouldShowTheWork() => bar.Segments.Count.ShouldBe(1);

        void ItShouldNotCallTheRestOfTheDayAGap() => bar.Gaps.ShouldBeEmpty();
    }

    [Test]
    public void WorkOutsideTheWorkHoursWidensTheSpanToWholeHours()
    {
        PeriodTimesheet sheet = Build(Block("s1", "portal", At(6).AddMinutes(40), 20), Block("s2", "portal", At(19).AddMinutes(10), 30));

        DayBar bar = Bar(sheet);

        ItShouldStartOnTheHourBeforeTheEarliestWork();
        ItShouldEndOnTheHourAfterTheLatestWork();
        ItShouldOnlyLookForGapsInTheWorkingDay();

        void ItShouldStartOnTheHourBeforeTheEarliestWork() => bar.Start.ShouldBe(At(6));

        void ItShouldEndOnTheHourAfterTheLatestWork() => bar.End.ShouldBe(At(20));

        void ItShouldOnlyLookForGapsInTheWorkingDay() => bar.Gaps.ShouldBe([new BarGap(At(8), At(17))]);
    }

    [Test]
    public void WorkEndingOnTheHourDoesNotWidenTheSpan()
    {
        DayBar bar = Bar(Build(Block("s1", "portal", At(16), 60)));

        ItShouldEndAtTheEndOfTheWorkingDay();

        void ItShouldEndAtTheEndOfTheWorkingDay() => bar.End.ShouldBe(At(17));
    }

    [Test]
    public void TheConfiguredWorkHoursAreTheSpan()
    {
        _config.Targets.WorkDayStart = new TimeOnly(7, 30);
        _config.Targets.WorkDayEnd = new TimeOnly(16, 0);

        DayBar bar = Bar(Build());

        ItShouldStartOnTheWholeHourBefore();
        ItShouldEndWhenTheWorkingDayDoes();
        ItShouldOnlyCallTheWorkingDayAGap();

        void ItShouldStartOnTheWholeHourBefore() => bar.Start.ShouldBe(At(7));

        void ItShouldEndWhenTheWorkingDayDoes() => bar.End.ShouldBe(At(16));

        void ItShouldOnlyCallTheWorkingDayAGap() => bar.Gaps.ShouldBe([new BarGap(At(7).AddMinutes(30), At(16))]);
    }

    [Test]
    [Arguments(17, 8)]
    [Arguments(9, 9)]
    public void WorkHoursThatEndBeforeTheyStartFallBackToTheDefault(int start, int end)
    {
        _config.Targets.WorkDayStart = new TimeOnly(start, 0);
        _config.Targets.WorkDayEnd = new TimeOnly(end, 0);

        DayBar bar = Bar(Build());

        ItShouldUseEightToFive();

        void ItShouldUseEightToFive() => (bar.Start, bar.End, bar.Gaps.Single()).ShouldBe((At(8), At(17), new BarGap(At(8), At(17))));
    }

    [Test]
    public void UntimedAndEmptyActivitiesAreLeftOffTheBar()
    {
        _journal.ManualEntries.Add(new ManualEntry { Id = "no-start", Date = Tuesday, Minutes = 60, CategoryId = DefaultWorkspace.ClientDevelopment, Description = "No start" });
        Activity allDay = TestData.AllDay("leave", "Leave", Tuesday, 1);
        Activity empty = TestData.Meeting("m0", "Zero", At(10), 0);

        DayBar bar = Bar(Build(allDay, empty));

        ItShouldShowNoSegments();
        ItShouldNotLetThemCloseAGap();

        void ItShouldShowNoSegments() => bar.Segments.ShouldBeEmpty();

        void ItShouldNotLetThemCloseAGap() => bar.Gaps.ShouldBe([new BarGap(At(8), At(17))]);
    }

    [Test]
    public void AManualEntryWithAStartIsOnTheBar()
    {
        _journal.ManualEntries.Add(new ManualEntry { Id = "timed", Date = Tuesday, Start = new TimeOnly(9, 0), Minutes = 60, CategoryId = DefaultWorkspace.ClientDevelopment, Description = "Timed" });

        DayBar bar = Bar(Build());

        ItShouldShowItAsAManualSegment();

        void ItShouldShowItAsAManualSegment() => bar.Segments.Single().ShouldSatisfyAllConditions(
            segment => segment.Kind.ShouldBe(BarSegmentKind.Manual),
            segment => (segment.Start, segment.End).ShouldBe((At(9), At(10))));
    }

    [Test]
    public void LeftOutWorkIsShownButDoesNotCloseAGap()
    {
        Activity block = Block("s1", "portal", At(9), 60);
        _journal.Overrides[block.Id] = new ActivityOverride { Excluded = true };

        DayBar bar = Bar(Build(block));

        ItShouldStillDrawIt();
        ItShouldCountItsTimeAsAGap();

        void ItShouldStillDrawIt() => bar.Segments.Single().Item.IsCounting.ShouldBeFalse();

        void ItShouldCountItsTimeAsAGap() => bar.Gaps.ShouldBe([new BarGap(At(8), At(17))]);
    }

    [Test]
    public void OverlappingWorkSitsOnLanesOfItsOwn()
    {
        DayBar bar = Bar(Build(Block("s1", "portal", At(9), 60), Block("s2", "wiki", At(9).AddMinutes(30), 60), Block("s3", "portal", At(11), 30)));

        ItShouldUseTwoLanes();
        ItShouldPutTheOverlapOnTheSecond();
        ItShouldReuseTheFirstOnceItIsFree();

        void ItShouldUseTwoLanes() => bar.Lanes.ShouldBe(2);

        void ItShouldPutTheOverlapOnTheSecond() => bar.Segments.Select(segment => segment.Lane).Take(2).ShouldBe([0, 1]);

        void ItShouldReuseTheFirstOnceItIsFree() => bar.Segments[2].Lane.ShouldBe(0);
    }

    [Test]
    public void BackToBackWorkLeavesNoGapAndSharesALane()
    {
        DayBar bar = Bar(Build(Block("s1", "portal", At(8), 240), Block("s2", "portal", At(12), 300)));

        ItShouldLeaveNoGap();
        ItShouldUseOneLane();

        void ItShouldLeaveNoGap() => bar.Gaps.ShouldBeEmpty();

        void ItShouldUseOneLane() => bar.Lanes.ShouldBe(1);
    }

    [Test]
    public void WorkAfterTheWorkingDayDoesNotHideTheGapBeforeItsEnd()
    {
        DayBar bar = Bar(Build(Block("s1", "portal", At(8), 60), Block("s2", "portal", At(18), 60)));

        ItShouldLeaveTheRestOfTheWorkingDayAsAGap();

        void ItShouldLeaveTheRestOfTheWorkingDayAsAGap() => bar.Gaps.ShouldBe([new BarGap(At(9), At(17))]);
    }

    [Test]
    public void ALateNightIsClippedToTheDay()
    {
        DayBar bar = Bar(Build(Block("s1", "portal", At(23), 30)));

        ItShouldEndAtMidnightAtTheLatest();
        ItShouldLabelMidnightAsTwentyFour();

        void ItShouldEndAtMidnightAtTheLatest() => bar.End.ShouldBeLessThanOrEqualTo(Tuesday.AddDays(1).ToDateTime(TimeOnly.MinValue));

        void ItShouldLabelMidnightAsTwentyFour() => bar.Ticks.Last().ShouldBe(new BarTick(Tuesday.AddDays(1).ToDateTime(TimeOnly.MinValue), true));
    }

    [Test]
    public void TicksAreHourlyWithALabelEveryFewHours()
    {
        DayBar workingDay = Bar(Build());
        DayBar longDay = Bar(Build(Block("s1", "portal", At(5), 30), Block("s2", "portal", At(21), 30)));

        ItShouldTickEveryHourOfTheSpan();
        ItShouldLabelEveryTwoHoursOnAShortDay();
        ItShouldLabelEveryThreeHoursOnALongDay();

        void ItShouldTickEveryHourOfTheSpan() => workingDay.Ticks.Select(tick => tick.At.Hour).ShouldBe([8, 9, 10, 11, 12, 13, 14, 15, 16, 17]);

        void ItShouldLabelEveryTwoHoursOnAShortDay() => workingDay.Ticks.Where(tick => tick.IsLabelled).Select(tick => tick.At.Hour).ShouldBe([8, 10, 12, 14, 16]);

        void ItShouldLabelEveryThreeHoursOnALongDay() => longDay.Ticks.Where(tick => tick.IsLabelled).Select(tick => tick.At.Hour).ShouldBe([6, 9, 12, 15, 18, 21]);
    }

    [Test]
    public void PositionsAreShareOfTheSpanAndStayOnTheBar()
    {
        DayBar bar = Bar(Build());

        ItShouldPlaceTheStartAtZero();
        ItShouldPlaceTheMiddle();
        ItShouldClampWhatIsOffTheBar();
        ItShouldNeverGiveANegativeWidth();

        void ItShouldPlaceTheStartAtZero() => bar.Percent(At(8)).ShouldBe(0);

        void ItShouldPlaceTheMiddle() => bar.Percent(At(12).AddMinutes(30)).ShouldBe(50);

        void ItShouldClampWhatIsOffTheBar() => (bar.Percent(At(2)), bar.Percent(At(22))).ShouldBe((0, 100));

        void ItShouldNeverGiveANegativeWidth() => bar.Width(At(12), At(10)).ShouldBe(0);
    }

    private static Activity Block(string sessionId, string project, DateTime start, int minutes) =>
        TestData.AgentBlock(sessionId, project, start, minutes, title: $"Work on {project}");

    private DayBar Bar(PeriodTimesheet sheet) =>
        DayBars.Build(Tuesday, sheet.Activities.Where(item => item.Date == Tuesday), _config.Targets, isWorkDay: true);

    private PeriodTimesheet Build(params Activity[] activities) =>
        new TimesheetBuilder().Build(November, _config.Normalize(), _journal.Normalize(), activities, today: new DateOnly(2026, 11, 30));

    private static DateTime At(int hour) => Tuesday.ToDateTime(new TimeOnly(hour, 0));
}
