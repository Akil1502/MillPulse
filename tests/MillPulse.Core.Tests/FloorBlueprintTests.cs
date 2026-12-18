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

    [Fact]
    public void A_scaled_floor_multiplies_every_section_and_numbers_large_sections_with_three_digits()
    {
        var scaled = FloorBlueprint.Scaled(10);

        Assert.Equal(2_100, scaled.Sum(s => s.MachineCount));
        Assert.Equal(FloorBlueprint.Sections.Select(s => s.Code), scaled.Select(s => s.Code));
        var ringA = FloorBlueprint.MachinesOf(scaled.Single(s => s.Code == "RA")).ToList();
        Assert.Equal("RA-001", ringA[0].Code);
        Assert.Equal("RA-600", ringA[^1].Code);
        Assert.Equal("BR-01", FloorBlueprint.MachinesOf(scaled[0]).First().Code);
        Assert.Same(FloorBlueprint.Sections, FloorBlueprint.Scaled(1));
    }
}
