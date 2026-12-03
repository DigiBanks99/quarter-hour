using QuarterHour.Core.Configuration;
using QuarterHour.Core.Model;

namespace QuarterHour.Core.Timesheets;

/// <summary>What a segment of the day's bar stands for: a block of agent work, a meeting, or a manual entry with a start time.</summary>
public enum BarSegmentKind
{
    Session,
    Meeting,
    Manual,
}

/// <summary>One timed activity on the bar, clipped to its day. Overlapping segments sit on different lanes.</summary>
public sealed record BarSegment(ActivityResult Item, BarSegmentKind Kind, DateTime Start, DateTime End, int Lane);

/// <summary>Part of the working day where nothing that counts happened.</summary>
public sealed record BarGap(DateTime Start, DateTime End);

/// <summary>A whole hour on the bar, with a label every few hours.</summary>
public sealed record BarTick(DateTime At, bool IsLabelled);

/// <summary>
/// A day's sessions, meetings and gaps as one horizontal bar. It spans the configured work hours, widened to whole hours
/// to take in anything outside them.
/// </summary>
public sealed record DayBar(DateTime Start, DateTime End, IReadOnlyList<BarSegment> Segments, IReadOnlyList<BarGap> Gaps, IReadOnlyList<BarTick> Ticks, int Lanes)
{
    /// <summary>How far along the bar a moment is, from 0 to 100.</summary>
    public double Percent(DateTime at)
    {
        double total = (End - Start).TotalMinutes;
        return total <= 0 ? 0 : Math.Clamp((at - Start).TotalMinutes / total * 100, 0, 100);
    }

    /// <summary>How much of the bar a stretch of time takes, from 0 to 100.</summary>
    public double Width(DateTime from, DateTime to) => Math.Max(0, Percent(to) - Percent(from));
}

public static class DayBars
{
    /// <summary>The working day used when none is configured, or the configured one ends before it starts.</summary>
    public static readonly TimeOnly DefaultStart = new(8, 0);
    public static readonly TimeOnly DefaultEnd = new(17, 0);

    /// <summary>Gaps shorter than this are noise from rounding, not time that went unrecorded.</summary>
    private static readonly TimeSpan ShortestGap = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Lays out the day's timed activities. Untimed ones (all-day events, manual entries without a start) and empty ones
    /// are left off. Gaps are only found on a working day, and only activities that count close them.
    /// </summary>
    public static DayBar Build(DateOnly date, IEnumerable<ActivityResult> items, TargetSettings targets, bool isWorkDay)
    {
        (TimeOnly workStart, TimeOnly workEnd) = WorkHours(targets);
        DateTime dayStart = date.ToDateTime(TimeOnly.MinValue);
        DateTime dayEnd = dayStart.AddDays(1);
        DateTime workFrom = date.ToDateTime(workStart);
        DateTime workTo = date.ToDateTime(workEnd);

        List<(ActivityResult Item, DateTime Start, DateTime End)> timed = items
            .Where(item => item.Activity.IsTimed && !item.Activity.IsAllDay)
            .Select(item => (Item: item, Start: Max(item.Start, dayStart), End: Min(item.End, dayEnd)))
            .Where(item => item.End > item.Start)
            .OrderBy(item => item.Start)
            .ThenByDescending(item => item.End)
            .ToList();

        DateTime start = FloorHour(timed.Select(item => item.Start).Append(workFrom).Min());
        DateTime end = CeilHour(timed.Select(item => item.End).Append(workTo).Max(), dayEnd);

        List<BarSegment> segments = [];
        List<DateTime> laneEnds = [];
        foreach ((ActivityResult item, DateTime from, DateTime to) in timed)
        {
            int lane = laneEnds.FindIndex(laneEnd => laneEnd <= from);
            if (lane < 0)
            {
                laneEnds.Add(to);
                lane = laneEnds.Count - 1;
            }
            else
            {
                laneEnds[lane] = to;
            }

            segments.Add(new BarSegment(item, KindOf(item), from, to, lane));
        }

        List<BarGap> gaps = isWorkDay
            ? Gaps(workFrom, workTo, segments.Where(segment => segment.Item.IsCounting))
            : [];
        return new DayBar(start, end, segments, gaps, Ticks(start, end), Math.Max(1, laneEnds.Count));
    }

    /// <summary>The configured work hours, or the default ones when they are missing or end before they start.</summary>
    public static (TimeOnly Start, TimeOnly End) WorkHours(TargetSettings targets) =>
        targets.WorkDayStart < targets.WorkDayEnd ? (targets.WorkDayStart, targets.WorkDayEnd) : (DefaultStart, DefaultEnd);

    private static BarSegmentKind KindOf(ActivityResult item) => item.Activity.Source switch
    {
        ActivitySource.Calendar => BarSegmentKind.Meeting,
        ActivitySource.Manual => BarSegmentKind.Manual,
        _ => BarSegmentKind.Session,
    };

    private static List<BarGap> Gaps(DateTime from, DateTime to, IEnumerable<BarSegment> busy)
    {
        List<BarGap> gaps = [];
        DateTime cursor = from;
        foreach (BarSegment segment in busy.OrderBy(segment => segment.Start))
        {
            if (segment.Start >= to)
            {
                break;
            }

            if (segment.Start - cursor >= ShortestGap)
            {
                gaps.Add(new BarGap(cursor, segment.Start));
            }

            cursor = Max(cursor, segment.End);
            if (cursor >= to)
            {
                return gaps;
            }
        }

        if (to - cursor >= ShortestGap)
        {
            gaps.Add(new BarGap(cursor, to));
        }

        return gaps;
    }

    /// <summary>A tick on every hour; a label every two hours on a short day and every three on a long one.</summary>
    private static List<BarTick> Ticks(DateTime start, DateTime end)
    {
        int hours = (int)Math.Round((end - start).TotalHours);
        int step = hours <= 12 ? 2 : 3;
        List<BarTick> ticks = [];
        for (DateTime at = start; at <= end; at = at.AddHours(1))
        {
            int hour = at.Date > start.Date ? 24 : at.Hour;
            ticks.Add(new BarTick(at, hour % step == 0));
        }

        return ticks;
    }

    private static DateTime FloorHour(DateTime at) => new(at.Year, at.Month, at.Day, at.Hour, 0, 0, at.Kind);

    private static DateTime CeilHour(DateTime at, DateTime limit)
    {
        DateTime floor = FloorHour(at);
        DateTime ceil = floor == at ? floor : floor.AddHours(1);
        return Min(ceil, limit);
    }

    private static DateTime Min(DateTime left, DateTime right) => left < right ? left : right;
    private static DateTime Max(DateTime left, DateTime right) => left > right ? left : right;
}
