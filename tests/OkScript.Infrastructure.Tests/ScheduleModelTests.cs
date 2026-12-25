using OkScript.Application.Scheduling;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class ScheduleModelTests
{
    private static ScheduleDefinition ValidSchedule(string id = "sched-1", params string[] dependsOn) => new()
    {
        ScheduleId = id,
        Name = $"Horaire {id}",
        WorkflowPath = "workflows/daily.json",
        TriggerType = ScheduleTriggerType.Daily,
        TriggerConfigJson = "{\"time\":\"08:30\"}",
        DependsOn = dependsOn
    };

    // ---- declencheurs -----------------------------------------------------

    [Fact]
    public void Once_ComputeNext_ReturnsMomentOnlyWhenStrictlyAfter()
    {
        const string config = "{\"at\":\"2026-12-25T08:00:00+00:00\"}";
        var at = new DateTimeOffset(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);

        Assert.Equal(at, ScheduleTrigger.ComputeNext(ScheduleTriggerType.Once, config, at.AddMinutes(-1)));
        Assert.Null(ScheduleTrigger.ComputeNext(ScheduleTriggerType.Once, config, at));
        Assert.Null(ScheduleTrigger.ComputeNext(ScheduleTriggerType.Once, config, at.AddMinutes(1)));
    }

    [Fact]
    public void ValidateConfig_AcceptsValidShapes_AndRejectsInvalidOnes()
    {
        Assert.Equal("{\"at\":\"2026-12-25T08:00:00+00:00\"}",
            ScheduleTrigger.ValidateConfig(ScheduleTriggerType.Once, "{\"at\":\"2026-12-25T08:00:00+00:00\"}"));
        Assert.Equal("{\"interval_minutes\":30}",
            ScheduleTrigger.ValidateConfig(ScheduleTriggerType.Interval, "{\"interval_minutes\":30}"));
        Assert.Equal("{\"time\":\"08:30\"}",
            ScheduleTrigger.ValidateConfig(ScheduleTriggerType.Daily, "{\"time\":\"08:30\"}"));

        Assert.Throws<ArgumentException>(() => ScheduleTrigger.ValidateConfig("weekly", "{}"));
        Assert.Throws<ArgumentException>(() => ScheduleTrigger.ValidateConfig(ScheduleTriggerType.Once, "{\"at\":\"demain\"}"));
        Assert.Throws<ArgumentException>(() => ScheduleTrigger.ValidateConfig(ScheduleTriggerType.Interval, "{\"interval_minutes\":0}"));
        Assert.Throws<ArgumentException>(() => ScheduleTrigger.ValidateConfig(ScheduleTriggerType.Interval, "{\"interval_minutes\":10081}"));
        Assert.Throws<ArgumentException>(() => ScheduleTrigger.ValidateConfig(ScheduleTriggerType.Daily, "{\"time\":\"25:99\"}"));
        Assert.Throws<ArgumentException>(() => ScheduleTrigger.ValidateConfig(ScheduleTriggerType.Daily, "not json"));
        Assert.Throws<ArgumentException>(() => ScheduleTrigger.ValidateConfig(ScheduleTriggerType.Daily, "[1,2]"));
    }

    [Fact]
    public void Interval_ComputeNext_AndAdvancePast_SkipsMissedOccurrencesOnTheSameGrid()
    {
        const string config = "{\"interval_minutes\":15}";
        var t0 = new DateTimeOffset(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);
        var after = t0.AddMinutes(30);

        Assert.Equal(t0.AddMinutes(45), ScheduleTrigger.ComputeNext(ScheduleTriggerType.Interval, config, after));

        // Previous occurrence at 08:00, now 10:07: next aligned slot is 10:15, all missed slots skipped.
        var advanced = ScheduleTrigger.AdvancePast(ScheduleTriggerType.Interval, config, t0, t0.AddHours(2).AddMinutes(7));
        Assert.Equal(t0.AddHours(2).AddMinutes(15), advanced);

        // A previous occurrence still in the future is returned unchanged.
        Assert.Equal(t0.AddMinutes(5), ScheduleTrigger.AdvancePast(ScheduleTriggerType.Interval, config, t0.AddMinutes(5), t0));
    }

    [Fact]
    public void Daily_ComputeNext_UsesRequestedTimeZone()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("Test+02", TimeSpan.FromHours(2), "Test+02", "Test+02");
        var after = new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.FromHours(2));

        var next = ScheduleTrigger.ComputeNext(ScheduleTriggerType.Daily, "{\"time\":\"08:30\"}", after, zone);

        Assert.Equal(new DateTimeOffset(2026, 12, 26, 8, 30, 0, TimeSpan.FromHours(2)), next);
    }

    [Fact]
    public void Daily_ComputeNext_IsDstSafe()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Central Europe Standard Time");
        var after = new DateTimeOffset(2026, 3, 28, 12, 0, 0, TimeSpan.FromHours(1)); // day before spring-forward

        var next = ScheduleTrigger.ComputeNext(ScheduleTriggerType.Daily, "{\"time\":\"08:30\"}", after, zone);

        Assert.Equal(new DateTimeOffset(2026, 3, 29, 8, 30, 0, TimeSpan.FromHours(2)), next);
        Assert.Equal(TimeSpan.FromHours(2), next!.Value.Offset);

        // 02:30 does not exist on 2026-03-29 in that zone: moved to the first valid instant after the gap, 03:00 (+02:00).
        var inGap = ScheduleTrigger.ComputeNext(ScheduleTriggerType.Daily, "{\"time\":\"02:30\"}",
            new DateTimeOffset(2026, 3, 29, 1, 0, 0, TimeSpan.FromHours(1)), zone);
        Assert.Equal(new DateTimeOffset(2026, 3, 29, 3, 0, 0, TimeSpan.FromHours(2)), inGap);
    }

    [Fact]
    public void ComputeNext_AndAdvancePast_ReturnNull_ForUnreadableConfiguration()
    {
        var now = new DateTimeOffset(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);

        Assert.Null(ScheduleTrigger.ComputeNext("weekly", "{}", now));
        Assert.Null(ScheduleTrigger.ComputeNext(ScheduleTriggerType.Daily, "not json", now));
        Assert.Null(ScheduleTrigger.ComputeNext(ScheduleTriggerType.Once, "{\"at\":12}", now));
        Assert.Null(ScheduleTrigger.AdvancePast(ScheduleTriggerType.Interval, "{\"interval_minutes\":0}", now, now.AddHours(1)));
        Assert.Null(ScheduleTrigger.AdvancePast("unknown", "{}", now, now.AddHours(1)));
    }

    [Fact]
    public void Describe_FormatsEachTriggerType()
    {
        Assert.StartsWith("une fois", ScheduleTrigger.Describe(ScheduleTriggerType.Once, "{\"at\":\"2026-12-25T08:00:00+00:00\"}"));
        Assert.Equal("toutes les 30 min", ScheduleTrigger.Describe(ScheduleTriggerType.Interval, "{\"interval_minutes\":30}"));
        Assert.Equal("quotidien · 08:30", ScheduleTrigger.Describe(ScheduleTriggerType.Daily, "{\"time\":\"08:30\"}"));
        Assert.Equal(ScheduleTriggerType.Daily, ScheduleTrigger.Describe(ScheduleTriggerType.Daily, "not json"));
    }

    // ---- statuts, priorites, limites --------------------------------------

    [Fact]
    public void JobStatus_TerminalSet_IsCaseInsensitive()
    {
        Assert.True(JobStatus.IsTerminal(JobStatus.Succeeded));
        Assert.True(JobStatus.IsTerminal(" FAILED "));
        Assert.True(JobStatus.IsTerminal(JobStatus.Cancelled));
        Assert.False(JobStatus.IsTerminal(JobStatus.Pending));
        Assert.False(JobStatus.IsTerminal(JobStatus.Blocked));
        Assert.False(JobStatus.IsTerminal(JobStatus.Running));
        Assert.False(JobStatus.IsTerminal(null));
    }

    [Fact]
    public void JobPriority_ParsesLabelsAndOrders()
    {
        Assert.Equal(JobPriority.High, JobPriority.Parse("haute"));
        Assert.Equal(JobPriority.Low, JobPriority.Parse("Low"));
        Assert.Equal(JobPriority.Normal, JobPriority.Parse("autre"));
        Assert.Equal(JobPriority.Normal, JobPriority.Parse(null));
        Assert.Equal("Haute", JobPriority.Label(JobPriority.High));
        Assert.Equal("Basse", JobPriority.Label(JobPriority.Low));
        Assert.Equal("Normale", JobPriority.Label(JobPriority.Normal));
        Assert.True(JobPriority.High > JobPriority.Normal && JobPriority.Normal > JobPriority.Low);
    }

    [Fact]
    public void ResourceLimits_DefaultIsValid_AndOutOfRangeValuesAreRejected()
    {
        var limits = ResourceLimits.Default.Validate();

        Assert.Equal(2, limits.MaxConcurrentJobs);
        Assert.Equal(1, limits.MaxJobsPerDevice);
        Assert.Throws<ArgumentOutOfRangeException>(() => new ResourceLimits(0, 1).Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new ResourceLimits(65, 1).Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new ResourceLimits(2, 0).Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new ResourceLimits(2, 9).Validate());
        Assert.Equal(64, new ResourceLimits(64, 8).Validate().MaxConcurrentJobs);
    }

    [Fact]
    public void ScheduledJob_IsTerminal_FollowsStatus()
    {
        var template = new ScheduledJob
        {
            JobId = "job-1", WorkflowPath = "wf.json", ScheduledFor = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow
        };

        Assert.False(template.IsTerminal);
        Assert.True((template with { Status = JobStatus.Failed }).IsTerminal);
        Assert.False((template with { Status = JobStatus.Running }).IsTerminal);
    }

    // ---- validation des horaires ------------------------------------------

    [Fact]
    public void ScheduleDefinition_Validate_AcceptsValidDefinition()
    {
        var schedule = ValidSchedule("sched-1", "sched-0");

        schedule.Validate();
    }

    [Theory]
    [InlineData("", "Nom", "wf.json", "daily", "{\"time\":\"08:30\"}")]
    [InlineData("id", " ", "wf.json", "daily", "{\"time\":\"08:30\"}")]
    [InlineData("id", "Nom", "", "daily", "{\"time\":\"08:30\"}")]
    [InlineData("id", "Nom", "wf.json", "weekly", "{}")]
    [InlineData("id", "Nom", "wf.json", "daily", "not json")]
    public void ScheduleDefinition_Validate_RejectsInvalidFields(string id, string name, string path, string type, string config)
    {
        var schedule = new ScheduleDefinition
        {
            ScheduleId = id, Name = name, WorkflowPath = path, TriggerType = type, TriggerConfigJson = config
        };

        Assert.Throws<ArgumentException>(() => schedule.Validate());
    }

    [Fact]
    public void ScheduleDefinition_Validate_RejectsBlankOrSelfDependency()
    {
        Assert.Throws<ArgumentException>(() => ValidSchedule("sched-1", " ").Validate());
        Assert.Throws<ArgumentException>(() => ValidSchedule("sched-1", "SCHED-1").Validate());
    }

    // ---- graphe de dependances ---------------------------------------------

    [Fact]
    public void DependencyGraph_ValidDag_HasNoIssues()
    {
        var schedules = new[]
        {
            ValidSchedule("a"),
            ValidSchedule("b", "a"),
            ValidSchedule("c", "a", "b")
        };

        Assert.Empty(TaskDependencyGraph.Validate(schedules));
    }

    [Fact]
    public void DependencyGraph_ReportsUnknownDuplicateAndSelfDependencies()
    {
        var schedules = new[]
        {
            ValidSchedule("a", "missing"),
            ValidSchedule("a"),
            ValidSchedule("self", "self"),
            new ScheduleDefinition
            {
                ScheduleId = "blank", Name = "Blank", WorkflowPath = "wf.json",
                TriggerType = ScheduleTriggerType.Daily, TriggerConfigJson = "{\"time\":\"08:30\"}",
                DependsOn = [""]
            }
        };

        var issues = TaskDependencyGraph.Validate(schedules);

        Assert.Contains(issues, i => i.Contains("duplique", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(issues, i => i.Contains("inconnue", StringComparison.OrdinalIgnoreCase) && i.Contains("missing", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(issues, i => i.Contains("lui-meme", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(issues, i => i.Contains("dependance vide", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DependencyGraph_HandlesDependencyDeclaredBeforeItsTarget()
    {
        var schedules = new[]
        {
            ValidSchedule("b", "a"),
            ValidSchedule("a")
        };

        Assert.Empty(TaskDependencyGraph.Validate(schedules));
    }

    [Fact]
    public void DependencyGraph_DetectsTwoNodeAndThreeNodeCycles()
    {
        var twoCycle = TaskDependencyGraph.Validate([ValidSchedule("a", "b"), ValidSchedule("b", "a")]);
        Assert.Contains(twoCycle, i => i.Contains("circulaire", StringComparison.OrdinalIgnoreCase));

        var threeCycle = TaskDependencyGraph.Validate([
            ValidSchedule("a", "c"), ValidSchedule("b", "a"), ValidSchedule("c", "b")
        ]);
        var issue = Assert.Single(threeCycle, i => i.Contains("circulaire", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("a", issue);
        Assert.Contains("b", issue);
        Assert.Contains("c", issue);
    }

    [Fact]
    public void GetUnmetDependencies_RequiresSucceededStatus_CaseInsensitively()
    {
        var schedule = ValidSchedule("c", "a", "b", "d");

        var unmet = TaskDependencyGraph.GetUnmetDependencies(schedule, new Dictionary<string, string?>
        {
            ["a"] = "Succeeded",
            ["b"] = JobStatus.Running,
            ["D"] = " failed "
        });

        Assert.Equal(["b", "d"], unmet);
        Assert.Empty(TaskDependencyGraph.GetUnmetDependencies(ValidSchedule("c"), new Dictionary<string, string?>()));
        Assert.Equal(["a"], TaskDependencyGraph.GetUnmetDependencies(ValidSchedule("c", "a"), new Dictionary<string, string?>()));
    }
}
