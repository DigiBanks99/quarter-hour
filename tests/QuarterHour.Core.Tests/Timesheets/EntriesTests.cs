using QuarterHour.Core.Configuration;
using QuarterHour.Core.Model;
using QuarterHour.Core.Time;
using QuarterHour.Core.Timesheets;

namespace QuarterHour.Core.Tests.Timesheets;

/// <summary>Agent blocks and manual entries of a day grouped into entries of their own.</summary>
public sealed class EntriesTests
{
    private static readonly TimesheetPeriod November = new(2026, 11);
    private static readonly DateOnly Monday = new(2026, 11, 9);

    private readonly WorkspaceConfig _config = TestData.Workspace();
    private readonly Journal _journal = new();

    public EntriesTests()
    {
        _config.Rules.Add(TestData.Direct("agent:portal", DefaultWorkspace.ClientDevelopment));
        _config.Rules.Add(TestData.Direct("agent:proposals", DefaultWorkspace.ClientDevelopment));
        _config.Rules.Add(TestData.Direct("agent:intranet", DefaultWorkspace.ClientAnalysis));
        _config.Rules.Add(TestData.Heuristic("Client meetings", "title", ConditionOperator.StartsWith, "Stand-up", DefaultWorkspace.ClientMeetings, scope: RuleScope.Calendar));
    }

    [Test]
    public void TwoProjectsAndAManualEntryAreGroupedIntoOneEntry()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity prompts = TestData.AgentBlock("s2", "proposals", At(11), 25, title: "Tune the prompts");
        Activity other = TestData.AgentBlock("s3", "portal", At(14), 60, title: "Fix filters");
        string review = Manual("w1", At(13), 20, DefaultWorkspace.ClientDevelopment, "Review the design");
        Group("e1", search.Id, prompts.Id, review);

        PeriodTimesheet sheet = Build(search, prompts, other);
        TimesheetLine entry = sheet.Lines.Single(line => line.EntryId == "e1");

        ItShouldLogTheEntryAsOneLine();
        ItShouldRoundItsTimeOnce();
        ItShouldSayEachActivityOnce();
        ItShouldLeaveTheRestOnTheirUsualLine();
        ItShouldTellEachActivityItsEntry();

        void ItShouldLogTheEntryAsOneLine() => entry.PieceIds.ShouldBe([search.Id, prompts.Id, review], ignoreOrder: true);

        void ItShouldRoundItsTimeOnce() => entry.Minutes.ShouldBe(90);

        void ItShouldSayEachActivityOnce() => entry.Description.ShouldBe("portal: Wire up search\nproposals: Tune the prompts\nReview the design");

        void ItShouldLeaveTheRestOnTheirUsualLine() =>
            sheet.Lines.Where(line => line.EntryId is null).Select(line => line.Description).ShouldBe(["portal: Fix filters"]);

        void ItShouldTellEachActivityItsEntry() =>
            sheet.Activities.Where(item => item.EntryId == "e1").Select(item => item.PieceId).ShouldBe([search.Id, review, prompts.Id], ignoreOrder: true);
    }

    [Test]
    public void ALegacyEntrysWorkWasDoneAtHomeAndAtTheClient()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 60, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 60, title: "Fix filters");
        Activity docs = TestData.AgentBlock("s3", "portal", At(13), 60, title: "Write the docs");
        Group("e1", search.Id, filters.Id, docs.Id);
        _journal.Overrides[filters.Id].Location = "Client";
        _journal.Overrides[docs.Id].Location = "Entelect";

        TimesheetLine entry = Build(search, filters, docs).Lines.Single();

        ItShouldBeLoggedWhereTheEntryOrderSays();

        void ItShouldBeLoggedWhereTheEntryOrderSays() => entry.Location.ShouldBe("Entelect");
    }

    [Test]
    public void AnActivityInAnEntryWasMovedToOther()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 60, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 60, title: "Fix filters");
        Activity docs = TestData.AgentBlock("s3", "portal", At(13), 60, title: "Write the docs");
        Group("e1", search.Id, filters.Id, docs.Id);
        _journal.Overrides[docs.Id].Location = "Other";

        PeriodTimesheet sheet = Build(search, filters, docs);

        ItShouldStayInTheEntry();
        ItShouldNotSplitItOffAsALineOfItsOwn();

        void ItShouldStayInTheEntry() => sheet.Lines.Single().ShouldSatisfyAllConditions(
            line => line.EntryId.ShouldBe("e1"),
            line => line.PieceIds.ShouldBe([search.Id, filters.Id, docs.Id], ignoreOrder: true));

        void ItShouldNotSplitItOffAsALineOfItsOwn() => sheet.Lines.Count(line => line.EntryId is null).ShouldBe(0);
    }

    [Test]
    public void AnEntryHoldsWorkOfSeveralCategories()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 60, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 60, title: "Fix filters");
        Activity themes = TestData.AgentBlock("s3", "intranet", At(13), 30, title: "Add themes");
        Group("e1", search.Id, filters.Id, themes.Id);

        PeriodTimesheet sheet = Build(search, filters, themes);
        TimesheetLine entry = sheet.Lines.Single();

        ItShouldKeepEveryMemberInTheEntry();
        ItShouldLogItAsOneLineWithAllTheTime();
        ItShouldFallBackToTheCategoryWithTheMostTimeForALegacyEntry();

        void ItShouldKeepEveryMemberInTheEntry() => sheet.Activities.Select(item => item.EntryId).ShouldAllBe(id => id == "e1");

        void ItShouldLogItAsOneLineWithAllTheTime() => entry.Minutes.ShouldBe(150);

        void ItShouldFallBackToTheCategoryWithTheMostTimeForALegacyEntry() => entry.CategoryId.ShouldBe(DefaultWorkspace.ClientDevelopment);
    }

    [Test]
    public void AnEntryHoldsUnmappedWork()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 60, title: "Wire up search");
        Activity notes = TestData.AgentBlock("s2", "notes", At(11), 60, title: "Sort the notes");
        Group("e1", search.Id, notes.Id);

        PeriodTimesheet sheet = Build(search, notes);

        ItShouldKeepTheUnmappedWorkInTheEntry();

        void ItShouldKeepTheUnmappedWorkInTheEntry() => sheet.Activities.Single(item => item.PieceId == notes.Id).EntryId.ShouldBe("e1");
    }

    [Test]
    public void SomeTitlesAreUnticked()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 20, title: "Fix filters");
        string review = Manual("w1", At(13), 30, DefaultWorkspace.ClientDevelopment, "Review the design");
        Group("e1", search.Id, filters.Id, review);
        _journal.Entries["e1"] = new EntryOverride { Unticked = ["portal: Fix filters"] };

        TimesheetLine entry = Build(search, filters).Lines.Single();

        ItShouldLeaveThemOutOfTheDescription();
        ItShouldStillCountTheirTime();

        void ItShouldLeaveThemOutOfTheDescription() => entry.Description.ShouldBe("portal: Wire up search\nReview the design");

        void ItShouldStillCountTheirTime() => entry.Minutes.ShouldBe(90);
    }

    [Test]
    public void EveryTitleIsUnticked()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 20, title: "Fix filters");
        Group("e1", search.Id, filters.Id);
        _journal.Entries["e1"] = new EntryOverride { Unticked = ["portal: Wire up search", "PORTAL: fix filters"] };

        TimesheetLine entry = Build(search, filters).Lines.Single();

        ItShouldStillSaySomething();

        void ItShouldStillSaySomething() => entry.Description.ShouldBe("portal: Wire up search; Fix filters");
    }

    [Test]
    public void AnEntryIsDescribedInMyOwnWords()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 20, title: "Fix filters");
        Group("e1", search.Id, filters.Id);
        _journal.Entries["e1"] = new EntryOverride { Description = "  Search for the portal  " };

        TimesheetLine entry = Build(search, filters).Lines.Single();

        ItShouldUseWhatIWrote();

        void ItShouldUseWhatIWrote() => entry.Description.ShouldBe("Search for the portal");
    }

    [Test]
    public void AnEntrysTitlesOutgrowTheDescriptionLimit()
    {
        Activity[] blocks = Enumerable.Range(0, 12)
            .Select(index => TestData.AgentBlock($"s{index}", "portal", At(8).AddMinutes(index * 30), 20, title: $"Session {index:00} " + new string('x', 40)))
            .ToArray();
        Group("e1", [.. blocks.Select(block => block.Id)]);

        PeriodTimesheet sheet = Build(blocks);

        ItShouldStayOneLine();
        ItShouldShortenTheDescriptionToFit();

        void ItShouldStayOneLine() => sheet.Lines.Count.ShouldBe(1);

        void ItShouldShortenTheDescriptionToFit() => sheet.Lines[0].Description.ShouldSatisfyAllConditions(
            description => description.Length.ShouldBe(TimesheetLine.MaxDescriptionLength),
            description => description.ShouldEndWith("…"));
    }

    [Test]
    public void AnEntrysLineWasEditedBeforeEntriesHadTheirOwnLines()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 20, title: "Fix filters");
        Group("e1", search.Id, filters.Id);
        _journal.Lines[$"line:2026-11-09:agent:{DefaultWorkspace.ClientDevelopment}:Home:entry:e1"] = new LineOverride { Ticket = "UY-42" };

        TimesheetLine entry = Build(search, filters).Lines.Single();

        ItShouldKeepTheEdit();

        void ItShouldKeepTheEdit() => entry.Ticket.ShouldBe("UY-42");
    }

    [Test]
    public void AMeetingIsDroppedOnAgentWork()
    {
        PeriodTimesheet sheet = Build(
            TestData.Meeting("m1", "Stand-up", At(9), 30),
            TestData.AgentBlock("s1", "portal", At(10), 60, title: "Wire up search"));
        ActivityResult meeting = sheet.Activities[0];
        ActivityResult block = sheet.Activities[1];

        ItShouldAllowIt();

        void ItShouldAllowIt() => Entries.WhyNotTogether(block, meeting).ShouldBeNull();
    }

    [Test]
    public void WorkOfAnotherCategoryIsDroppedOnAgentWork()
    {
        PeriodTimesheet sheet = Build(
            TestData.AgentBlock("s1", "portal", At(9), 60, title: "Wire up search"),
            TestData.AgentBlock("s2", "intranet", At(11), 60, title: "Add themes"));

        ItShouldAllowIt();

        void ItShouldAllowIt() => Entries.WhyNotTogether(sheet.Activities[0], sheet.Activities[1]).ShouldBeNull();
    }

    [Test]
    public void WorkOfAnotherDayIsDroppedOnAgentWork()
    {
        PeriodTimesheet sheet = Build(
            TestData.AgentBlock("s1", "portal", At(9), 60, title: "Wire up search"),
            TestData.AgentBlock("s2", "portal", At(9).AddDays(1), 60, title: "Fix filters"));

        string? reason = Entries.WhyNotTogether(sheet.Activities[0], sheet.Activities[1]);

        ItShouldRefuse();

        void ItShouldRefuse() => reason.ShouldBe("Entries stay within one day");
    }

    [Test]
    public void AnActivityIsDroppedOnItself()
    {
        PeriodTimesheet sheet = Build(TestData.AgentBlock("s1", "portal", At(9), 60, title: "Wire up search"));

        string? reason = Entries.WhyNotTogether(sheet.Activities[0], sheet.Activities[0]);

        ItShouldRefuse();

        void ItShouldRefuse() => reason.ShouldBe("It's the same activity");
    }

    [Test]
    public void WorkThatIsLeftOutIsDroppedOnAgentWork()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 60, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 60, title: "Fix filters");
        _journal.Overrides[filters.Id] = new ActivityOverride { Excluded = true };
        PeriodTimesheet sheet = Build(search, filters);

        string? reason = Entries.WhyNotTogether(Item(sheet, search.Id), Item(sheet, filters.Id));

        ItShouldRefuse();

        void ItShouldRefuse() => reason.ShouldBe("It's left out");
    }

    [Test]
    public void TwoBlocksOfTheSameCategoryMeet()
    {
        PeriodTimesheet sheet = Build(
            TestData.AgentBlock("s1", "portal", At(9), 60, title: "Wire up search"),
            TestData.AgentBlock("s2", "proposals", At(11), 60, title: "Tune the prompts"));

        string? reason = Entries.WhyNotTogether(sheet.Activities[0], sheet.Activities[1]);

        ItShouldAllowThem();

        void ItShouldAllowThem() => reason.ShouldBeNull();
    }

    [Test]
    public void ABlockIsDroppedOnAnother()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity prompts = TestData.AgentBlock("s2", "proposals", At(11), 20, title: "Tune the prompts");
        PeriodTimesheet sheet = Build(search, prompts);

        string entry = Entries.Join(_journal, Item(sheet, prompts.Id), Item(sheet, search.Id), sheet.Activities);
        PeriodTimesheet after = Build(search, prompts);

        ItShouldMakeAnEntryOfBoth();

        void ItShouldMakeAnEntryOfBoth() => after.Lines.Single().ShouldSatisfyAllConditions(
            line => line.EntryId.ShouldBe(entry),
            line => line.PieceIds.ShouldBe([search.Id, prompts.Id], ignoreOrder: true));
    }

    [Test]
    public void AManualEntryIsDroppedOnAnEntry()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity prompts = TestData.AgentBlock("s2", "proposals", At(11), 20, title: "Tune the prompts");
        string review = Manual("w1", At(13), 30, DefaultWorkspace.ClientDevelopment, "Review the design");
        Group("e1", search.Id, prompts.Id);
        PeriodTimesheet sheet = Build(search, prompts);

        Entries.Join(_journal, Item(sheet, review), Item(sheet, search.Id), sheet.Activities);
        PeriodTimesheet after = Build(search, prompts);

        ItShouldJoinThatEntry();

        void ItShouldJoinThatEntry() => after.Lines.Single().ShouldSatisfyAllConditions(
            line => line.EntryId.ShouldBe("e1"),
            line => line.PieceIds.Count.ShouldBe(3));
    }

    [Test]
    public void ABlockIsMovedFromOneEntryToAnother()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(10), 40, title: "Fix filters");
        Activity docs = TestData.AgentBlock("s3", "portal", At(11), 40, title: "Write the docs");
        Activity prompts = TestData.AgentBlock("s4", "proposals", At(13), 20, title: "Tune the prompts");
        Activity tests = TestData.AgentBlock("s5", "proposals", At(14), 20, title: "Add tests");
        Group("e1", search.Id, filters.Id, docs.Id);
        Group("e2", prompts.Id, tests.Id);
        PeriodTimesheet sheet = Build(search, filters, docs, prompts, tests);

        Entries.Join(_journal, Item(sheet, docs.Id), Item(sheet, prompts.Id), sheet.Activities);
        PeriodTimesheet after = Build(search, filters, docs, prompts, tests);

        ItShouldLeaveItsOldEntry();
        ItShouldJoinTheNewOne();

        void ItShouldLeaveItsOldEntry() => after.Lines.Single(line => line.EntryId == "e1").PieceIds.ShouldBe([search.Id, filters.Id], ignoreOrder: true);

        void ItShouldJoinTheNewOne() => after.Lines.Single(line => line.EntryId == "e2").PieceIds.ShouldBe([docs.Id, prompts.Id, tests.Id], ignoreOrder: true);
    }

    [Test]
    public void TheSecondLastActivityIsTakenOutOfAnEntry()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 20, title: "Fix filters");
        Group("e1", search.Id, filters.Id);
        _journal.Entries["e1"] = new EntryOverride { Description = "Search" };
        PeriodTimesheet sheet = Build(search, filters);
        _journal.Lines[sheet.Lines.Single().Id] = new LineOverride { Ticket = "UY-42" };

        Entries.TakeOut(_journal, Item(sheet, filters.Id), sheet.Activities);

        ItShouldBreakTheEntryUp();
        ItShouldForgetHowTheEntryWasDescribed();

        void ItShouldBreakTheEntryUp() => _journal.Overrides.ShouldBeEmpty();

        void ItShouldForgetHowTheEntryWasDescribed() => _journal.ShouldSatisfyAllConditions(
            journal => journal.Entries.ShouldBeEmpty(),
            journal => journal.Lines.ShouldBeEmpty());
    }

    [Test]
    public void AnActivityIsTakenOutOfABiggerEntry()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 20, title: "Fix filters");
        Activity docs = TestData.AgentBlock("s3", "portal", At(13), 20, title: "Write the docs");
        Group("e1", search.Id, filters.Id, docs.Id);
        _journal.Overrides[docs.Id].Location = "Client";
        PeriodTimesheet sheet = Build(search, filters, docs);

        Entries.TakeOut(_journal, Item(sheet, docs.Id), sheet.Activities);

        ItShouldKeepTheEntry();
        ItShouldKeepTheActivitysOtherChanges();

        void ItShouldKeepTheEntry() => _journal.Overrides.Where(pair => pair.Value.Entry == "e1").Select(pair => pair.Key).ShouldBe([search.Id, filters.Id], ignoreOrder: true);

        void ItShouldKeepTheActivitysOtherChanges() => _journal.Overrides[docs.Id].Location.ShouldBe("Client");
    }

    [Test]
    public void ABlocksCommitsAreTickedOneByOne()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 60, title: "Search session") with
        {
            Commits = [Commit("a1", "feat(search): add the search box"), Commit("a2", "chore: bump the version"), Commit("a3", "fix(search): trim the query")],
        };
        string review = Manual("w1", At(11), 30, DefaultWorkspace.ClientDevelopment, "Review the design");
        Group("e1", search.Id, review);
        _journal.Entries["e1"] = new EntryOverride { Unticked = ["portal: Bump the version"] };

        PeriodTimesheet sheet = Build(search);
        IReadOnlyList<EntryTitle> titles = TimesheetBuilder.EntryTitles(sheet.Activities.Where(item => item.EntryId == "e1"));

        ItShouldListEachMessage();
        ItShouldLeaveTheUntickedOneOut();
        ItShouldStillCountTheBlocksTime();

        void ItShouldListEachMessage() => titles.Select(title => title.Key).ShouldBe(
            ["portal: Add the search box", "portal: Bump the version", "portal: Trim the query", "Review the design"]);

        void ItShouldLeaveTheUntickedOneOut() => sheet.Lines.Single().Description.ShouldBe("portal: Add the search box; Trim the query\nReview the design");

        void ItShouldStillCountTheBlocksTime() => sheet.Lines.Single().Minutes.ShouldBe(90);
    }

    [Test]
    public void ASessionWithUntickedCommitsIsGroupedIntoAnEntry()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 60, title: "Search session") with
        {
            Commits = [Commit("a1", "feat(search): add the search box"), Commit("a2", "chore: bump the version")],
        };
        string review = Manual("w1", At(11), 30, DefaultWorkspace.ClientDevelopment, "Review the design");
        Group("e1", search.Id, review);
        _journal.Overrides[search.Id].Unticked = ["Bump the version"];

        PeriodTimesheet sheet = Build(search);
        IReadOnlyList<EntryTitle> titles = TimesheetBuilder.EntryTitles(sheet.Activities.Where(item => item.EntryId == "e1"));

        ItShouldOfferEveryCommitToTick();
        ItShouldSayWhatTheEntryTicks();

        void ItShouldOfferEveryCommitToTick() => titles.Select(title => title.Key).ShouldBe(
            ["portal: Add the search box", "portal: Bump the version", "Review the design"]);

        void ItShouldSayWhatTheEntryTicks() => sheet.Lines.Single().Description.ShouldBe("portal: Add the search box; Bump the version\nReview the design");
    }

    [Test]
    public void TheEntryEditorPreviewsTheTickedTitles()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity prompts = TestData.AgentBlock("s2", "proposals", At(11), 20, title: "Tune the prompts");
        Activity filters = TestData.AgentBlock("s3", "portal", At(13), 20, title: "Fix filters");
        string review = Manual("w1", At(14), 30, DefaultWorkspace.ClientDevelopment, "Review the design");
        Group("e1", search.Id, prompts.Id, filters.Id, review);
        _journal.Entries["e1"] = new EntryOverride { Unticked = ["proposals: Tune the prompts"] };
        PeriodTimesheet sheet = Build(search, prompts, filters);

        string preview = TimesheetBuilder.DescribeEntry(sheet.Activities.Where(item => item.EntryId == "e1").Reverse(), ["Proposals: tune the prompts"]);

        ItShouldSayWhatTheLineSays();

        void ItShouldSayWhatTheLineSays() => preview.ShouldSatisfyAllConditions(
            text => text.ShouldBe(sheet.Lines.Single().Description),
            text => text.ShouldBe("portal: Wire up search; Fix filters\nReview the design"));
    }

    [Test]
    public void AnEntryIsDescribedAfterItsLineWasEdited()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 20, title: "Fix filters");
        Group("e1", search.Id, filters.Id);
        string lineId = Build(search, filters).Lines.Single().Id;
        _journal.Lines[lineId] = new LineOverride { Description = "Old words", Ticket = "UY-42" };

        Entries.Describe(_journal, "e1", ["portal: Fix filters"], "  Search for the portal ");
        TimesheetLine entry = Build(search, filters).Lines.Single();

        ItShouldSayWhatWasWrittenInTheEditor();
        ItShouldKeepTheLinesOtherChanges();
        ItShouldRememberTheTicks();

        void ItShouldSayWhatWasWrittenInTheEditor() => entry.Description.ShouldBe("Search for the portal");

        void ItShouldKeepTheLinesOtherChanges() => entry.Ticket.ShouldBe("UY-42");

        void ItShouldRememberTheTicks() => _journal.Entries["e1"].Unticked.ShouldBe(["portal: Fix filters"]);
    }

    [Test]
    public void AnEntrysOwnDescriptionIsCleared()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 20, title: "Fix filters");
        Group("e1", search.Id, filters.Id);
        _journal.Entries["e1"] = new EntryOverride { Description = "Search for the portal" };

        Entries.Describe(_journal, "e1", [], "   ");
        TimesheetLine entry = Build(search, filters).Lines.Single();

        ItShouldGoBackToTheTickedTitles();
        ItShouldForgetTheEntrysDescription();

        void ItShouldGoBackToTheTickedTitles() => entry.Description.ShouldBe("portal: Wire up search; Fix filters");

        void ItShouldForgetTheEntrysDescription() => _journal.Entries.ShouldBeEmpty();
    }

    [Test]
    public void AnActivityInAnEntryWithACategoryOverrideIsReset()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 20, title: "Fix filters");
        Group("e1", search.Id, filters.Id);
        _journal.Overrides[search.Id] = new ActivityOverride { Entry = "e1", CategoryId = DefaultWorkspace.ClientDevelopment, Description = "Mine", Minutes = 30 };
        PeriodTimesheet sheet = Build(search, filters);

        Entries.ResetActivity(_journal, Item(sheet, search.Id));
        PeriodTimesheet after = Build(search, filters);

        ItShouldKeepNoOtherOverride();
        ItShouldStayInTheEntry();

        void ItShouldKeepNoOtherOverride() => _journal.Overrides[search.Id].ShouldSatisfyAllConditions(
            change => change.CategoryId.ShouldBeNull(),
            change => change.Description.ShouldBeNull(),
            change => change.Minutes.ShouldBeNull());

        void ItShouldStayInTheEntry() => after.Lines.Single().ShouldSatisfyAllConditions(
            line => line.EntryId.ShouldBe("e1"),
            line => line.PieceIds.ShouldBe([search.Id, filters.Id], ignoreOrder: true));
    }

    [Test]
    public void AnActivityOutsideAnEntryIsReset()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        _journal.Overrides[search.Id] = new ActivityOverride { Description = "Mine" };
        PeriodTimesheet sheet = Build(search);

        Entries.ResetActivity(_journal, Item(sheet, search.Id));

        ItShouldRemoveTheOverride();

        void ItShouldRemoveTheOverride() => _journal.Overrides.ShouldBeEmpty();
    }

    [Test]
    public void AnEntrysDescriptionIsOverriddenWithATitleUnticked()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(10), 20, title: "Fix filters");
        Activity docs = TestData.AgentBlock("s3", "portal", At(11), 30, title: "Write the docs");
        Group("e1", search.Id, filters.Id, docs.Id);

        Entries.Describe(_journal, "e1", ["portal: Fix filters"], "Search and docs for the portal");
        TimesheetLine entry = Build(search, filters, docs).Lines.Single();

        ItShouldSayExactlyTheOverride();
        ItShouldStillCountTheUntickedTime();

        void ItShouldSayExactlyTheOverride() => entry.Description.ShouldBe("Search and docs for the portal");

        void ItShouldStillCountTheUntickedTime() => entry.Minutes.ShouldBe(90);
    }

    [Test]
    public void AnEntryIsSavedWithoutChangingItsText()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 20, title: "Fix filters");
        Group("e1", search.Id, filters.Id);

        Entries.Describe(_journal, "e1", [], null);

        ItShouldStoreNoOverride();

        void ItShouldStoreNoOverride() => _journal.Entries.ShouldBeEmpty();
    }

    private static Commit Commit(string sha, string subject) =>
        new() { Sha = sha, Subject = subject, AuthoredAt = new DateTimeOffset(At(9), TimeSpan.Zero), ProjectKey = "portal" };

    private static ActivityResult Item(PeriodTimesheet sheet, string pieceId) => sheet.Activities.Single(item => item.PieceId == pieceId);

    private void Group(string entry, params string[] pieceIds)
    {
        foreach (string pieceId in pieceIds)
        {
            _journal.Overrides[pieceId] = new ActivityOverride { Entry = entry };
        }
    }

    private string Manual(string id, DateTime start, int minutes, string categoryId, string description)
    {
        _journal.ManualEntries.Add(new ManualEntry
        {
            Id = id,
            Date = DateOnly.FromDateTime(start),
            Start = TimeOnly.FromDateTime(start),
            Minutes = minutes,
            CategoryId = categoryId,
            Description = description,
        });
        return $"manual:{id}";
    }

    private PeriodTimesheet Build(params Activity[] activities) =>
        new TimesheetBuilder().Build(November, _config.Normalize(), _journal.Normalize(), activities, today: new DateOnly(2026, 11, 30));

    private static DateTime At(int hour) => Monday.ToDateTime(new TimeOnly(hour, 0));
}
