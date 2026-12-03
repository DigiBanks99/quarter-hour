using QuarterHour.Core.Model;
using QuarterHour.Core.Timesheets;

namespace QuarterHour.Core.Tests.Timesheets;

public sealed class DayTrayTests
{
    private static readonly DateOnly Tuesday = new(2026, 11, 10);
    private static readonly DateTime Monday = new(2026, 11, 9);
    private static readonly TimeZoneInfo Johannesburg = TimeZoneInfo.FindSystemTimeZoneById("Africa/Johannesburg");

    [Test]
    public void ADayWithTwoOrphansListsBothUnderToday()
    {
        Placement[] candidates = [Commit("b2", Tuesday.ToDateTime(new TimeOnly(15, 0))), Commit("a1", Tuesday.ToDateTime(new TimeOnly(9, 0)))];

        DayTray tray = DayTray.For(candidates, Tuesday, TimeZoneInfo.Utc);

        ItShouldListThemOldestFirst();
        ItShouldHaveNothingFromTheDayBefore();
        ItShouldHaveNothingNotRelevant();
        ItShouldShowTheTray();

        void ItShouldListThemOldestFirst() => tray.Today.Select(candidate => candidate.Key).ShouldBe(["commit:a1", "commit:b2"]);

        void ItShouldHaveNothingFromTheDayBefore() => tray.FromDayBefore.ShouldBeEmpty();

        void ItShouldHaveNothingNotRelevant() => tray.NotRelevant.ShouldBeEmpty();

        void ItShouldShowTheTray() => tray.IsEmpty.ShouldBeFalse();
    }

    [Test]
    public void AnOrphanFromNineInTheEveningTheDayBeforeShowsUnderFromTheDayBefore()
    {
        DayTray tray = DayTray.For([Commit("a1", Monday.AddHours(21))], Tuesday, TimeZoneInfo.Utc);

        ItShouldListItFromTheDayBefore();
        ItShouldNotListItToday();
        ItShouldSayThereIsSomethingWaiting();

        void ItShouldListItFromTheDayBefore() => tray.FromDayBefore.Select(candidate => candidate.Key).ShouldBe(["commit:a1"]);

        void ItShouldNotListItToday() => tray.Today.ShouldBeEmpty();

        void ItShouldSayThereIsSomethingWaiting() => tray.HasWaiting.ShouldBeTrue();
    }

    [Test]
    public void ADayWithNoOrphansHasNoTray()
    {
        DayTray tray = DayTray.For([], Tuesday, TimeZoneInfo.Utc);

        ItShouldBeEmpty();
        ItShouldHaveNothingWaiting();

        void ItShouldBeEmpty() => tray.IsEmpty.ShouldBeTrue();

        void ItShouldHaveNothingWaiting() => tray.HasWaiting.ShouldBeFalse();
    }

    [Test]
    public void CandidatesThatAreAlreadyPlacedAreNotInTheTray()
    {
        DateTime at = Tuesday.ToDateTime(new TimeOnly(10, 0));
        Placement[] candidates =
        [
            Commit("claimed", at, CandidatePlace.Claimed),
            Commit("bytime", at, CandidatePlace.ByTime),
            Commit("moved", at, CandidatePlace.Moved),
            Commit("inentry", at, CandidatePlace.InEntry),
        ];

        DayTray tray = DayTray.For(candidates, Tuesday, TimeZoneInfo.Utc);

        ItShouldHaveNothingToAttach();
        ItShouldShowNoTray();

        void ItShouldHaveNothingToAttach() => tray.HasWaiting.ShouldBeFalse();

        void ItShouldShowNoTray() => tray.IsEmpty.ShouldBeTrue();
    }

    [Test]
    public void OnlyThePreviousCalendarDayCounts()
    {
        Placement[] candidates =
        [
            Commit("twodaysago", Monday.AddDays(-1).AddHours(21)),
            Commit("lastweek", Monday.AddDays(-7).AddHours(21)),
            Commit("tomorrow", Tuesday.AddDays(1).ToDateTime(new TimeOnly(8, 0))),
        ];

        DayTray tray = DayTray.For(candidates, Tuesday, TimeZoneInfo.Utc);

        ItShouldIgnoreEarlierOrphans();
        ItShouldIgnoreLaterOrphans();

        void ItShouldIgnoreEarlierOrphans() => tray.FromDayBefore.ShouldBeEmpty();

        void ItShouldIgnoreLaterOrphans()
        {
            tray.Today.ShouldBeEmpty();
            tray.IsEmpty.ShouldBeTrue();
        }
    }

    [Test]
    public void TheDayChangesAtLocalMidnightNotUtcMidnight()
    {
        // 23:30 UTC on Monday is 01:30 on Tuesday in Johannesburg; 21:30 UTC on Monday is 23:30 that Monday.
        Placement[] candidates = [Commit("late", Monday.AddHours(23.5)), Commit("evening", Monday.AddHours(21.5))];

        DayTray tray = DayTray.For(candidates, Tuesday, Johannesburg);

        ItShouldCountTheLateOneAsToday();
        ItShouldCountTheEveningOneAsTheDayBefore();

        void ItShouldCountTheLateOneAsToday() => tray.Today.Select(candidate => candidate.Key).ShouldBe(["commit:late"]);

        void ItShouldCountTheEveningOneAsTheDayBefore() => tray.FromDayBefore.Select(candidate => candidate.Key).ShouldBe(["commit:evening"]);
    }

    [Test]
    public void TheLastMinuteOfTheDayBeforeAndTheFirstOfTheDayAreOnTheirOwnSides()
    {
        Placement[] candidates = [Commit("last", Monday.AddHours(23).AddMinutes(59)), Commit("first", Tuesday.ToDateTime(TimeOnly.MinValue))];

        DayTray tray = DayTray.For(candidates, Tuesday, TimeZoneInfo.Utc);

        ItShouldPutTheLastMinuteInTheDayBefore();
        ItShouldPutMidnightInToday();

        void ItShouldPutTheLastMinuteInTheDayBefore() => tray.FromDayBefore.Select(candidate => candidate.Key).ShouldBe(["commit:last"]);

        void ItShouldPutMidnightInToday() => tray.Today.Select(candidate => candidate.Key).ShouldBe(["commit:first"]);
    }

    [Test]
    public void ANotRelevantCandidateLeavesTheListsAndWaitsToBeRestored()
    {
        Placement[] candidates =
        [
            Commit("today", Tuesday.ToDateTime(new TimeOnly(10, 0)), CandidatePlace.NotRelevant),
            Commit("before", Monday.AddHours(21), CandidatePlace.NotRelevant),
            Commit("old", Monday.AddDays(-5), CandidatePlace.NotRelevant),
            Commit("waiting", Tuesday.ToDateTime(new TimeOnly(11, 0))),
        ];

        DayTray tray = DayTray.For(candidates, Tuesday, TimeZoneInfo.Utc);

        ItShouldListTheDismissedOnesOfBothDaysOldestFirst();
        ItShouldKeepThemOutOfTheWaitingLists();
        ItShouldNotListDismissedOnesOfOtherDays();

        void ItShouldListTheDismissedOnesOfBothDaysOldestFirst() => tray.NotRelevant.Select(candidate => candidate.Key).ShouldBe(["commit:before", "commit:today"]);

        void ItShouldKeepThemOutOfTheWaitingLists()
        {
            tray.Today.Select(candidate => candidate.Key).ShouldBe(["commit:waiting"]);
            tray.FromDayBefore.ShouldBeEmpty();
        }

        void ItShouldNotListDismissedOnesOfOtherDays() => tray.NotRelevant.ShouldNotContain(candidate => candidate.Key == "commit:old");
    }

    [Test]
    public void OnlyDismissedCandidatesStillShowTheTrayButNothingWaits()
    {
        DayTray tray = DayTray.For([Commit("today", Tuesday.ToDateTime(new TimeOnly(10, 0)), CandidatePlace.NotRelevant)], Tuesday, TimeZoneInfo.Utc);

        ItShouldStillOfferARestore();
        ItShouldHaveNothingWaiting();

        void ItShouldStillOfferARestore() => tray.IsEmpty.ShouldBeFalse();

        void ItShouldHaveNothingWaiting() => tray.HasWaiting.ShouldBeFalse();
    }

    [Test]
    public void APullRequestIsFiledByTheDayItWasCreated()
    {
        Placement pullRequest = new()
        {
            Key = "pr:482",
            PullRequest = new PullRequest { Id = 482, Title = "Add SSO login", CreatedAt = new DateTimeOffset(Monday.AddHours(22), TimeSpan.Zero), ProjectKey = "portal-api" },
            Place = CandidatePlace.Unattributed,
        };

        DayTray tray = DayTray.For([pullRequest], Tuesday, TimeZoneInfo.Utc);

        ItShouldListItFromTheDayBefore();

        void ItShouldListItFromTheDayBefore() => tray.FromDayBefore.Select(candidate => candidate.Key).ShouldBe(["pr:482"]);
    }

    private static Placement Commit(string sha, DateTime utc, CandidatePlace place = CandidatePlace.Unattributed) => new()
    {
        Key = "commit:" + sha,
        Commit = new Commit { Sha = sha, Subject = "feat: " + sha, AuthoredAt = new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Unspecified), TimeSpan.Zero), ProjectKey = "portal-api" },
        Place = place,
    };
}
