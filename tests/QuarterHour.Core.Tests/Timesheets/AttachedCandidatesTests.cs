using QuarterHour.Core.Configuration;
using QuarterHour.Core.Model;
using QuarterHour.Core.Time;
using QuarterHour.Core.Timesheets;

namespace QuarterHour.Core.Tests.Timesheets;

/// <summary>What the timesheet says when commits and pull requests are attached to an entry or a manual entry, and what it must not say.</summary>
public sealed class AttachedCandidatesTests
{
    private static readonly TimeSpan IdleGap = TimeSpan.FromMinutes(15);
    private static readonly TimesheetPeriod November = new(2026, 11);
    private static readonly DateOnly Monday = new(2026, 11, 9);

    private readonly WorkspaceConfig _config = TestData.Workspace();
    private readonly Journal _journal = new();

    public AttachedCandidatesTests()
    {
        _config.Rules.Add(TestData.Direct("agent:portal", DefaultWorkspace.ClientDevelopment));
        _config.Rules.Add(TestData.Direct("agent:proposals", DefaultWorkspace.ClientDevelopment));
    }

    [Test]
    public void ACommitIsAttachedToAnEntry()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 20, title: "Fix filters");
        Group("e1", search, filters);
        PeriodTimesheet without = Build([search, filters]);
        Attach("commit:a1", new CandidateOverride { EntryId = "e1" });

        PeriodTimesheet sheet = Build([search, filters], Commit("a1", "portal", 20, "feat: add export"));

        ItShouldAddItsSubjectToTheEntrysDescription();
        ItShouldLeaveTheEntrysTimeAlone();
        ItShouldKeepTheEntryAsOneLine();

        void ItShouldAddItsSubjectToTheEntrysDescription() => sheet.Lines.Single(line => line.EntryId == "e1").Description.ShouldBe("portal: Wire up search; Fix filters; Add export");

        void ItShouldLeaveTheEntrysTimeAlone() => sheet.Lines.Single(line => line.EntryId == "e1").ShouldSatisfyAllConditions(
            line => line.Minutes.ShouldBe(without.Lines.Single(other => other.EntryId == "e1").Minutes),
            line => line.Raw.ShouldBe(without.Lines.Single(other => other.EntryId == "e1").Raw));

        void ItShouldKeepTheEntryAsOneLine() => sheet.Lines.Count.ShouldBe(without.Lines.Count);
    }

    [Test]
    public void ACommitIsAttachedToAnEntryOfAnotherProject()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity prompts = TestData.AgentBlock("s2", "portal", At(11), 20, title: "Tune the prompts");
        Group("e1", search, prompts);
        Attach("commit:a1", new CandidateOverride { EntryId = "e1" });

        PeriodTimesheet sheet = Build([search, prompts], Commit("a1", "client-360", 20, "fix: read the budget"));

        ItShouldSayItUnderItsOwnProject();

        void ItShouldSayItUnderItsOwnProject() => sheet.Lines.Single(line => line.EntryId == "e1").Description.ShouldBe("portal: Wire up search; Tune the prompts\nclient-360: Read the budget");
    }

    [Test]
    public void APullRequestIsAttachedToAnEntry()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 20, title: "Fix filters");
        Group("e1", search, filters);
        Attach("pr:482", new CandidateOverride { EntryId = "e1" });

        PeriodTimesheet sheet = Build([search, filters], pullRequests: [new PullRequest { Id = 482, Title = "Add SSO login", CreatedAt = Stamp(At(20)), ProjectKey = "portal" }]);

        ItShouldSayThePullRequestsTitle();

        void ItShouldSayThePullRequestsTitle() => sheet.Lines.Single(line => line.EntryId == "e1").Description.ShouldContain("Add SSO login (PR 482)");
    }

    [Test]
    public void ACommitIsAttachedToAManualEntry()
    {
        string review = Manual("m1", At(13), 20, "Review the design");
        PeriodTimesheet without = Build([]);
        Attach("commit:a1", new CandidateOverride { ManualEntryId = "m1" });

        PeriodTimesheet sheet = Build([], Commit("a1", "client-360", 20, "feat: add export"));

        ItShouldAddItsSubjectToTheManualEntrysDescription();
        ItShouldLeaveItsTimeAlone();
        ItShouldShowItOnTheActivity();

        void ItShouldAddItsSubjectToTheManualEntrysDescription() => sheet.Lines.Single().Description.ShouldBe("Review the design; Add export");

        void ItShouldLeaveItsTimeAlone() => sheet.Lines.Single().Minutes.ShouldBe(without.Lines.Single().Minutes);

        void ItShouldShowItOnTheActivity() => sheet.Activities.Single(item => item.PieceId == review).Description.ShouldBe("Review the design; Add export");
    }

    [Test]
    public void ACommitIsAttachedToAManualEntryInsideAnEntry()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        string review = Manual("m1", At(13), 20, "Review the design");
        Group("e1", search.Id, review);
        Attach("commit:a1", new CandidateOverride { ManualEntryId = "m1" });

        PeriodTimesheet sheet = Build([search], Commit("a1", "client-360", 20, "feat: add export"));

        ItShouldSayItInTheEntrysDescription();

        void ItShouldSayItInTheEntrysDescription() => sheet.Lines.Single(line => line.EntryId == "e1").Description.ShouldBe("portal: Wire up search\nReview the design; Add export");
    }

    [Test]
    public void SeveralCommitsAreAttachedToAManualEntry()
    {
        Manual("m1", At(13), 20, "Review the design");
        Attach("commit:a1", new CandidateOverride { ManualEntryId = "m1" });
        Attach("commit:a2", new CandidateOverride { ManualEntryId = "m1" });
        Attach("commit:a3", new CandidateOverride { ManualEntryId = "m1" });

        PeriodTimesheet sheet = Build([], Commit("a1", "client-360", 18, "feat: add export"), Commit("a2", "client-360", 19, "fix: trim names"), Commit("a3", "client-360", 20, "feat: add export"));

        ItShouldSayEachSubjectOnceInOrder();

        void ItShouldSayEachSubjectOnceInOrder() => sheet.Lines.Single().Description.ShouldBe("Review the design; Add export; Trim names");
    }

    [Test]
    public void ACommitIsAttachedToAnEntryThatIsGone()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 20, title: "Fix filters");
        Group("e1", search, filters);
        Attach("commit:a1", new CandidateOverride { EntryId = "gone" });

        PeriodTimesheet sheet = Build([search, filters], Commit("a1", "client-360", 20, "feat: add export"));

        ItShouldNotSayTheSubjectAnywhere();
        ItShouldLeaveTheCommitUnattributed();

        void ItShouldNotSayTheSubjectAnywhere() => sheet.Lines.ShouldAllBe(line => !line.Description.Contains("Add export"));

        void ItShouldLeaveTheCommitUnattributed() => sheet.Unattributed.Select(candidate => candidate.Key).ShouldBe(["commit:a1"]);
    }

    [Test]
    public void ACommitIsAttachedToAManualEntryThatIsGone()
    {
        Manual("m1", At(13), 20, "Review the design");
        Attach("commit:a1", new CandidateOverride { ManualEntryId = "gone" });

        PeriodTimesheet sheet = Build([], Commit("a1", "client-360", 20, "feat: add export"));

        ItShouldNotChangeTheDescription();

        void ItShouldNotChangeTheDescription() => sheet.Lines.Single().Description.ShouldBe("Review the design");
    }

    [Test]
    public void ACommitIsAttachedToAManualEntryInAnotherPeriod()
    {
        Manual("m1", new DateTime(2026, 12, 3, 13, 0, 0), 20, "Review the design");
        Attach("commit:a1", new CandidateOverride { ManualEntryId = "m1" });

        PeriodTimesheet sheet = Build([], Commit("a1", "client-360", 20, "feat: add export"));

        ItShouldNotCountTheOtherPeriodsEntry();

        void ItShouldNotCountTheOtherPeriodsEntry() => sheet.Unattributed.Select(candidate => candidate.Key).ShouldBe(["commit:a1"]);
    }

    [Test]
    public void AnEntryHasADescriptionOfItsOwn()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 20, title: "Fix filters");
        Group("e1", search, filters);
        Entries.Describe(_journal, "e1", [], "Search and filters for the portal");
        Attach("commit:a1", new CandidateOverride { EntryId = "e1" });

        PeriodTimesheet sheet = Build([search, filters], Commit("a1", "portal", 20, "feat: add export"));

        ItShouldSayExactlyTheUsersWords();

        void ItShouldSayExactlyTheUsersWords() => sheet.Lines.Single(line => line.EntryId == "e1").Description.ShouldBe("Search and filters for the portal");
    }

    [Test]
    public void AManualEntryHasADescriptionOfItsOwn()
    {
        string review = Manual("m1", At(13), 20, "Review the design");
        _journal.Overrides[review] = new ActivityOverride { Description = "Design review with the client" };
        Attach("commit:a1", new CandidateOverride { ManualEntryId = "m1" });

        PeriodTimesheet sheet = Build([], Commit("a1", "client-360", 20, "feat: add export"));

        ItShouldSayExactlyTheUsersWords();

        void ItShouldSayExactlyTheUsersWords() => sheet.Lines.Single().Description.ShouldBe("Design review with the client");
    }

    [Test]
    public void TheAttachedSubjectIsUntickedInTheEntry()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 20, title: "Fix filters");
        Group("e1", search, filters);
        Attach("commit:a1", new CandidateOverride { EntryId = "e1" });
        Entries.Describe(_journal, "e1", ["portal: Add export"], null);

        PeriodTimesheet sheet = Build([search, filters], Commit("a1", "portal", 20, "feat: add export"));

        ItShouldLeaveItOut();
        ItShouldStillCountItsTime();

        void ItShouldLeaveItOut() => sheet.Lines.Single(line => line.EntryId == "e1").Description.ShouldBe("portal: Wire up search; Fix filters");

        void ItShouldStillCountItsTime() => sheet.Lines.Single(line => line.EntryId == "e1").Minutes.ShouldBe(60);
    }

    [Test]
    public void TheEntryEditorListsTheAttachedSubject()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 20, title: "Fix filters");
        Group("e1", search, filters);
        Attach("commit:a1", new CandidateOverride { EntryId = "e1" });
        PeriodTimesheet sheet = Build([search, filters], Commit("a1", "portal", 20, "feat: add export"));
        List<ActivityResult> members = [.. sheet.Activities.Where(item => item.EntryId == "e1")];

        IReadOnlyList<EntryTitle> titles = TimesheetBuilder.EntryTitles(members, sheet.CandidatesOfEntry("e1"));
        string preview = TimesheetBuilder.DescribeEntry(members, [], sheet.CandidatesOfEntry("e1"));
        string without = TimesheetBuilder.DescribeEntry(members, []);

        ItShouldOfferItToBeTickedWithNoTimeOfItsOwn();
        ItShouldPreviewTheLine();
        ItShouldNotPreviewItWhenNothingIsAttached();

        void ItShouldOfferItToBeTickedWithNoTimeOfItsOwn() => titles.Single(title => title.Text == "Add export").ShouldSatisfyAllConditions(
            title => title.Key.ShouldBe("portal: Add export"),
            title => title.Time.ShouldBe(TimeSpan.Zero),
            title => title.PieceIds.ShouldBeEmpty());

        void ItShouldPreviewTheLine() => preview.ShouldBe(sheet.Lines.Single(line => line.EntryId == "e1").Description);

        void ItShouldNotPreviewItWhenNothingIsAttached() => without.ShouldBe("portal: Wire up search; Fix filters");
    }

    [Test]
    public void ACommitIsAttachedToABlockInsteadOfAnEntry()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 20, title: "Fix filters");
        Group("e1", search, filters);
        Attach("commit:a1", new CandidateOverride { BlockId = filters.Id });

        PeriodTimesheet sheet = Build([search, filters], Commit("a1", "portal", 20, "feat: add export"));

        ItShouldBeSaidOnceAsTheBlocksOwn();

        void ItShouldBeSaidOnceAsTheBlocksOwn() => sheet.Lines.Single(line => line.EntryId == "e1").Description.ShouldBe("portal: Wire up search; Add export");
    }

    [Test]
    public void ACommitIsAttachedToABlockThreeDaysAway()
    {
        Activity thursday = TestData.AgentBlock("s2", "portal", At(9).AddDays(3), 60, title: "Fix filters");
        Attach("commit:a1", new CandidateOverride { BlockId = thursday.Id });
        _journal.CountedAs["s2"] = "portal";

        PeriodTimesheet sheet = Build([thursday], Commit("a1", "client-360", 20, "feat: add export"));

        ItShouldDescribeThatDaysLine();
        ItShouldLeaveMondayEmpty();

        void ItShouldDescribeThatDaysLine() => sheet.Lines.Single(line => line.Date == Monday.AddDays(3)).Description.ShouldBe("portal: Add export");

        void ItShouldLeaveMondayEmpty() => sheet.Lines.Count(line => line.Date == Monday).ShouldBe(0);
    }

    [Test]
    public void NothingIsAttachedToAManualEntry()
    {
        Manual("m1", At(13), 20, "Review the design");

        PeriodTimesheet sheet = Build([]);

        ItShouldSayOnlyTheEntry();

        void ItShouldSayOnlyTheEntry() => sheet.Lines.Single().Description.ShouldBe("Review the design");
    }

    [Test]
    public void ACommitIsAttachedToAManualEntryWithoutAWordOfItsOwn()
    {
        Manual("m1", At(13), 20, "");
        Attach("commit:a1", new CandidateOverride { ManualEntryId = "m1" });

        PeriodTimesheet sheet = Build([], Commit("a1", "client-360", 20, "feat: add export"));

        ItShouldNotStartWithASeparator();

        void ItShouldNotStartWithASeparator() => sheet.Lines.Single().Description.ShouldBe("Manual entry; Add export");
    }

    [Test]
    public void ANoiseCommitIsAttachedToAnEntry()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 20, title: "Fix filters");
        Group("e1", search, filters);
        Attach("commit:a1", new CandidateOverride { EntryId = "e1" });

        PeriodTimesheet sheet = Build([search, filters], Commit("a1", "portal", 20, "fixup! feat: add export"));

        ItShouldNotSayIt();

        void ItShouldNotSayIt() => sheet.Lines.Single(line => line.EntryId == "e1").Description.ShouldBe("portal: Wire up search; Fix filters");
    }

    [Test]
    public void ACommitIsMarkedNotRelevantAndNamesAnEntry()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 20, title: "Fix filters");
        Group("e1", search, filters);
        Attach("commit:a1", new CandidateOverride { NotRelevant = true, EntryId = "e1" });

        PeriodTimesheet sheet = Build([search, filters], Commit("a1", "portal", 20, "feat: add export"));

        ItShouldNotSayIt();

        void ItShouldNotSayIt() => sheet.Lines.Single(line => line.EntryId == "e1").Description.ShouldBe("portal: Wire up search; Fix filters");
    }

    [Test]
    public void ACommitIsAttachedToAnEntryBeforeAnyCandidatesAreKnown()
    {
        Activity search = TestData.AgentBlock("s1", "portal", At(9), 40, title: "Wire up search");
        Activity filters = TestData.AgentBlock("s2", "portal", At(11), 20, title: "Fix filters");
        Group("e1", search, filters);
        Attach("commit:a1", new CandidateOverride { EntryId = "e1" });

        PeriodTimesheet sheet = new TimesheetBuilder().Build(November, _config.Normalize(), _journal.Normalize(), [search, filters], today: new DateOnly(2026, 11, 30));

        ItShouldSayOnlyTheWork();

        void ItShouldSayOnlyTheWork() => sheet.Lines.Single(line => line.EntryId == "e1").Description.ShouldBe("portal: Wire up search; Fix filters");
    }

    private PeriodTimesheet Build(IReadOnlyList<Activity> blocks, params Commit[] commits) => Build(blocks, commits, null);

    private PeriodTimesheet Build(IReadOnlyList<Activity> blocks, IReadOnlyList<Commit>? commits = null, IReadOnlyList<PullRequest>? pullRequests = null)
    {
        WorkspaceConfig config = _config.Normalize();
        Journal journal = _journal.Normalize();
        Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);
        AttributionResult attribution = CandidateAttribution.Attribute(blocks, commits ?? [], IdleGap, TimeZoneInfo.Utc, pullRequests,
            AttributionChoices.From(journal, names, November, blocks));
        return new TimesheetBuilder().Build(November, config, journal, attribution.Activities, new DateOnly(2026, 11, 30), attribution.Placements) with { Candidates = attribution.Placements };
    }

    private void Attach(string key, CandidateOverride choice) => _journal.Candidates[key] = choice;

    private void Group(string entry, params Activity[] blocks) => Group(entry, [.. blocks.Select(block => block.Id)]);

    private void Group(string entry, params string[] pieceIds)
    {
        foreach (string pieceId in pieceIds)
        {
            _journal.Overrides[pieceId] = new ActivityOverride { Entry = entry };
        }
    }

    private string Manual(string id, DateTime start, int minutes, string description)
    {
        _journal.ManualEntries.Add(new ManualEntry
        {
            Id = id,
            Date = DateOnly.FromDateTime(start),
            Start = TimeOnly.FromDateTime(start),
            Minutes = minutes,
            CategoryId = DefaultWorkspace.ClientDevelopment,
            Description = description,
        });
        return $"manual:{id}";
    }

    private static Commit Commit(string sha, string project, int hour, string subject) => new()
    {
        Sha = sha,
        Subject = subject,
        AuthoredAt = Stamp(At(hour)),
        ProjectKey = project,
    };

    private static DateTimeOffset Stamp(DateTime at) => new(at, TimeSpan.Zero);

    private static DateTime At(int hour) => Monday.ToDateTime(new TimeOnly(hour, 0));
}
