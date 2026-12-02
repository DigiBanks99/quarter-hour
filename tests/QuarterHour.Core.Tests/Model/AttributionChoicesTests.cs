using QuarterHour.Core.Configuration;
using QuarterHour.Core.Model;
using QuarterHour.Core.Time;

namespace QuarterHour.Core.Tests.Model;

public sealed class AttributionChoicesTests
{
    private static readonly TimeSpan IdleGap = TimeSpan.FromMinutes(15);
    private static readonly DateTime Monday = new(2026, 11, 9);

    [Test]
    public void AClaimedCommitIsMovedToAnotherBlock()
    {
        Activity morning = TestData.AgentBlock("s1", "portal", Monday.AddHours(9), 60) with { Claims = [new Claim(ClaimKind.Commit, "a1", Stamp(Monday.AddHours(9.5)))] };
        Activity afternoon = TestData.AgentBlock("s2", "portal", Monday.AddHours(14), 60);
        Journal journal = new() { Candidates = { ["commit:a1"] = new CandidateOverride { BlockId = afternoon.Id } } };

        AttributionResult result = Attribute([morning, afternoon], journal, Commit("a1", "portal", Monday.AddHours(9.5)));

        ItShouldDescribeTheChosenBlock();
        ItShouldSayTheUserMovedIt();

        void ItShouldDescribeTheChosenBlock()
        {
            result.Activities.Single(block => block.Id == afternoon.Id).Commits.ShouldHaveSingleItem();
            result.Activities.Single(block => block.Id == morning.Id).Commits.ShouldBeEmpty();
        }

        void ItShouldSayTheUserMovedIt() => result.Placements.Single().ShouldSatisfyAllConditions(
            placement => placement.Place.ShouldBe(CandidatePlace.Moved),
            placement => placement.BlockId.ShouldBe(afternoon.Id),
            placement => placement.Commit!.Claimed.ShouldBeFalse());
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(-1)]
    [Arguments(3)]
    [Arguments(-8)]
    public void ACommitIsMovedToABlockDaysAway(int days)
    {
        Activity today = TestData.AgentBlock("s1", "portal", Monday.AddHours(9), 60);
        Activity other = TestData.AgentBlock("s2", "portal", Monday.AddDays(days).AddHours(9), 60);
        Journal journal = new() { Candidates = { ["commit:a1"] = new CandidateOverride { BlockId = other.Id } } };

        Placement placement = Attribute([today, other], journal, Commit("a1", "portal", Monday.AddHours(9.5))).Placements.Single();

        ItShouldStayWhereTheUserPutIt();

        void ItShouldStayWhereTheUserPutIt() => placement.ShouldSatisfyAllConditions(
            () => placement.Place.ShouldBe(CandidatePlace.Moved),
            () => placement.BlockId.ShouldBe(other.Id));
    }

    [Test]
    public void ACommitIsMovedToASessionOfAnotherProject()
    {
        Activity portal = TestData.AgentBlock("s1", "portal", Monday.AddHours(9), 60);
        Activity billing = TestData.AgentBlock("s2", "billing", Monday.AddHours(13), 60);
        Journal journal = new() { Candidates = { ["commit:a1"] = new CandidateOverride { BlockId = billing.Id } } };

        AttributionResult result = Attribute([portal, billing], journal, Commit("a1", "portal", Monday.AddHours(9.5)));

        ItShouldDescribeTheSessionOfTheOtherProject();
        ItShouldNotDescribeTheCommitsOwnProject();

        void ItShouldDescribeTheSessionOfTheOtherProject() => result.Activities.Single(block => block.Id == billing.Id).Commits.ShouldHaveSingleItem();

        void ItShouldNotDescribeTheCommitsOwnProject() => result.Activities.Single(block => block.Id == portal.Id).Commits.ShouldBeEmpty();
    }

    [Test]
    public void ACommitIsAttachedToAnEntry()
    {
        Activity block = TestData.AgentBlock("s1", "portal", Monday.AddHours(9), 60);
        Journal journal = new() { Overrides = { [block.Id] = new ActivityOverride { Entry = "e1" } }, Candidates = { ["commit:a1"] = new CandidateOverride { EntryId = "e1" } } };

        AttributionResult result = Attribute([block], journal, Commit("a1", "portal", Monday.AddHours(9.5)));

        ItShouldBePlacedInTheEntry();
        ItShouldNotDescribeAnyBlock();
        ItShouldNotBeAnOrphan();

        void ItShouldBePlacedInTheEntry() => result.Placements.Single().ShouldSatisfyAllConditions(
            placement => placement.Place.ShouldBe(CandidatePlace.Moved),
            placement => placement.AttachedEntryId.ShouldBe("e1"),
            placement => placement.AttachedManualEntryId.ShouldBeNull(),
            placement => placement.BlockId.ShouldBeNull());

        void ItShouldNotDescribeAnyBlock() => result.Activities.Single().Commits.ShouldBeEmpty();

        void ItShouldNotBeAnOrphan() => result.Orphans.ShouldBeEmpty();
    }

    [Test]
    public void ACommitIsAttachedToAManualEntryOnAnotherDay()
    {
        Journal journal = new()
        {
            ManualEntries = [new ManualEntry { Id = "m1", Date = DateOnly.FromDateTime(Monday.AddDays(5)) }],
            Candidates = { ["commit:a1"] = new CandidateOverride { ManualEntryId = "m1" } },
        };

        Placement placement = Attribute([], journal, Commit("a1", "portal", Monday.AddHours(9.5))).Placements.Single();

        ItShouldBePlacedInTheManualEntry();

        void ItShouldBePlacedInTheManualEntry() => placement.ShouldSatisfyAllConditions(
            () => placement.Place.ShouldBe(CandidatePlace.Moved),
            () => placement.AttachedManualEntryId.ShouldBe("m1"),
            () => placement.AttachedEntryId.ShouldBeNull());
    }

    [Test]
    public void ACommitWasAttachedToAnEntryThatIsGone()
    {
        Activity block = TestData.AgentBlock("s1", "portal", Monday.AddHours(9), 60);
        Journal journal = new() { Candidates = { ["commit:a1"] = new CandidateOverride { EntryId = "gone" } } };

        Placement placement = Attribute([block], journal, Commit("a1", "portal", Monday.AddHours(9.5))).Placements.Single();

        ItShouldFallBackToAutomaticAttribution();

        void ItShouldFallBackToAutomaticAttribution() => placement.ShouldSatisfyAllConditions(
            () => placement.Place.ShouldBe(CandidatePlace.ByTime),
            () => placement.BlockId.ShouldBe(block.Id),
            () => placement.AttachedEntryId.ShouldBeNull());
    }

    [Test]
    public void ACommitWasAttachedToAManualEntryThatIsGone()
    {
        Journal journal = new() { Candidates = { ["commit:a1"] = new CandidateOverride { ManualEntryId = "gone" } } };

        Placement placement = Attribute([], journal, Commit("a1", "portal", Monday.AddHours(9.5))).Placements.Single();

        ItShouldBeAnOrphanAgain();

        void ItShouldBeAnOrphanAgain() => placement.ShouldSatisfyAllConditions(
            () => placement.Place.ShouldBe(CandidatePlace.Unattributed),
            () => placement.AttachedManualEntryId.ShouldBeNull());
    }

    [Test]
    public void ACommitWasAttachedToATargetOutsideThePeriod()
    {
        TimesheetPeriod november = new(2026, 11);
        DateOnly december = new(2026, 12, 3);
        Activity block = TestData.AgentBlock("s1", "portal", Monday.AddHours(9), 60);
        Journal journal = new()
        {
            ManualEntries = [new ManualEntry { Id = "m1", Date = december }],
            Overrides = { [$"agent:copilot-cli:s9:20261203T090000@{december:yyyy-MM-dd}"] = new ActivityOverride { Entry = "e1" } },
            Candidates =
            {
                ["commit:a1"] = new CandidateOverride { ManualEntryId = "m1" },
                ["commit:a2"] = new CandidateOverride { EntryId = "e1" },
            },
        };

        AttributionResult result = CandidateAttribution.Attribute([block], [Commit("a1", "portal", Monday.AddHours(9.5)), Commit("a2", "portal", Monday.AddHours(9.75))], IdleGap,
            TimeZoneInfo.Utc, choices: AttributionChoices.From(journal, Names(), november, [block]));

        ItShouldIgnoreBothAndAttributeThemAutomatically();

        void ItShouldIgnoreBothAndAttributeThemAutomatically() => result.Placements.ShouldAllBe(placement => placement.Place == CandidatePlace.ByTime && placement.BlockId == block.Id);
    }

    [Test]
    public void ACommitWasAttachedToAnEntryOfThePeriod()
    {
        TimesheetPeriod november = new(2026, 11);
        Activity block = TestData.AgentBlock("s1", "portal", Monday.AddHours(9), 60);
        Journal journal = new()
        {
            Overrides = { [block.Id] = new ActivityOverride { Entry = "e1" } },
            Candidates = { ["commit:a1"] = new CandidateOverride { EntryId = "e1" } },
        };

        AttributionResult result = CandidateAttribution.Attribute([block], [Commit("a1", "portal", Monday.AddHours(9.5))], IdleGap,
            TimeZoneInfo.Utc, choices: AttributionChoices.From(journal, Names(), november, [block]));

        ItShouldBeAttachedToTheEntry();

        void ItShouldBeAttachedToTheEntry() => result.Placements.Single().AttachedEntryId.ShouldBe("e1");
    }

    [Test]
    public void ACommitIsNotRelevantAndAlsoAttached()
    {
        Journal journal = new()
        {
            ManualEntries = [new ManualEntry { Id = "m1", Date = DateOnly.FromDateTime(Monday) }],
            Candidates = { ["commit:a1"] = new CandidateOverride { NotRelevant = true, ManualEntryId = "m1" } },
        };

        Placement placement = Attribute([], journal, Commit("a1", "portal", Monday.AddHours(9.5))).Placements.Single();

        ItShouldStayNotRelevant();

        void ItShouldStayNotRelevant() => placement.Place.ShouldBe(CandidatePlace.NotRelevant);
    }

    [Test]
    public void ACommitMadeIntoAManualEntryIsAlsoAttachedSomewhere()
    {
        Activity block = TestData.AgentBlock("s1", "portal", Monday.AddHours(9), 60);
        Journal journal = new()
        {
            ManualEntries = [new ManualEntry { Id = "m1", Date = DateOnly.FromDateTime(Monday), Candidates = ["commit:a1"] }],
            Candidates = { ["commit:a1"] = new CandidateOverride { BlockId = block.Id } },
        };

        Placement placement = Attribute([block], journal, Commit("a1", "portal", Monday.AddHours(9.5))).Placements.Single();

        ItShouldStayInTheManualEntryItMade();

        void ItShouldStayInTheManualEntryItMade() => placement.Place.ShouldBe(CandidatePlace.InEntry);
    }

    [Test]
    public void AnOverrideWithNoTargetIsEmpty()
    {
        CandidateOverride choice = new();

        ItShouldBeEmpty();

        void ItShouldBeEmpty() => choice.IsEmpty.ShouldBeTrue();
    }

    [Test]
    public void APullRequestIsMarkedNotRelevant()
    {
        Activity block = TestData.AgentBlock("s1", "portal", Monday.AddHours(9), 60) with { Branch = "feature/sso" };
        Journal journal = new() { Candidates = { ["pr:482"] = new CandidateOverride { NotRelevant = true } } };
        PullRequest pullRequest = new() { Id = 482, Title = "Bump packages", CreatedAt = Stamp(Monday.AddHours(9.5)), ProjectKey = "portal", SourceBranch = "feature/sso" };

        AttributionResult result = CandidateAttribution.Attribute([block], [], IdleGap, TimeZoneInfo.Utc, [pullRequest], AttributionChoices.From(journal, Names()));

        ItShouldDescribeNothing();
        ItShouldNotBeAnOrphan();

        void ItShouldDescribeNothing() => result.Activities.Single().PullRequests.ShouldBeEmpty();

        void ItShouldNotBeAnOrphan() => result.ShouldSatisfyAllConditions(
            () => result.OrphanPullRequests.ShouldBeEmpty(),
            () => result.Placements.Single().Place.ShouldBe(CandidatePlace.NotRelevant));
    }

    [Test]
    public void AnOrphanBecameAManualEntry()
    {
        Journal journal = new() { ManualEntries = [new ManualEntry { Id = "e1", Date = DateOnly.FromDateTime(Monday), Candidates = ["commit:a1"] }] };
        Commit orphan = Commit("a1", "portal", Monday.AddHours(20));

        Placement converted = Attribute([], journal, orphan).Placements.Single();
        journal.ManualEntries.Clear();
        Placement afterDeleting = Attribute([], journal, orphan).Placements.Single();

        ItShouldLeaveTheUnattributedColumn();
        ItShouldComeBackWhenTheEntryIsDeleted();

        void ItShouldLeaveTheUnattributedColumn() => converted.ShouldSatisfyAllConditions(
            () => converted.Place.ShouldBe(CandidatePlace.InEntry),
            () => converted.EntryId.ShouldBe("e1"));

        void ItShouldComeBackWhenTheEntryIsDeleted() => afterDeleting.Place.ShouldBe(CandidatePlace.Unattributed);
    }

    [Test]
    public void TheBlockACommitWasMovedToIsGone()
    {
        Activity block = TestData.AgentBlock("s1", "portal", Monday.AddHours(9), 60);
        Journal journal = new() { Candidates = { ["commit:a1"] = new CandidateOverride { BlockId = "agent:copilot-cli:gone:20261109T090000" } } };

        Placement placement = Attribute([block], journal, Commit("a1", "portal", Monday.AddHours(9.5))).Placements.Single();

        ItShouldFallBackToTime();

        void ItShouldFallBackToTime() => placement.ShouldSatisfyAllConditions(
            () => placement.Place.ShouldBe(CandidatePlace.ByTime),
            () => placement.BlockId.ShouldBe(block.Id));
    }

    private static AttributionResult Attribute(IReadOnlyList<Activity> blocks, Journal journal, params Commit[] commits) =>
        CandidateAttribution.Attribute(blocks, commits, IdleGap, TimeZoneInfo.Utc, choices: AttributionChoices.From(journal, Names()));

    private static Dictionary<string, string> Names() => new(StringComparer.OrdinalIgnoreCase);

    private static DateTimeOffset Stamp(DateTime at) => new(at, TimeSpan.Zero);

    private static Commit Commit(string sha, string project, DateTime at) => new()
    {
        Sha = sha,
        Subject = "feat: add login",
        AuthoredAt = Stamp(at),
        ProjectKey = project,
    };
}
