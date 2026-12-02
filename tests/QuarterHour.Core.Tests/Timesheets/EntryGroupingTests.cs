using QuarterHour.Core.Configuration;
using QuarterHour.Core.Model;
using QuarterHour.Core.Time;
using QuarterHour.Core.Timesheets;

namespace QuarterHour.Core.Tests.Timesheets;

/// <summary>Any same-day activities grouped into one entry, and the amber warnings for groupings that look like a mistake.</summary>
public sealed class EntryGroupingTests
{
    private static readonly TimesheetPeriod November = new(2026, 11);
    private static readonly DateOnly Monday = new(2026, 11, 9);

    private readonly WorkspaceConfig _config = TestData.Workspace();
    private readonly Journal _journal = new();

    public EntryGroupingTests()
    {
        _config.Rules.Add(TestData.Direct("agent:client-360", DefaultWorkspace.ClientDevelopment));
        _config.Rules.Add(TestData.Direct("agent:portal", DefaultWorkspace.ClientDevelopment));
        _config.Rules.Add(TestData.Direct("agent:platform", DefaultWorkspace.OnlineReviewCapture));
        _config.Rules.Add(TestData.Direct("agent:wiki", DefaultWorkspace.KnowledgeSharing));
        _config.Rules.Add(TestData.Heuristic("Client meetings", "title", ConditionOperator.StartsWith, "Stand-up", DefaultWorkspace.ClientMeetings, scope: RuleScope.Calendar));
    }

    [Test]
    public void ADevelopmentBlockIsDroppedOnAReviewBlock()
    {
        Activity development = TestData.AgentBlock("s1", "client-360", At(9), 60, title: "Build the dashboard");
        Activity review = TestData.AgentBlock("s2", "platform", At(11), 30, title: "Review the pull request");
        _journal.Overrides[review.Id] = new ActivityOverride { Location = "Client" };
        PeriodTimesheet sheet = Build(development, review);

        string entry = Entries.Join(_journal, Item(sheet, development.Id), Item(sheet, review.Id), sheet.Activities);
        PeriodTimesheet after = Build(development, review);
        TimesheetLine line = after.Lines.Single();

        ItShouldMakeOneLine();
        ItShouldTakeTheTargetsCategory();
        ItShouldTakeTheTargetsLocation();
        ItShouldKeepBothMembersInTheEntry();
        ItShouldCountAllTheTimeOnTheLine();
        ItShouldKeepTheCategoryAndLocationWithTheEntry();

        void ItShouldMakeOneLine() => line.EntryId.ShouldBe(entry);

        void ItShouldTakeTheTargetsCategory() => line.CategoryId.ShouldBe(DefaultWorkspace.OnlineReviewCapture);

        void ItShouldTakeTheTargetsLocation() => line.Location.ShouldBe("Client");

        void ItShouldKeepBothMembersInTheEntry() => after.Activities.Select(item => item.EntryId).ShouldAllBe(id => id == entry);

        void ItShouldCountAllTheTimeOnTheLine() => line.Minutes.ShouldBe(90);

        void ItShouldKeepTheCategoryAndLocationWithTheEntry() => _journal.Entries[entry].ShouldSatisfyAllConditions(
            change => change.CategoryId.ShouldBe(DefaultWorkspace.OnlineReviewCapture),
            change => change.Location.ShouldBe("Client"));
    }

    [Test]
    public void TheTargetIsTheDevelopmentBlockInstead()
    {
        Activity development = TestData.AgentBlock("s1", "client-360", At(9), 60, title: "Build the dashboard");
        Activity review = TestData.AgentBlock("s2", "platform", At(11), 30, title: "Review the pull request");
        PeriodTimesheet sheet = Build(development, review);

        Entries.Join(_journal, Item(sheet, review.Id), Item(sheet, development.Id), sheet.Activities);
        TimesheetLine line = Build(development, review).Lines.Single();

        ItShouldTakeTheOtherCategory();

        void ItShouldTakeTheOtherCategory() => line.CategoryId.ShouldBe(DefaultWorkspace.ClientDevelopment);
    }

    [Test]
    public void ABlockIsDroppedOnAnEntryOfAnotherCategory()
    {
        Activity first = TestData.AgentBlock("s1", "client-360", At(9), 60, title: "Build the dashboard");
        Activity second = TestData.AgentBlock("s2", "portal", At(10), 60, title: "Fix filters");
        Activity review = TestData.AgentBlock("s3", "platform", At(13), 30, title: "Review the pull request");
        PeriodTimesheet sheet = Build(first, second, review);
        string entry = Entries.Join(_journal, Item(sheet, first.Id), Item(sheet, second.Id), sheet.Activities);
        _journal.Entries[entry].Location = "Client";
        PeriodTimesheet made = Build(first, second, review);

        Entries.Join(_journal, Item(made, review.Id), Item(made, second.Id), made.Activities);
        TimesheetLine line = Build(first, second, review).Lines.Single();

        ItShouldKeepTheEntrysCategory();
        ItShouldKeepTheEntrysLocation();
        ItShouldHoldTheNewcomer();

        void ItShouldKeepTheEntrysCategory() => line.CategoryId.ShouldBe(DefaultWorkspace.ClientDevelopment);

        void ItShouldKeepTheEntrysLocation() => line.Location.ShouldBe("Client");

        void ItShouldHoldTheNewcomer() => line.PieceIds.ShouldContain(review.Id);
    }

    [Test]
    public void ACalendarEventIsDroppedOnAnAgentBlock()
    {
        Activity standUp = TestData.Meeting("m1", "Stand-up with the team", At(9), 30);
        Activity block = TestData.AgentBlock("s1", "portal", At(10), 60, title: "Fix filters");
        PeriodTimesheet sheet = Build(standUp, block);
        TimesheetLine meetingLine = sheet.Lines.Single(line => line.PieceIds.Contains(standUp.Id));

        Entries.Join(_journal, Item(sheet, standUp.Id), Item(sheet, block.Id), sheet.Activities);
        PeriodTimesheet after = Build(standUp, block);
        TimesheetLine entry = after.Lines.Single();

        ItShouldHaveHadALineOfItsOwnBefore();
        ItShouldLeaveItsMeetingLine();
        ItShouldMoveItsTimeIntoTheEntry();
        ItShouldSayItsTitleInTheDescription();
        ItShouldTakeTheAgentBlocksCategory();

        void ItShouldHaveHadALineOfItsOwnBefore() => meetingLine.CategoryId.ShouldBe(DefaultWorkspace.ClientMeetings);

        void ItShouldLeaveItsMeetingLine() => after.Lines.Count(line => line.EntryId is null).ShouldBe(0);

        void ItShouldMoveItsTimeIntoTheEntry() => entry.Minutes.ShouldBe(90);

        void ItShouldSayItsTitleInTheDescription() => entry.Description.ShouldContain("Stand-up with the team");

        void ItShouldTakeTheAgentBlocksCategory() => entry.CategoryId.ShouldBe(DefaultWorkspace.ClientDevelopment);
    }

    [Test]
    public void AMeetingNotGroupedKeepsItsLine()
    {
        Activity standUp = TestData.Meeting("m1", "Stand-up with the team", At(9), 30);
        Activity block = TestData.AgentBlock("s1", "portal", At(10), 60, title: "Fix filters");
        Activity other = TestData.AgentBlock("s2", "client-360", At(13), 60, title: "Build the dashboard");
        PeriodTimesheet sheet = Build(standUp, block, other);
        Entries.Join(_journal, Item(sheet, block.Id), Item(sheet, other.Id), sheet.Activities);

        PeriodTimesheet after = Build(standUp, block, other);

        ItShouldStillHaveItsMeetingLine();

        void ItShouldStillHaveItsMeetingLine() => after.Lines.Single(line => line.EntryId is null).ShouldSatisfyAllConditions(
            line => line.PieceIds.ShouldBe([standUp.Id]),
            line => line.CategoryId.ShouldBe(DefaultWorkspace.ClientMeetings),
            line => line.Minutes.ShouldBe(30),
            line => line.Warnings.ShouldBeEmpty());
    }

    [Test]
    public void TwoBlocksWhoseMappingsDiffer()
    {
        TimesheetLine line = Entry(("client-360", 9, 60), ("platform", 11, 30));

        ItShouldWarnTheyMixClientsOrMappings();
        ItShouldExplainItself();
        ItShouldShowTheMarker();

        void ItShouldWarnTheyMixClientsOrMappings() => line.Warnings.Select(warning => warning.Kind).ShouldContain(EntryWarningKind.MixedClientsOrMappings);

        void ItShouldExplainItself() => line.Warnings.Single(warning => warning.Kind == EntryWarningKind.MixedClientsOrMappings).Reason
            .ShouldBe("Mixes clients or mappings: its activities map to different clients or categories");

        void ItShouldShowTheMarker() => line.ActiveWarnings.ShouldNotBeEmpty();
    }

    [Test]
    public void TwoBlocksMixCategories()
    {
        TimesheetLine line = Entry(("client-360", 9, 60), ("platform", 11, 30));

        ItShouldWarnTheyMixCategories();

        void ItShouldWarnTheyMixCategories() => line.Warnings.Single(warning => warning.Kind == EntryWarningKind.MixedCategories).Reason
            .ShouldBe("Mixes categories: some activities have a category other than the entry's");
    }

    [Test]
    public void AnEntryHasOneCategoryAndNoCalendarEvents()
    {
        TimesheetLine line = Entry(("client-360", 9, 60), ("portal", 11, 30));

        ItShouldShowNoWarning();

        void ItShouldShowNoWarning() => line.ShouldSatisfyAllConditions(
            entry => entry.Warnings.ShouldBeEmpty(),
            entry => entry.ActiveWarnings.ShouldBeEmpty());
    }

    [Test]
    public void AnEntryHoldsOneBlockOfWorkThatIsNoMixAtAll()
    {
        Activity block = TestData.AgentBlock("s1", "portal", At(9), 60, title: "Fix filters");
        Group("e1", block.Id);

        TimesheetLine line = Build(block).Lines.Single();

        ItShouldShowNoWarning();

        void ItShouldShowNoWarning() => line.Warnings.ShouldBeEmpty();
    }

    [Test]
    public void ALineThatIsNoEntryHasNoWarnings()
    {
        PeriodTimesheet sheet = Build(
            TestData.Meeting("m1", "Stand-up", At(9), 30),
            TestData.AgentBlock("s1", "platform", At(11), 60, title: "Review"),
            TestData.AgentBlock("s2", "client-360", At(13), 60, title: "Build"));

        ItShouldHaveNone();

        void ItShouldHaveNone() => sheet.Lines.ShouldAllBe(line => line.Warnings.Count == 0);
    }

    [Test]
    public void ACalendarEventIsInAnEntry()
    {
        Activity standUp = TestData.Meeting("m1", "Stand-up", At(9), 30);
        Activity block = TestData.AgentBlock("s1", "portal", At(10), 60, title: "Fix filters");
        Group("e1", standUp.Id, block.Id);

        TimesheetLine line = Build(standUp, block).Lines.Single();

        ItShouldWarnAboutTheCalendarEvent();
        ItShouldAlsoWarnAboutTheMeetingsOtherCategory();

        void ItShouldWarnAboutTheCalendarEvent() => line.Warnings.Single(warning => warning.Kind == EntryWarningKind.CalendarEvent).Reason
            .ShouldBe("Includes a calendar event, which leaves its meeting line");

        void ItShouldAlsoWarnAboutTheMeetingsOtherCategory() => line.Warnings.Select(warning => warning.Kind).ShouldBe([EntryWarningKind.MixedClientsOrMappings, EntryWarningKind.MixedCategories, EntryWarningKind.CalendarEvent]);
    }

    [Test]
    public void TheWarningIsDismissed()
    {
        Activity first = TestData.AgentBlock("s1", "client-360", At(9), 60, title: "Build the dashboard");
        Activity second = TestData.AgentBlock("s2", "platform", At(11), 30, title: "Review the pull request");
        string entry = Grouped(first, second);
        TimesheetLine before = Build(first, second).Lines.Single();

        Entries.Dismiss(_journal, entry, before.Warnings.Select(warning => warning.Kind));
        TimesheetLine after = Build(first, second).Lines.Single();

        ItShouldHideTheMarker();
        ItShouldStillKnowTheKinds();
        ItShouldStoreTheKindsAtThatMoment();

        void ItShouldHideTheMarker() => after.ActiveWarnings.ShouldBeEmpty();

        void ItShouldStillKnowTheKinds() => after.Warnings.ShouldAllBe(warning => warning.Dismissed);

        void ItShouldStoreTheKindsAtThatMoment() => _journal.Entries[entry].Dismissed.ShouldBe(["MixedClientsOrMappings", "MixedCategories"], ignoreOrder: true);
    }

    [Test]
    public void AnotherBlockOfTheSameOtherClientIsAddedAfterTheDismissal()
    {
        Activity first = TestData.AgentBlock("s1", "client-360", At(9), 60, title: "Build the dashboard");
        Activity second = TestData.AgentBlock("s2", "platform", At(11), 30, title: "Review the pull request");
        Activity third = TestData.AgentBlock("s3", "wiki", At(13), 30, title: "Write it up");
        string entry = Grouped(first, second);
        Entries.Dismiss(_journal, entry, Build(first, second).Lines.Single().Warnings.Select(warning => warning.Kind));
        PeriodTimesheet sheet = Build(first, second, third);

        Entries.Join(_journal, Item(sheet, third.Id), Item(sheet, second.Id), sheet.Activities);
        TimesheetLine line = Build(first, second, third).Lines.Single();

        ItShouldKeepItHidden();

        void ItShouldKeepItHidden() => line.ShouldSatisfyAllConditions(
            entryLine => entryLine.PieceIds.Count.ShouldBe(3),
            entryLine => entryLine.ActiveWarnings.ShouldBeEmpty());
    }

    [Test]
    public void ACalendarEventIsAddedAfterTheDismissal()
    {
        Activity first = TestData.AgentBlock("s1", "client-360", At(9), 60, title: "Build the dashboard");
        Activity second = TestData.AgentBlock("s2", "platform", At(11), 30, title: "Review the pull request");
        Activity standUp = TestData.Meeting("m1", "Stand-up", At(13), 30);
        string entry = Grouped(first, second);
        Entries.Dismiss(_journal, entry, Build(first, second).Lines.Single().Warnings.Select(warning => warning.Kind));
        PeriodTimesheet sheet = Build(first, second, standUp);

        Entries.Join(_journal, Item(sheet, standUp.Id), Item(sheet, second.Id), sheet.Activities);
        TimesheetLine line = Build(first, second, standUp).Lines.Single();

        ItShouldBringTheMarkerBack();
        ItShouldListOnlyTheCalendarReason();
        ItShouldKeepTheEarlierKindsDismissed();

        void ItShouldBringTheMarkerBack() => line.ActiveWarnings.ShouldNotBeEmpty();

        void ItShouldListOnlyTheCalendarReason() => line.ActiveWarnings.Select(warning => warning.Kind).ShouldBe([EntryWarningKind.CalendarEvent]);

        void ItShouldKeepTheEarlierKindsDismissed() => line.Warnings.Where(warning => warning.Kind != EntryWarningKind.CalendarEvent).ShouldAllBe(warning => warning.Dismissed);
    }

    [Test]
    public void AKindGoesAwayAndComesBack()
    {
        Activity first = TestData.AgentBlock("s1", "client-360", At(9), 60, title: "Build the dashboard");
        Activity second = TestData.AgentBlock("s2", "platform", At(11), 30, title: "Review the pull request");
        Activity third = TestData.AgentBlock("s3", "portal", At(13), 30, title: "Fix filters");
        string entry = Grouped(first, second, third);
        Entries.Dismiss(_journal, entry, Build(first, second, third).Lines.Single().Warnings.Select(warning => warning.Kind));
        PeriodTimesheet sheet = Build(first, second, third);

        Entries.TakeOut(_journal, Item(sheet, second.Id), sheet.Activities);
        TimesheetLine without = Build(first, second, third).Lines.Single(line => line.EntryId == entry);
        PeriodTimesheet again = Build(first, second, third);
        Entries.Join(_journal, Item(again, second.Id), Item(again, third.Id), again.Activities);
        TimesheetLine back = Build(first, second, third).Lines.Single();

        ItShouldHaveNoMixLeftWhileItWasOut();
        ItShouldNeverBringTheMarkerBackForWhatWasStored();

        void ItShouldHaveNoMixLeftWhileItWasOut() => without.Warnings.ShouldBeEmpty();

        void ItShouldNeverBringTheMarkerBackForWhatWasStored() => back.ActiveWarnings.ShouldBeEmpty();
    }

    [Test]
    public void TheWarningIsDismissedWithNothingToWarnAbout()
    {
        Activity first = TestData.AgentBlock("s1", "client-360", At(9), 60, title: "Build the dashboard");
        Activity second = TestData.AgentBlock("s2", "portal", At(11), 30, title: "Fix filters");
        string entry = Grouped(first, second);

        Entries.Dismiss(_journal, entry, []);

        ItShouldStoreNoKind();

        void ItShouldStoreNoKind() => _journal.Entries[entry].Dismissed.ShouldBeEmpty();
    }

    [Test]
    public void TheWarningIsDismissedTwice()
    {
        Activity first = TestData.AgentBlock("s1", "client-360", At(9), 60, title: "Build the dashboard");
        Activity second = TestData.AgentBlock("s2", "platform", At(11), 30, title: "Review the pull request");
        string entry = Grouped(first, second);
        List<EntryWarningKind> kinds = [.. Build(first, second).Lines.Single().Warnings.Select(warning => warning.Kind)];

        Entries.Dismiss(_journal, entry, kinds);
        Entries.Dismiss(_journal, entry, kinds);

        ItShouldStoreEachKindOnce();

        void ItShouldStoreEachKindOnce() => _journal.Entries[entry].Dismissed.Count.ShouldBe(2);
    }

    [Test]
    public void ADismissedKindIsUnknown()
    {
        Activity first = TestData.AgentBlock("s1", "client-360", At(9), 60, title: "Build the dashboard");
        Activity second = TestData.AgentBlock("s2", "platform", At(11), 30, title: "Review the pull request");
        string entry = Grouped(first, second);
        _journal.Entries[entry] = new EntryOverride { Dismissed = ["NotAKind"] };

        TimesheetLine line = Build(first, second).Lines.Single();

        ItShouldIgnoreItAndStillWarn();

        void ItShouldIgnoreItAndStillWarn() => line.ActiveWarnings.Select(warning => warning.Kind).ShouldBe([EntryWarningKind.MixedClientsOrMappings, EntryWarningKind.MixedCategories]);
    }

    [Test]
    public void ABlockFromAnotherDayIsGrouped()
    {
        Activity monday = TestData.AgentBlock("s1", "portal", At(9), 60, title: "Fix filters");
        Activity tuesday = TestData.AgentBlock("s2", "portal", At(9).AddDays(1), 60, title: "Write the docs");
        PeriodTimesheet sheet = Build(monday, tuesday);

        string? reason = Entries.WhyNotTogether(Item(sheet, monday.Id), Item(sheet, tuesday.Id));

        ItShouldBeTheOnlyRefusalLeft();

        void ItShouldBeTheOnlyRefusalLeft() => reason.ShouldBe("Entries stay within one day");
    }

    [Test]
    public void AnEntryChangesCategoryAndLocation()
    {
        Activity first = TestData.AgentBlock("s1", "client-360", At(9), 60, title: "Build the dashboard");
        Activity second = TestData.AgentBlock("s2", "platform", At(11), 30, title: "Review the pull request");
        string entry = Grouped(first, second);

        Entries.Recategorise(_journal, entry, DefaultWorkspace.ClientAnalysis, "Entelect");
        PeriodTimesheet sheet = Build(first, second);
        TimesheetLine line = sheet.Lines.Single();

        ItShouldMoveTheLine();
        ItShouldKeepEveryMember();
        ItShouldKeepTheMembersOwnCategories();

        void ItShouldMoveTheLine() => line.ShouldSatisfyAllConditions(
            entryLine => entryLine.CategoryId.ShouldBe(DefaultWorkspace.ClientAnalysis),
            entryLine => entryLine.Location.ShouldBe("Entelect"));

        void ItShouldKeepEveryMember() => sheet.Activities.ShouldAllBe(item => item.EntryId == entry);

        void ItShouldKeepTheMembersOwnCategories() => sheet.Activities.Select(item => item.CategoryId).ShouldBe(
            [DefaultWorkspace.ClientDevelopment, DefaultWorkspace.OnlineReviewCapture]);
    }

    [Test]
    public void AnEntryIsChangedToNothing()
    {
        Activity first = TestData.AgentBlock("s1", "client-360", At(9), 60, title: "Build the dashboard");
        Activity second = TestData.AgentBlock("s2", "portal", At(11), 30, title: "Fix filters");
        string entry = Grouped(first, second);
        _journal.Entries.Clear();

        Entries.Recategorise(_journal, entry, null, " ");

        ItShouldStoreNothing();

        void ItShouldStoreNothing() => _journal.Entries.ShouldBeEmpty();
    }

    [Test]
    public void AnEntrysCategoryWasDeleted()
    {
        Activity first = TestData.AgentBlock("s1", "client-360", At(9), 60, title: "Build the dashboard");
        Activity second = TestData.AgentBlock("s2", "portal", At(11), 30, title: "Fix filters");
        string entry = Grouped(first, second);
        _journal.Entries[entry] = new EntryOverride { CategoryId = "a-deleted-category" };

        TimesheetLine line = Build(first, second).Lines.Single();

        ItShouldFallBackToTheMembersCategory();

        void ItShouldFallBackToTheMembersCategory() => line.CategoryId.ShouldBe(DefaultWorkspace.ClientDevelopment);
    }

    [Test]
    public void AnEntryIsDescribedAfterItWasGiven_ACategoryAndDismissed()
    {
        Activity first = TestData.AgentBlock("s1", "client-360", At(9), 60, title: "Build the dashboard");
        Activity second = TestData.AgentBlock("s2", "platform", At(11), 30, title: "Review the pull request");
        string entry = Grouped(first, second);
        Entries.Dismiss(_journal, entry, [EntryWarningKind.MixedCategories]);

        Entries.Describe(_journal, entry, [], "In my words");
        Entries.Describe(_journal, entry, [], null);

        ItShouldKeepTheCategoryLocationAndDismissal();

        void ItShouldKeepTheCategoryLocationAndDismissal() => _journal.Entries[entry].ShouldSatisfyAllConditions(
            change => change.CategoryId.ShouldBe(DefaultWorkspace.ClientDevelopment),
            change => change.Dismissed.ShouldBe(["MixedCategories"]));
    }

    [Test]
    public void AnEntryIsBrokenUp()
    {
        Activity first = TestData.AgentBlock("s1", "client-360", At(9), 60, title: "Build the dashboard");
        Activity second = TestData.AgentBlock("s2", "platform", At(11), 30, title: "Review the pull request");
        string entry = Grouped(first, second);
        Entries.Dismiss(_journal, entry, [EntryWarningKind.MixedCategories]);
        PeriodTimesheet sheet = Build(first, second);

        Entries.BreakUp(_journal, entry, sheet.Activities);
        PeriodTimesheet after = Build(first, second);

        ItShouldForgetItsCategoryLocationAndDismissals();
        ItShouldPutTheWorkBackOnItsUsualLines();

        void ItShouldForgetItsCategoryLocationAndDismissals() => _journal.Entries.ShouldBeEmpty();

        void ItShouldPutTheWorkBackOnItsUsualLines() => after.Lines.ShouldSatisfyAllConditions(
            lines => lines.ShouldAllBe(line => line.EntryId == null && line.Warnings.Count == 0),
            lines => lines.Select(line => line.CategoryId).ShouldBe([DefaultWorkspace.ClientDevelopment, DefaultWorkspace.OnlineReviewCapture], ignoreOrder: true));
    }

    [Test]
    public void AnUnmappedBlockIsTheTarget()
    {
        Activity notes = TestData.AgentBlock("s1", "notes", At(9), 60, title: "Sort the notes");
        Activity block = TestData.AgentBlock("s2", "portal", At(11), 60, title: "Fix filters");
        PeriodTimesheet sheet = Build(notes, block);

        Entries.Join(_journal, Item(sheet, block.Id), Item(sheet, notes.Id), sheet.Activities);
        TimesheetLine line = Build(notes, block).Lines.Single();

        ItShouldTakeTheMappedMembersCategoryWhileTheTargetHasNone();
        ItShouldKeepBothMembers();

        void ItShouldTakeTheMappedMembersCategoryWhileTheTargetHasNone() => line.CategoryId.ShouldBe(DefaultWorkspace.ClientDevelopment);

        void ItShouldKeepBothMembers() => line.PieceIds.Count.ShouldBe(2);
    }

    [Test]
    public void ADroppedBlockIsAlreadyInTheEntry()
    {
        Activity first = TestData.AgentBlock("s1", "client-360", At(9), 60, title: "Build the dashboard");
        Activity second = TestData.AgentBlock("s2", "platform", At(11), 30, title: "Review the pull request");
        string entry = Grouped(first, second);
        string before = Json(_journal);
        PeriodTimesheet sheet = Build(first, second);

        string again = Entries.Join(_journal, Item(sheet, first.Id), Item(sheet, second.Id), sheet.Activities);

        ItShouldChangeNothing();

        void ItShouldChangeNothing() => (again, Json(_journal)).ShouldBe((entry, before));
    }

    [Test]
    public void TopUpStillLandsOnTheTopUpCategoryAfterGrouping()
    {
        _config.Targets.TopUpCategoryId = DefaultWorkspace.ClientDevelopment;
        Activity first = TestData.AgentBlock("s1", "client-360", At(9), 60, title: "Build the dashboard");
        Activity standUp = TestData.Meeting("m1", "Stand-up", At(11), 30);
        PeriodTimesheet sheet = Build(first, standUp);
        Entries.Join(_journal, Item(sheet, standUp.Id), Item(sheet, first.Id), sheet.Activities);

        PeriodTimesheet after = Build(first, standUp);

        ItShouldTopTheDayUpOnTheEntryLine();
        ItShouldCountTheDayInFull();

        void ItShouldTopTheDayUpOnTheEntryLine() => after.Lines.Where(line => line.Date == Monday).ShouldHaveSingleItem().TopUpMinutes.ShouldBeGreaterThan(0);

        void ItShouldCountTheDayInFull() => after.Days.Single(day => day.Date == Monday).TotalMinutes.ShouldBe(after.Days.Single(day => day.Date == Monday).ExpectedMinutes);
    }

    private static string Json(Journal journal) => System.Text.Json.JsonSerializer.Serialize(journal);

    /// <summary>Groups blocks (project, start hour, minutes) into one entry the way a drop does, the first being the target, and builds the day.</summary>
    private TimesheetLine Entry(params (string Project, int Hour, int Minutes)[] blocks)
    {
        Activity[] activities = blocks
            .Select((block, index) => TestData.AgentBlock($"s{index}", block.Project, At(block.Hour), block.Minutes, title: $"Work on {block.Project}"))
            .ToArray();
        PeriodTimesheet sheet = Build(activities);
        Entries.Join(_journal, Item(sheet, activities[1].Id), Item(sheet, activities[0].Id), sheet.Activities);
        return Build(activities).Lines.Single();
    }

    private string Grouped(params Activity[] activities)
    {
        PeriodTimesheet sheet = Build(activities);
        string entry = Entries.Join(_journal, Item(sheet, activities[1].Id), Item(sheet, activities[0].Id), sheet.Activities);
        PeriodTimesheet made = Build(activities);
        foreach (Activity activity in activities.Skip(2))
        {
            entry = Entries.Join(_journal, Item(made, activity.Id), Item(made, activities[0].Id), made.Activities);
        }

        return entry;
    }

    private void Group(string entry, params string[] pieceIds)
    {
        foreach (string pieceId in pieceIds)
        {
            _journal.Overrides[pieceId] = new ActivityOverride { Entry = entry };
        }
    }

    private static ActivityResult Item(PeriodTimesheet sheet, string pieceId) => sheet.Activities.Single(item => item.PieceId == pieceId);

    private PeriodTimesheet Build(params Activity[] activities) =>
        new TimesheetBuilder().Build(November, _config.Normalize(), _journal.Normalize(), activities, today: new DateOnly(2026, 11, 30));

    private static DateTime At(int hour) => Monday.ToDateTime(new TimeOnly(hour, 0));
}
