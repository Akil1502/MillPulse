using MillPulse.Core.Floor;
using MillPulse.Core.Telemetry;

namespace MillPulse.Core.Simulation;

/// <summary>
/// Simulates one machine's controller. Each <see cref="Step"/> advances it by one tick and returns the reading it
/// would publish. All randomness comes from the <see cref="Random"/> passed in, so a seeded run is repeatable.
/// </summary>
public sealed class MachineSimulator
{
    /// <summary>Time a machine takes to reach full speed after a restart.</summary>
    public static readonly TimeSpan RampUp = TimeSpan.FromSeconds(8);

    private readonly MachineProfile _profile;
    private readonly Random _rng;
    private readonly double _condition;

    private MachineState _state = MachineState.Running;
    private StopCode _stopCode = StopCode.None;
    private TimeSpan _remainingStop;
    private TimeSpan _sinceRestart = RampUp;
    private double _temperatureC;

    public MachineSimulator(int machineId, MachineProfile profile, Random rng, bool randomStartState = true)
    {
        MachineId = machineId;
        _profile = profile;
        _rng = rng;
        // Older or worn machines never quite reach rated speed.
        _condition = 0.94 + 0.06 * rng.NextDouble();
        _temperatureC = profile.RunningTemperatureC;

        // Start some machines mid-stop so a fresh floor looks like a real one, not 100% green.
        if (randomStartState && rng.NextDouble() < 0.1)
        {
            var stop = PickStop();
            BeginStop(stop.Code, TimeSpan.FromMinutes(stop.MeanMinutes * rng.NextDouble()));
        }
    }

    public int MachineId { get; }
    public MachineState State => _state;
    public StopCode StopCode => _stopCode;
    public TimeSpan RemainingStop => _remainingStop;

    public TelemetryMessage Step(DateTimeOffset now, TimeSpan dt, double humidityPct, double ambientC)
    {
        var seconds = dt.TotalSeconds;

        if (_state == MachineState.Running)
        {
            _sinceRestart += dt;
            var stopProbability = seconds / (_profile.MeanMinutesBetweenStops * 60);
            if (_rng.NextDouble() < stopProbability)
            {
                var stop = PickStop();
                BeginStop(stop.Code, SampleDuration(stop.MeanMinutes));
            }
        }
        else
        {
            _remainingStop -= dt;
            if (_remainingStop <= TimeSpan.Zero)
            {
                Restart();
            }
        }

        var running = _state == MachineState.Running;
        var ramp = Math.Min(1, _sinceRestart / RampUp);
        var noise = 1 + (_rng.NextDouble() - 0.5) * 0.02;
        var speed = running ? _profile.RatedSpeed * _condition * ramp * noise : 0;
        var speedRatio = speed / _profile.RatedSpeed;

        var outputKg = running ? _profile.RatedOutputKgPerHour * speedRatio * seconds / 3600 : 0;
        var breaks = running
            ? SamplePoisson(_profile.BreaksPerHour * seconds / 3600 * speedRatio * HumidityFactor(humidityPct))
            : 0;
        var wasteKg = running
            ? Math.Min(outputKg, outputKg * _profile.Waste.Fraction * (0.8 + 0.4 * _rng.NextDouble()) + breaks * _profile.Waste.KgPerBreak)
            : 0;

        // Motors warm up while running and cool towards the room temperature when stopped (time constant 2 min).
        var targetTemperature = running ? _profile.RunningTemperatureC * (0.9 + 0.1 * speedRatio) : ambientC;
        _temperatureC += (targetTemperature - _temperatureC) * (1 - Math.Exp(-seconds / 120));

        return new TelemetryMessage(
            MachineId,
            now,
            _state,
            _stopCode,
            Math.Round(speed, 1),
            Math.Round(outputKg, 6),
            breaks,
            Math.Round(_temperatureC, 1),
            Math.Round(humidityPct, 1),
            Math.Round(wasteKg, 6));
    }

    /// <summary>Stops the machine for a known time, for example a power cut. Overrides any current stop.</summary>
    public void ForceStop(StopCode code, TimeSpan duration) => BeginStop(code, duration);

    /// <summary>Ends a power cut early, restarting after <paramref name="restartDelay"/> (machines come back one by one).</summary>
    public void RestorePower(TimeSpan restartDelay)
    {
        if (_stopCode == StopCode.PowerFailure)
        {
            _remainingStop = restartDelay;
        }
    }

    /// <summary>End breaks rise when the room humidity drifts away from the section's target.</summary>
    internal double HumidityFactor(double humidityPct)
    {
        var deviation = Math.Abs(humidityPct - _profile.TargetHumidityPct);
        return 1 + 0.08 * Math.Max(0, deviation - 2);
    }

    private void BeginStop(StopCode code, TimeSpan duration)
    {
        _state = StopCodes.StateFor(code);
        _stopCode = code;
        _remainingStop = duration;
    }

    private void Restart()
    {
        _state = MachineState.Running;
        _stopCode = StopCode.None;
        _remainingStop = TimeSpan.Zero;
        _sinceRestart = TimeSpan.Zero;
    }

    private StopProfile PickStop()
    {
        var total = _profile.Stops.Sum(s => s.Weight);
        var roll = _rng.NextDouble() * total;
        foreach (var stop in _profile.Stops)
        {
            roll -= stop.Weight;
            if (roll <= 0)
            {
                return stop;
            }
        }

        return _profile.Stops[^1];
    }

    /// <summary>Uniform between half and one and a half times the mean: varied, but never absurdly long.</summary>
    private TimeSpan SampleDuration(double meanMinutes) =>
        TimeSpan.FromMinutes(meanMinutes * (0.5 + _rng.NextDouble()));

    private int SamplePoisson(double lambda)
    {
        if (lambda <= 0)
        {
            return 0;
        }

        // Knuth's method: fine for the small rates of a one-second tick.
        var limit = Math.Exp(-lambda);
        var k = 0;
        var p = 1.0;
        do
        {
            k++;
            p *= _rng.NextDouble();
        }
        while (p > limit && k < 1_000);

        return k - 1;
    }
}
