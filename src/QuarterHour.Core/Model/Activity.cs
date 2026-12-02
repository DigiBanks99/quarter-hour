namespace QuarterHour.Core.Model;

public enum ActivitySource
{
    Calendar,
    Agent,
    Manual,
}

/// <summary>
/// Something that took time: a calendar event, a block of agent coding work or a manual entry.
/// Times are local wall-clock times in the workspace's time zone.
/// </summary>
public sealed record Activity
{
    public required string Id { get; init; }
    public required ActivitySource Source { get; init; }
    public required DateTime Start { get; init; }
    public required DateTime End { get; init; }
    public required string Title { get; init; }

    /// <summary>What the mapping board groups by: a normalised subject for meetings, the project for agent work.</summary>
    public required string GroupKey { get; init; }

    public required string GroupLabel { get; init; }

    public bool IsAllDay { get; init; }

    /// <summary>Time-less activities (all-day events, manual entries without a start) don't occupy the timeline.</summary>
    public bool IsTimed { get; init; } = true;

    /// <summary>Minutes a time-less activity counts for.</summary>
    public int? FixedMinutes { get; init; }

    // Calendar
    public string? Organizer { get; init; }
    public string? OrganizerEmail { get; init; }
    public string? EventLocation { get; init; }
    public IReadOnlyList<string> Categories { get; init; } = [];
    public string? ShowAs { get; init; }
    public string? Response { get; init; }
    public bool IsOrganizer { get; init; }
    public int AttendeeCount { get; init; }
    public bool IsOnlineMeeting { get; init; }
    public bool IsRecurring { get; init; }
    public string? Sensitivity { get; init; }
    public bool IsCancelled { get; init; }

    // Agent
    public string? Agent { get; init; }
    public string? SessionId { get; init; }
    public string? SessionTitle { get; init; }

    /// <summary>The project's own name (repository or folder), before any friendly name.</summary>
    public string? ProjectName { get; init; }

    public string? ProjectPath { get; init; }
    public string? Repository { get; init; }
    public string? Branch { get; init; }

    /// <summary>
    /// The project key of the project the session ran in, when the session counts as another project
    /// (see <see cref="Timesheets.CountedAs"/>); null when it counts as the one it ran in. The group, project name and
    /// label of such a block are the counted-as project's.
    /// </summary>
    public string? RanInKey { get; init; }

    /// <summary>The label of the project the session ran in, set together with <see cref="RanInKey"/>.</summary>
    public string? RanInLabel { get; init; }

    public int MessageCount { get; init; }

    /// <summary>The commits attributed to this block of agent work, oldest first.</summary>
    public IReadOnlyList<Commit> Commits { get; init; } = [];

    /// <summary>Pull requests attributed to this block of agent work, which describe it before its commits.</summary>
    public IReadOnlyList<PullRequest> PullRequests { get; init; } = [];

    /// <summary>Commits and pull requests this block's tool output shows it made, which it takes ahead of any other block.</summary>
    public IReadOnlyList<Claim> Claims { get; init; } = [];

    // Manual
    public string? ManualCategoryId { get; init; }
    public string? ManualLocation { get; init; }

    public TimeSpan Duration => End > Start ? End - Start : TimeSpan.Zero;
}
