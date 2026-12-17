using QuarterHour.Core.Configuration;
using QuarterHour.Core.Time;

namespace QuarterHour.Core.Model;

/// <param name="Activities">Every activity, agent blocks carrying the candidates attributed to them.</param>
/// <param name="Orphans">Commits no block could take.</param>
/// <param name="OrphanPullRequests">Pull requests no block could take.</param>
/// <param name="Placements">Where every candidate went, including those marked not relevant or made into entries.</param>
public sealed record AttributionResult(IReadOnlyList<Activity> Activities, IReadOnlyList<Commit> Orphans, IReadOnlyList<PullRequest> OrphanPullRequests,
    IReadOnlyList<Placement> Placements);

/// <summary>What the user decided about candidates: where some go instead, and which became manual entries.</summary>
public sealed record AttributionChoices
{
    public static AttributionChoices None { get; } = new();

    /// <summary>Moves and exclusions, keyed by <see cref="CandidateKeys"/>.</summary>
    public IReadOnlyDictionary<string, CandidateOverride> Overrides { get; init; } = new Dictionary<string, CandidateOverride>();

    /// <summary>Candidate key to the id of the manual entry made from it.</summary>
    public IReadOnlyDictionary<string, string> Entries { get; init; } = new Dictionary<string, string>();

    /// <summary>Project key to friendly name: candidates may move between repositories that share one.</summary>
    public IReadOnlyDictionary<string, string> FriendlyNames { get; init; } = new Dictionary<string, string>();

    /// <summary>The entries (<see cref="ActivityOverride.Entry"/>) of the period, which candidates may be attached to.</summary>
    public IReadOnlySet<string> EntryIds { get; init; } = new HashSet<string>();

    /// <summary>The manual entries of the period, which candidates may be attached to.</summary>
    public IReadOnlySet<string> ManualEntryIds { get; init; } = new HashSet<string>();

    /// <param name="journal">The user's choices.</param>
    /// <param name="friendlyNames">Project key to friendly name.</param>
    /// <param name="period">The period attributed. Entries and manual entries outside it can't take a candidate; everything counts when null.</param>
    /// <param name="activities">The period's activities, which say which entries belong to it.</param>
    public static AttributionChoices From(Journal journal, IReadOnlyDictionary<string, string> friendlyNames, TimesheetPeriod? period = null,
        IEnumerable<Activity>? activities = null)
    {
        Dictionary<string, string> entries = new(StringComparer.OrdinalIgnoreCase);
        foreach (ManualEntry entry in journal.ManualEntries)
        {
            foreach (string key in entry.Candidates ?? [])
            {
                entries.TryAdd(key, entry.Id);
            }
        }

        HashSet<string> manualIds = journal.ManualEntries
            .Where(entry => period is not { } within || within.Contains(entry.Date))
            .Select(entry => entry.Id)
            .ToHashSet(StringComparer.Ordinal);
        HashSet<string> inPeriod = (activities ?? []).Select(activity => activity.Id).Concat(manualIds.Select(id => $"manual:{id}")).ToHashSet(StringComparer.Ordinal);
        HashSet<string> entryIds = journal.Overrides
            .Where(pair => pair.Value.Entry is { Length: > 0 } && (period is not { } within || BelongsTo(pair.Key, within, inPeriod)))
            .Select(pair => pair.Value.Entry!)
            .ToHashSet(StringComparer.Ordinal);

        return new AttributionChoices
        {
            Overrides = new Dictionary<string, CandidateOverride>(journal.Candidates, StringComparer.OrdinalIgnoreCase),
            Entries = entries,
            FriendlyNames = friendlyNames,
            EntryIds = entryIds,
            ManualEntryIds = manualIds,
        };
    }

    /// <summary>An activity override is kept under the activity's id, or under "id@yyyy-MM-dd" for one day of an activity spanning several.</summary>
    private static bool BelongsTo(string overrideKey, TimesheetPeriod period, HashSet<string> inPeriod)
    {
        int at = overrideKey.LastIndexOf('@');
        if (at >= 0 && DateOnly.TryParseExact(overrideKey[(at + 1)..], "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateOnly day))
        {
            return period.Contains(day);
        }

        return inPeriod.Contains(overrideKey);
    }
}

/// <summary>
/// Attributes candidates (commits and pull requests) to the work they describe, in order:
/// <list type="number">
/// <item>A claim, across every session in every folder: a block whose transcript shows it made the candidate takes it
/// (the earliest claim, if several do). A pull request id only claims when it was seen around the pull request's
/// creation, since later sessions list and review pull requests too.</item>
/// <item>A pull request's source branch: the nearest block of its project on that branch, at any distance.</item>
/// <item>Time: of the blocks that touched the candidate's project, the one active when it was made, or that ended less
/// than an idle gap before (it was the block's last act). Of several, the nearest wins. A block touched a project when
/// its own project is that one (or shares its friendly name), or when its session claimed a candidate there that day.</item>
/// <item>Otherwise the candidate is an orphan.</item>
/// </list>
/// The user's choices beat everything: a candidate made into a manual entry, or marked not relevant, describes no block,
/// and one attached to a block, an entry or a manual entry of the period goes there while that target exists. Candidates
/// only describe time; they never add or move it.
/// </summary>
public static class CandidateAttribution
{
    private sealed record Decision(CandidatePlace Place, Activity? Block = null, string? ManualEntryMadeFrom = null, string? AttachedEntryId = null, string? AttachedManualEntryId = null);

    public static AttributionResult Attribute(IReadOnlyList<Activity> activities, IReadOnlyList<Commit> commits, TimeSpan idleGap, TimeZoneInfo timeZone,
        IReadOnlyList<PullRequest>? pullRequests = null, AttributionChoices? choices = null)
    {
        choices ??= AttributionChoices.None;
        List<Activity> agentBlocks = activities
            .Where(activity => activity.Source == ActivitySource.Agent && ProjectNaming.KeyOfGroup(activity.GroupKey) is not null)
            .DistinctBy(activity => activity.Id)
            .ToList();
        Dictionary<string, List<Activity>> blocksByProject = agentBlocks
            .GroupBy(activity => ProjectNaming.KeyOfGroup(activity.GroupKey)!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);
        Dictionary<string, Activity> blocksById = agentBlocks.ToDictionary(block => block.Id, StringComparer.Ordinal);

        List<Commit> orderedCommits = [.. commits
            .Where(commit => !CommitSubjects.IsNoise(commit.Subject))
            .DistinctBy(commit => commit.Sha)
            .OrderBy(commit => commit.AuthoredAt)];
        List<PullRequest> orderedPullRequests = [.. (pullRequests ?? []).DistinctBy(pullRequest => pullRequest.Id).OrderBy(pullRequest => pullRequest.CreatedAt)];

        // Claims first, over every block: they decide both who takes a candidate and which projects a session touched.
        Dictionary<string, Activity?> claimants = [];
        Dictionary<string, HashSet<(string Project, DateOnly Day)>> touched = new(StringComparer.Ordinal);
        foreach (Commit commit in orderedCommits)
        {
            Claim(CandidateKeys.Of(commit), commit.ProjectKey, commit.AuthoredAt, Claimant(agentBlocks, claim => claim.Claims(commit)));
        }

        foreach (PullRequest pullRequest in orderedPullRequests)
        {
            Claim(CandidateKeys.Of(pullRequest), pullRequest.ProjectKey, pullRequest.CreatedAt, Claimant(agentBlocks, claim => claim.Claims(pullRequest)
                && claim.At >= pullRequest.CreatedAt - PullRequestClaimLead && claim.At <= pullRequest.CreatedAt + PullRequestClaimWindow));
        }

        void Claim(string key, string projectKey, DateTimeOffset at, Activity? claimant)
        {
            claimants[key] = claimant;
            if (claimant is null)
            {
                return;
            }

            string session = SessionOf(claimant);
            if (!touched.TryGetValue(session, out HashSet<(string Project, DateOnly Day)>? seen))
            {
                touched[session] = seen = [];
            }

            seen.Add((ProjectName(projectKey, choices.FriendlyNames).ToLowerInvariant(), DayOf(at, timeZone)));
        }

        // The blocks that may take a candidate of this project by time: its own project's, and sessions that claimed work in it that day.
        List<Activity> Touching(string projectKey, DateTimeOffset at)
        {
            string name = ProjectName(projectKey, choices.FriendlyNames).ToLowerInvariant();
            DateOnly day = DayOf(at, timeZone);
            return agentBlocks
                .Where(block => string.Equals(ProjectName(ProjectNaming.KeyOfGroup(block.GroupKey)!, choices.FriendlyNames), name, StringComparison.OrdinalIgnoreCase)
                                || (touched.TryGetValue(SessionOf(block), out HashSet<(string Project, DateOnly Day)>? seen) && seen.Contains((name, day))))
                .ToList();
        }

        List<Placement> placements = [];
        Decision Decide(string key, Activity? claimant, Func<Activity?> automatic)
        {
            if (choices.Entries.TryGetValue(key, out string? madeFrom))
            {
                return new Decision(CandidatePlace.InEntry, ManualEntryMadeFrom: madeFrom);
            }

            CandidateOverride? choice = choices.Overrides.GetValueOrDefault(key);
            if (choice?.NotRelevant == true)
            {
                return new Decision(CandidatePlace.NotRelevant);
            }

            // Manual moves are free: the only rule is that the target is in the period. A target that is gone is ignored.
            if (choice?.BlockId is { } blockId && blocksById.TryGetValue(blockId, out Activity? chosen))
            {
                return new Decision(CandidatePlace.Moved, chosen);
            }

            if (choice?.EntryId is { } entryId && choices.EntryIds.Contains(entryId))
            {
                return new Decision(CandidatePlace.Moved, AttachedEntryId: entryId);
            }

            if (choice?.ManualEntryId is { } manualEntryId && choices.ManualEntryIds.Contains(manualEntryId))
            {
                return new Decision(CandidatePlace.Moved, AttachedManualEntryId: manualEntryId);
            }

            if (claimant is not null)
            {
                return new Decision(CandidatePlace.Claimed, claimant);
            }

            return automatic() is { } block ? new Decision(CandidatePlace.ByTime, block) : new Decision(CandidatePlace.Unattributed);
        }

        Dictionary<string, List<Commit>> commitsByBlock = [];
        List<Commit> orphans = [];
        foreach (Commit commit in orderedCommits)
        {
            string key = CandidateKeys.Of(commit);
            Decision decision = Decide(key, claimants[key], () => Active(Touching(commit.ProjectKey, commit.AuthoredAt), TimeZoneInfo.ConvertTime(commit.AuthoredAt, timeZone).DateTime, idleGap));
            Commit placed = commit with { Claimed = decision.Place == CandidatePlace.Claimed };
            placements.Add(Place(key, decision, commit: placed));
            if (decision.Block is not null)
            {
                Add(commitsByBlock, decision.Block.Id, placed);
            }
            else if (decision.Place == CandidatePlace.Unattributed)
            {
                orphans.Add(placed);
            }
        }

        Dictionary<string, List<PullRequest>> pullRequestsByBlock = [];
        List<PullRequest> orphanPullRequests = [];
        foreach (PullRequest pullRequest in orderedPullRequests)
        {
            string key = CandidateKeys.Of(pullRequest);
            DateTime at = TimeZoneInfo.ConvertTime(pullRequest.CreatedAt, timeZone).DateTime;
            Decision decision = Decide(key, claimants[key], () =>
                OnBranch(blocksByProject.GetValueOrDefault(pullRequest.ProjectKey), pullRequest.SourceBranch, at)
                ?? Active(Touching(pullRequest.ProjectKey, pullRequest.CreatedAt), at, idleGap));
            PullRequest placed = pullRequest with { Claimed = decision.Place == CandidatePlace.Claimed };
            placements.Add(Place(key, decision, pullRequest: placed));
            if (decision.Block is not null)
            {
                Add(pullRequestsByBlock, decision.Block.Id, placed);
            }
            else if (decision.Place == CandidatePlace.Unattributed)
            {
                orphanPullRequests.Add(placed);
            }
        }

        List<Activity> result = activities
            .Select(activity => commitsByBlock.ContainsKey(activity.Id) || pullRequestsByBlock.ContainsKey(activity.Id)
                ? activity with
                {
                    Commits = [.. (commitsByBlock.GetValueOrDefault(activity.Id) ?? []).OrderBy(commit => commit.AuthoredAt)],
                    PullRequests = [.. (pullRequestsByBlock.GetValueOrDefault(activity.Id) ?? []).OrderBy(pullRequest => pullRequest.CreatedAt)],
                }
                : activity)
            .ToList();
        return new AttributionResult(result, orphans, orphanPullRequests, placements);
    }

    private static Placement Place(string key, Decision decision, Commit? commit = null, PullRequest? pullRequest = null) => new()
    {
        Key = key,
        Commit = commit,
        PullRequest = pullRequest,
        Place = decision.Place,
        BlockId = decision.Block?.Id,
        EntryId = decision.ManualEntryMadeFrom,
        AttachedEntryId = decision.AttachedEntryId,
        AttachedManualEntryId = decision.AttachedManualEntryId,
    };

    private static string ProjectName(string key, IReadOnlyDictionary<string, string>? friendlyNames) =>
        friendlyNames?.GetValueOrDefault(key) is { Length: > 0 } name ? name : key;

    private static string SessionOf(Activity block) => block.SessionId is { Length: > 0 } session ? $"{block.Agent}:{session}" : block.Id;

    private static DateOnly DayOf(DateTimeOffset at, TimeZoneInfo timeZone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, timeZone).DateTime);

    /// <summary>How long after a pull request's creation its id still claims it; later mentions are reviews and lookups.</summary>
    public static readonly TimeSpan PullRequestClaimWindow = TimeSpan.FromMinutes(30);

    /// <summary>Slack for clocks: a claim may be stamped a little before Azure DevOps stamped the creation.</summary>
    private static readonly TimeSpan PullRequestClaimLead = TimeSpan.FromMinutes(5);

    /// <summary>The block that claimed first; of equal claims, the one that started first.</summary>
    private static Activity? Claimant(IEnumerable<Activity> blocks, Func<Claim, bool> claims) =>
        blocks
            .Select(block => (Block: block, First: block.Claims.Where(claims).Select(claim => (DateTimeOffset?)claim.At).Min()))
            .Where(candidate => candidate.First is not null)
            .OrderBy(candidate => candidate.First)
            .ThenBy(candidate => candidate.Block.Start)
            .ThenBy(candidate => candidate.Block.Id, StringComparer.Ordinal)
            .Select(candidate => candidate.Block)
            .FirstOrDefault();

    private static Activity? Active(IEnumerable<Activity> blocks, DateTime at, TimeSpan idleGap) =>
        blocks
            .Where(candidate => candidate.Start <= at && at <= candidate.End + idleGap)
            .OrderBy(candidate => Distance(candidate, at))
            .ThenByDescending(candidate => candidate.Start)
            .ThenBy(candidate => candidate.Id, StringComparer.Ordinal)
            .FirstOrDefault();

    private static Activity? OnBranch(List<Activity>? blocks, string? branch, DateTime at) =>
        branch is null
            ? null
            : blocks?
                .Where(candidate => string.Equals(candidate.Branch, branch, StringComparison.OrdinalIgnoreCase))
                .OrderBy(candidate => Distance(candidate, at))
                .ThenByDescending(candidate => candidate.Start)
                .FirstOrDefault();

    private static TimeSpan Distance(Activity block, DateTime at) =>
        at < block.Start ? block.Start - at : at > block.End ? at - block.End : TimeSpan.Zero;

    private static void Add<T>(Dictionary<string, List<T>> byBlock, string blockId, T candidate)
    {
        if (!byBlock.TryGetValue(blockId, out List<T>? list))
        {
            byBlock[blockId] = list = [];
        }

        list.Add(candidate);
    }
}

/// <summary>What a block of agent work did, in timesheet words: its pull requests and commits, else its session's title.</summary>
public static class AgentWork
{
    public static IReadOnlyList<string> PullRequests(Activity activity) =>
        activity.PullRequests.Select(pullRequest => pullRequest.Describe()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The block's commit subjects, leaving out the commits of its pull requests, whose titles already say it.</summary>
    public static IReadOnlyList<string> Commits(Activity activity)
    {
        HashSet<string> inPullRequests = new(activity.PullRequests.SelectMany(pullRequest => pullRequest.CommitShas), StringComparer.OrdinalIgnoreCase);
        return activity.Commits
            .Where(commit => !inPullRequests.Contains(commit.Sha))
            .Select(commit => CommitSubjects.Clean(commit.Subject))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static IReadOnlyList<string> Parts(Activity activity)
    {
        List<string> parts = [.. PullRequests(activity), .. Commits(activity)];
        return parts.Count > 0 ? parts : [activity.Title];
    }

    /// <summary>
    /// What the block says, leaving out the messages the user unticked on its session. A block whose every message is
    /// unticked says nothing: the session's other blocks say what it did.
    /// </summary>
    public static IReadOnlyList<string> Parts(Activity activity, IEnumerable<string>? unticked)
    {
        IReadOnlyList<string> parts = Parts(activity);
        if (unticked is null)
        {
            return parts;
        }

        HashSet<string> left = new(unticked, StringComparer.OrdinalIgnoreCase);
        return parts.Where(part => !left.Contains(part)).ToList();
    }

    /// <summary>What the block says on its own: its ticked messages, or its session's title when none is ticked.</summary>
    public static string Describe(Activity activity, IEnumerable<string>? unticked = null) =>
        Parts(activity, unticked) is { Count: > 0 } parts ? string.Join("; ", parts) : activity.Title;

    /// <summary>A description with the pull requests and commits attached to the activity said after it.</summary>
    public static string Extend(string description, Activity activity) =>
        string.Join("; ", new[] { description }.Concat(PullRequests(activity)).Concat(Commits(activity)).Where(part => part.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase));
}
