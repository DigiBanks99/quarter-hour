using System.Globalization;
using QuarterHour.Core.Configuration;
using QuarterHour.Core.Locations;
using QuarterHour.Core.Model;
using QuarterHour.Core.Rules;
using QuarterHour.Core.Time;
using QuarterHour.Core.Timeline;

namespace QuarterHour.Core.Timesheets;

/// <summary>
/// Builds a period's timesheet from raw activities:
/// classify (rules) → apply overrides → split per day → resolve overlaps → resolve locations →
/// group into lines (meetings one each, agent work per day/category/location) → round → write agent work per
/// project, in descriptions the Timesheet system accepts → total.
/// </summary>
public sealed class TimesheetBuilder
{
    private const int ManualPriority = 3;
    private const int CalendarPriority = 2;
    private const int AgentPriority = 1;

    /// <summary>Agents running side by side split the overlapping time evenly.</summary>
    private static readonly IReadOnlySet<int> SharedPriorities = new HashSet<int> { AgentPriority };

    /// <param name="candidates">
    /// Where commits and pull requests went. Those the user attached to a manual entry or an entry add their subjects to
    /// its description; they never add or move time.
    /// </param>
    public PeriodTimesheet Build(TimesheetPeriod period, WorkspaceConfig config, Journal journal, IReadOnlyList<Activity> sourceActivities, DateOnly? today = null,
        IReadOnlyList<Placement>? candidates = null)
    {
        IReadOnlyDictionary<string, string> friendlyNames = config.FriendlyProjectNames();
        sourceActivities = CountedAs.Apply(sourceActivities, friendlyNames, journal.CountedAs);
        List<Placement> attached = [.. (candidates ?? []).Where(candidate => candidate.IsAttachedElsewhere)];
        WorkCalendar workCalendar = new(config.Targets);
        RuleEngine rules = new(config.Rules);
        LocationResolver locations = new(config.Locations, journal);
        Dictionary<string, Category> categories = config.Categories.ToDictionary(category => category.Id);
        Dictionary<DateOnly, ResolvedLocation> dayLocations = period.Days().ToDictionary(day => day, locations.ForDay);

        List<Piece> pieces = [];
        foreach (Activity activity in sourceActivities.Concat(ManualActivities(journal, period, attached)))
        {
            RuleMatch match = rules.Classify(activity);
            foreach (Piece piece in Split(activity, period, workCalendar, config.Targets))
            {
                Decide(piece, match, rules, journal, categories);
                pieces.Add(piece);
            }
        }

        if (config.Targets.IgnoreMeetingsOnLeaveDays)
        {
            LeaveOutMeetingsOnLeaveDays(pieces, categories, config.Targets);
        }

        ResolveOverlaps(pieces, config.General.OverlapPolicy);
        foreach (Piece piece in pieces)
        {
            piece.Location = LocationFor(piece, dayLocations[piece.Date]);
            piece.Description = DescriptionFor(piece);
        }

        List<TimesheetLine> lines = BuildLines(pieces, config.Rounding, config.Export.DefaultSentiment, journal, config.Locations.EntryOrder, attached, friendlyNames, categories);
        lines = TopUp(lines, pieces, config, categories, workCalendar, dayLocations, today);
        lines = ApplyLineOverrides(lines, journal);
        List<ActivityResult> results = pieces
            .OrderBy(piece => piece.Start)
            .ThenBy(piece => piece.Id, StringComparer.Ordinal)
            .Select(piece => piece.ToResult())
            .ToList();

        List<DaySummary> days = period.Days()
            .Select(day => Summarise(day, workCalendar, dayLocations[day], lines, pieces, categories, journal, today))
            .ToList();

        return new PeriodTimesheet
        {
            Period = period,
            Activities = results,
            Lines = lines,
            Days = days,
            Totals = Totalise(lines, days, pieces, categories, config.Targets),
        };
    }

    private static IEnumerable<Activity> ManualActivities(Journal journal, TimesheetPeriod period, IReadOnlyList<Placement> attached)
    {
        foreach (ManualEntry entry in journal.ManualEntries.Where(entry => period.Contains(entry.Date)))
        {
            DateTime dayStart = entry.Date.ToDateTime(TimeOnly.MinValue);
            DateTime start = entry.Start is { } time ? entry.Date.ToDateTime(time) : dayStart;
            string description = string.IsNullOrWhiteSpace(entry.Description) ? "Manual entry" : entry.Description.Trim();
            yield return new Activity
            {
                Id = $"manual:{entry.Id}",
                Source = ActivitySource.Manual,
                Start = start,
                End = entry.Start is null ? start : start.AddMinutes(Math.Max(0, entry.Minutes)),
                IsTimed = entry.Start is not null,
                FixedMinutes = entry.Start is null ? Math.Max(0, entry.Minutes) : null,
                Title = description,
                GroupKey = "manual",
                GroupLabel = "Manual entries",
                ManualCategoryId = entry.CategoryId,
                ManualLocation = entry.Location,
                Commits = [.. attached.Where(candidate => candidate.AttachedManualEntryId == entry.Id && candidate.Commit is not null).OrderBy(candidate => candidate.At).Select(candidate => candidate.Commit!)],
                PullRequests = [.. attached.Where(candidate => candidate.AttachedManualEntryId == entry.Id && candidate.PullRequest is not null).OrderBy(candidate => candidate.At).Select(candidate => candidate.PullRequest!)],
            };
        }
    }

    private static IEnumerable<Piece> Split(Activity activity, TimesheetPeriod period, WorkCalendar workCalendar, TargetSettings targets)
    {
        if (!activity.IsTimed)
        {
            if (activity.IsAllDay)
            {
                DateOnly first = DateOnly.FromDateTime(activity.Start);
                DateOnly afterLast = DateOnly.FromDateTime(activity.End);
                if (afterLast <= first)
                {
                    afterLast = first.AddDays(1);
                }

                bool multiDay = afterLast.DayNumber - first.DayNumber > 1;
                int dayMinutes = (int)Math.Round(targets.AllDayEventHours * 60);
                for (DateOnly day = first; day < afterLast; day = day.AddDays(1))
                {
                    if (!period.Contains(day))
                    {
                        continue;
                    }

                    DateTime dayStart = day.ToDateTime(TimeOnly.MinValue);
                    yield return new Piece(activity, multiDay ? PieceId(activity, day) : activity.Id, day, dayStart, dayStart.AddDays(1), timed: false,
                        TimeSpan.FromMinutes(workCalendar.IsWorkDay(day) ? dayMinutes : 0));
                }

                yield break;
            }

            DateOnly date = DateOnly.FromDateTime(activity.Start);
            if (period.Contains(date))
            {
                yield return new Piece(activity, activity.Id, date, activity.Start, activity.Start, timed: false,
                    TimeSpan.FromMinutes(activity.FixedMinutes ?? 0));
            }

            yield break;
        }

        DateOnly startDate = DateOnly.FromDateTime(activity.Start);
        DateOnly endDate = DateOnly.FromDateTime(activity.End > activity.Start ? activity.End.AddTicks(-1) : activity.Start);
        bool spansDays = endDate > startDate;
        for (DateOnly day = startDate; day <= endDate; day = day.AddDays(1))
        {
            if (!period.Contains(day))
            {
                continue;
            }

            DateTime dayStart = day.ToDateTime(TimeOnly.MinValue);
            DateTime pieceStart = activity.Start > dayStart ? activity.Start : dayStart;
            DateTime pieceEnd = activity.End < dayStart.AddDays(1) ? activity.End : dayStart.AddDays(1);
            if (pieceEnd < pieceStart)
            {
                pieceEnd = pieceStart;
            }

            yield return new Piece(activity, spansDays ? PieceId(activity, day) : activity.Id, day, pieceStart, pieceEnd, timed: true, pieceEnd - pieceStart);
        }
    }

    private static string PieceId(Activity activity, DateOnly day) =>
        $"{activity.Id}@{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";

    private static void Decide(Piece piece, RuleMatch match, RuleEngine rules, Journal journal, Dictionary<string, Category> categories)
    {
        Activity activity = piece.Activity;
        ActivityOverride? activityOverride = journal.Overrides.GetValueOrDefault(piece.Id)
            ?? (piece.Id != activity.Id ? journal.Overrides.GetValueOrDefault(activity.Id) : null);
        piece.Match = match;
        piece.Override = activityOverride;

        if (activityOverride?.Excluded == true)
        {
            piece.Status = ActivityStatus.Excluded;
            piece.MappingRule = match.Rule;
            return;
        }

        bool forcedIn = activityOverride?.Excluded == false || activityOverride?.CategoryId is not null;
        RuleMatch mapping = match;
        if (match.Outcome == RuleOutcome.Filtered && forcedIn)
        {
            mapping = rules.ClassifyIgnoringFilters(activity);
        }

        piece.MappingRule = mapping.Outcome is RuleOutcome.Mapped or RuleOutcome.NotRelevant ? mapping.Rule : match.Rule;
        string? categoryId = activityOverride?.CategoryId;
        ActivityStatus status;
        switch (mapping.Outcome)
        {
            case RuleOutcome.Filtered:
                status = ActivityStatus.Filtered;
                break;
            case RuleOutcome.NotRelevant:
                status = forcedIn ? ActivityStatus.Counted : ActivityStatus.NotRelevant;
                break;
            case RuleOutcome.Mapped:
                status = ActivityStatus.Counted;
                categoryId ??= mapping.Rule?.CategoryId;
                break;
            case RuleOutcome.Manual:
                status = ActivityStatus.Counted;
                categoryId ??= activity.ManualCategoryId;
                break;
            default:
                status = ActivityStatus.Counted;
                break;
        }

        if (status == ActivityStatus.Counted && (categoryId is null || !categories.ContainsKey(categoryId)))
        {
            status = ActivityStatus.Unmapped;
            categoryId = null;
        }

        piece.Status = status;
        piece.CategoryId = categoryId;
    }

    /// <summary>
    /// Leave usually doesn't clear the calendar: recurring meetings stay in it. On a day with a full day of leave,
    /// meetings are left out unless the user chose to count them.
    /// </summary>
    private static void LeaveOutMeetingsOnLeaveDays(List<Piece> pieces, Dictionary<string, Category> categories, TargetSettings targets)
    {
        TimeSpan fullDay = TimeSpan.FromHours(targets.StandardDayHours);
        HashSet<DateOnly> leaveDays = pieces
            .Where(piece => piece.Status == ActivityStatus.Counted && piece.Raw >= fullDay && IsLeaveCategory(piece.CategoryId, categories))
            .Select(piece => piece.Date)
            .ToHashSet();
        foreach (Piece piece in pieces)
        {
            bool chosenByUser = piece.Override?.Excluded == false || piece.Override?.CategoryId is not null;
            if (leaveDays.Contains(piece.Date) && piece.Activity.Source == ActivitySource.Calendar && piece.IsCounting
                && !IsLeaveCategory(piece.CategoryId, categories) && !chosenByUser)
            {
                piece.Status = ActivityStatus.Filtered;
                piece.Note = "On leave that day";
            }
        }
    }

    private static bool IsLeaveCategory(string? categoryId, Dictionary<string, Category> categories) =>
        categoryId is not null && categories.TryGetValue(categoryId, out Category? category) && category.IsLeave;

    private static void ResolveOverlaps(List<Piece> pieces, OverlapPolicy policy)
    {
        foreach (IGrouping<DateOnly, Piece> day in pieces.GroupBy(piece => piece.Date))
        {
            List<Piece> onTimeline = day.Where(piece => piece.IsCounting && piece.Timed && piece.Raw > TimeSpan.Zero).ToList();
            IReadOnlyDictionary<string, TimelineSlot> slots = TimelineResolver.Resolve(
                onTimeline.Select(piece => new TimelineItem(piece.Id, piece.Start, piece.End, Priority(piece.Activity.Source))),
                policy,
                SharedPriorities);

            foreach (Piece piece in day)
            {
                if (!piece.IsCounting)
                {
                    piece.Counted = TimeSpan.Zero;
                    continue;
                }

                if (slots.TryGetValue(piece.Id, out TimelineSlot? slot))
                {
                    piece.Counted = slot.Effective;
                    piece.OverlappedBy = slot.OverlappedBy;
                }
                else
                {
                    piece.Counted = piece.Raw;
                }

                if (piece.Override?.Minutes is { } minutes)
                {
                    piece.Counted = TimeSpan.FromMinutes(Math.Max(0, minutes));
                }
            }
        }
    }

    private static int Priority(ActivitySource source) => source switch
    {
        ActivitySource.Manual => ManualPriority,
        ActivitySource.Calendar => CalendarPriority,
        _ => AgentPriority,
    };

    private static ResolvedLocation LocationFor(Piece piece, ResolvedLocation dayLocation)
    {
        if (!string.IsNullOrWhiteSpace(piece.Override?.Location))
        {
            return new ResolvedLocation(piece.Override.Location, LocationOrigin.EntryOverride, "Set on this entry");
        }

        if (piece.Activity.Source == ActivitySource.Manual && !string.IsNullOrWhiteSpace(piece.Activity.ManualLocation))
        {
            return new ResolvedLocation(piece.Activity.ManualLocation, LocationOrigin.ManualEntry, "Set on the manual entry");
        }

        if (piece.MappingRule is { Action: RuleAction.Map, LocationPin: { Length: > 0 } pin } rule)
        {
            return new ResolvedLocation(pin, LocationOrigin.MeetingPin, $"Pinned by \"{rule.Name}\"");
        }

        return dayLocation;
    }

    private static string DescriptionFor(Piece piece)
    {
        if (!string.IsNullOrWhiteSpace(piece.Override?.Description))
        {
            return piece.Override.Description.Trim();
        }

        if (piece.MappingRule is { DescriptionTemplate: { Length: > 0 } template })
        {
            string rendered = DescriptionTemplate.Render(template, piece.Activity);
            if (rendered.Length > 0)
            {
                return rendered;
            }
        }

        return piece.Activity.Source switch
        {
            ActivitySource.Agent => AgentWork.Describe(piece.Activity, piece.Override?.Unticked),
            ActivitySource.Manual => AgentWork.Extend(piece.Activity.Title, piece.Activity),
            _ => piece.Activity.Title,
        };
    }

    /// <summary>
    /// Time is added up and rounded per meeting, or per day, category and location for agent work (or for everything,
    /// when rounding the daily total). That rounded time is then shared between the lines it is written as: one per
    /// project for agent work, and more when a description would outgrow <see cref="TimesheetLine.MaxDescriptionLength"/>.
    /// Activities the user grouped into an entry (<see cref="ActivityOverride.Entry"/>) leave their usual lines first and
    /// are written as one line per entry, rounded on its own.
    /// </summary>
    private static List<TimesheetLine> BuildLines(List<Piece> pieces, RoundingSettings rounding, string sentiment, Journal journal, IReadOnlyList<string> entryOrder,
        IReadOnlyList<Placement> attached, IReadOnlyDictionary<string, string> friendlyNames, Dictionary<string, Category> categories)
    {
        List<Piece> counting = pieces.Where(piece => piece.IsCounting).OrderBy(piece => piece.Start).ToList();
        List<(List<Piece> Pieces, List<LineDraft> Drafts)> rounded = [];
        foreach (Entry entry in GroupEntries(counting, journal, categories, entryOrder))
        {
            rounded.Add((entry.Pieces, [EntryDraft(entry, journal, attached, friendlyNames, categories)]));
        }

        counting = counting.Where(piece => piece.EntryId is null).ToList();
        bool dailyTotals = rounding.Scope == RoundingScope.DailyTotalPerCategory;
        List<List<Piece>> groups = [];
        if (dailyTotals)
        {
            groups.AddRange(counting
                .GroupBy(piece => (piece.Date, piece.CategoryId, piece.Location.Name))
                .Select(group => group.ToList()));
        }
        else
        {
            groups.AddRange(counting.Where(piece => piece.Activity.Source != ActivitySource.Agent).Select(piece => new List<Piece> { piece }));
            groups.AddRange(counting
                .Where(piece => piece.Activity.Source == ActivitySource.Agent)
                .GroupBy(piece => (piece.Date, piece.CategoryId, piece.Location.Name))
                .Select(group => group.ToList()));
        }

        foreach (List<Piece> group in groups)
        {
            Piece first = group[0];
            if (group.Count == 1 && first.Activity.Source != ActivitySource.Agent)
            {
                rounded.Add((group, [new LineDraft("line:" + first.Id, first.Description, first.Counted, group)]));
                continue;
            }

            string id = $"line:{DayKey(first.Date)}:{(group.All(piece => piece.Activity.Source == ActivitySource.Agent) ? "agent" : "all")}:{first.CategoryId ?? "unmapped"}:{first.Location.Name}";
            rounded.Add((group, dailyTotals
                ? Drafts(id, group)
                : group.GroupBy(piece => piece.Activity.GroupLabel).SelectMany(project => Drafts($"{id}:{project.Key}", project.ToList())).ToList()));
        }

        List<TimesheetLine> lines = [];
        foreach ((List<Piece> group, List<LineDraft> drafts) in rounded)
        {
            Piece first = group[0];
            TimeSpan raw = group.Aggregate(TimeSpan.Zero, (total, piece) => total + piece.Counted);
            int[] minutes = Share(Rounding.RoundMinutes(raw, rounding), Math.Max(1, rounding.IncrementMinutes), drafts.Select(draft => draft.Raw).ToList());
            for (int index = 0; index < drafts.Count; index++)
            {
                LineDraft draft = drafts[index];
                List<Piece> timed = draft.Pieces.Where(piece => piece.Timed).ToList();
                TimesheetLine line = new()
                {
                    Id = draft.Id,
                    EntryId = draft.EntryId,
                    Date = first.Date,
                    CategoryId = draft.EntryId is null ? first.CategoryId : draft.CategoryId,
                    Location = draft.Location ?? first.Location.Name,
                    Description = draft.Description,
                    Warnings = draft.Warnings,
                    Source = draft.Pieces.Select(piece => piece.Activity.Source).Distinct().Count() == 1 ? draft.Pieces[0].Activity.Source : null,
                    Raw = draft.Raw,
                    Minutes = minutes[index],
                    PieceIds = draft.Pieces.Select(piece => piece.Id).ToList(),
                    Start = timed.Count > 0 ? timed.Min(piece => piece.Start) : null,
                    End = timed.Count > 0 ? timed.Max(piece => piece.End) : null,
                    Sentiment = sentiment,
                };

                foreach (Piece piece in draft.Pieces)
                {
                    piece.LineId ??= line.Id;
                }

                lines.Add(line);
            }
        }

        return lines
            .OrderBy(line => line.Date)
            .ThenBy(line => line.Start ?? line.Date.ToDateTime(TimeOnly.MaxValue))
            .ThenBy(line => line.Id, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// The lines a group of activities is written as: one, or as many as it takes to keep every description within
    /// <see cref="TimesheetLine.MaxDescriptionLength"/>. Each line carries the time of the work it describes.
    /// </summary>
    private static List<LineDraft> Drafts(string id, List<Piece> group)
    {
        List<List<DescriptionPart>> lines = [[]];
        foreach (DescriptionPart part in Parts(group, ownTicks: true))
        {
            if (lines[^1].Count > 0 && Describe([.. lines[^1], part]).Length > TimesheetLine.MaxDescriptionLength)
            {
                lines.Add([]);
            }

            lines[^1].Add(part);
        }

        return lines
            .Select((parts, index) =>
            {
                string description = Describe(parts);
                return new LineDraft(
                    index == 0 ? id : $"{id}#{index + 1}",
                    description.Length <= TimesheetLine.MaxDescriptionLength ? description : description[..(TimesheetLine.MaxDescriptionLength - 1)] + "…",
                    parts.Aggregate(TimeSpan.Zero, (total, part) => total + part.Time),
                    parts.SelectMany(part => part.Pieces).OfType<Piece>().Distinct().OrderBy(piece => piece.Start).ToList());
            })
            .ToList();
    }

    /// <summary>
    /// What there is to say about a group, in the order it is written: agent work with a description of its own (an
    /// override or a mapping's template), then each project's pull request titles and commit subjects or, without
    /// either, its session's title, then anything that isn't agent work. Something said twice is said once, and an
    /// activity's time is spread evenly over what it says. With <paramref name="ownTicks"/>, agent work leaves out the
    /// messages unticked on it (<see cref="ActivityOverride.Unticked"/>); an entry ticks its messages itself instead.
    /// </summary>
    private static List<DescriptionPart> Parts(IReadOnlyList<IDescribable> group, IReadOnlyList<(string Project, string Text)>? attached = null, bool ownTicks = false)
    {
        List<DescriptionPart> parts = [];
        List<IDescribable> agentPieces = group.Where(piece => piece.Activity.Source == ActivitySource.Agent).ToList();
        foreach (IDescribable piece in agentPieces.Where(HasOwnDescription))
        {
            Add(piece, null, [piece.Description]);
        }

        foreach (IGrouping<string, IDescribable> project in agentPieces.Where(piece => !HasOwnDescription(piece)).GroupBy(piece => piece.Activity.GroupLabel))
        {
            foreach (IDescribable piece in project)
            {
                List<string> titles = AgentWork.Parts(piece.Activity, ownTicks ? piece.Override?.Unticked : null)
                    .Where(title => !string.Equals(title, project.Key, StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                Add(piece, project.Key, titles.Count == 0 ? [""] : titles);
            }
        }

        // Attached candidates say their subject under their project and carry no time.
        foreach ((string project, string text) in attached ?? [])
        {
            if (!parts.Any(existing => existing.Project == project && string.Equals(existing.Text, text, StringComparison.OrdinalIgnoreCase)))
            {
                parts.Add(new DescriptionPart(project, text));
            }
        }

        foreach (IDescribable piece in group.Where(piece => piece.Activity.Source != ActivitySource.Agent))
        {
            Add(piece, null, [piece.Description]);
        }

        return parts;

        void Add(IDescribable piece, string? project, IReadOnlyList<string> texts)
        {
            foreach (string text in texts)
            {
                DescriptionPart? part = parts.Find(existing => existing.Project == project && string.Equals(existing.Text, text, StringComparison.OrdinalIgnoreCase));
                if (part is null)
                {
                    parts.Add(part = new DescriptionPart(project, text));
                }

                part.Time += piece.Counted / texts.Count;
                part.Pieces.Add(piece);
            }
        }
    }

    private static bool HasOwnDescription(IDescribable piece) =>
        piece.Override?.Description is not null || piece.MappingRule?.DescriptionTemplate is { Length: > 0 };

    /// <summary>One line per workstream, like the Timesheet system's own rows: "portal: Fix login; Add tests".</summary>
    private static string Describe(List<DescriptionPart> parts)
    {
        List<string> lines = [];
        int index = 0;
        while (index < parts.Count)
        {
            if (parts[index].Project is not { } project)
            {
                lines.Add(parts[index++].Text);
                continue;
            }

            List<string> titles = [];
            for (; index < parts.Count && parts[index].Project == project; index++)
            {
                if (parts[index].Text.Length > 0)
                {
                    titles.Add(parts[index].Text);
                }
            }

            lines.Add(titles.Count == 0 ? project : $"{project}: {string.Join("; ", titles)}");
        }

        return string.Join("\n", lines.Where(line => line.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Shares rounded time between lines in whole increments, by the time each measured, so splitting never changes
    /// the total: work measured at 1h, 15m and 30m gets exactly that. A line that would get nothing takes an increment
    /// from the biggest, while there are enough to go round, so that none drops off the export.
    /// </summary>
    private static int[] Share(int minutes, int increment, IReadOnlyList<TimeSpan> measured)
    {
        if (measured.Count == 1)
        {
            return [minutes];
        }

        int units = minutes / increment;
        double total = measured.Sum(time => time.TotalMinutes);
        double[] quotas = measured.Select(time => total > 0 ? units * time.TotalMinutes / total : (double)units / measured.Count).ToArray();
        int[] counts = quotas.Select(quota => (int)Math.Floor(quota)).ToArray();
        int left = units - counts.Sum();
        foreach (int index in Enumerable.Range(0, counts.Length).OrderByDescending(index => quotas[index] - counts[index]).ThenBy(index => index).Take(left))
        {
            counts[index]++;
        }

        if (units >= counts.Length)
        {
            for (int index = 0; index < counts.Length; index++)
            {
                if (counts[index] == 0)
                {
                    int biggest = Array.IndexOf(counts, counts.Max());
                    counts[biggest]--;
                    counts[index]++;
                }
            }
        }

        int[] shares = counts.Select(count => count * increment).ToArray();
        shares[0] += minutes - units * increment;
        return shares;
    }

    /// <summary>
    /// The entries of each day: every counting activity sharing an <see cref="ActivityOverride.Entry"/>. Nothing is sent
    /// back to its usual line. An entry's category and location are the ones kept with it; an entry made before it kept
    /// them takes the category with the most time and the location its entry order picks.
    /// </summary>
    private static List<Entry> GroupEntries(List<Piece> counting, Journal journal, Dictionary<string, Category> categories, IReadOnlyList<string> entryOrder)
    {
        List<Entry> entries = [];
        IEnumerable<IGrouping<(DateOnly Date, string Entry), Piece>> grouped = counting
            .Where(piece => piece.Override?.Entry is { Length: > 0 })
            .GroupBy(piece => (piece.Date, piece.Override!.Entry!));
        foreach (IGrouping<(DateOnly Date, string Entry), Piece> group in grouped)
        {
            List<Piece> members = [.. group];
            EntryOverride? kept = journal.Entries.GetValueOrDefault(group.Key.Entry);
            string? categoryId = kept?.CategoryId is { } own && categories.ContainsKey(own)
                ? own
                : members
                    .Where(piece => piece.CategoryId is not null)
                    .GroupBy(piece => piece.CategoryId!)
                    .OrderByDescending(category => category.Aggregate(TimeSpan.Zero, (total, piece) => total + piece.Counted))
                    .ThenBy(category => category.Min(piece => piece.Start))
                    .FirstOrDefault()?.Key;
            string location = !string.IsNullOrWhiteSpace(kept?.Location) ? kept.Location : Entries.LocationOf(members.Select(piece => piece.Location.Name), entryOrder);
            foreach (Piece piece in members)
            {
                piece.EntryId = group.Key.Entry;
            }

            entries.Add(new Entry(group.Key.Entry, members, categoryId, location));
        }

        return entries;
    }

    /// <summary>
    /// What is wrong with an entry that looks like a mistake: its members' own mappings resolve to different clients
    /// (category groups) or categories, a member's own category isn't the entry's, or a calendar event is in it. Kinds
    /// the user dismissed are marked so; they return only when a kind not dismissed appears.
    /// </summary>
    private static List<EntryWarning> WarningsOf(Entry entry, EntryOverride? kept, Dictionary<string, Category> categories)
    {
        HashSet<string> dismissed = new(kept?.Dismissed ?? [], StringComparer.Ordinal);
        List<EntryWarning> warnings = [];
        string?[] clients = entry.Pieces.Select(piece => piece.CategoryId is { } id && categories.TryGetValue(id, out Category? category) ? category.Group : null).Distinct().ToArray();
        string?[] mappings = entry.Pieces.Select(piece => piece.MappingRule?.CategoryId).OfType<string>().Distinct().ToArray();
        if (clients.OfType<string>().Count() > 1 || mappings.Length > 1)
        {
            Add(EntryWarningKind.MixedClientsOrMappings, "Mixes clients or mappings: its activities map to different clients or categories");
        }

        if (entry.Pieces.Any(piece => piece.CategoryId != entry.CategoryId))
        {
            Add(EntryWarningKind.MixedCategories, "Mixes categories: some activities have a category other than the entry's");
        }

        if (entry.Pieces.Any(piece => piece.Activity.Source == ActivitySource.Calendar))
        {
            Add(EntryWarningKind.CalendarEvent, "Includes a calendar event, which leaves its meeting line");
        }

        return warnings;

        void Add(EntryWarningKind kind, string reason) => warnings.Add(new EntryWarning(kind, reason, dismissed.Contains(kind.ToString())));
    }

    /// <summary>
    /// An entry's one line. Its description is the user's own, or the ticked activities said the way a line says them
    /// (all of them when none is ticked); it is never split, only shortened to fit.
    /// </summary>
    private static LineDraft EntryDraft(Entry group, Journal journal, IReadOnlyList<Placement> attached, IReadOnlyDictionary<string, string> friendlyNames,
        Dictionary<string, Category> categories)
    {
        List<Piece> entry = group.Pieces;
        string entryId = group.Id;
        EntryOverride? change = journal.Entries.GetValueOrDefault(entryId);
        string description;
        if (!string.IsNullOrWhiteSpace(change?.Description))
        {
            description = change.Description.Trim();
        }
        else
        {
            description = EntryDescription(entry, change?.Unticked ?? [], Attachments(attached.Where(candidate => candidate.AttachedEntryId == entryId), entry.Select(piece => piece.Activity), friendlyNames));
        }

        return new LineDraft($"line:{DayKey(entry[0].Date)}:entry:{entryId}", description, entry.Aggregate(TimeSpan.Zero, (total, piece) => total + piece.Counted), entry)
        {
            EntryId = entryId,
            CategoryId = group.CategoryId,
            Location = group.Location,
            Warnings = WarningsOf(group, change, categories),
        };
    }

    /// <summary>
    /// Every message an entry of these activities could say, in the order it says them: each pull request title,
    /// commit subject or session title under its project, and the description of anything else. A message several
    /// activities share is listed once.
    /// </summary>
    public static IReadOnlyList<EntryTitle> EntryTitles(IEnumerable<ActivityResult> items, IEnumerable<Placement>? attached = null,
        IReadOnlyDictionary<string, string>? friendlyNames = null) =>
        Parts(items.OrderBy(item => item.Start).ToList(), Attachments(attached, items.Select(item => item.Activity), friendlyNames))
            .Select(part => new EntryTitle(Key(part), part.Project, part.Text, part.Time, part.Pieces.OfType<ActivityResult>().Select(item => item.PieceId).Distinct().ToList()))
            .ToList();

    /// <summary>
    /// What an entry of these activities says when the user hasn't written its description: its ticked messages said
    /// the way a line says them (all of them when none is ticked), shortened to fit. The entry editor previews it.
    /// </summary>
    public static string DescribeEntry(IEnumerable<ActivityResult> items, IEnumerable<string> unticked, IEnumerable<Placement>? attached = null,
        IReadOnlyDictionary<string, string>? friendlyNames = null) =>
        EntryDescription(items.OrderBy(item => item.Start).ToList(), unticked, Attachments(attached, items.Select(item => item.Activity), friendlyNames));

    /// <summary>
    /// What attached candidates say: each one's subject under its project, named as the entry's own work for that
    /// project names it, else by friendly name or repository.
    /// </summary>
    private static List<(string Project, string Text)> Attachments(IEnumerable<Placement>? attached, IEnumerable<Activity> activities, IReadOnlyDictionary<string, string>? friendlyNames)
    {
        List<Activity> members = [.. activities];
        return (attached ?? [])
            .OrderBy(candidate => candidate.At)
            .Select(candidate => (
                Project: members.FirstOrDefault(member => member.GroupKey.Equals("agent:" + candidate.ProjectKey, StringComparison.OrdinalIgnoreCase))?.GroupLabel
                         ?? (friendlyNames?.GetValueOrDefault(candidate.ProjectKey) is { Length: > 0 } friendly ? friendly : candidate.ProjectKey),
                Text: candidate.Text))
            .ToList();
    }

    private static string EntryDescription(IReadOnlyList<IDescribable> entry, IEnumerable<string> unticked, IReadOnlyList<(string Project, string Text)>? attached = null)
    {
        HashSet<string> left = new(unticked, StringComparer.OrdinalIgnoreCase);
        List<DescriptionPart> parts = Parts(entry, attached);
        List<DescriptionPart> ticked = parts.Where(part => !left.Contains(Key(part))).ToList();
        string description = Describe(ticked.Count > 0 ? ticked : parts);
        return description.Length <= TimesheetLine.MaxDescriptionLength
            ? description
            : description[..(TimesheetLine.MaxDescriptionLength - 1)] + "…";
    }

    /// <summary>How a message is named when it is ticked or unticked: "portal: Fix filters", or the text alone.</summary>
    private static string Key(DescriptionPart part) =>
        part.Project is null ? part.Text : part.Text.Length == 0 ? part.Project : $"{part.Project}: {part.Text}";

    private static string DayKey(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private sealed record LineDraft(string Id, string Description, TimeSpan Raw, List<Piece> Pieces)
    {
        public string? EntryId { get; init; }

        /// <summary>The category an entry's line is logged under.</summary>
        public string? CategoryId { get; init; }

        public IReadOnlyList<EntryWarning> Warnings { get; init; } = [];

        /// <summary>Where the line is logged, when not where its first activity was (an entry's chosen location).</summary>
        public string? Location { get; init; }
    }

    private sealed record Entry(string Id, List<Piece> Pieces, string? CategoryId, string Location);

    /// <summary>One thing a description says, such as a commit subject under its project, and the time behind it.</summary>
    private sealed class DescriptionPart(string? project, string text)
    {
        public string? Project { get; } = project;
        public string Text { get; } = text;
        public TimeSpan Time { get; set; }
        public List<IDescribable> Pieces { get; } = [];
    }

    /// <summary>
    /// Brings each past working day that has something recorded up to the standard hours, by adding the missing time
    /// to that day's line for the top-up category (or a new one).
    /// </summary>
    private static List<TimesheetLine> TopUp(List<TimesheetLine> lines, List<Piece> pieces, WorkspaceConfig config, Dictionary<string, Category> categories,
        WorkCalendar workCalendar, Dictionary<DateOnly, ResolvedLocation> dayLocations, DateOnly? today)
    {
        if (config.Targets.TopUpCategoryId is not { } topUpId || !categories.TryGetValue(topUpId, out Category? topUpCategory))
        {
            return lines;
        }

        HashSet<DateOnly> recorded = pieces.Where(piece => piece.IsCounting && piece.Counted > TimeSpan.Zero).Select(piece => piece.Date).ToHashSet();
        List<TimesheetLine> result = [.. lines];
        foreach (DateOnly day in dayLocations.Keys.Order())
        {
            if (!workCalendar.IsWorkDay(day) || (today is { } now && day >= now) || !recorded.Contains(day))
            {
                continue;
            }

            int missing = workCalendar.ExpectedMinutes(day) - result.Where(line => line.Date == day).Sum(line => line.Minutes);
            missing = Rounding.RoundMinutes(TimeSpan.FromMinutes(missing), config.Rounding);
            if (missing <= 0)
            {
                continue;
            }

            string location = dayLocations[day].Name;
            int index = result.FindIndex(line => line.Date == day && line.CategoryId == topUpId && line.Source == ActivitySource.Agent && line.Location == location);
            if (index < 0)
            {
                index = result.FindIndex(line => line.Date == day && line.CategoryId == topUpId && line.Location == location);
            }

            if (index >= 0)
            {
                result[index] = result[index] with { Minutes = result[index].Minutes + missing, TopUpMinutes = missing };
                continue;
            }

            result.Add(new TimesheetLine
            {
                Id = $"line:{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}:topup:{topUpId}:{location}",
                Date = day,
                CategoryId = topUpId,
                Location = location,
                Description = topUpCategory.Name,
                Source = null,
                Minutes = missing,
                TopUpMinutes = missing,
                Sentiment = config.Export.DefaultSentiment,
            });
        }

        return result
            .OrderBy(line => line.Date)
            .ThenBy(line => line.Start ?? line.Date.ToDateTime(TimeOnly.MaxValue))
            .ThenBy(line => line.Id, StringComparer.Ordinal)
            .ToList();
    }

    private static List<TimesheetLine> ApplyLineOverrides(List<TimesheetLine> lines, Journal journal)
    {
        if (journal.Lines.Count == 0)
        {
            return lines;
        }

        return lines.Select(line => FindLineOverride(line, journal) is { IsEmpty: false } change
            ? line with
            {
                Description = string.IsNullOrWhiteSpace(change.Description) ? line.Description : change.Description.Trim(),
                Sentiment = string.IsNullOrWhiteSpace(change.Sentiment) ? line.Sentiment : change.Sentiment,
                Ticket = string.IsNullOrWhiteSpace(change.Ticket) ? line.Ticket : change.Ticket.Trim(),
                Minutes = change.Minutes is { } minutes ? Math.Max(0, minutes) : line.Minutes,
                Override = change,
            }
            : line).ToList();
    }

    /// <summary>
    /// A line's changes. An entry's line used to be named after the category and location it was split from
    /// ("line:&lt;day&gt;:agent:&lt;category&gt;:&lt;location&gt;:entry:&lt;id&gt;"), so changes saved under that name still apply.
    /// </summary>
    private static LineOverride? FindLineOverride(TimesheetLine line, Journal journal)
    {
        if (journal.Lines.TryGetValue(line.Id, out LineOverride? change))
        {
            return change;
        }

        if (line.EntryId is not { } entryId)
        {
            return null;
        }

        string prefix = $"line:{DayKey(line.Date)}:";
        string suffix = $":entry:{entryId}";
        return journal.Lines.FirstOrDefault(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal) && pair.Key.EndsWith(suffix, StringComparison.Ordinal)).Value;
    }

    private static DaySummary Summarise(DateOnly day, WorkCalendar workCalendar, ResolvedLocation location, List<TimesheetLine> lines,
        List<Piece> pieces, Dictionary<string, Category> categories, Journal journal, DateOnly? today)
    {
        List<TimesheetLine> dayLines = lines.Where(line => line.Date == day).ToList();
        List<Piece> dayPieces = pieces.Where(piece => piece.Date == day && piece.IsCounting).ToList();
        return new DaySummary
        {
            Date = day,
            Kind = workCalendar.KindOf(day),
            HolidayName = workCalendar.HolidayName(day),
            Location = location,
            ExpectedMinutes = workCalendar.ExpectedMinutes(day),
            TotalMinutes = dayLines.Sum(line => line.Minutes),
            BillableMinutes = dayLines.Where(line => IsBillable(line, categories)).Sum(line => line.Minutes),
            LeaveMinutes = dayLines.Where(line => IsLeave(line, categories)).Sum(line => line.Minutes),
            UnmappedMinutes = dayLines.Where(line => line.CategoryId is null).Sum(line => line.Minutes),
            UnmappedCount = dayPieces.Count(piece => piece.Status == ActivityStatus.Unmapped),
            OverlapCount = dayPieces.Count(piece => piece.OverlappedBy.Count > 0),
            ActivityCount = dayPieces.Count,
            IsFuture = today is { } now && day > now,
            IsToday = today is { } current && day == current,
            Note = journal.FindDay(day)?.Note,
        };
    }

    private static PeriodTotals Totalise(List<TimesheetLine> lines, List<DaySummary> days, List<Piece> pieces,
        Dictionary<string, Category> categories, TargetSettings targets)
    {
        int total = lines.Sum(line => line.Minutes);
        int billable = lines.Where(line => IsBillable(line, categories)).Sum(line => line.Minutes);
        int leave = lines.Where(line => IsLeave(line, categories)).Sum(line => line.Minutes);
        int unmapped = lines.Where(line => line.CategoryId is null).Sum(line => line.Minutes);
        int target = (int)Math.Round(targets.BillableTargetHours * 60) - (targets.ReduceTargetByLeave ? leave : 0);
        List<DaySummary> pastDays = days.Where(day => !day.IsFuture && !day.IsToday).ToList();

        return new PeriodTotals
        {
            TotalMinutes = total,
            BillableMinutes = billable,
            LeaveMinutes = leave,
            UnmappedMinutes = unmapped,
            NonBillableMinutes = total - billable - leave - unmapped,
            TargetMinutes = Math.Max(0, target),
            ExpectedMinutes = days.Sum(day => day.ExpectedMinutes),
            WorkDays = days.Count(day => day.Kind == DayKind.WorkDay),
            DaysMissingTime = pastDays.Count(day => day.MissingMinutes > 0),
            MissingMinutes = pastDays.Sum(day => day.MissingMinutes),
            UnmappedActivities = pieces.Count(piece => piece.Status == ActivityStatus.Unmapped),
            OverlappingActivities = pieces.Count(piece => piece.IsCounting && piece.OverlappedBy.Count > 0),
            WeekendOrHolidayDaysWorked = days.Count(day => day.Kind != DayKind.WorkDay && day.TotalMinutes > 0),
            ByCategory = lines
                .GroupBy(line => line.CategoryId)
                .Select(group => new CategoryTotal(group.Key, group.Sum(line => line.Minutes)))
                .Where(categoryTotal => categoryTotal.Minutes > 0)
                .OrderByDescending(categoryTotal => categoryTotal.Minutes)
                .ToList(),
            ByLocation = lines
                .Where(line => line.Minutes > 0)
                .GroupBy(line => line.Location)
                .Select(group => new LocationTotal(group.Key, group.Sum(line => line.Minutes), group.Select(line => line.Date).Distinct().Count()))
                .OrderByDescending(locationTotal => locationTotal.Minutes)
                .ToList(),
        };
    }

    private static bool IsBillable(TimesheetLine line, Dictionary<string, Category> categories) =>
        line.CategoryId is not null && categories.TryGetValue(line.CategoryId, out Category? category) && category.Billable && !category.IsLeave;

    private static bool IsLeave(TimesheetLine line, Dictionary<string, Category> categories) =>
        line.CategoryId is not null && categories.TryGetValue(line.CategoryId, out Category? category) && category.IsLeave;

    private sealed class Piece(Activity activity, string id, DateOnly date, DateTime start, DateTime end, bool timed, TimeSpan raw) : IDescribable
    {
        public Activity Activity { get; } = activity;
        public string Id { get; } = id;
        public DateOnly Date { get; } = date;
        public DateTime Start { get; } = start;
        public DateTime End { get; } = end;
        public bool Timed { get; } = timed;
        public TimeSpan Raw { get; } = raw;
        public RuleMatch Match { get; set; } = RuleMatch.Unmapped;
        public Rule? MappingRule { get; set; }
        public ActivityOverride? Override { get; set; }
        public ActivityStatus Status { get; set; }
        public string? CategoryId { get; set; }
        public TimeSpan Counted { get; set; }
        public IReadOnlyList<string> OverlappedBy { get; set; } = [];
        public ResolvedLocation Location { get; set; } = new("", LocationOrigin.Default);
        public string Description { get; set; } = "";
        public string? LineId { get; set; }

        /// <summary>The entry it is logged in, once it qualified for the one it was grouped into.</summary>
        public string? EntryId { get; set; }

        public string? Note { get; set; }

        public bool IsCounting => Status is ActivityStatus.Counted or ActivityStatus.Unmapped;

        public ActivityResult ToResult() => new()
        {
            Activity = Activity,
            PieceId = Id,
            Date = Date,
            Start = Start,
            End = End,
            Status = Status,
            Match = Match,
            MappingRule = MappingRule,
            CategoryId = CategoryId,
            Location = Location,
            Description = Description,
            Raw = Raw,
            Counted = Counted,
            OverlappedBy = OverlappedBy,
            Override = Override,
            LineId = LineId,
            EntryId = EntryId,
            Note = Note,
        };
    }
}
