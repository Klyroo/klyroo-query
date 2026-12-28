using Xunit;

namespace Klyroo.Query.Tests;

public sealed class TimeZoneTests
{
    private sealed record Shipment(
        int Id,
        DateTimeOffset ShippedAt,
        DateTime UtcRecordedAt,
        DateTime LocalRecordedAt,
        DateOnly CalendarDay);

    private static readonly DataListSchema<Shipment> Schema = DataListSchema.For<Shipment>(s => s
        .RowKey(x => x.Id)
        .Field(x => x.ShippedAt, f => f.Filter(DataListFilter.Date()))
        .Field(x => x.UtcRecordedAt, f => f.Filter(DataListFilter.Date()))
        .Field(x => x.LocalRecordedAt, f => f.StoresLocalTime().Filter(DataListFilter.Date()))
        .Field(x => x.CalendarDay, f => f.Filter(DataListFilter.Date()))
        .DefaultSort(x => x.Id));

    private static readonly DataListSchema<Shipment> HourlyLocalSchema = DataListSchema.For<Shipment>(s => s
        .RowKey(x => x.Id)
        .Field(x => x.UtcRecordedAt, f => f.Filter(DataListFilter.Date(DateGranularity.Hour)))
        .Field(x => x.LocalRecordedAt, f => f.StoresLocalTime().Filter(DataListFilter.Date(DateGranularity.Hour)))
        .DefaultSort(x => x.Id));

    private static Shipment At(int id, DateTimeOffset utc, DateTime? localWallClock = null, DateOnly? day = null) =>
        new(
            id,
            utc,
            utc.UtcDateTime,
            DateTime.SpecifyKind(localWallClock ?? utc.UtcDateTime, DateTimeKind.Unspecified),
            day ?? DateOnly.FromDateTime(utc.UtcDateTime));

    private static DataListRequest DateRequest(string field, FilterOperator op, DateOnly day, string? timeZone = null) =>
        new(
            DataListPaging.None.Instance,
            [],
            DataListFilterGroup.And(new FilterRule(field, op, new FilterValue.Date(day))),
            timeZone: timeZone);

    [Fact]
    public void Date_filter_uses_the_request_time_zone_and_defaults_to_UTC()
    {
        // In Europe/Paris (UTC+1 in early March), 2026-03-02 is [2026-03-01T23:00Z, 2026-03-02T23:00Z).
        var shipments = new[]
        {
            At(1, new DateTimeOffset(2026, 3, 1, 22, 59, 59, TimeSpan.Zero)), // Mar 1 in UTC and Paris
            At(2, new DateTimeOffset(2026, 3, 1, 23, 30, 0, TimeSpan.Zero)),  // Mar 1 in UTC, Mar 2 (00:30+01) in Paris
            At(3, new DateTimeOffset(2026, 3, 2, 12, 0, 0, TimeSpan.Zero)),   // Mar 2 in UTC and Paris
            At(4, new DateTimeOffset(2026, 3, 2, 23, 0, 0, TimeSpan.Zero)),   // Mar 2 in UTC, Mar 3 (00:00+01) in Paris
        };

        var march2 = new DateOnly(2026, 3, 2);

        var inParis = Schema.ExecuteInMemory(shipments, DateRequest("shippedAt", FilterOperator.Is, march2, "Europe/Paris"));
        Assert.Equal([2, 3], inParis.Items.Select(x => x.Id));

        var withoutZone = Schema.ExecuteInMemory(shipments, DateRequest("shippedAt", FilterOperator.Is, march2));
        Assert.Equal([3, 4], withoutZone.Items.Select(x => x.Id));

        // An unknown time zone is cleared by Sanitize and falls back to UTC.
        var unknownZone = Schema.ExecuteInMemory(shipments, DateRequest("shippedAt", FilterOperator.Is, march2, "Nowhere/Unknown"));
        Assert.Equal([3, 4], unknownZone.Items.Select(x => x.Id));

        // Before and After use the same zone-adjusted day boundaries.
        var beforeInParis = Schema.ExecuteInMemory(shipments, DateRequest("shippedAt", FilterOperator.Before, march2, "Europe/Paris"));
        Assert.Equal([1], beforeInParis.Items.Select(x => x.Id));

        var afterInParis = Schema.ExecuteInMemory(shipments, DateRequest("shippedAt", FilterOperator.After, march2, "Europe/Paris"));
        Assert.Equal([4], afterInParis.Items.Select(x => x.Id));

        // DateOnly fields compare the calendar day itself regardless of the request's time zone.
        var byDateOnly = Schema.ExecuteInMemory(shipments, DateRequest("calendarDay", FilterOperator.Is, march2, "Europe/Paris"));
        Assert.Equal([3, 4], byDateOnly.Items.Select(x => x.Id));
    }

    [Fact]
    public void StoresLocalTime_compares_wall_clock_DateTime_values_in_the_request_zone()
    {
        var shipments = new[]
        {
            // 2026-03-01T23:30Z is 2026-03-02 00:30 in Europe/Paris, but wall-clock value 2026-03-01 23:30 is still March 1.
            At(1, new DateTimeOffset(2026, 3, 1, 23, 30, 0, TimeSpan.Zero), localWallClock: new DateTime(2026, 3, 1, 23, 30, 0)),
            At(2, new DateTimeOffset(2026, 3, 1, 23, 30, 0, TimeSpan.Zero), localWallClock: new DateTime(2026, 3, 2, 0, 30, 0)),
            At(3, new DateTimeOffset(2026, 3, 2, 22, 59, 59, TimeSpan.Zero), localWallClock: new DateTime(2026, 3, 2, 23, 59, 59)),
            At(4, new DateTimeOffset(2026, 3, 2, 23, 0, 0, TimeSpan.Zero), localWallClock: new DateTime(2026, 3, 3, 0, 0, 0)),
        };

        var march2 = new DateOnly(2026, 3, 2);

        // Without StoresLocalTime, DateTime is treated as UTC instants: [2026-03-01T23:00Z, 2026-03-02T23:00Z).
        var utcField = Schema.ExecuteInMemory(shipments, DateRequest("utcRecordedAt", FilterOperator.Is, march2, "Europe/Paris"));
        Assert.Equal([1, 2, 3], utcField.Items.Select(x => x.Id));

        // With StoresLocalTime, bounds are wall-clock [2026-03-02 00:00:00, 2026-03-03 00:00:00).
        var localField = Schema.ExecuteInMemory(shipments, DateRequest("localRecordedAt", FilterOperator.Is, march2, "Europe/Paris"));
        Assert.Equal([2, 3], localField.Items.Select(x => x.Id));

        // At hour granularity, a Moment at 2026-03-01T23:30Z cuts the 00:00..01:00 wall-clock hour of March 2 in Europe/Paris,
        // whereas in UTC it cuts the 23:00..24:00 hour of March 1.
        var moment = new FilterValue.Moment(new DateTimeOffset(2026, 3, 1, 23, 30, 0, TimeSpan.Zero));

        var localHourInParis = HourlyLocalSchema.ExecuteInMemory(shipments, new DataListRequest(
            DataListPaging.None.Instance,
            [],
            DataListFilterGroup.And(new FilterRule("localRecordedAt", FilterOperator.Is, moment)),
            timeZone: "Europe/Paris"));
        Assert.Equal([2], localHourInParis.Items.Select(x => x.Id));

        var localHourInUtc = HourlyLocalSchema.ExecuteInMemory(shipments, new DataListRequest(
            DataListPaging.None.Instance,
            [],
            DataListFilterGroup.And(new FilterRule("localRecordedAt", FilterOperator.Is, moment))));
        Assert.Equal([1], localHourInUtc.Items.Select(x => x.Id));

        var utcHourInParis = HourlyLocalSchema.ExecuteInMemory(shipments, new DataListRequest(
            DataListPaging.None.Instance,
            [],
            DataListFilterGroup.And(new FilterRule("utcRecordedAt", FilterOperator.Is, moment)),
            timeZone: "Europe/Paris"));
        Assert.Equal([1, 2], utcHourInParis.Items.Select(x => x.Id));
    }

    [Fact]
    public void Spring_forward_DST_day_is_23_hours_long()
    {
        // Europe/Paris springs forward on 2026-03-29 (02:00 CET -> 03:00 CEST):
        // local day 2026-03-29 is [2026-03-28T23:00Z, 2026-03-29T22:00Z), 23 hours long.
        var shipments = new[]
        {
            At(1, new DateTimeOffset(2026, 3, 28, 22, 59, 59, TimeSpan.Zero)), // 2026-03-28 23:59:59+01
            At(2, new DateTimeOffset(2026, 3, 28, 23, 0, 0, TimeSpan.Zero)),   // 2026-03-29 00:00:00+01
            At(3, new DateTimeOffset(2026, 3, 29, 1, 0, 0, TimeSpan.Zero)),    // 2026-03-29 03:00:00+02 (right after jump)
            At(4, new DateTimeOffset(2026, 3, 29, 21, 59, 59, TimeSpan.Zero)), // 2026-03-29 23:59:59+02
            At(5, new DateTimeOffset(2026, 3, 29, 22, 0, 0, TimeSpan.Zero)),   // 2026-03-30 00:00:00+02 (23h after start)
            At(6, new DateTimeOffset(2026, 3, 29, 22, 30, 0, TimeSpan.Zero)),  // 2026-03-30 00:30:00+02 (would match a naive 24h day)
        };

        var result = Schema.ExecuteInMemory(shipments, DateRequest("shippedAt", FilterOperator.Is, new DateOnly(2026, 3, 29), "Europe/Paris"));
        Assert.Equal([2, 3, 4], result.Items.Select(x => x.Id));
    }

    [Fact]
    public void Fall_back_DST_day_is_25_hours_long()
    {
        // Europe/Paris falls back on 2026-10-25 (03:00 CEST -> 02:00 CET):
        // local day 2026-10-25 is [2026-10-24T22:00Z, 2026-10-25T23:00Z), 25 hours long.
        var shipments = new[]
        {
            At(1, new DateTimeOffset(2026, 10, 24, 21, 59, 59, TimeSpan.Zero)), // 2026-10-24 23:59:59+02
            At(2, new DateTimeOffset(2026, 10, 24, 22, 0, 0, TimeSpan.Zero)),   // 2026-10-25 00:00:00+02
            At(3, new DateTimeOffset(2026, 10, 25, 0, 30, 0, TimeSpan.Zero)),   // 2026-10-25 02:30:00+02 (first pass)
            At(4, new DateTimeOffset(2026, 10, 25, 1, 30, 0, TimeSpan.Zero)),   // 2026-10-25 02:30:00+01 (second pass)
            At(5, new DateTimeOffset(2026, 10, 25, 22, 30, 0, TimeSpan.Zero)),  // 2026-10-25 23:30:00+01 (24.5h after start)
            At(6, new DateTimeOffset(2026, 10, 25, 22, 59, 59, TimeSpan.Zero)), // 2026-10-25 23:59:59+01
            At(7, new DateTimeOffset(2026, 10, 25, 23, 0, 0, TimeSpan.Zero)),   // 2026-10-26 00:00:00+01 (25h after start)
        };

        var result = Schema.ExecuteInMemory(shipments, DateRequest("shippedAt", FilterOperator.Is, new DateOnly(2026, 10, 25), "Europe/Paris"));
        Assert.Equal([2, 3, 4, 5, 6], result.Items.Select(x => x.Id));
    }
}
