using QuarterHour.Core.Model;

namespace QuarterHour.Core.Timesheets;

/// <summary>
/// The commits and pull requests a day's page offers to attach: the day's unattributed candidates, those of the
/// calendar day before (late-evening work shows up the morning after), and the ones the user marked not relevant on
/// either day, so a mistaken click can be undone.
/// </summary>
/// <param name="Today">Unattributed candidates made on the day, oldest first.</param>
/// <param name="FromDayBefore">Unattributed candidates made on the previous calendar day, oldest first. Earlier orphans are reached by opening their own day.</param>
/// <param name="NotRelevant">Candidates of either day the user marked not relevant, oldest first.</param>
public sealed record DayTray(IReadOnlyList<Placement> Today, IReadOnlyList<Placement> FromDayBefore, IReadOnlyList<Placement> NotRelevant)
{
    /// <summary>Whether there is nothing to show: no tray appears then.</summary>
    public bool IsEmpty => Today.Count == 0 && FromDayBefore.Count == 0 && NotRelevant.Count == 0;

    /// <summary>Whether something waits to be attached or dismissed (the "Not relevant" section alone does not).</summary>
    public bool HasWaiting => Today.Count > 0 || FromDayBefore.Count > 0;

    public static DayTray For(IEnumerable<Placement> candidates, DateOnly day, TimeZoneInfo timeZone)
    {
        DateOnly before = day.AddDays(-1);
        List<(Placement Candidate, DateOnly Day)> dated = [.. candidates.OrderBy(candidate => candidate.At).Select(candidate => (candidate, candidate.Day(timeZone)))];
        return new DayTray(
            Pick(candidate => candidate.IsUnattributed, day),
            Pick(candidate => candidate.IsUnattributed, before),
            [.. dated.Where(pair => pair.Candidate.Place == CandidatePlace.NotRelevant && (pair.Day == day || pair.Day == before)).Select(pair => pair.Candidate)]);

        List<Placement> Pick(Func<Placement, bool> wanted, DateOnly on) => [.. dated.Where(pair => pair.Day == on && wanted(pair.Candidate)).Select(pair => pair.Candidate)];
    }
}
