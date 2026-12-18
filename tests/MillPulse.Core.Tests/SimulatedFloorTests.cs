using MillPulse.Core.Floor;
using MillPulse.Core.Simulation;
using MillPulse.Core.Telemetry;

namespace MillPulse.Core.Tests;

public sealed class SimulatedFloorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);

    private static SimulatedFloor CreateFloor()
    {
        var id = 0;
        var machines = FloorBlueprint.Sections
            .SelectMany(FloorBlueprint.MachinesOf)
            .Select(m => new SimulatedMachine(++id, m.Code, m.SectionCode, m.Kind));
        return new SimulatedFloor(machines, seed: 2026, randomStartState: false);
    }

    [Fact]
    public void Step_publishes_one_reading_per_machine_on_its_own_topic()
    {
        var floor = CreateFloor();

        var readings = floor.Step(Now, TimeSpan.FromSeconds(1));

        Assert.Equal(210, readings.Count);
        Assert.Contains(readings, r => r.Topic == "millpulse/telemetry/RA/RA-07");
        Assert.Equal(readings.Count, readings.Select(r => r.Topic).Distinct().Count());
    }

    [Fact]
    public void Power_cut_affects_only_the_chosen_section()
    {
        var floor = CreateFloor();

        var affected = floor.Apply(new SimulatorCommand(SimulatorCommandType.PowerCut, "RA", 60));
        var readings = floor.Step(Now, TimeSpan.FromSeconds(1));

        Assert.Equal(60, affected);
        Assert.All(readings.Where(r => r.Topic.Contains("/RA/", StringComparison.Ordinal)),
            r => Assert.Equal(StopCode.PowerFailure, r.Message.StopCode));
        Assert.DoesNotContain(readings.Where(r => !r.Topic.Contains("/RA/", StringComparison.Ordinal)),
            r => r.Message.StopCode == StopCode.PowerFailure);
    }

    [Fact]
    public void Restore_all_brings_power_back_within_seconds()
    {
        var floor = CreateFloor();
        floor.Apply(new SimulatorCommand(SimulatorCommandType.PowerCut, "RB", 600));

        var restored = floor.Apply(new SimulatorCommand(SimulatorCommandType.RestoreAll));

        Assert.Equal(60, restored);
        IReadOnlyList<TopicReading> readings = [];
        for (var i = 1; i <= 12; i++)
        {
            readings = floor.Step(Now.AddSeconds(i), TimeSpan.FromSeconds(1));
        }

        Assert.DoesNotContain(readings, r => r.Message.StopCode == StopCode.PowerFailure);
    }

    [Fact]
    public void A_humidity_drift_moves_one_section_and_ends_by_itself()
    {
        var floor = CreateFloor();

        var affected = floor.Apply(new SimulatorCommand(SimulatorCommandType.HumidityDrift, "RA", DurationSeconds: 120, Amount: 15));
        for (var i = 0; i < 90; i++)
        {
            floor.Step(Now.AddSeconds(i), TimeSpan.FromSeconds(1));
        }

        Assert.Equal(60, affected);
        Assert.InRange(floor.ClimateFor("RA").HumidityPct, 66, 72);
        Assert.InRange(floor.ClimateFor("RB").HumidityPct, 52, 58);

        for (var i = 90; i < 400; i++)
        {
            floor.Step(Now.AddSeconds(i), TimeSpan.FromSeconds(1));
        }

        Assert.False(floor.ClimateFor("RA").Drifting);
        Assert.InRange(floor.ClimateFor("RA").HumidityPct, 52, 58);
    }

    [Fact]
    public void Restore_all_also_ends_humidity_drifts()
    {
        var floor = CreateFloor();
        floor.Apply(new SimulatorCommand(SimulatorCommandType.HumidityDrift, "AC", DurationSeconds: 600, Amount: -12));

        floor.Apply(new SimulatorCommand(SimulatorCommandType.RestoreAll));

        Assert.False(floor.ClimateFor("AC").Drifting);
        Assert.Equal(floor.ClimateFor("AC").NormalHumidityPct, floor.ClimateFor("AC").TargetHumidityPct);
    }

    [Fact]
    public void Overheat_and_repair_reach_only_the_chosen_machine()
    {
        var floor = CreateFloor();

        Assert.Equal(1, floor.Apply(new SimulatorCommand(SimulatorCommandType.Overheat, MachineId: 7)));
        Assert.Equal(0, floor.Apply(new SimulatorCommand(SimulatorCommandType.Overheat, MachineId: 7)));
        Assert.Equal(0, floor.Apply(new SimulatorCommand(SimulatorCommandType.Overheat, MachineId: 9_999)));

        Assert.True(floor.SimulatorFor(7).HasFault);
        Assert.False(floor.SimulatorFor(8).HasFault);
        Assert.Equal(1, floor.Apply(new SimulatorCommand(SimulatorCommandType.Repair, MachineId: 7)));
        Assert.False(floor.SimulatorFor(7).HasFault);
        Assert.Equal(0, floor.Apply(new SimulatorCommand(SimulatorCommandType.Repair, MachineId: 7)));
    }
}
