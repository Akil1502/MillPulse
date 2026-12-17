using MillPulse.Core.Floor;

namespace MillPulse.Core.Tests;

public sealed class FloorBlueprintTests
{
    [Fact]
    public void Demo_floor_has_about_two_hundred_machines_with_unique_codes()
    {
        var machines = FloorBlueprint.Sections.SelectMany(FloorBlueprint.MachinesOf).ToList();

        Assert.Equal(210, machines.Count);
        Assert.Equal(machines.Count, machines.Select(m => m.Code).Distinct().Count());
    }

    [Fact]
    public void Sections_are_in_process_order_from_blow_room_to_winding()
    {
        var kinds = FloorBlueprint.Sections.Select(s => s.Kind).ToList();

        Assert.Equal(MachineKind.BlowRoom, kinds[0]);
        Assert.Equal(MachineKind.Autoconer, kinds[^1]);
        Assert.Equal(kinds.OrderBy(k => k), kinds);
    }

    [Fact]
    public void Every_kind_has_a_profile_with_positive_ratings_and_stop_reasons()
    {
        foreach (var profile in MachineProfile.All)
        {
            Assert.True(profile.RatedSpeed > 0, $"{profile.Kind} rated speed");
            Assert.True(profile.RatedOutputKgPerHour > 0, $"{profile.Kind} rated output");
            Assert.NotEmpty(profile.Stops);
            Assert.All(profile.Stops, stop => Assert.NotEqual(StopCode.None, stop.Code));
        }
    }

    [Theory]
    [InlineData(StopCode.None, MachineState.Running)]
    [InlineData(StopCode.Doffing, MachineState.Idle)]
    [InlineData(StopCode.CountChange, MachineState.Idle)]
    [InlineData(StopCode.Mechanical, MachineState.Stopped)]
    [InlineData(StopCode.PowerFailure, MachineState.Stopped)]
    public void Planned_stops_are_idle_and_everything_else_is_a_breakdown(StopCode code, MachineState expected) =>
        Assert.Equal(expected, StopCodes.StateFor(code));
}
