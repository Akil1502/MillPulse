using MillPulse.Core.Oee;

namespace MillPulse.Core.Tests;

public sealed class OeeTimesTests
{
    [Fact]
    public void Oee_is_availability_times_performance_times_quality()
    {
        // 8 h planned, 7 h running, at 90% of rated speed, 2% waste. Rated 26 kg/h.
        var output = 26 * 7 * 0.9;
        var times = OeeTimes.ForMachine(8 * 3600, 7 * 3600, output, output * 0.02, 26);

        Assert.Equal(7.0 / 8, times.Availability, 6);
        Assert.Equal(0.9, times.Performance!.Value, 6);
        Assert.Equal(0.98, times.Quality!.Value, 6);
        Assert.Equal(7.0 / 8 * 0.9 * 0.98, times.Oee, 6);
    }

    [Fact]
    public void Losses_add_up_to_the_planned_time_not_spent_fully_productive()
    {
        var times = OeeTimes.ForMachine(3600, 3000, 20, 0.5, 26);

        Assert.Equal(times.PlannedSeconds - times.FullyProductiveSeconds,
            times.DowntimeLossSeconds + times.SpeedLossSeconds + times.QualityLossSeconds, 6);
    }

    [Fact]
    public void Machines_combine_by_time_so_a_long_stop_weighs_more_than_a_short_one()
    {
        var allDay = OeeTimes.ForMachine(28_800, 28_800, 26 * 8, 0, 26);
        var stoppedAllDay = OeeTimes.ForMachine(28_800, 0, 0, 0, 26);
        var briefly = OeeTimes.ForMachine(60, 0, 0, 0, 26);

        Assert.Equal(0.5, (allDay + stoppedAllDay).Oee, 6);
        Assert.Equal(28_800.0 / 28_860, (allDay + briefly).Oee, 6);
    }

    [Fact]
    public void Performance_and_quality_are_unknown_when_nothing_ran()
    {
        var times = OeeTimes.ForMachine(3600, 0, 0, 0, 26);

        Assert.Equal(0, times.Availability);
        Assert.Null(times.Performance);
        Assert.Null(times.Quality);
        Assert.Equal(0, times.Oee);
        Assert.Equal(0, OeeTimes.Zero.Oee);
    }
}
