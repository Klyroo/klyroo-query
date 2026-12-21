using System.Collections.Concurrent;

namespace Klyroo.Query;

/// <summary>
/// The half-open range <c>[start, next)</c> that a date filter value stands for, in the user's time zone: a <see cref="FilterValue.Date"/> is that local day
/// (23 or 25 hours long on a daylight saving change), a <see cref="FilterValue.Moment"/> is the hour, minute or second that contains it (or the local day for day
/// granularity). Day boundaries that fall in a daylight saving gap start at the first valid time after the gap, and in an overlap at the earlier instant.
/// Hour, minute and second units are cut using the zone's offset at the instant, so a zone with a half-hour offset gets local hours.
/// </summary>
internal readonly struct DateUnit(DateTimeOffset startUtc, DateTimeOffset nextUtc, DateOnly startDay, DateOnly? nextDay)
{
    // A plain struct, not a record struct: nothing compares, prints or deconstructs it, and a record struct would add ten members to the assembly.
    public DateTimeOffset StartUtc { get; } = startUtc;
    public DateTimeOffset NextUtc { get; } = nextUtc;
    public DateOnly StartDay { get; } = startDay;
    public DateOnly? NextDay { get; } = nextDay;

    public static DateUnit Of(FilterValue value, DateGranularity granularity, TimeZoneInfo zone)
    {
        switch (value)
        {
            case FilterValue.Date date:
                return ForDay(date.Value, zone);
            case FilterValue.Moment moment:
                var offset = zone.GetUtcOffset(moment.Value);
                var local = ToLocal(moment.Value, offset);
                if (granularity == DateGranularity.Day) return ForDay(DateOnly.FromDateTime(local), zone);
                var unit = granularity switch
                {
                    DateGranularity.Hour => TimeSpan.TicksPerHour,
                    DateGranularity.Minute => TimeSpan.TicksPerMinute,
                    _ => TimeSpan.TicksPerSecond,
                };
                var startLocalTicks = local.Ticks - local.Ticks % unit;
                var start = FromLocal(new DateTime(startLocalTicks), offset);
                var next = start.Ticks > DateTimeOffset.MaxValue.Ticks - unit ? DateTimeOffset.MaxValue : start.AddTicks(unit);
                var day = DateOnly.FromDateTime(local);
                return new DateUnit(start, next, day, day == DateOnly.MaxValue ? null : day.AddDays(1));
            default:
                throw new InvalidOperationException("A date filter value must be a Date or a Moment.");
        }
    }

    private static DateUnit ForDay(DateOnly day, TimeZoneInfo zone)
    {
        var nextDay = day == DateOnly.MaxValue ? (DateOnly?)null : day.AddDays(1);
        return new DateUnit(
            LocalStart(day, zone),
            nextDay is { } n ? LocalStart(n, zone) : DateTimeOffset.MaxValue,
            day,
            nextDay);
    }

    private static DateTime ToLocal(DateTimeOffset instant, TimeSpan offset)
    {
        try { return instant.UtcDateTime + offset; }
        catch (ArgumentOutOfRangeException) { return instant.UtcDateTime; }
    }

    private static DateTimeOffset FromLocal(DateTime local, TimeSpan offset)
    {
        try { return new DateTimeOffset(local, offset); }
        catch (ArgumentOutOfRangeException) { return DateTimeOffset.MinValue; }
    }

    /// <summary>Midnight of a local day as an instant (the instant the clocks resume when midnight is in a gap, see <see cref="LocalInstants"/>).</summary>
    private static DateTimeOffset LocalStart(DateOnly day, TimeZoneInfo zone)
    {
        try { return LocalInstants.At(day, TimeOnly.MinValue, zone); }
        catch (ArgumentOutOfRangeException) { return DateTimeOffset.MinValue; }
    }
}

/// <summary>Resolves the IANA time zone ids of requests.</summary>
/// <remarks>
/// The id comes from the client, so it can be anything. Zones that exist and ids that do not are cached apart: the second cache is cleared when full,
/// so made-up ids cost one lookup each and never keep real zones, or the next unknown ids, out of the cache.
/// </remarks>
internal static class TimeZones
{
    internal const int MaxFound = 1024;
    internal const int MaxUnknown = 256;

    private static readonly ConcurrentDictionary<string, TimeZoneInfo> Found = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, byte> Unknown = new(StringComparer.Ordinal);

    /// <summary>The zone with this id (IANA, or whatever the platform accepts), or <see langword="null"/> when there is none.</summary>
    public static TimeZoneInfo? Resolve(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 64) return null;
        if (Found.TryGetValue(id, out var zone)) return zone;
        if (Unknown.ContainsKey(id)) return null;
        if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out zone))
        {
            if (Found.Count < MaxFound) Found[id] = zone;
            return zone;
        }
        if (Unknown.Count >= MaxUnknown) Unknown.Clear();
        Unknown[id] = 0;
        return null;
    }

    internal static bool IsCached(string id) => Found.ContainsKey(id) || Unknown.ContainsKey(id);
}
