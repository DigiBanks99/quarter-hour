using QuarterHour.Core.Configuration;
using QuarterHour.Core.Model;
using QuarterHour.Core.Time;
using QuarterHour.Core.Timesheets;

namespace QuarterHour.Core.Tests.Timesheets;

/// <summary>An agent session is one row per day, however many blocks it was split into, and what is done to the row is done to every block.</summary>
public sealed class SessionRowsTests
{
    private static readonly TimesheetPeriod November = new(2026, 11);
    private static readonly DateOnly Tuesday = new(2026, 11, 10);

    private readonly WorkspaceConfig _config = TestData.Workspace();
    private readonly Journal _journal = new();

    public SessionRowsTests()
    {
        _config.Rules.Add(TestData.Direct("agent:portal", DefaultWorkspace.ClientDevelopment));
        _config.Rules.Add(TestData.Direct("agent:wiki", DefaultWorkspace.KnowledgeSharing));
    }

    [Test]
    public void ThreeBlocksOfOneSessionAreOneRow()
    {
        Activity[] blocks = [Block("s1", 9, 30), Block("s1", 11, 60), Block("s1", 14, 45)];
        PeriodTimesheet sheet = Build(blocks);

        List<SessionRow> rows = SessionRows.Fold(Day(sheet));
        SessionRow row = rows.Single();

        ItShouldFoldTheBlocksIntoOneRow();
        ItShouldAddUpTheirTime();
        ItShouldNotUseTheSpanAsTheTime();
        ItShouldRunFromTheFirstStartToTheLastEnd();

        void ItShouldFoldTheBlocksIntoOneRow() => row.Blocks.Count.ShouldBe(3);

        void ItShouldAddUpTheirTime() => row.Raw.ShouldBe(TimeSpan.FromMinutes(135));

        void ItShouldNotUseTheSpanAsTheTime() => (row.End - row.Start).ShouldBeGreaterThan(row.Raw);

        void ItShouldRunFromTheFirstStartToTheLastEnd() => (row.Start, row.End).ShouldBe((At(9), At(14).AddMinutes(45)));
    }

    [Test]
    public void TwoSessionsInOneRepoAreTwoRowsOnOneLine()
    {
        PeriodTimesheet sheet = Build(Block("s1", 9, 30), Block("s1", 10, 30), Block("s2", 13, 30));

        List<SessionRow> rows = SessionRows.Fold(Day(sheet));
        List<TimesheetLine> lines = sheet.Lines.Where(line => line.Date == Tuesday).ToList();

        ItShouldShowOneRowPerSession();
        ItShouldShareOneTimesheetLine();
        ItShouldKeepTheLinesTimeUnchanged();

        void ItShouldShowOneRowPerSession() => rows.Select(row => row.Blocks.Count).ShouldBe([2, 1]);

        void ItShouldShareOneTimesheetLine() => lines.Count.ShouldBe(1);

        void ItShouldKeepTheLinesTimeUnchanged() => lines.Single().Minutes.ShouldBe(90);
    }

    [Test]
    public void BlocksThatAreNotOfASessionAreNotFolded()
    {
        Activity noSession = TestData.AgentBlock("s1", "portal", At(9), 30) with { SessionId = null };
        Activity otherNoSession = TestData.AgentBlock("s1", "portal", At(10), 30) with { SessionId = null };
        Activity blankSession = TestData.AgentBlock("s1", "portal", At(11), 30) with { SessionId = "" };
        Activity otherBlankSession = TestData.AgentBlock("s1", "portal", At(12), 30) with { SessionId = "" };
        Activity meeting = TestData.Meeting("m1", "Stand-up", At(13), 30);
        Activity otherMeeting = TestData.Meeting("m2", "Stand-up", At(14), 30);
        PeriodTimesheet sheet = Build(noSession, otherNoSession, blankSession, otherBlankSession, meeting, otherMeeting);

        List<SessionRow> rows = SessionRows.Fold(Day(sheet));

        ItShouldKeepEveryOneAsARowOfItsOwn();

        void ItShouldKeepEveryOneAsARowOfItsOwn() => rows.ShouldAllBe(row => !row.IsFolded);
    }

    [Test]
    public void ABlockOfAnotherDayIsNotFoldedIn()
    {
        Activity monday = TestData.AgentBlock("s1", "portal", At(9).AddDays(-1), 30);
        PeriodTimesheet sheet = Build(monday, Block("s1", 9, 30));

        List<SessionRow> tuesday = SessionRows.Fold(Day(sheet));

        ItShouldFoldNothingAcrossDays();

        void ItShouldFoldNothingAcrossDays() => tuesday.Single().Blocks.Count.ShouldBe(1);
    }

    [Test]
    public void ASessionRunningThroughMidnightIsARowOnEachDay()
    {
        Activity overnight = TestData.AgentBlock("s1", "portal", At(23), 120);
        PeriodTimesheet sheet = Build(overnight);

        List<SessionRow> first = SessionRows.Fold(sheet.Activities.Where(item => item.Date == Tuesday));
        List<SessionRow> second = SessionRows.Fold(sheet.Activities.Where(item => item.Date == Tuesday.AddDays(1)));

        ItShouldShowOnTheFirstDay();
        ItShouldShowOnTheNextDay();
        ItShouldSplitTheTimeBetweenTheDays();

        void ItShouldShowOnTheFirstDay() => first.Single().Raw.ShouldBe(TimeSpan.FromHours(1));

        void ItShouldShowOnTheNextDay() => second.Single().Raw.ShouldBe(TimeSpan.FromHours(1));

        void ItShouldSplitTheTimeBetweenTheDays() => (first.Single().Lead.PieceId == second.Single().Lead.PieceId).ShouldBeFalse();
    }

    [Test]
    public void ACategoryOnTheRowIsSetOnEveryBlock()
    {
        Activity[] blocks = [Block("s1", 9, 30), Block("s1", 11, 60), Block("s1", 14, 45), Block("s2", 16, 30)];
        PeriodTimesheet sheet = Build(blocks);

        SessionRows.UpdateOverrides(_journal, Item(sheet, blocks[0]), sheet.Activities, (current, _) => current.CategoryId = DefaultWorkspace.KnowledgeSharing);
        PeriodTimesheet after = Build(blocks);

        ItShouldSetItOnAllThreeBlocks();
        ItShouldLeaveAnotherSessionAlone();

        void ItShouldSetItOnAllThreeBlocks() => after.Activities.Where(item => item.Activity.SessionId == "s1").ShouldAllBe(item => item.CategoryId == DefaultWorkspace.KnowledgeSharing);

        void ItShouldLeaveAnotherSessionAlone() => after.Activities.Single(item => item.Activity.SessionId == "s2").CategoryId.ShouldBe(DefaultWorkspace.ClientDevelopment);
    }

    [Test]
    public void ExcludingTheRowLeavesOutEveryBlock()
    {
        Activity[] blocks = [Block("s1", 9, 30), Block("s1", 11, 60)];
        PeriodTimesheet sheet = Build(blocks);

        SessionRows.UpdateOverrides(_journal, Item(sheet, blocks[1]), sheet.Activities, (current, _) => current.Excluded = true);
        PeriodTimesheet after = Build(blocks);

        ItShouldLeaveBothBlocksOut();
        ItShouldLogNothing();

        void ItShouldLeaveBothBlocksOut() => after.Activities.ShouldAllBe(item => !item.IsCounting);

        void ItShouldLogNothing() => after.Lines.ShouldBeEmpty();
    }

    [Test]
    public void MinutesOnTheRowAreSharedInProportionToMeasuredTime()
    {
        Activity[] blocks = [Block("s1", 9, 30), Block("s1", 11, 60)];
        PeriodTimesheet sheet = Build(blocks);

        SessionRows.SetMinutes(_journal, Item(sheet, blocks[0]), sheet.Activities, 90);

        ItShouldStoreThirtyAndSixty();

        void ItShouldStoreThirtyAndSixty() => (_journal.Overrides[Item(sheet, blocks[0]).PieceId].Minutes, _journal.Overrides[Item(sheet, blocks[1]).PieceId].Minutes).ShouldBe((30, 60));
    }

    [Test]
    public void MinutesThatDoNotShareEvenlyStillAddUpToWhatWasTyped()
    {
        Activity[] blocks = [Block("s1", 9, 20), Block("s1", 11, 20), Block("s1", 14, 20)];
        PeriodTimesheet sheet = Build(blocks);

        SessionRows.SetMinutes(_journal, Item(sheet, blocks[0]), sheet.Activities, 100);
        List<int?> stored = blocks.Select(block => _journal.Overrides[Item(sheet, block).PieceId].Minutes).ToList();
        PeriodTimesheet after = Build(blocks);

        ItShouldAddUpToTheTotal();
        ItShouldKeepTheSharesWithinAMinuteOfEachOther();
        ItShouldCountTheTotalOnTheLine();

        void ItShouldAddUpToTheTotal() => stored.Sum().ShouldBe(100);

        void ItShouldKeepTheSharesWithinAMinuteOfEachOther() => (stored.Max() - stored.Min()).ShouldBe(1);

        void ItShouldCountTheTotalOnTheLine() => after.Lines.Single().Minutes.ShouldBe(105);
    }

    [Test]
    public void ClearingTheMinutesPutsEveryBlockBackOnItsMeasuredTime()
    {
        Activity[] blocks = [Block("s1", 9, 30), Block("s1", 11, 60)];
        PeriodTimesheet sheet = Build(blocks);
        SessionRows.SetMinutes(_journal, Item(sheet, blocks[0]), sheet.Activities, 45);

        SessionRows.SetMinutes(_journal, Item(sheet, blocks[0]), sheet.Activities, null);

        ItShouldLeaveNoOverrideBehind();

        void ItShouldLeaveNoOverrideBehind() => _journal.Overrides.Values.ShouldAllBe(current => current.Minutes == null);
    }

    [Test]
    public void SharingMinutesOverBlocksWithoutMeasuredTimeSplitsThemEvenly()
    {
        int?[] shares = SessionRows.Share(10, [TimeSpan.Zero, TimeSpan.Zero]);

        ItShouldSplitThemEvenly();

        void ItShouldSplitThemEvenly() => shares.ShouldBe([5, 5]);
    }

    [Test]
    public void DraggingTheRowIntoAnEntryMovesEveryBlockAndTheLineHasAllTheirTime()
    {
        Activity[] session = [Block("s1", 9, 30), Block("s1", 11, 60), Block("s1", 14, 45)];
        Activity target = TestData.AgentBlock("s2", "wiki", At(16), 30);
        Activity[] all = [.. session, target];
        PeriodTimesheet sheet = Build(all);

        string entry = Entries.Join(_journal, Item(sheet, session[0]), Item(sheet, target), sheet.Activities);
        PeriodTimesheet after = Build(all);

        ItShouldPutAllThreeBlocksInTheEntry();
        ItShouldHaveOneLineWithAllTheTime();

        void ItShouldPutAllThreeBlocksInTheEntry() => after.Activities.ShouldAllBe(item => item.EntryId == entry);

        void ItShouldHaveOneLineWithAllTheTime() => after.Lines.Single().Minutes.ShouldBe(165);
    }

    [Test]
    public void DroppingAnotherRowOnASessionRowGroupsAllItsBlocksToo()
    {
        Activity[] session = [Block("s1", 9, 30), Block("s1", 11, 60)];
        Activity other = TestData.AgentBlock("s2", "wiki", At(16), 30);
        Activity[] all = [.. session, other];
        PeriodTimesheet sheet = Build(all);

        string entry = Entries.Join(_journal, Item(sheet, other), Item(sheet, session[0]), sheet.Activities);
        PeriodTimesheet after = Build(all);

        ItShouldGroupAllThreeBlocks();

        void ItShouldGroupAllThreeBlocks() => after.Activities.ShouldAllBe(item => item.EntryId == entry);
    }

    [Test]
    public void TakingTheRowOutOfAnEntryTakesEveryBlockOut()
    {
        Activity[] session = [Block("s1", 9, 30), Block("s1", 11, 60)];
        Activity[] others = [TestData.AgentBlock("s2", "wiki", At(16), 30), TestData.AgentBlock("s3", "wiki", At(17), 30)];
        Activity[] all = [.. session, .. others];
        PeriodTimesheet sheet = Build(all);
        string entry = Entries.Join(_journal, Item(sheet, others[0]), Item(sheet, session[0]), sheet.Activities);
        Entries.Join(_journal, Item(Build(all), others[1]), Item(Build(all), session[0]), Build(all).Activities);
        PeriodTimesheet grouped = Build(all);

        Entries.TakeOut(_journal, Item(grouped, session[1]), grouped.Activities);
        PeriodTimesheet after = Build(all);

        ItShouldTakeBothBlocksOut();
        ItShouldKeepTheRestInTheEntry();

        void ItShouldTakeBothBlocksOut() => after.Activities.Where(item => item.Activity.SessionId == "s1").ShouldAllBe(item => item.EntryId == null);

        void ItShouldKeepTheRestInTheEntry() => after.Activities.Where(item => item.Activity.SessionId != "s1").ShouldAllBe(item => item.EntryId == entry);
    }

    [Test]
    public void ABlockCantBeGroupedWithAnotherBlockOfItsOwnSession()
    {
        Activity[] blocks = [Block("s1", 9, 30), Block("s1", 11, 60)];
        PeriodTimesheet sheet = Build(blocks);

        string? reason = Entries.WhyNotTogether(Item(sheet, blocks[0]), Item(sheet, blocks[1]));

        ItShouldSayItIsTheSameSession();

        void ItShouldSayItIsTheSameSession() => reason.ShouldBe("It's the same session");
    }

    [Test]
    public void ALeftOutBlockStaysWhereItIsWhenItsSessionIsGrouped()
    {
        Activity[] session = [Block("s1", 9, 30), Block("s1", 11, 60)];
        Activity target = TestData.AgentBlock("s2", "wiki", At(16), 30);
        _journal.Overrides[session[1].Id] = new ActivityOverride { Excluded = true };
        Activity[] all = [.. session, target];
        PeriodTimesheet sheet = Build(all);

        Entries.Join(_journal, Item(sheet, session[0]), Item(sheet, target), sheet.Activities);
        PeriodTimesheet after = Build(all);

        ItShouldNotPutTheLeftOutBlockInTheEntry();
        ItShouldKeepItLeftOut();

        void ItShouldNotPutTheLeftOutBlockInTheEntry() => Item(after, session[1]).EntryId.ShouldBeNull();

        void ItShouldKeepItLeftOut() => Item(after, session[1]).IsCounting.ShouldBeFalse();
    }

    [Test]
    public void AMorningBlockInAnEntryPullsTheWholeSessionIn()
    {
        Activity[] session = [Block("s1", 9, 30), Block("s1", 11, 60), Block("s1", 14, 45)];
        Activity other = TestData.AgentBlock("s2", "wiki", At(16), 30);
        Group("holdings-grid", session[0], other);
        Activity[] all = [.. session, other];
        PeriodTimesheet sheet = Build(all);

        bool changed = Entries.MergeSplitSessions(_journal, sheet.Activities);
        PeriodTimesheet after = Build(all);

        ItShouldChangeTheJournal();
        ItShouldHaveTheWholeSessionInTheEntry();
        ItShouldNotNeedMergingAgain();

        void ItShouldChangeTheJournal() => changed.ShouldBeTrue();

        void ItShouldHaveTheWholeSessionInTheEntry() => after.Activities.Where(item => item.Activity.SessionId == "s1").ShouldAllBe(item => item.EntryId == "holdings-grid");

        void ItShouldNotNeedMergingAgain() => Entries.MergeSplitSessions(_journal, after.Activities).ShouldBeFalse();
    }

    [Test]
    public void ASessionInTwoEntriesJoinsTheOneWithMostOfItsTime()
    {
        Activity[] session = [Block("s1", 9, 40), Block("s1", 11, 20)];
        Activity inX = TestData.AgentBlock("s2", "wiki", At(13), 30);
        Activity inY = TestData.AgentBlock("s3", "wiki", At(14), 30);
        Group("x", session[0], inX);
        Group("y", session[1], inY);
        Activity[] all = [.. session, inX, inY];

        bool changed = Entries.MergeSplitSessions(_journal, Build(all).Activities);
        PeriodTimesheet after = Build(all);

        ItShouldChangeTheJournal();
        ItShouldJoinTheEntryWithMostOfTheTime();
        ItShouldBreakUpTheEntryLeftWithOneRow();

        void ItShouldChangeTheJournal() => changed.ShouldBeTrue();

        void ItShouldJoinTheEntryWithMostOfTheTime() => after.Activities.Where(item => item.Activity.SessionId == "s1").ShouldAllBe(item => item.EntryId == "x");

        void ItShouldBreakUpTheEntryLeftWithOneRow() => Item(after, inY).EntryId.ShouldBeNull();
    }

    [Test]
    public void ATieGoesToTheEntryOfTheEarliestBlock()
    {
        Activity[] session = [Block("s1", 9, 30), Block("s1", 11, 30)];
        Activity inX = TestData.AgentBlock("s2", "wiki", At(13), 30);
        Activity inY = TestData.AgentBlock("s3", "wiki", At(14), 30);
        Group("y", session[1], inY);
        Group("x", session[0], inX);
        Activity[] all = [.. session, inX, inY];

        Entries.MergeSplitSessions(_journal, Build(all).Activities);

        ItShouldJoinTheEntryOfTheEarliestBlock();

        void ItShouldJoinTheEntryOfTheEarliestBlock() => Build(all).Activities.Where(item => item.Activity.SessionId == "s1").ShouldAllBe(item => item.EntryId == "x");
    }

    [Test]
    public void ASessionAlreadyWhollyInAnEntryIsLeftAlone()
    {
        Activity[] session = [Block("s1", 9, 30), Block("s1", 11, 60)];
        Activity other = TestData.AgentBlock("s2", "wiki", At(16), 30);
        Group("x", session[0], session[1], other);
        string before = Json(_journal);

        bool changed = Entries.MergeSplitSessions(_journal, Build(session[0], session[1], other).Activities);

        ItShouldNotChangeTheJournal();
        ItShouldLeaveTheJournalAsItWas();

        void ItShouldNotChangeTheJournal() => changed.ShouldBeFalse();

        void ItShouldLeaveTheJournalAsItWas() => Json(_journal).ShouldBe(before);
    }

    [Test]
    public void ASessionWithNoBlockInAnEntryIsNotPutInOne()
    {
        Activity[] session = [Block("s1", 9, 30), Block("s1", 11, 60)];
        Activity other = TestData.AgentBlock("s2", "wiki", At(16), 30);
        Group("x", other, TestData.AgentBlock("s3", "wiki", At(17), 30));
        string before = Json(_journal);

        bool changed = Entries.MergeSplitSessions(_journal, Build(session[0], session[1], other, TestData.AgentBlock("s3", "wiki", At(17), 30)).Activities);

        ItShouldNotChangeTheJournal();
        ItShouldLeaveTheJournalAsItWas();

        void ItShouldNotChangeTheJournal() => changed.ShouldBeFalse();

        void ItShouldLeaveTheJournalAsItWas() => Json(_journal).ShouldBe(before);
    }

    [Test]
    public void AnotherSessionOrAnotherDayIsNotPulledIntoTheEntry()
    {
        Activity[] session = [Block("s1", 9, 30), Block("s1", 11, 60)];
        Activity sameRepoOtherSession = Block("s2", 13, 30);
        Activity nextDay = TestData.AgentBlock("s1", "portal", At(9).AddDays(1), 30);
        Activity other = TestData.AgentBlock("s3", "wiki", At(16), 30);
        Group("x", session[0], other);
        Activity[] all = [.. session, sameRepoOtherSession, nextDay, other];

        Entries.MergeSplitSessions(_journal, Build(all).Activities);
        PeriodTimesheet after = Build(all);

        ItShouldLeaveTheOtherSessionOut();
        ItShouldLeaveTheNextDayOut();

        void ItShouldLeaveTheOtherSessionOut() => Item(after, sameRepoOtherSession).EntryId.ShouldBeNull();

        void ItShouldLeaveTheNextDayOut() => Item(after, nextDay).EntryId.ShouldBeNull();
    }

    [Test]
    public void ALeftOutBlockIsNotMergedIntoTheEntry()
    {
        Activity[] session = [Block("s1", 9, 30), Block("s1", 11, 60)];
        Activity other = TestData.AgentBlock("s2", "wiki", At(16), 30);
        _journal.Overrides[session[1].Id] = new ActivityOverride { Excluded = true };
        Group("x", session[0], other);

        bool changed = Entries.MergeSplitSessions(_journal, Build(session[0], session[1], other).Activities);

        ItShouldNotChangeTheJournal();

        void ItShouldNotChangeTheJournal() => changed.ShouldBeFalse();
    }

    [Test]
    public void UngroupedAgentWorkStaysOneLinePerProjectPerDay()
    {
        PeriodTimesheet sheet = Build(Block("s1", 9, 30), Block("s1", 11, 30), Block("s2", 14, 30), TestData.AgentBlock("s3", "wiki", At(16), 30));

        List<TimesheetLine> lines = sheet.Lines.Where(line => line.Date == Tuesday).OrderBy(line => line.Description).ToList();

        ItShouldHaveALinePerProject();
        ItShouldNotChangeTheirTime();

        void ItShouldHaveALinePerProject() => lines.Count.ShouldBe(2);

        void ItShouldNotChangeTheirTime() => lines.Select(line => line.Minutes).Order().ShouldBe([30, 90]);
    }

    private static string Json(Journal journal) => System.Text.Json.JsonSerializer.Serialize(journal);

    private void Group(string entry, params Activity[] activities)
    {
        foreach (Activity activity in activities)
        {
            _journal.Overrides[activity.Id] = new ActivityOverride { Entry = entry };
        }
    }

    private static Activity Block(string sessionId, int hour, int minutes) => TestData.AgentBlock(sessionId, "portal", At(hour), minutes, title: "Build the portal");

    private static List<ActivityResult> Day(PeriodTimesheet sheet) => sheet.Activities.Where(item => item.Date == Tuesday).ToList();

    private static ActivityResult Item(PeriodTimesheet sheet, Activity activity) => sheet.Activities.Single(item => item.Activity.Id == activity.Id);

    private PeriodTimesheet Build(params Activity[] activities) =>
        new TimesheetBuilder().Build(November, _config.Normalize(), _journal.Normalize(), activities, today: new DateOnly(2026, 11, 30));

    private static DateTime At(int hour) => Tuesday.ToDateTime(new TimeOnly(hour, 0));
}
