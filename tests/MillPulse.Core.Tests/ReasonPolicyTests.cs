using MillPulse.Core.Downtime;
using MillPulse.Core.Floor;

namespace MillPulse.Core.Tests;

public sealed class ReasonPolicyTests
{
    private static readonly TimeSpan Threshold = TimeSpan.FromMinutes(1);

    [Theory]
    [InlineData(MachineState.Stopped, StopCode.Mechanical, 90, true)]
    [InlineData(MachineState.Stopped, StopCode.Electrical, 60, true)]
    [InlineData(MachineState.Stopped, StopCode.Mechanical, 59, false)]
    [InlineData(MachineState.Stopped, StopCode.PowerFailure, 600, false)]
    [InlineData(MachineState.Idle, StopCode.Doffing, 600, false)]
    [InlineData(MachineState.Offline, StopCode.None, 600, false)]
    public void Only_long_breakdowns_other_than_power_cuts_need_a_reason(
        MachineState state, StopCode reported, int seconds, bool expected)
    {
        Assert.Equal(expected, ReasonPolicy.RequiresReason(state, reported, TimeSpan.FromSeconds(seconds), Threshold));
    }

    [Fact]
    public void A_confirmed_reason_settles_the_stop()
    {
        Assert.True(ReasonPolicy.NeedsReason(MachineState.Stopped, StopCode.Mechanical, null, TimeSpan.FromMinutes(5), Threshold));
        Assert.False(ReasonPolicy.NeedsReason(MachineState.Stopped, StopCode.Mechanical, StopCode.Mechanical, TimeSpan.FromMinutes(5), Threshold));
    }

    [Theory]
    [InlineData(StopCode.Mechanical, true)]
    [InlineData(StopCode.PowerFailure, true)]
    [InlineData(StopCode.None, false)]
    [InlineData((StopCode)99, false)]
    public void Operators_can_pick_any_real_reason(StopCode code, bool expected)
    {
        Assert.Equal(expected, ReasonPolicy.IsSelectable(code));
    }
}
