namespace QuarterHour.App.Components.Shared;

/// <summary>A row of the day page a commit or pull request can be attached to: a session ("block:"), an entry ("entry:") or a manual entry ("manual:").</summary>
public sealed record CandidateTarget(string Key, string Label)
{
    private const string BlockPrefix = "block:";
    private const string EntryPrefix = "entry:";
    private const string ManualPrefix = "manual:";

    public static string ForBlock(string activityId) => BlockPrefix + activityId;

    public static string ForEntry(string entryId) => EntryPrefix + entryId;

    public static string ForManualEntry(string manualEntryId) => ManualPrefix + manualEntryId;

    /// <summary>The journal choice that attaches a candidate to the target, or null for a key that names none.</summary>
    public static QuarterHour.Core.Configuration.CandidateOverride? ToOverride(string key) => key switch
    {
        _ when key.StartsWith(BlockPrefix, StringComparison.Ordinal) && key.Length > BlockPrefix.Length => new() { BlockId = key[BlockPrefix.Length..] },
        _ when key.StartsWith(EntryPrefix, StringComparison.Ordinal) && key.Length > EntryPrefix.Length => new() { EntryId = key[EntryPrefix.Length..] },
        _ when key.StartsWith(ManualPrefix, StringComparison.Ordinal) && key.Length > ManualPrefix.Length => new() { ManualEntryId = key[ManualPrefix.Length..] },
        _ => null,
    };
}
