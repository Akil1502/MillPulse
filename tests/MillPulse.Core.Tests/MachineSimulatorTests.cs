using MillPulse.Core.Floor;
using MillPulse.Core.Simulation;

namespace MillPulse.Core.Tests;

public sealed class MachineSimulatorTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);
    private static readonly MachineProfile Ring = MachineProfile.For(MachineKind.RingFrame);

    [Fact]
    public void Same_seed_gives_the_same_readings()
    {
        var a = new MachineSimulator(1, Ring, new Random(42));
        var b = new MachineSimulator(1, Ring, new Random(42));

        for (var i = 0; i < 3_600; i++)
        {
            var now = Start.AddSeconds(i);
            Assert.Equal(a.Step(now, Tick, 55, 31), b.Step(now, Tick, 55, 31));
        }
    }

    [Fact]
    public void Running_machine_produces_rated_output_scaled_by_speed()
    {
        var machine = new MachineSimulator(1, Ring, new Random(1), randomStartState: false);
        machine.Step(Start, MachineSimulator.RampUp, 55, 31);

        var reading = machine.Step(Start.AddSeconds(10), Tick, 55, 31);

        Assert.Equal(MachineState.Running, reading.State);
        var expected = Ring.RatedOutputKgPerHour * (reading.Speed / Ring.RatedSpeed) / 3600;
        Assert.Equal(expected, reading.OutputKg, precision: 5);
    }

    [Fact]
    public void Power_cut_stops_the_machine_then_it_ramps_back_up()
    {
        var machine = new MachineSimulator(1, Ring, new Random(7), randomStartState: false);
        machine.ForceStop(StopCode.PowerFailure, TimeSpan.FromSeconds(5));

        var during = machine.Step(Start, Tick, 55, 31);
        Assert.Equal(MachineState.Stopped, during.State);
        Assert.Equal(StopCode.PowerFailure, during.StopCode);
        Assert.Equal(0, during.Speed);
        Assert.Equal(0, during.OutputKg);
        Assert.Equal(0, during.Breaks);

        var readings = Enumerable.Range(1, 20).Select(i => machine.Step(Start.AddSeconds(i), Tick, 55, 31)).ToList();
        var firstRunning = readings.First(r => r.State == MachineState.Running);
        Assert.True(firstRunning.Speed < Ring.RatedSpeed * 0.5, "restarts slowly, not at full speed");
        Assert.True(readings[^1].Speed > Ring.RatedSpeed * 0.9, "reaches near rated speed after the ramp");
    }

    [Fact]
    public void Restoring_power_shortens_a_long_power_cut()
    {
        var machine = new MachineSimulator(1, Ring, new Random(7), randomStartState: false);
        machine.ForceStop(StopCode.PowerFailure, TimeSpan.FromHours(1));

        machine.RestorePower(TimeSpan.FromSeconds(2));

        Assert.Equal(TimeSpan.FromSeconds(2), machine.RemainingStop);
    }

    [Fact]
    public void Machines_stop_from_time_to_time_with_a_reason()
    {
        var machine = new MachineSimulator(1, Ring, new Random(3), randomStartState: false);

        var states = Enumerable.Range(0, 4 * 3_600).Select(i => machine.Step(Start.AddSeconds(i), Tick, 55, 31)).ToList();

        Assert.Contains(states, r => r.State != MachineState.Running);
        Assert.All(states.Where(r => r.State != MachineState.Running), r => Assert.NotEqual(StopCode.None, r.StopCode));
        // Mostly running: a demo floor around 85-95% efficient.
        Assert.InRange(states.Count(r => r.State == MachineState.Running) / (double)states.Count, 0.75, 0.98);
    }

    [Theory]
    [InlineData(55, 1.0)]
    [InlineData(57, 1.0)]
    [InlineData(60, 1.24)]
    [InlineData(50, 1.24)]
    public void End_breaks_rise_when_humidity_drifts_from_target(double humidity, double expectedFactor)
    {
        var machine = new MachineSimulator(1, Ring, new Random(1), randomStartState: false);

        Assert.Equal(expectedFactor, machine.HumidityFactor(humidity), precision: 6);
    }

    [Fact]
    public void Part_of_the_output_becomes_waste_and_more_when_humidity_raises_breaks()
    {
        static double WasteShare(double humidity)
        {
            var machine = new MachineSimulator(1, Ring, new Random(5), randomStartState: false);
            double output = 0, waste = 0;
            for (var i = 0; i < 8 * 3_600; i++)
            {
                var reading = machine.Step(Start.AddSeconds(i), Tick, humidity, 31);
                Assert.InRange(reading.WasteKg, 0, reading.OutputKg);
                output += reading.OutputKg;
                waste += reading.WasteKg;
            }

            return waste / output;
        }

        var normal = WasteShare(55);
        Assert.InRange(normal, 0.01, 0.03);
        Assert.True(WasteShare(62) > normal);
    }
}
