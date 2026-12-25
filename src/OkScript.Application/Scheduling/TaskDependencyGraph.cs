namespace OkScript.Application.Scheduling;

/// <summary>Validation and queries for schedule dependencies (DAG, no cycle, no self-dependency).</summary>
public static class TaskDependencyGraph
{
    /// <summary>
    /// Returns the list of dependency problems: duplicate ids, empty or unknown dependencies,
    /// self-dependencies and dependency cycles. An empty list means the graph is valid.
    /// </summary>
    public static IReadOnlyList<string> Validate(IReadOnlyList<ScheduleDefinition> schedules)
    {
        ArgumentNullException.ThrowIfNull(schedules);
        var issues = new List<string>();
        var byId = new Dictionary<string, ScheduleDefinition>(StringComparer.OrdinalIgnoreCase);

        foreach (var schedule in schedules)
        {
            if (schedule is null)
            {
                issues.Add("Un horaire est nul.");
                continue;
            }
            if (string.IsNullOrWhiteSpace(schedule.ScheduleId))
            {
                issues.Add("Un horaire a un identifiant vide.");
                continue;
            }
            if (!byId.TryAdd(schedule.ScheduleId.Trim(), schedule))
                issues.Add($"Identifiant d'horaire duplique : {schedule.ScheduleId}.");
        }

        // Dependencies are checked once all ids are known, whatever the declaration order.
        foreach (var schedule in byId.Values)
        {
            foreach (var dependency in schedule.DependsOn ?? [])
            {
                if (string.IsNullOrWhiteSpace(dependency))
                {
                    issues.Add($"Horaire '{schedule.ScheduleId}' : dependance vide.");
                    continue;
                }
                var trimmed = dependency.Trim();
                if (trimmed.Equals(schedule.ScheduleId.Trim(), StringComparison.OrdinalIgnoreCase))
                    issues.Add($"Horaire '{schedule.ScheduleId}' : dependance a lui-meme.");
                else if (!byId.ContainsKey(trimmed))
                    issues.Add($"Horaire '{schedule.ScheduleId}' : dependance inconnue '{dependency}'.");
            }
        }

        var state = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); // 0/absent: unvisited, 1: visiting, 2: done
        var path = new List<string>();
        foreach (var id in byId.Keys)
        {
            if (state.TryGetValue(id, out var value) && value != 0) continue;
            Visit(id);
        }

        void Visit(string id)
        {
            state[id] = 1;
            path.Add(id);
            foreach (var dependency in byId[id].DependsOn ?? [])
            {
                if (string.IsNullOrWhiteSpace(dependency)) continue;
                var trimmed = dependency.Trim();
                if (trimmed.Equals(id, StringComparison.OrdinalIgnoreCase)) continue;
                if (!byId.ContainsKey(trimmed)) continue;
                var depState = state.TryGetValue(trimmed, out var existing) ? existing : 0;
                if (depState == 0)
                {
                    Visit(trimmed);
                }
                else if (depState == 1)
                {
                    var start = path.FindIndex(item => item.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
                    var cycle = string.Join(" -> ", path.Skip(start).Append(trimmed));
                    var issue = $"Dependance circulaire : {cycle}.";
                    if (!issues.Contains(issue)) issues.Add(issue);
                }
            }
            path.RemoveAt(path.Count - 1);
            state[id] = 2;
        }

        return issues;
    }

    /// <summary>
    /// Returns the dependency ids that have not succeeded yet. A missing status or a status
    /// other than <see cref="JobStatus.Succeeded"/> leaves the dependency unmet (case-insensitive).
    /// </summary>
    public static IReadOnlyList<string> GetUnmetDependencies(
        ScheduleDefinition schedule,
        IReadOnlyDictionary<string, string?> lastStatusByScheduleId)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(lastStatusByScheduleId);

        var unmet = new List<string>();
        foreach (var dependency in schedule.DependsOn ?? [])
        {
            if (string.IsNullOrWhiteSpace(dependency)) continue;
            var trimmed = dependency.Trim();
            var status = FindStatus(lastStatusByScheduleId, trimmed);
            if (!string.Equals(status?.Trim(), JobStatus.Succeeded, StringComparison.OrdinalIgnoreCase) &&
                !unmet.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                unmet.Add(trimmed);
        }
        return unmet;
    }

    private static string? FindStatus(IReadOnlyDictionary<string, string?> statuses, string scheduleId)
    {
        if (statuses.TryGetValue(scheduleId, out var direct)) return direct;
        foreach (var pair in statuses)
        {
            if (pair.Key.Trim().Equals(scheduleId, StringComparison.OrdinalIgnoreCase))
                return pair.Value;
        }
        return null;
    }
}
