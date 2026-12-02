using QuarterHour.Core.Configuration;
using QuarterHour.Core.Model;

namespace QuarterHour.Core.Timesheets;

/// <summary>
/// One agent session on one day, however many blocks it was split into. The row is (day, session ID): its time is the
/// sum of its blocks' time, not the span between the first start and the last end. Anything else (calendar events,
/// manual entries, agent work without a session ID) is a row of one.
/// </summary>
public sealed record SessionRow(IReadOnlyList<ActivityResult> Blocks)
{
    /// <summary>The first block, which stands for the row where one activity is needed (its id, its rule, its description).</summary>
    public ActivityResult Lead => Blocks[0];

    /// <summary>More than one block was folded into this row.</summary>
    public bool IsFolded => Blocks.Count > 1;

    public DateTime Start => Blocks.Min(block => block.Start);
    public DateTime End => Blocks.Max(block => block.End);

    /// <summary>The measured time of every block added up.</summary>
    public TimeSpan Raw => Blocks.Aggregate(TimeSpan.Zero, (sum, block) => sum + block.Raw);

    /// <summary>The time that counts (after overlaps and overrides) of every block added up.</summary>
    public TimeSpan Counted => Blocks.Aggregate(TimeSpan.Zero, (sum, block) => sum + block.Counted);

    public bool WasClipped => Blocks.Any(block => block.WasClipped);
    public bool HasOverride => Blocks.Any(block => block.Override is not null);
    public bool Contains(string pieceId) => Blocks.Any(block => block.PieceId == pieceId);
}

public static class SessionRows
{
    /// <summary>Whether an activity is a block of an agent session, which can be folded with the session's other blocks of the day.</summary>
    public static bool IsSessionBlock(ActivityResult item) =>
        item.Activity is { Source: ActivitySource.Agent, SessionId: { Length: > 0 } };

    /// <summary>
    /// Folds blocks of one session and day into one row, in the order of the first block of each. Blocks of different
    /// days are never folded, so a session spanning midnight is a row on each day.
    /// </summary>
    public static List<SessionRow> Fold(IEnumerable<ActivityResult> items)
    {
        List<SessionRow> rows = [];
        Dictionary<(DateOnly Date, string SessionId), List<ActivityResult>> sessions = [];
        foreach (ActivityResult item in items)
        {
            if (!IsSessionBlock(item))
            {
                rows.Add(new SessionRow([item]));
                continue;
            }

            (DateOnly, string) key = (item.Date, item.Activity.SessionId!);
            if (sessions.TryGetValue(key, out List<ActivityResult>? blocks))
            {
                blocks.Add(item);
                continue;
            }

            blocks = [item];
            sessions[key] = blocks;
            rows.Add(new SessionRow(blocks));
        }

        return rows;
    }

    /// <summary>Every block of the item's session on the item's day, left-out ones included, in time order. Any other activity is its own only block.</summary>
    public static List<ActivityResult> BlocksOf(ActivityResult item, IEnumerable<ActivityResult> activities)
    {
        if (!IsSessionBlock(item))
        {
            return [item];
        }

        List<ActivityResult> blocks = activities
            .Where(other => other.Date == item.Date && IsSessionBlock(other) && other.Activity.SessionId == item.Activity.SessionId)
            .DistinctBy(other => other.PieceId)
            .OrderBy(other => other.Start)
            .ToList();
        return blocks.Count == 0 ? [item] : blocks;
    }

    /// <summary>
    /// Changes the override of every block of the item's session on its day, so what is set on a row applies to all of
    /// it. <paramref name="change"/> is given each block's override and the block.
    /// </summary>
    public static void UpdateOverrides(Journal journal, ActivityResult item, IEnumerable<ActivityResult> activities, Action<ActivityOverride, ActivityResult> change)
    {
        foreach (ActivityResult block in BlocksOf(item, activities))
        {
            ActivityOverride current = journal.Overrides.GetValueOrDefault(block.PieceId) ?? journal.Overrides.GetValueOrDefault(block.Activity.Id) ?? new ActivityOverride();
            change(current, block);
            journal.Overrides.Remove(block.Activity.Id);
            if (current.IsEmpty)
            {
                journal.Overrides.Remove(block.PieceId);
            }
            else
            {
                journal.Overrides[block.PieceId] = current;
            }
        }
    }

    /// <summary>
    /// Sets the minutes of a whole row: the total is shared across its blocks in proportion to their measured time, so
    /// the blocks' minutes add up to exactly what was typed. Null puts every block back on its measured time.
    /// </summary>
    public static void SetMinutes(Journal journal, ActivityResult item, IEnumerable<ActivityResult> activities, int? total)
    {
        List<ActivityResult> blocks = BlocksOf(item, activities);
        int?[] shares = Share(total, blocks.Select(block => block.Raw).ToList());
        UpdateOverrides(journal, item, activities, (current, block) => current.Minutes = shares[blocks.FindIndex(other => other.PieceId == block.PieceId)]);
    }

    /// <summary>Shares whole minutes in proportion to the given times (largest remainder), so the shares add up to the total.</summary>
    public static int?[] Share(int? total, IReadOnlyList<TimeSpan> times)
    {
        if (total is not { } minutes)
        {
            return new int?[times.Count];
        }

        double sum = times.Sum(time => time.TotalMinutes);
        double[] exact = times.Select(time => sum > 0 ? minutes * time.TotalMinutes / sum : (double)minutes / times.Count).ToArray();
        int[] shares = exact.Select(value => (int)Math.Floor(value)).ToArray();
        int left = minutes - shares.Sum();
        foreach (int index in Enumerable.Range(0, shares.Length).OrderByDescending(index => exact[index] - shares[index]).ThenBy(index => index).Take(left))
        {
            shares[index]++;
        }

        return shares.Select(share => (int?)share).ToArray();
    }

    /// <summary>
    /// Sessions whose blocks of one day sit in different places: some in an entry and some out of it, or in more than
    /// one entry. Only blocks that count are looked at.
    /// </summary>
    public static IEnumerable<List<ActivityResult>> Split(IEnumerable<ActivityResult> activities) =>
        Fold(activities.Where(item => item.IsCounting && IsSessionBlock(item)))
            .Where(row => row.IsFolded && row.Blocks.Select(block => block.EntryId).Distinct().Count() > 1 && row.Blocks.Any(block => block.EntryId is not null))
            .Select(row => row.Blocks.ToList());

    /// <summary>
    /// The entry a split session joins: the one holding most of its time, and on a tie the one of its earliest block.
    /// </summary>
    public static string EntryForSplit(IReadOnlyList<ActivityResult> blocks) =>
        blocks
            .Where(block => block.EntryId is not null)
            .GroupBy(block => block.EntryId!)
            .Select(entry => (Entry: entry.Key, Time: entry.Aggregate(TimeSpan.Zero, (sum, block) => sum + block.Raw), First: entry.Min(block => block.Start)))
            .OrderByDescending(entry => entry.Time)
            .ThenBy(entry => entry.First)
            .First()
            .Entry;
}
