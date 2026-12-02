using QuarterHour.Core.Model;

namespace QuarterHour.Core.Timesheets;

/// <summary>
/// The project an agent session counts as. A session whose attributed commits and pull requests all belong to one other
/// project counts as that project; any other session counts as the project it ran in. The user can choose a project for
/// a session, which wins on every day the session spans, and clearing the choice brings back the automatic rule.
/// The counted-as project replaces the session's own wherever a project is used (its line, mapping and category); the
/// project it ran in is kept for display.
/// </summary>
public static class CountedAs
{
    /// <summary>
    /// Moves each session's blocks to the project it counts as, after attribution. Blocks of no session (and calendar
    /// activities) are left as they are.
    /// </summary>
    /// <param name="choices">The user's choice per session ID: a project key. Keys with a blank value are ignored.</param>
    public static IReadOnlyList<Activity> Apply(IReadOnlyList<Activity> activities, IReadOnlyDictionary<string, string> friendlyNames,
        IReadOnlyDictionary<string, string>? choices = null)
    {
        Dictionary<string, List<Activity>> sessions = activities
            .Where(IsProjectBlock)
            .GroupBy(SessionOf)
            .ToDictionary(group => group.Key, group => group.ToList());
        if (sessions.Count == 0)
        {
            return activities;
        }

        Dictionary<string, (string Key, string Label)> labels = new(StringComparer.OrdinalIgnoreCase);
        foreach (Activity block in activities.Where(IsProjectBlock))
        {
            labels.TryAdd(KeyOf(block), (KeyOf(block), Name(KeyOf(block), friendlyNames, block.ProjectName)));
        }

        Dictionary<string, Activity> replaced = new(StringComparer.Ordinal);
        foreach ((string session, List<Activity> blocks) in sessions)
        {
            string ranIn = KeyOf(blocks[0]);
            string? target = Target(session, blocks, friendlyNames, choices);
            if (target is null || SameProject(target, ranIn, friendlyNames))
            {
                continue;
            }

            string repository = labels.TryGetValue(target, out (string Key, string Label) known) ? known.Label : target;
            string label = friendlyNames.GetValueOrDefault(target) is { Length: > 0 } friendly ? friendly : repository;
            foreach (Activity block in blocks)
            {
                replaced[block.Id] = block with
                {
                    GroupKey = "agent:" + target.ToLowerInvariant(),
                    GroupLabel = label,
                    ProjectName = repository,
                    RanInKey = KeyOf(block),
                    RanInLabel = block.GroupLabel,
                };
            }
        }

        return replaced.Count == 0 ? activities : [.. activities.Select(activity => replaced.GetValueOrDefault(activity.Id) ?? activity)];
    }

    /// <summary>
    /// The period's projects to choose from: every project agent work counted as or ran in, one per friendly name,
    /// ordered by label.
    /// </summary>
    public static IReadOnlyList<(string Key, string Label)> Projects(IEnumerable<Activity> activities)
    {
        List<(string Key, string Label)> projects = [];
        foreach (Activity activity in activities.Where(activity => activity.Source == ActivitySource.Agent && ProjectNaming.KeyOfGroup(activity.GroupKey) is not null))
        {
            projects.Add((KeyOf(activity), activity.GroupLabel));
            if (activity.RanInKey is { } ranIn)
            {
                projects.Add((ranIn, activity.RanInLabel ?? ranIn));
            }
        }

        return [.. projects.DistinctBy(project => project.Label, StringComparer.OrdinalIgnoreCase).OrderBy(project => project.Label, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The key of the project the session counts as when it differs from where it ran, else null.</summary>
    private static string? Target(string session, List<Activity> blocks, IReadOnlyDictionary<string, string> friendlyNames, IReadOnlyDictionary<string, string>? choices)
    {
        if (blocks[0].SessionId is { } sessionId && choices?.GetValueOrDefault(sessionId) is { } chosen && !string.IsNullOrWhiteSpace(chosen))
        {
            return chosen.Trim();
        }

        List<string> projects = [.. blocks
            .SelectMany(block => block.Commits.Select(commit => commit.ProjectKey).Concat(block.PullRequests.Select(pullRequest => pullRequest.ProjectKey)))
            .GroupBy(key => Name(key, friendlyNames, null), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())];
        return projects.Count == 1 ? projects[0] : null;
    }

    private static bool IsProjectBlock(Activity activity) =>
        activity.Source == ActivitySource.Agent && activity.SessionId is { Length: > 0 } && ProjectNaming.KeyOfGroup(activity.GroupKey) is not null;

    private static string SessionOf(Activity block) => block.SessionId!;

    private static string KeyOf(Activity block) => ProjectNaming.KeyOfGroup(block.GroupKey)!;

    private static bool SameProject(string a, string b, IReadOnlyDictionary<string, string> friendlyNames) =>
        string.Equals(Name(a, friendlyNames, null), Name(b, friendlyNames, null), StringComparison.OrdinalIgnoreCase);

    /// <summary>Projects sharing a friendly name are one project.</summary>
    private static string Name(string key, IReadOnlyDictionary<string, string> friendlyNames, string? fallback) =>
        friendlyNames.GetValueOrDefault(key) is { Length: > 0 } friendly ? friendly : fallback ?? key;
}
