using Xunit;

namespace Klyroo.Query.Tests;

public sealed class TimeZoneCacheTests
{
    [Fact]
    public void Unknown_ids_never_keep_real_zones_or_later_unknown_ids_out_of_the_cache()
    {
        // A client can send any id. Hundreds of made-up ones must not fill the cache for good, or every later id is looked up on the system again.
        string? last = null;
        for (var i = 0; i < 600; i++)
        {
            last = $"Nowhere/Zone{i}{Guid.NewGuid():N}"[..40];
            Assert.Null(TimeZones.Resolve(last));
        }

        Assert.NotNull(TimeZones.Resolve("Pacific/Chatham"));
        Assert.True(TimeZones.IsCached("Pacific/Chatham"));
        Assert.True(TimeZones.IsCached(last!));
    }
}
