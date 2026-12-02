using QuarterHour.Core.Configuration;
using QuarterHour.Core.Model;
using QuarterHour.Core.Time;
using QuarterHour.Core.Timesheets;

namespace QuarterHour.Core.Tests.Timesheets;

/// <summary>A session counts as the one repo it committed to, unless the user chose otherwise, and nothing else changes when it doesn't.</summary>
public sealed class CountedAsTests
{
    private static readonly TimeSpan IdleGap = TimeSpan.FromMinutes(15);
    private static readonly TimesheetPeriod November = new(2026, 11);
    private static readonly DateOnly Monday = new(2026, 11, 9);

    private readonly WorkspaceConfig _config = TestData.Workspace();
    private readonly Journal _journal = new();
    private readonly Dictionary<string, string> _friendlyNames = new(StringComparer.OrdinalIgnoreCase);

    public CountedAsTests()
    {
        _config.Rules.Add(TestData.Direct("agent:home", DefaultWorkspace.KnowledgeSharing));
        _config.Rules.Add(TestData.Direct("agent:client-360", DefaultWorkspace.ClientDevelopment));
        _config.Rules.Add(TestData.Direct("agent:platform", DefaultWorkspace.SolutionsArchitecture));
    }

    [Test]
    public void ASessionWhoseCommitsAreAllInOneOtherRepoLandsOnThatRepo()
    {
        Activity block = Home("s1", 9, 60, "a1", "a2", "a3");
        PeriodTimesheet sheet = Build([block], Commit("a1", "client-360", 9), Commit("a2", "client-360", 10), Commit("a3", "client-360", 10));

        ActivityResult result = sheet.Activities.Single();

        ItShouldGroupItWithTheOtherRepo();
        ItShouldUseTheOtherReposMapping();
        ItShouldLogItOnTheOtherReposLine();
        ItShouldRememberWhereItRan();

        void ItShouldGroupItWithTheOtherRepo() => result.Activity.GroupKey.ShouldBe("agent:client-360");

        void ItShouldUseTheOtherReposMapping() => result.CategoryId.ShouldBe(DefaultWorkspace.ClientDevelopment);

        void ItShouldLogItOnTheOtherReposLine() => sheet.Lines.Single().Description.ShouldStartWith("client-360:");

        void ItShouldRememberWhereItRan() => (result.Activity.RanInKey, result.Activity.RanInLabel).ShouldBe(("home", "home"));
    }

    [Test]
    public void ASessionWithCommitsInTwoOtherReposStaysWhereItRan()
    {
        Activity block = Home("s1", 9, 60, "a1", "a2");
        PeriodTimesheet sheet = Build([block], Commit("a1", "client-360", 9), Commit("a2", "platform", 10));

        ActivityResult result = sheet.Activities.Single();

        ItShouldStayOnTheRepoItRanIn();
        ItShouldKeepItsOwnMapping();
        ItShouldNotSayItWasCountedAsAnything();

        void ItShouldStayOnTheRepoItRanIn() => result.Activity.GroupKey.ShouldBe("agent:home");

        void ItShouldKeepItsOwnMapping() => result.CategoryId.ShouldBe(DefaultWorkspace.KnowledgeSharing);

        void ItShouldNotSayItWasCountedAsAnything() => result.Activity.RanInKey.ShouldBeNull();
    }

    [Test]
    public void ASessionWithOneCommitInItsOwnRepoAndOneElsewhereStaysWhereItRan()
    {
        Activity block = Home("s1", 9, 60, "a1", "a2");
        PeriodTimesheet sheet = Build([block], Commit("a1", "home", 9), Commit("a2", "client-360", 10));

        ItShouldStayOnTheRepoItRanIn();

        void ItShouldStayOnTheRepoItRanIn() => sheet.Activities.Single().Activity.GroupKey.ShouldBe("agent:home");
    }

    [Test]
    public void ASessionWithNoCommitsStaysWhereItRan()
    {
        PeriodTimesheet sheet = Build([Home("s1", 9, 60)]);

        ActivityResult result = sheet.Activities.Single();

        ItShouldStayOnTheRepoItRanIn();
        ItShouldNotSayItWasCountedAsAnything();

        void ItShouldStayOnTheRepoItRanIn() => result.Activity.GroupKey.ShouldBe("agent:home");

        void ItShouldNotSayItWasCountedAsAnything() => result.Activity.RanInKey.ShouldBeNull();
    }

    [Test]
    public void ASessionWhoseCommitsAreAllInItsOwnRepoShowsNoCountedAs()
    {
        Activity block = TestData.AgentBlock("s1", "client-360", At(9), 60) with { Claims = [Claim("a1", 9)] };
        PeriodTimesheet sheet = Build([block], Commit("a1", "client-360", 9));

        ActivityResult result = sheet.Activities.Single();

        ItShouldStayOnItsOwnRepo();
        ItShouldNotSayItWasCountedAsAnything();

        void ItShouldStayOnItsOwnRepo() => result.Activity.GroupKey.ShouldBe("agent:client-360");

        void ItShouldNotSayItWasCountedAsAnything() => (result.Activity.RanInKey, result.Activity.RanInLabel).ShouldBe((null, null));
    }

    [Test]
    public void ASessionSpanningTwoDaysCountsAsTheOtherRepoOnBothDays()
    {
        Activity first = Home("s1", 9, 60, "a1");
        Activity second = TestData.AgentBlock("s1", "home", At(9).AddDays(1), 60);
        PeriodTimesheet sheet = Build([first, second], Commit("a1", "client-360", 9));

        List<ActivityResult> results = [.. sheet.Activities.OrderBy(item => item.Date)];

        ItShouldCountBothDaysAsTheOtherRepo();
        ItShouldMapBothDaysTheSame();

        void ItShouldCountBothDaysAsTheOtherRepo() => results.Select(item => item.Activity.GroupKey).ShouldBe(["agent:client-360", "agent:client-360"]);

        void ItShouldMapBothDaysTheSame() => results.Select(item => item.CategoryId).ShouldBe([DefaultWorkspace.ClientDevelopment, DefaultWorkspace.ClientDevelopment]);
    }

    [Test]
    public void ACommitOnlyOnTheSecondDayStillMovesBothDays()
    {
        Activity first = TestData.AgentBlock("s1", "home", At(9), 60);
        Activity second = TestData.AgentBlock("s1", "home", At(9).AddDays(1), 60) with { Claims = [Claim("a1", 9, 1)] };
        PeriodTimesheet sheet = Build([first, second], Commit("a1", "client-360", 9, 1));

        ItShouldCountBothDaysAsTheOtherRepo();

        void ItShouldCountBothDaysAsTheOtherRepo() => sheet.Activities.ShouldAllBe(item => item.Activity.GroupKey == "agent:client-360");
    }

    [Test]
    public void ChoosingTheRepoItRanInOverridesTheAutomaticRule()
    {
        _journal.CountedAs["s1"] = "home";
        PeriodTimesheet sheet = Build([Home("s1", 9, 60, "a1")], Commit("a1", "client-360", 9));

        ActivityResult result = sheet.Activities.Single();

        ItShouldStayOnTheRepoItRanIn();
        ItShouldNotSayItWasCountedAsAnything();

        void ItShouldStayOnTheRepoItRanIn() => result.Activity.GroupKey.ShouldBe("agent:home");

        void ItShouldNotSayItWasCountedAsAnything() => result.Activity.RanInKey.ShouldBeNull();
    }

    [Test]
    public void ClearingTheChoiceRestoresTheAutomaticRule()
    {
        _journal.CountedAs["s1"] = "home";
        _journal.CountedAs.Remove("s1");
        PeriodTimesheet sheet = Build([Home("s1", 9, 60, "a1")], Commit("a1", "client-360", 9));

        ItShouldCountAsTheOtherRepoAgain();

        void ItShouldCountAsTheOtherRepoAgain() => sheet.Activities.Single().Activity.GroupKey.ShouldBe("agent:client-360");
    }

    [Test]
    public void AChoiceCountsASessionAsARepoItNeverCommittedTo()
    {
        _journal.CountedAs["s1"] = "platform";
        PeriodTimesheet sheet = Build([Home("s1", 9, 60)]);

        ActivityResult result = sheet.Activities.Single();

        ItShouldCountAsTheChosenRepo();
        ItShouldUseItsMapping();

        void ItShouldCountAsTheChosenRepo() => result.Activity.GroupKey.ShouldBe("agent:platform");

        void ItShouldUseItsMapping() => result.CategoryId.ShouldBe(DefaultWorkspace.SolutionsArchitecture);
    }

    [Test]
    public void AChoiceAppliesOnEveryDayOfTheSession()
    {
        _journal.CountedAs["s1"] = "client-360";
        PeriodTimesheet sheet = Build([Home("s1", 9, 60), TestData.AgentBlock("s1", "home", At(9).AddDays(2), 60)]);

        ItShouldCountEveryDayAsTheChosenRepo();

        void ItShouldCountEveryDayAsTheChosenRepo() => sheet.Activities.ShouldAllBe(item => item.Activity.GroupKey == "agent:client-360");
    }

    [Test]
    public void AChoiceForAnotherSessionChangesNothing()
    {
        _journal.CountedAs["other"] = "client-360";
        PeriodTimesheet sheet = Build([Home("s1", 9, 60)]);

        ItShouldStayOnTheRepoItRanIn();

        void ItShouldStayOnTheRepoItRanIn() => sheet.Activities.Single().Activity.GroupKey.ShouldBe("agent:home");
    }

    [Test]
    public void ABlankChoiceIsTheAutomaticRule()
    {
        _journal.CountedAs["s1"] = " ";
        PeriodTimesheet sheet = Build([Home("s1", 9, 60, "a1")], Commit("a1", "client-360", 9));

        ItShouldFollowTheAutomaticRule();

        void ItShouldFollowTheAutomaticRule() => sheet.Activities.Single().Activity.GroupKey.ShouldBe("agent:client-360");
    }

    [Test]
    public void ProjectsSharingAFriendlyNameAreOneProject()
    {
        _friendlyNames["client-360"] = "Client 360";
        _friendlyNames["client-360-api"] = "Client 360";
        _config.Projects.Add(new ProjectSettings { Key = "client-360", FriendlyName = "Client 360" });
        _config.Projects.Add(new ProjectSettings { Key = "client-360-api", FriendlyName = "Client 360" });
        PeriodTimesheet sheet = Build([Home("s1", 9, 60, "a1", "a2")], Commit("a1", "client-360", 9), Commit("a2", "client-360-api", 10));

        ActivityResult result = sheet.Activities.Single();

        ItShouldCountAsThatProject();
        ItShouldLabelItWithTheFriendlyName();

        void ItShouldCountAsThatProject() => result.Activity.GroupKey.ShouldStartWith("agent:client-360");

        void ItShouldLabelItWithTheFriendlyName() => result.Activity.GroupLabel.ShouldBe("Client 360");
    }

    [Test]
    public void ASessionWhoseCommitsShareItsOwnFriendlyNameStaysWhereItRan()
    {
        _config.Projects.Add(new ProjectSettings { Key = "home", FriendlyName = "Client 360" });
        _config.Projects.Add(new ProjectSettings { Key = "client-360", FriendlyName = "Client 360" });
        _friendlyNames["home"] = "Client 360";
        _friendlyNames["client-360"] = "Client 360";
        PeriodTimesheet sheet = Build([Home("s1", 9, 60, "a1")], Commit("a1", "client-360", 9));

        ItShouldNotMoveIt();

        void ItShouldNotMoveIt() => sheet.Activities.Single().Activity.RanInKey.ShouldBeNull();
    }

    [Test]
    public void TwoSessionsInOneRepoCanCountAsDifferentRepos()
    {
        Activity committed = Home("s1", 9, 60, "a1");
        Activity plain = TestData.AgentBlock("s2", "home", At(11), 60);
        PeriodTimesheet sheet = Build([committed, plain], Commit("a1", "client-360", 9));

        ItShouldMoveOnlyTheSessionThatCommitted();

        void ItShouldMoveOnlyTheSessionThatCommitted() => sheet.Activities.OrderBy(item => item.Start).Select(item => item.Activity.GroupKey).ShouldBe(["agent:client-360", "agent:home"]);
    }

    [Test]
    public void CalendarEventsAndSessionsWithoutAnIdAreNeverMoved()
    {
        Activity meeting = TestData.Meeting("m1", "Stand-up", At(8), 30);
        Activity noSession = TestData.AgentBlock("s1", "home", At(9), 60) with { SessionId = null, Commits = [Commit("a1", "client-360", 9)] };
        PeriodTimesheet sheet = Build([meeting, noSession]);

        ItShouldLeaveThemAlone();

        void ItShouldLeaveThemAlone()
        {
            sheet.Activities.Single(item => item.Activity.Source == ActivitySource.Calendar).Activity.GroupKey.ShouldBe(meeting.GroupKey);
            sheet.Activities.Single(item => item.Activity.Source == ActivitySource.Agent).Activity.GroupKey.ShouldBe("agent:home");
        }
    }

    [Test]
    public void ACommitMarkedNotRelevantDoesNotMoveTheSession()
    {
        _journal.Candidates["commit:a1"] = new CandidateOverride { NotRelevant = true };
        PeriodTimesheet sheet = Build([Home("s1", 9, 60, "a1")], Commit("a1", "client-360", 9));

        ItShouldStayOnTheRepoItRanIn();

        void ItShouldStayOnTheRepoItRanIn() => sheet.Activities.Single().Activity.GroupKey.ShouldBe("agent:home");
    }

    [Test]
    public void ACommitAttachedByHandCountsAsEvidence()
    {
        Activity block = TestData.AgentBlock("s1", "home", At(9), 60);
        _journal.Candidates["commit:a1"] = new CandidateOverride { BlockId = block.Id };
        PeriodTimesheet sheet = Build([block], Commit("a1", "client-360", 3));

        ItShouldCountAsTheOtherRepo();

        void ItShouldCountAsTheOtherRepo() => sheet.Activities.Single().Activity.GroupKey.ShouldBe("agent:client-360");
    }

    [Test]
    public void ToolCallPathsAreNotEvidence()
    {
        Activity block = TestData.AgentBlock("s1", "home", At(9), 60) with { Branch = "client-360", ProjectPath = @"C:\source\client-360" };
        PeriodTimesheet sheet = Build([block]);

        ItShouldStayOnTheRepoItRanIn();

        void ItShouldStayOnTheRepoItRanIn() => sheet.Activities.Single().Activity.GroupKey.ShouldBe("agent:home");
    }

    [Test]
    public void ApplyingTwiceMovesNothingFurther()
    {
        Activity block = Home("s1", 9, 60, "a1");
        AttributionResult attribution = CandidateAttribution.Attribute([block], [Commit("a1", "client-360", 9)], IdleGap, TimeZoneInfo.Utc);

        IReadOnlyList<Activity> once = CountedAs.Apply(attribution.Activities, _friendlyNames, null);
        IReadOnlyList<Activity> twice = CountedAs.Apply(once, _friendlyNames, null);

        ItShouldGiveTheSameResult();

        void ItShouldGiveTheSameResult() => twice.ShouldBe(once);
    }

    [Test]
    public void TheProjectsToChooseFromIncludeWhereASessionRanAndWhatItCountsAsOnceEach()
    {
        Activity away = Home("s1", 9, 60, "a1");
        Activity plain = TestData.AgentBlock("s2", "platform", At(11), 60);
        AttributionResult attribution = CandidateAttribution.Attribute([away, plain], [Commit("a1", "client-360", 9)], IdleGap, TimeZoneInfo.Utc);

        IReadOnlyList<(string Key, string Label)> projects = CountedAs.Projects(CountedAs.Apply(attribution.Activities, _friendlyNames, null));

        ItShouldListEachProjectOnce();

        void ItShouldListEachProjectOnce() => projects.Select(project => project.Label).ShouldBe(["client-360", "home", "platform"]);
    }

    [Test]
    public void NoProjectsAreOfferedWhenThereIsNoAgentWork()
    {
        IReadOnlyList<(string Key, string Label)> projects = CountedAs.Projects([TestData.Meeting("m1", "Stand-up", At(8), 30)]);

        ItShouldOfferNone();

        void ItShouldOfferNone() => projects.ShouldBeEmpty();
    }

    private PeriodTimesheet Build(IReadOnlyList<Activity> blocks, params Commit[] commits)
    {
        WorkspaceConfig config = _config.Normalize();
        Journal journal = _journal.Normalize();
        AttributionResult attribution = CandidateAttribution.Attribute(blocks, commits, IdleGap, TimeZoneInfo.Utc, null,
            AttributionChoices.From(journal, config.FriendlyProjectNames(), November, blocks));
        return new TimesheetBuilder().Build(November, config, journal, attribution.Activities, new DateOnly(2026, 11, 30), attribution.Placements) with { Candidates = attribution.Placements };
    }

    /// <summary>A block of a session that ran in "home" and whose transcript shows it made the given commits.</summary>
    private static Activity Home(string sessionId, int hour, int minutes, params string[] shas) =>
        TestData.AgentBlock(sessionId, "home", At(hour), minutes) with { Claims = [.. shas.Select(sha => Claim(sha, hour))] };

    private static Claim Claim(string sha, int hour, int dayOffset = 0) => new(ClaimKind.Commit, sha, Stamp(At(hour).AddDays(dayOffset)));

    private static Commit Commit(string sha, string project, int hour, int dayOffset = 0) => new()
    {
        Sha = sha,
        Subject = "feat: change " + sha,
        AuthoredAt = Stamp(At(hour).AddDays(dayOffset)),
        ProjectKey = project,
    };

    private static DateTimeOffset Stamp(DateTime at) => new(at, TimeSpan.Zero);

    private static DateTime At(int hour) => Monday.ToDateTime(new TimeOnly(hour, 0));
}
