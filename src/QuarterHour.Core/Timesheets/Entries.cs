using QuarterHour.Core.Configuration;
using QuarterHour.Core.Model;

namespace QuarterHour.Core.Timesheets;

/// <summary>
/// What may be grouped into an entry: any activities of one day, whatever their project, category or source (calendar
/// events included). An entry has one category and one location for its whole life, taken from the activity it was made
/// on (the drop target) and kept in the journal; dropping onto an entry keeps the entry's.
/// </summary>
public static class Entries
{
    /// <summary>Why an activity can't be in an entry at all, or null when it can.</summary>
    public static string? WhyNot(ActivityResult item) => item.IsCounting ? null : "It's left out";

    /// <summary>Why two activities can't share an entry, or null when they can. Only the day matters.</summary>
    public static string? WhyNotTogether(ActivityResult item, ActivityResult other)
    {
        if (WhyNot(item) is { } reason)
        {
            return reason;
        }

        if (WhyNot(other) is { } otherReason)
        {
            return otherReason;
        }

        if (item.PieceId == other.PieceId)
        {
            return "It's the same activity";
        }

        if (SessionRows.IsSessionBlock(item) && SessionRows.IsSessionBlock(other) && item.Date == other.Date && item.Activity.SessionId == other.Activity.SessionId)
        {
            return "It's the same session";
        }

        return item.Date != other.Date ? "Entries stay within one day" : null;
    }

    /// <summary>
    /// The location of an entry made before entries kept their own: the first of its activities' locations in
    /// <paramref name="entryOrder"/>, with locations outside the order last.
    /// </summary>
    public static string LocationOf(IEnumerable<string> locations, IReadOnlyList<string> entryOrder) =>
        locations.OrderBy(location => Rank(location, entryOrder) is var rank and >= 0 ? rank : int.MaxValue).First();

    /// <summary>
    /// Puts <paramref name="item"/> in <paramref name="target"/>'s entry, or in a new entry with it that takes the
    /// target's category and location. Check <see cref="WhyNotTogether"/> first. Leaving another entry may break that
    /// one up. Returns the entry's id.
    /// </summary>
    public static string Join(Journal journal, ActivityResult item, ActivityResult target, IEnumerable<ActivityResult> activities)
    {
        List<ActivityResult> day = activities.Where(other => other.Date == item.Date).ToList();
        string entry = target.EntryId ?? WorkspaceConfig.NewId();
        List<ActivityResult> moving = SessionRows.BlocksOf(item, day).Where(block => block.IsCounting && block.EntryId != entry).ToList();
        foreach (ActivityResult block in moving.Where(block => block.EntryId is not null))
        {
            TakeOut(journal, block, day);
        }

        if (target.EntryId is null)
        {
            foreach (ActivityResult block in SessionRows.BlocksOf(target, day).Where(block => block.IsCounting))
            {
                SetEntry(journal, block, entry);
            }

            EntryOverride made = journal.Entries.GetValueOrDefault(entry) ?? new EntryOverride();
            made.CategoryId = target.CategoryId;
            made.Location = target.Location.Name;
            journal.Entries[entry] = made;
        }

        foreach (ActivityResult block in moving)
        {
            SetEntry(journal, block, entry);
        }

        return entry;
    }

    /// <summary>
    /// Brings a session's blocks of a day that sit in different places into one entry (see
    /// <see cref="SessionRows.EntryForSplit"/>). Returns whether the journal changed, so it is written once.
    /// </summary>
    public static bool MergeSplitSessions(Journal journal, IEnumerable<ActivityResult> activities)
    {
        List<ActivityResult> all = activities.ToList();
        bool changed = false;
        foreach (List<ActivityResult> blocks in SessionRows.Split(all).ToList())
        {
            string entry = SessionRows.EntryForSplit(blocks);
            List<ActivityResult> day = all.Where(other => other.Date == blocks[0].Date).ToList();
            foreach (ActivityResult block in blocks.Where(block => block.EntryId != entry))
            {
                if (block.EntryId is not null)
                {
                    TakeOut(journal, block, day);
                }

                SetEntry(journal, block, entry);
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>
    /// Moves an entry to another category and location. Null leaves a part as it is, and
    /// <paramref name="categoryId"/> is kept as the entry's own even when no member has it.
    /// </summary>
    public static void Recategorise(Journal journal, string entry, string? categoryId, string? location)
    {
        if (categoryId is null && string.IsNullOrWhiteSpace(location))
        {
            return;
        }

        EntryOverride change = journal.Entries.GetValueOrDefault(entry) ?? new EntryOverride();
        change.CategoryId = categoryId ?? change.CategoryId;
        change.Location = string.IsNullOrWhiteSpace(location) ? change.Location : location;
        journal.Entries[entry] = change;
    }

    /// <summary>
    /// Dismisses an entry's warning: stores the kinds of mix there are now, so the marker only returns when a kind not
    /// stored appears. No reason is asked for, and kinds that go away are never forgotten.
    /// </summary>
    public static void Dismiss(Journal journal, string entry, IEnumerable<EntryWarningKind> present)
    {
        if (!present.Any())
        {
            return;
        }

        EntryOverride change = journal.Entries.GetValueOrDefault(entry) ?? new EntryOverride();
        foreach (EntryWarningKind kind in present)
        {
            if (!change.Dismissed.Contains(kind.ToString()))
            {
                change.Dismissed.Add(kind.ToString());
            }
        }

        journal.Entries[entry] = change;
    }

    /// <summary>
    /// Takes an activity, and the rest of its session that day, out of its entry; an entry left with one row is broken up.
    /// </summary>
    public static void TakeOut(Journal journal, ActivityResult item, IEnumerable<ActivityResult> activities)
    {
        if ((item.EntryId ?? item.Override?.Entry) is not { } entry)
        {
            return;
        }

        List<ActivityResult> all = activities.ToList();
        List<ActivityResult> leaving = SessionRows.BlocksOf(item, all).Where(block => (block.EntryId ?? block.Override?.Entry) == entry).ToList();
        foreach (ActivityResult block in leaving)
        {
            SetEntry(journal, block, null);
        }

        List<ActivityResult> rest = Members(entry, all).Where(other => leaving.All(block => block.PieceId != other.PieceId)).ToList();
        if (SessionRows.Fold(rest.Where(other => other.EntryId == entry)).Count <= 1)
        {
            BreakUp(journal, entry, rest);
        }
    }

    /// <summary>
    /// Clears what the activity dialog edits (exclusion, category, location, description and minutes) from an
    /// activity's override. The entry it was grouped into is kept; the override goes only when nothing is left.
    /// </summary>
    public static void ResetActivity(Journal journal, ActivityResult item)
    {
        ActivityOverride? current = journal.Overrides.GetValueOrDefault(item.PieceId) ?? journal.Overrides.GetValueOrDefault(item.Activity.Id);
        journal.Overrides.Remove(item.Activity.Id);
        journal.Overrides.Remove(item.PieceId);
        if (current?.Entry is not { } entry)
        {
            return;
        }

        journal.Overrides[item.PieceId] = new ActivityOverride { Entry = entry };
    }

    /// <summary>Puts every activity of an entry back on its usual line and forgets how the entry was described.</summary>
    public static void BreakUp(Journal journal, string entry, IEnumerable<ActivityResult> activities)
    {
        foreach (ActivityResult member in Members(entry, activities))
        {
            SetEntry(journal, member, null);
        }

        journal.Entries.Remove(entry);
        foreach (string key in journal.Lines.Keys.Where(key => key.EndsWith($":entry:{entry}", StringComparison.Ordinal)).ToList())
        {
            journal.Lines.Remove(key);
        }
    }

    /// <summary>
    /// Saves how an entry is described: the messages that stay out (<see cref="EntryTitle.Key"/>), and the user's own
    /// description (null or blank to use the ticked messages). A description written on the entry's line before is dropped, so this one
    /// is what the timesheet says; the line's other changes, such as its ticket, are kept.
    /// </summary>
    public static void Describe(Journal journal, string entry, IEnumerable<string> unticked, string? description)
    {
        EntryOverride change = journal.Entries.GetValueOrDefault(entry) ?? new EntryOverride();
        change.Unticked = unticked.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        change.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (change.IsEmpty)
        {
            journal.Entries.Remove(entry);
        }
        else
        {
            journal.Entries[entry] = change;
        }

        foreach ((string key, LineOverride line) in journal.Lines.Where(pair => pair.Key.EndsWith($":entry:{entry}", StringComparison.Ordinal)).ToList())
        {
            line.Description = null;
            if (line.IsEmpty)
            {
                journal.Lines.Remove(key);
            }
        }
    }

    /// <summary>The activities grouped into an entry, including those that no longer qualify for it.</summary>
    private static IEnumerable<ActivityResult> Members(string entry, IEnumerable<ActivityResult> activities) =>
        activities.Where(other => other.EntryId == entry || other.Override?.Entry == entry).DistinctBy(other => other.PieceId);

    /// <summary>Activity overrides are kept per piece, replacing one kept for the whole activity.</summary>
    private static void SetEntry(Journal journal, ActivityResult item, string? entry)
    {
        ActivityOverride current = journal.Overrides.GetValueOrDefault(item.PieceId) ?? journal.Overrides.GetValueOrDefault(item.Activity.Id) ?? new ActivityOverride();
        current.Entry = entry;
        journal.Overrides.Remove(item.Activity.Id);
        if (current.IsEmpty)
        {
            journal.Overrides.Remove(item.PieceId);
        }
        else
        {
            journal.Overrides[item.PieceId] = current;
        }
    }

    private static int Rank(string location, IReadOnlyList<string> entryOrder)
    {
        for (int index = 0; index < entryOrder.Count; index++)
        {
            if (string.Equals(entryOrder[index], location, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return -1;
    }
}
