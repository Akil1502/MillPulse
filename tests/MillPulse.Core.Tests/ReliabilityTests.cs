using MillPulse.Core.Floor;
using MillPulse.Core.Maintenance;

namespace MillPulse.Core.Tests;

public sealed class ReliabilityTests
{
    [Fact]
    public void Mtbf_is_running_time_per_failure_and_mttr_the_average_repair()
    {
        var figures = Reliability.Compute(
            runSeconds: 40 * 3600,
            failures: 4,
            repairTimes: [TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(30)]);

        Assert.Equal(40, figures.RunHours);
        Assert.Equal(10, figures.MtbfHours);
        Assert.Equal(20, figures.MttrMinutes);
        Assert.Equal(1, figures.RepairHours);
    }

    [Fact]
    public void A_machine_without_failures_has_no_mtbf_or_mttr()
    {
        var figures = Reliability.Compute(runSeconds: 3600, failures: 0, repairTimes: []);

        Assert.Null(figures.MtbfHours);
        Assert.Null(figures.MttrMinutes);
    }

    [Theory]
    [InlineData(StopCode.Mechanical, true)]
    [InlineData(StopCode.Electrical, true)]
    [InlineData(StopCode.MaterialShortage, false)]
    [InlineData(StopCode.QualityStop, false)]
    [InlineData(StopCode.PowerFailure, false)]
    [InlineData(StopCode.Doffing, false)]
    public void Only_faults_a_fitter_or_electrician_fixes_count_as_failures(StopCode code, bool failure)
    {
        Assert.Equal(failure, Reliability.IsFailure(code));
    }
}
