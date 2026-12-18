using MillPulse.Core.Floor;
using MillPulse.Core.Telemetry;

namespace MillPulse.Core.Simulation;

public sealed record SimulatedMachine(int Id, string Code, string SectionCode, MachineKind Kind);

/// <summary>A reading ready to publish, with the MQTT topic it belongs on.</summary>
public sealed record TopicReading(string Topic, TelemetryMessage Message);

/// <summary>
/// Every simulated machine on the floor, plus each section's room climate. Not thread-safe: the simulator steps
/// it from a single loop and applies commands between steps.
/// </summary>
public sealed class SimulatedFloor
{
    private readonly List<Unit> _units = [];
    private readonly Dictionary<string, SectionClimate> _climates = [];
    private readonly Random _rng;

    public SimulatedFloor(IEnumerable<SimulatedMachine> machines, int seed, bool randomStartState = true)
    {
        _rng = new Random(seed);
        foreach (var machine in machines.OrderBy(m => m.Id))
        {
            var profile = MachineProfile.For(machine.Kind);
            if (!_climates.ContainsKey(machine.SectionCode))
            {
                // Seeds derived from position, not string hashes, which differ between processes.
                var climateSeed = unchecked(seed * 7919 + _climates.Count);
                _climates[machine.SectionCode] = new SectionClimate(profile.TargetHumidityPct, new Random(climateSeed));
            }

            var simulator = new MachineSimulator(
                machine.Id, profile, new Random(unchecked(seed * 397 ^ machine.Id)), randomStartState);
            _units.Add(new Unit(machine, simulator, MqttTopics.Telemetry(machine.SectionCode, machine.Code)));
        }
    }

    public int MachineCount => _units.Count;

    public IReadOnlyList<TopicReading> Step(DateTimeOffset now, TimeSpan dt)
    {
        foreach (var climate in _climates.Values)
        {
            climate.Step(dt);
        }

        var readings = new List<TopicReading>(_units.Count);
        foreach (var unit in _units)
        {
            var climate = _climates[unit.Machine.SectionCode];
            var message = unit.Simulator.Step(now, dt, climate.HumidityPct, climate.TemperatureC);
            readings.Add(new TopicReading(unit.Topic, message));
        }

        return readings;
    }

    /// <summary>Applies a demo scenario. Returns how many machines it affected.</summary>
    public int Apply(SimulatorCommand command)
    {
        switch (command.Type)
        {
            case SimulatorCommandType.PowerCut:
                var duration = TimeSpan.FromSeconds(Math.Clamp(command.DurationSeconds, 1, 3_600));
                var affected = 0;
                foreach (var unit in _units.Where(u => command.SectionCode is null || u.Machine.SectionCode == command.SectionCode))
                {
                    // Power returns at once, but the machines are restarted one by one over about 20 seconds.
                    unit.Simulator.ForceStop(StopCode.PowerFailure, duration + TimeSpan.FromSeconds(_rng.NextDouble() * 20));
                    affected++;
                }

                return affected;

            case SimulatorCommandType.RestoreAll:
                var restored = 0;
                foreach (var unit in _units.Where(u => u.Simulator.StopCode == StopCode.PowerFailure))
                {
                    unit.Simulator.RestorePower(TimeSpan.FromSeconds(_rng.NextDouble() * 10));
                    restored++;
                }

                foreach (var (code, climate) in _climates.Where(c => c.Value.Drifting))
                {
                    climate.EndDrift();
                    restored += _units.Count(u => u.Machine.SectionCode == code);
                }

                return restored;

            case SimulatorCommandType.Overheat:
                return _units.FirstOrDefault(u => u.Machine.Id == command.MachineId)?.Simulator.StartFault() == true ? 1 : 0;

            case SimulatorCommandType.Repair:
                return _units.FirstOrDefault(u => u.Machine.Id == command.MachineId)?.Simulator
                    .Repair(TimeSpan.FromSeconds(2 + _rng.NextDouble() * 3)) == true ? 1 : 0;

            case SimulatorCommandType.HumidityDrift:
                if (command.SectionCode is null || !_climates.TryGetValue(command.SectionCode, out var drifting))
                {
                    return 0;
                }

                drifting.Drift(
                    Math.Clamp(command.Amount, -30, 30),
                    TimeSpan.FromSeconds(Math.Clamp(command.DurationSeconds, 1, 3_600)));
                return _units.Count(u => u.Machine.SectionCode == command.SectionCode);

            default:
                return 0;
        }
    }

    public MachineSimulator SimulatorFor(int machineId) => _units.First(u => u.Machine.Id == machineId).Simulator;

    public SectionClimate ClimateFor(string sectionCode) => _climates[sectionCode];

    private sealed record Unit(SimulatedMachine Machine, MachineSimulator Simulator, string Topic);
}
