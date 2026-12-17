namespace QuarterHour.Core.Configuration;

/// <summary>
/// The user's corrections and additions: per-activity overrides, per-day notes and locations, and manual entries.
/// </summary>
public sealed class Journal
{
    /// <summary>Keyed by activity id (or activity piece id for activities that span several days).</summary>
    public Dictionary<string, ActivityOverride> Overrides { get; set; } = [];

    /// <summary>Keyed by date as yyyy-MM-dd.</summary>
    public Dictionary<string, DayOverride> Days { get; set; } = [];

    public List<ManualEntry> ManualEntries { get; set; } = [];

    /// <summary>Changes made to whole timesheet lines (such as the day's description of agent work), keyed by line id.</summary>
    public Dictionary<string, LineOverride> Lines { get; set; } = [];

    /// <summary>Where commits and pull requests go instead of where attribution put them, keyed like "commit:&lt;sha&gt;" or "pr:&lt;id&gt;".</summary>
    public Dictionary<string, CandidateOverride> Candidates { get; set; } = [];

    /// <summary>How each entry (<see cref="ActivityOverride.Entry"/>) is described, keyed by entry id.</summary>
    public Dictionary<string, EntryOverride> Entries { get; set; } = [];

    /// <summary>
    /// The project an agent session counts as, instead of what the automatic rule decides: a project key, keyed by
    /// session ID. It applies on every day the session spans; removing the entry brings the automatic rule back.
    /// </summary>
    public Dictionary<string, string> CountedAs { get; set; } = [];

    public static string DayKey(DateOnly date) => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public DayOverride? FindDay(DateOnly date) => Days.GetValueOrDefault(DayKey(date));

    public Journal Normalize()
    {
        Overrides ??= [];
        Days ??= [];
        ManualEntries ??= [];
        Lines ??= [];
        Candidates ??= [];
        Entries ??= [];
        CountedAs ??= [];
        foreach (ManualEntry entry in ManualEntries)
        {
            entry.Candidates ??= [];
        }

        foreach (EntryOverride entry in Entries.Values)
        {
            entry.Unticked ??= [];
            entry.Dismissed ??= [];
        }

        return this;
    }
}

public sealed class LineOverride
{
    public string? Description { get; set; }
    public string? Sentiment { get; set; }
    public string? Ticket { get; set; }

    /// <summary>Replaces the line's logged (rounded) minutes.</summary>
    public int? Minutes { get; set; }

    public bool IsEmpty => string.IsNullOrWhiteSpace(Description) && string.IsNullOrWhiteSpace(Sentiment) && string.IsNullOrWhiteSpace(Ticket) && Minutes is null;
}

/// <summary>
/// A commit or pull request attached to somewhere other than where attribution put it, or marked not relevant. At most
/// one target is set; journals written before entries and manual entries could be targets hold only a block.
/// </summary>
public sealed class CandidateOverride
{
    /// <summary>The block of agent work (activity id) it describes instead.</summary>
    public string? BlockId { get; set; }

    /// <summary>The entry (<see cref="ActivityOverride.Entry"/>) it describes instead.</summary>
    public string? EntryId { get; set; }

    /// <summary>The manual entry (<see cref="ManualEntry.Id"/>) it describes instead.</summary>
    public string? ManualEntryId { get; set; }

    /// <summary>It describes nothing.</summary>
    public bool NotRelevant { get; set; }

    public bool IsEmpty => BlockId is null && EntryId is null && ManualEntryId is null && !NotRelevant;
}

/// <summary>
/// What the user decided about an entry: its category and location (the drop target's when the entry was made), how it
/// is described (the titles left out, or a description of its own) and which warnings they dismissed.
/// </summary>
public sealed class EntryOverride
{
    /// <summary>
    /// The category the entry is logged under, for its whole life. Null for an entry made before entries kept
    /// one: it takes the category with the most time.
    /// </summary>
    public string? CategoryId { get; set; }

    /// <summary>The location the entry is logged at, for its whole life. Null for an entry made before entries kept one.</summary>
    public string? Location { get; set; }

    /// <summary>
    /// The kinds of mix (<see cref="Timesheets.EntryWarningKind"/> names) present when the user dismissed the entry's
    /// warning. The warning returns only when a kind not listed appears.
    /// </summary>
    public List<string> Dismissed { get; set; } = [];

    /// <summary>
    /// The messages that stay out of the description (each <see cref="Timesheets.EntryTitle.Key"/>, such as
    /// "portal: Fix filters"). The time of the work behind them still counts.
    /// </summary>
    public List<string> Unticked { get; set; } = [];

    /// <summary>Replaces the description made from the ticked titles.</summary>
    public string? Description { get; set; }

    public bool IsEmpty => Unticked.Count == 0 && string.IsNullOrWhiteSpace(Description) && CategoryId is null && string.IsNullOrWhiteSpace(Location) && Dismissed.Count == 0;
}

public sealed class ActivityOverride
{
    /// <summary>true excludes the activity, false forces it in even when a rule filtered it out.</summary>
    public bool? Excluded { get; set; }

    public string? CategoryId { get; set; }
    public string? Location { get; set; }
    public string? Description { get; set; }

    /// <summary>
    /// The pull request titles and commit subjects of agent work its description leaves out (see
    /// <see cref="Model.AgentWork.Parts(Model.Activity, IEnumerable{string}?)"/>), kept on every block of its session.
    /// Null when every one is said; never all of them, since a session with nothing ticked says everything. An entry
    /// the activity is grouped into keeps its own (<see cref="EntryOverride.Unticked"/>).
    /// </summary>
    public List<string>? Unticked { get; set; }

    /// <summary>Replaces the measured minutes (before rounding).</summary>
    public int? Minutes { get; set; }

    /// <summary>
    /// The timesheet entry the user grouped this activity into. Agent blocks and manual entries of one day and category
    /// sharing an entry leave their usual lines and are logged together, as one line, rounded on their own
    /// (see <see cref="Timesheets.Entries"/>).
    /// </summary>
    public string? Entry { get; set; }

    public bool IsEmpty => Excluded is null && CategoryId is null && Location is null && Description is null && Unticked is not { Count: > 0 } && Minutes is null && Entry is null;
}

public sealed class DayOverride
{
    public string? Location { get; set; }
    public string? Note { get; set; }

    public bool IsEmpty => string.IsNullOrWhiteSpace(Location) && string.IsNullOrWhiteSpace(Note);
}

/// <summary>Time the sources can't see, such as work without an agent, travel or a workshop.</summary>
public sealed class ManualEntry
{
    public string Id { get; set; } = WorkspaceConfig.NewId();
    public DateOnly Date { get; set; }

    /// <summary>When set, the entry occupies that part of the day and wins any overlap.</summary>
    public TimeOnly? Start { get; set; }

    public int Minutes { get; set; }
    public string? CategoryId { get; set; }
    public string? Location { get; set; }
    public string Description { get; set; } = "";

    /// <summary>The unattributed commits and pull requests this entry was made from, which leave the Unattributed column while it exists.</summary>
    public List<string> Candidates { get; set; } = [];
}
