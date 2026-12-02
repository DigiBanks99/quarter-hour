using QuarterHour.Core.Model;

namespace QuarterHour.Core.Tests.Model;

/// <summary>Claims match across every session in every folder, and time only picks sessions that touched the repository.</summary>
public sealed class AttributionAcrossSessionsTests
{
    private static readonly TimeSpan IdleGap = TimeSpan.FromMinutes(15);
    private static readonly DateTime Monday = new(2026, 11, 9);

    [Test]
    public void ASessionInAnotherFolderMadeTheCommit()
    {
        Activity home = Block("s1", "home", 9, 60, Claim("c1c1c1c1", 9.5));

        AttributionResult result = Attribute([home], Commit("c1c1c1c1aaaa", "client-360", 9.5));

        ItShouldGoToTheClaimingSession();
        ItShouldSayItWasClaimed();
        ItShouldNotBeAnOrphan();

        void ItShouldGoToTheClaimingSession() => result.Activities.Single().Commits.Select(commit => commit.Sha).ShouldBe(["c1c1c1c1aaaa"]);

        void ItShouldSayItWasClaimed() => result.Placements.Single().ShouldSatisfyAllConditions(
            placement => placement.Place.ShouldBe(CandidatePlace.Claimed),
            placement => placement.BlockId.ShouldBe(home.Id));

        void ItShouldNotBeAnOrphan() => result.Orphans.ShouldBeEmpty();
    }

    [Test]
    public void AClaimOfAnotherCommitDoesNotTakeThisOne()
    {
        Activity home = Block("s1", "home", 9, 60, Claim("deadbee", 9.5));

        AttributionResult result = Attribute([home], Commit("c1c1c1c1aaaa", "client-360", 9.5));

        ItShouldStayAnOrphan();
        ItShouldNotDescribeTheSession();

        void ItShouldStayAnOrphan() => result.Orphans.Select(commit => commit.Sha).ShouldBe(["c1c1c1c1aaaa"]);

        void ItShouldNotDescribeTheSession() => result.Activities.Single().Commits.ShouldBeEmpty();
    }

    [Test]
    public void TwoSessionsClaimTheSameCommit()
    {
        Activity later = Block("s1", "home", 9, 120, Claim("c1c1c1c", 10.5));
        Activity earlier = Block("s2", "notes", 9, 120, Claim("c1c1c1c", 10));

        AttributionResult result = Attribute([later, earlier], Commit("c1c1c1c1aaaa", "client-360", 10));

        ItShouldGoToTheEarlierClaim();

        void ItShouldGoToTheEarlierClaim() => result.Placements.Single().BlockId.ShouldBe(earlier.Id);
    }

    [Test]
    public void TwoSessionsClaimTheSameCommitAtTheSameMoment()
    {
        Activity first = Block("s1", "home", 9, 120, Claim("c1c1c1c", 10));
        Activity second = Block("s2", "notes", 9, 120, Claim("c1c1c1c", 10));

        string[] forwards = [.. Attribute([first, second], Commit("c1c1c1c1aaaa", "client-360", 10)).Placements.Select(placement => placement.BlockId!)];
        string[] backwards = [.. Attribute([second, first], Commit("c1c1c1c1aaaa", "client-360", 10)).Placements.Select(placement => placement.BlockId!)];

        ItShouldNotDependOnTheOrderTheBlocksCameIn();

        void ItShouldNotDependOnTheOrderTheBlocksCameIn() => forwards.ShouldBe(backwards);
    }

    [Test]
    public void ASessionThatClaimedAnotherCommitInTheRepositoryTodayIsActive()
    {
        Activity home = Block("s1", "home", 9, 120, Claim("aaaaaaa", 9.5));

        AttributionResult result = Attribute([home], Commit("aaaaaaa1111", "client-360", 9.5), Commit("bbbbbbb2222", "client-360", 10.25));

        ItShouldTakeTheUnclaimedCommitByTime();

        void ItShouldTakeTheUnclaimedCommitByTime() =>
            result.Placements.Single(placement => placement.Commit!.Sha == "bbbbbbb2222").ShouldSatisfyAllConditions(
                placement => placement.Place.ShouldBe(CandidatePlace.ByTime),
                placement => placement.BlockId.ShouldBe(home.Id));
    }

    [Test]
    public void ASessionThatOnlyTouchedItsOwnFolderIsActive()
    {
        Activity home = Block("s1", "home", 9, 120);

        AttributionResult result = Attribute([home], Commit("bbbbbbb2222", "client-360", 10.25));

        ItShouldNotTakeTheCommitByTime();
        ItShouldLeaveItUnattributed();

        void ItShouldNotTakeTheCommitByTime() => result.Activities.Single().Commits.ShouldBeEmpty();

        void ItShouldLeaveItUnattributed() => result.Placements.Single().Place.ShouldBe(CandidatePlace.Unattributed);
    }

    [Test]
    public void ASessionClaimedInTheRepositoryOnAnotherDay()
    {
        Activity home = Block("s1", "home", 9, 120, Claim("aaaaaaa", 9.5));

        AttributionResult result = Attribute([home], Commit("aaaaaaa1111", "client-360", 9.5), Commit("bbbbbbb2222", "client-360", 10.25, days: 1));

        ItShouldNotCountAsTouchingTheRepositoryOnTheOtherDay();

        void ItShouldNotCountAsTouchingTheRepositoryOnTheOtherDay() =>
            result.Orphans.Select(commit => commit.Sha).ShouldBe(["bbbbbbb2222"]);
    }

    [Test]
    public void ASessionClaimedInAnotherRepositoryToday()
    {
        Activity home = Block("s1", "home", 9, 120, Claim("aaaaaaa", 9.5));

        AttributionResult result = Attribute([home], Commit("aaaaaaa1111", "billing", 9.5), Commit("bbbbbbb2222", "client-360", 10.25));

        ItShouldOnlyTouchTheRepositoryItClaimedIn();

        void ItShouldOnlyTouchTheRepositoryItClaimedIn() => result.Orphans.Select(commit => commit.Sha).ShouldBe(["bbbbbbb2222"]);
    }

    [Test]
    public void ASessionTouchedTheRepositoryButWasNotActiveAtTheTime()
    {
        Activity home = Block("s1", "home", 9, 60, Claim("aaaaaaa", 9.5));

        AttributionResult result = Attribute([home], Commit("aaaaaaa1111", "client-360", 9.5), Commit("bbbbbbb2222", "client-360", 13));

        ItShouldLeaveTheLaterCommitAnOrphan();

        void ItShouldLeaveTheLaterCommitAnOrphan() => result.Orphans.Select(commit => commit.Sha).ShouldBe(["bbbbbbb2222"]);
    }

    [Test]
    public void ASessionLostTheClaimToAnEarlierOne()
    {
        Activity loser = Block("s1", "home", 9, 120, Claim("aaaaaaa", 10.5));
        Activity winner = Block("s2", "notes", 9, 120, Claim("aaaaaaa", 10));

        AttributionResult result = Attribute([loser, winner], Commit("aaaaaaa1111", "client-360", 10), Commit("bbbbbbb2222", "client-360", 10.25));

        ItShouldOnlyCountTheWinnerAsTouchingTheRepository();

        void ItShouldOnlyCountTheWinnerAsTouchingTheRepository() =>
            result.Placements.Single(placement => placement.Commit!.Sha == "bbbbbbb2222").BlockId.ShouldBe(winner.Id);
    }

    [Test]
    public void TwoSessionsTouchedTheRepositoryAndOneIsNearer()
    {
        Activity far = Block("s1", "home", 9, 60, Claim("aaaaaaa", 9.25));
        Activity near = Block("s2", "notes", 9.5, 60, Claim("ccccccc", 9.75));

        AttributionResult result = Attribute([far, near], Commit("aaaaaaa1111", "client-360", 9.25), Commit("ccccccc3333", "client-360", 9.75), Commit("bbbbbbb2222", "client-360", 10.25));

        ItShouldGoToTheBlockActiveAtTheTime();

        void ItShouldGoToTheBlockActiveAtTheTime() =>
            result.Placements.Single(placement => placement.Commit!.Sha == "bbbbbbb2222").BlockId.ShouldBe(near.Id);
    }

    [Test]
    public void AnotherBlockOfTheSameSessionClaimedInTheRepository()
    {
        Activity morning = Block("s1", "home", 9, 60, Claim("aaaaaaa", 9.5));
        Activity afternoon = Block("s1", "home", 13, 60);

        AttributionResult result = Attribute([morning, afternoon], Commit("aaaaaaa1111", "client-360", 9.5), Commit("bbbbbbb2222", "client-360", 13.5));

        ItShouldTreatTheWholeSessionAsHavingTouchedIt();

        void ItShouldTreatTheWholeSessionAsHavingTouchedIt() =>
            result.Placements.Single(placement => placement.Commit!.Sha == "bbbbbbb2222").BlockId.ShouldBe(afternoon.Id);
    }

    [Test]
    public void ProjectsSharingAFriendlyNameCountAsOne()
    {
        Activity web = Block("s1", "portal-web", 9, 120);
        Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase) { ["portal-web"] = "Portal", ["portal-api"] = "Portal", ["billing"] = "Billing" };

        AttributionResult sameName = Attribute([web], names, Commit("aaaaaaa1111", "portal-api", 10));
        AttributionResult otherName = Attribute([web], names, Commit("bbbbbbb2222", "billing", 10));

        ItShouldTakeAnApiCommitForTheWebSession();
        ItShouldNotTakeABillingCommit();

        void ItShouldTakeAnApiCommitForTheWebSession() => sameName.Placements.Single().BlockId.ShouldBe(web.Id);

        void ItShouldNotTakeABillingCommit() => otherName.Placements.Single().Place.ShouldBe(CandidatePlace.Unattributed);
    }

    [Test]
    public void AClaimInASessionOfAFriendlyNamedProjectCountsAsTouchingIt()
    {
        Activity home = Block("s1", "home", 9, 120, Claim("aaaaaaa", 9.5));
        Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase) { ["client-360-web"] = "Client", ["client-360-api"] = "Client" };

        AttributionResult result = Attribute([home], names, Commit("aaaaaaa1111", "client-360-web", 9.5), Commit("bbbbbbb2222", "client-360-api", 10));

        ItShouldTouchEveryRepositoryOfTheFriendlyName();

        void ItShouldTouchEveryRepositoryOfTheFriendlyName() =>
            result.Placements.Single(placement => placement.Commit!.Sha == "bbbbbbb2222").BlockId.ShouldBe(home.Id);
    }

    [Test]
    public void APullRequestIsClaimedByASessionInAnotherFolder()
    {
        Activity home = Block("s1", "home", 15, 60, new Claim(ClaimKind.PullRequest, "482", Stamp(Monday.AddHours(15).AddMinutes(5))));

        AttributionResult result = AttributePullRequests([home], PullRequest(482, "client-360", Monday.AddHours(15), "feature/sso"));

        ItShouldGoToTheClaimingSession();
        ItShouldBeClaimed();

        void ItShouldGoToTheClaimingSession() => result.Activities.Single().PullRequests.Select(pullRequest => pullRequest.Id).ShouldBe([482]);

        void ItShouldBeClaimed() => result.Placements.Single().Place.ShouldBe(CandidatePlace.Claimed);
    }

    [Test]
    public void APullRequestIsMentionedLongAfterItWasRaised()
    {
        Activity home = Block("s1", "home", 15, 240, new Claim(ClaimKind.PullRequest, "482", Stamp(Monday.AddHours(18))));

        AttributionResult result = AttributePullRequests([home], PullRequest(482, "client-360", Monday.AddHours(15), "feature/sso"));

        ItShouldNotCountAsAClaimInAnotherFolder();

        void ItShouldNotCountAsAClaimInAnotherFolder() => result.OrphanPullRequests.Select(pullRequest => pullRequest.Id).ShouldBe([482]);
    }

    [Test]
    public void APullRequestsBranchBeatsASessionThatOnlyTouchedItsRepository()
    {
        Activity home = Block("s1", "home", 9, 240, Claim("aaaaaaa", 9.5));
        Activity onBranch = Block("s2", "client-360", 16, 60) with { Branch = "feature/sso" };

        AttributionResult result = AttributePullRequests([home, onBranch], [Commit("aaaaaaa1111", "client-360", 9.5)], PullRequest(482, "client-360", Monday.AddHours(10), "feature/sso"));

        ItShouldTakeTheBranchFirst();

        void ItShouldTakeTheBranchFirst() => result.Placements.Single(placement => placement.PullRequest is not null).BlockId.ShouldBe(onBranch.Id);
    }

    [Test]
    public void APullRequestOnNoBranchTakesATouchingSessionByTime()
    {
        Activity home = Block("s1", "home", 9, 240, Claim("aaaaaaa", 9.5));

        AttributionResult result = AttributePullRequests([home], [Commit("aaaaaaa1111", "client-360", 9.5)], PullRequest(482, "client-360", Monday.AddHours(11), "feature/sso"));

        ItShouldTakeItByTime();

        void ItShouldTakeItByTime() => result.Placements.Single(placement => placement.PullRequest is not null).ShouldSatisfyAllConditions(
            placement => placement.Place.ShouldBe(CandidatePlace.ByTime),
            placement => placement.BlockId.ShouldBe(home.Id));
    }

    private static Activity Block(string session, string project, double hour, int minutes, params Claim[] claims) =>
        TestData.AgentBlock(session, project, Monday.AddHours(hour), minutes) with { Claims = claims };

    private static Claim Claim(string sha, double hour) => new(ClaimKind.Commit, sha, Stamp(Monday.AddHours(hour)));

    private static AttributionResult Attribute(IReadOnlyList<Activity> blocks, params Commit[] commits) =>
        CandidateAttribution.Attribute(blocks, commits, IdleGap, TimeZoneInfo.Utc);

    private static AttributionResult Attribute(IReadOnlyList<Activity> blocks, Dictionary<string, string> names, params Commit[] commits) =>
        CandidateAttribution.Attribute(blocks, commits, IdleGap, TimeZoneInfo.Utc, choices: new AttributionChoices { FriendlyNames = names });

    private static AttributionResult AttributePullRequests(IReadOnlyList<Activity> blocks, params PullRequest[] pullRequests) =>
        CandidateAttribution.Attribute(blocks, [], IdleGap, TimeZoneInfo.Utc, pullRequests);

    private static AttributionResult AttributePullRequests(IReadOnlyList<Activity> blocks, IReadOnlyList<Commit> commits, params PullRequest[] pullRequests) =>
        CandidateAttribution.Attribute(blocks, commits, IdleGap, TimeZoneInfo.Utc, pullRequests);

    private static PullRequest PullRequest(int id, string project, DateTime at, string branch) =>
        new() { Id = id, Title = "Add SSO login", CreatedAt = Stamp(at), ProjectKey = project, SourceBranch = branch };

    private static DateTimeOffset Stamp(DateTime at) => new(at, TimeSpan.Zero);

    private static Commit Commit(string sha, string project, double hour, int days = 0) => new()
    {
        Sha = sha,
        Subject = $"feat: add {sha[..3]}",
        AuthoredAt = Stamp(Monday.AddDays(days).AddHours(hour)),
        ProjectKey = project,
    };
}
