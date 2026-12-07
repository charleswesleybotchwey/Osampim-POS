using FluentAssertions;
using Osampim.Shared.Abstractions;

namespace Osampim.Tests;

public class OfflineTimeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 14, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(72);
    private static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(5);

    [Fact]
    public void Missing_or_unreadable_header_means_an_online_request()
    {
        OfflineTime.Resolve(null, Now, MaxAge, Tolerance).Should().BeNull();
        OfflineTime.Resolve("  ", Now, MaxAge, Tolerance).Should().BeNull();
        OfflineTime.Resolve("yesterday", Now, MaxAge, Tolerance).Should().BeNull();
    }

    [Fact]
    public void Capture_time_inside_the_window_is_trusted()
    {
        OfflineTime.Resolve("2026-12-07T11:30:00Z", Now, MaxAge, Tolerance).Should().Be(new DateTimeOffset(2026, 12, 7, 11, 30, 0, TimeSpan.Zero));
        OfflineTime.Resolve("2026-12-07T11:30:00+01:00", Now, MaxAge, Tolerance).Should().Be(new DateTimeOffset(2026, 12, 7, 10, 30, 0, TimeSpan.Zero));
    }

    [Fact]
    public void Slightly_fast_device_clock_is_capped_at_server_time()
    {
        OfflineTime.Resolve("2026-12-07T14:03:00Z", Now, MaxAge, Tolerance).Should().Be(Now);
    }

    [Fact]
    public void Untrustworthy_times_fall_back_to_server_time_but_still_count_as_offline()
    {
        OfflineTime.Resolve("2026-12-08T14:00:00Z", Now, MaxAge, Tolerance).Should().Be(Now);
        OfflineTime.Resolve("2026-11-01T09:00:00Z", Now, MaxAge, Tolerance).Should().Be(Now);
    }
}
