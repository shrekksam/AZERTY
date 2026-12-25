using System.Globalization;
using System.Text.Json;

namespace OkScript.Application.Scheduling;

/// <summary>
/// Pure trigger computation for once / interval / daily schedules.
/// Config JSON shapes:
///   once     {"at":"2026-12-21T08:00:00+01:00"}
///   interval {"interval_minutes":30}   (1 to 10080)
///   daily    {"time":"08:30"}          (local wall clock in the given time zone)
/// </summary>
public static class ScheduleTrigger
{
    public static string ValidateConfig(string? triggerType, string? triggerConfigJson)
    {
        var type = NormalizeType(triggerType);
        var json = string.IsNullOrWhiteSpace(triggerConfigJson) ? "{}" : triggerConfigJson;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new ArgumentException($"Configuration de declencheur invalide pour '{type}' : un objet JSON est attendu.");
            switch (type)
            {
                case ScheduleTriggerType.Once:
                    if (!TryReadDate(root, "at", out _))
                        throw new ArgumentException($"Configuration 'once' invalide : 'at' doit etre une date ISO 8601.");
                    break;
                case ScheduleTriggerType.Interval:
                    if (!TryReadIntervalMinutes(root, out _))
                        throw new ArgumentException("Configuration 'interval' invalide : 'interval_minutes' doit etre un entier entre 1 et 10080.");
                    break;
                case ScheduleTriggerType.Daily:
                    if (!TryReadWallTime(root, "time", out _))
                        throw new ArgumentException("Configuration 'daily' invalide : 'time' doit etre une heure locale HH:mm.");
                    break;
            }
        }
        catch (JsonException)
        {
            throw new ArgumentException($"Configuration de declencheur JSON invalide pour '{type}'.");
        }
        return json;
    }

    /// <summary>
    /// Next occurrence strictly after <paramref name="after"/>; null when the schedule is exhausted
    /// or its configuration is unreadable. <paramref name="zone"/> defines the local wall clock used by
    /// <c>daily</c> (defaults to the machine zone).
    /// </summary>
    public static DateTimeOffset? ComputeNext(
        string? triggerType,
        string? triggerConfigJson,
        DateTimeOffset after,
        TimeZoneInfo? zone = null)
    {
        if (string.IsNullOrWhiteSpace(triggerType) || !ScheduleTriggerType.All.Contains(triggerType.Trim()))
            return null;

        try
        {
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(triggerConfigJson) ? "{}" : triggerConfigJson!);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            switch (NormalizeType(triggerType))
            {
                case ScheduleTriggerType.Once:
                    return TryReadDate(root, "at", out var moment) && moment > after ? moment : null;

                case ScheduleTriggerType.Interval:
                    if (!TryReadIntervalMinutes(root, out var minutes)) return null;
                    var interval = TimeSpan.FromMinutes(minutes);
                    if (after > DateTimeOffset.MaxValue - interval) return null;
                    return after + interval;

                case ScheduleTriggerType.Daily:
                    if (!TryReadWallTime(root, "time", out var daily)) return null;
                    var timeZone = zone ?? TimeZoneInfo.Local;
                    var localAfter = TimeZoneInfo.ConvertTime(after, timeZone);
                    for (var dayOffset = 0; dayOffset <= 2; dayOffset++)
                    {
                        var wall = localAfter.Date.AddDays(dayOffset).Add(daily.ToTimeSpan());
                        var occurrence = ToInstant(wall, timeZone);
                        if (occurrence > after) return occurrence;
                    }
                    return null;

                default:
                    return null;
            }
        }
        catch (JsonException)
        {
            return null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Advances a schedule occurrence past <paramref name="now"/>. For interval schedules, missed
    /// occurrences are skipped in constant time and the result stays aligned on the original grid.
    /// </summary>
    public static DateTimeOffset? AdvancePast(string? triggerType, string? triggerConfigJson, DateTimeOffset previous, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(triggerType) || !ScheduleTriggerType.All.Contains(triggerType.Trim()))
            return null;

        if (!NormalizeType(triggerType).Equals(ScheduleTriggerType.Interval, StringComparison.Ordinal))
            return ComputeNext(triggerType, triggerConfigJson, now);

        if (previous > now) return previous;
        try
        {
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(triggerConfigJson) ? "{}" : triggerConfigJson!);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !TryReadIntervalMinutes(document.RootElement, out var minutes))
                return null;
            var step = TimeSpan.FromMinutes(minutes);
            var missed = (now - previous).Ticks / step.Ticks;
            var next = previous + TimeSpan.FromTicks(step.Ticks * (missed + 1));
            return next > now ? next : null;
        }
        catch (JsonException)
        {
            return null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public static string Describe(string? triggerType, string? triggerConfigJson)
    {
        if (string.IsNullOrWhiteSpace(triggerType)) return "?";
        if (!ScheduleTriggerType.All.Contains(triggerType.Trim())) return triggerType;
        var type = NormalizeType(triggerType);
        try
        {
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(triggerConfigJson) ? "{}" : triggerConfigJson!);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return type;
            return type switch
            {
                ScheduleTriggerType.Once => $"une fois · {(root.TryGetProperty("at", out var at) && at.ValueKind == JsonValueKind.String ? at.GetString() : "?")}",
                ScheduleTriggerType.Interval => root.TryGetProperty("interval_minutes", out var minutes) && minutes.TryGetInt32(out var value)
                    ? $"toutes les {value} min"
                    : "intervalle ?",
                ScheduleTriggerType.Daily => root.TryGetProperty("time", out var time) && time.ValueKind == JsonValueKind.String
                    ? $"quotidien · {time.GetString()}"
                    : "quotidien ?",
                _ => type
            };
        }
        catch (JsonException)
        {
            return type;
        }
    }

    private static string NormalizeType(string? triggerType)
    {
        var trimmed = triggerType?.Trim().ToLowerInvariant();
        return trimmed is not null && ScheduleTriggerType.All.Contains(trimmed)
            ? trimmed
            : throw new ArgumentException($"Type de declencheur inconnu : '{triggerType}'.", nameof(triggerType));
    }

    private static bool TryReadDate(JsonElement root, string property, out DateTimeOffset value)
    {
        value = default;
        return root.TryGetProperty(property, out var element) &&
               element.ValueKind == JsonValueKind.String &&
               DateTimeOffset.TryParse(element.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out value);
    }

    private static bool TryReadIntervalMinutes(JsonElement root, out int minutes)
    {
        minutes = 0;
        return root.TryGetProperty("interval_minutes", out var element) &&
               element.ValueKind == JsonValueKind.Number &&
               element.TryGetInt32(out minutes) &&
               minutes is >= 1 and <= 10080;
    }

    private static bool TryReadWallTime(JsonElement root, string property, out TimeOnly value)
    {
        value = default;
        return root.TryGetProperty(property, out var element) &&
               element.ValueKind == JsonValueKind.String &&
               TimeOnly.TryParse(element.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }

    /// <summary>
    /// Converts a wall-clock time of <paramref name="zone"/> into an instant, using the offset valid
    /// on that day (DST-safe). A wall time inside a spring-forward gap moves to the first valid instant after it.
    /// </summary>
    private static DateTimeOffset ToInstant(DateTime wall, TimeZoneInfo zone)
    {
        if (zone.IsInvalidTime(wall))
        {
            var adjusted = wall;
            while (zone.IsInvalidTime(adjusted)) adjusted = adjusted.AddMinutes(15);
            wall = adjusted;
        }
        return new DateTimeOffset(wall, zone.GetUtcOffset(wall));
    }
}
