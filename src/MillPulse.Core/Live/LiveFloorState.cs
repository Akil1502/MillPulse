using System.Collections.Frozen;
using MillPulse.Core.Floor;
using MillPulse.Core.Shifts;
using MillPulse.Core.Telemetry;

namespace MillPulse.Core.Live;

/// <summary>
/// The latest known state of every machine, kept in memory and updated by each telemetry message.
/// <para>
/// Telemetry arrives about 200 times a second, but people only need to see what changed. <see cref="CollectChanges"/>
/// returns only the machines whose state changed noticeably since they were last sent (or that are due a heartbeat),
/// which keeps the real-time feed small.
/// </para>
/// Thread-safe: telemetry, broadcasts and snapshot requests arrive on different threads.
/// </summary>
public sealed class LiveFloorState(ShiftCalendar shifts, TimeProvider time, LiveFloorOptions? options = null)
{
    private readonly LiveFloorOptions _options = options ?? new LiveFloorOptions();
    private readonly Lock _shiftGate = new();
    private FrozenDictionary<int, Entry> _entries = FrozenDictionary<int, Entry>.Empty;
    private ShiftWindow? _shift;
    private double _shiftYarnKg;

    public int MachineCount => _entries.Count;

    /// <summary>Sets the machines to track. Machines start offline until their first reading arrives.</summary>
    public void Load(IEnumerable<MachineInfo> machines)
    {
        var now = time.GetUtcNow();
        _entries = machines.ToFrozenDictionary(m => m.Id, m => new Entry(m, now));
    }

    /// <summary>Restores the shift's production after a restart, from the readings already stored.</summary>
    public void SeedShiftOutput(ShiftWindow shift, double yarnKg)
    {
        lock (_shiftGate)
        {
            _shift = shift;
            _shiftYarnKg = yarnKg;
        }
    }

    /// <summary>Applies one reading. Returns false if the machine is unknown.</summary>
    public bool Apply(TelemetryMessage message)
    {
        if (!_entries.TryGetValue(message.MachineId, out var entry))
        {
            return false;
        }

        var receivedAt = time.GetUtcNow();
        lock (entry.Gate)
        {
            if (entry.LastSampleAt is { } previous && message.Timestamp <= previous)
            {
                return true; // Late or duplicate reading: newer data already applied.
            }

            var elapsed = entry.LastSampleAt is { } last
                ? Clamp(message.Timestamp - last, TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(10))
                : TimeSpan.FromSeconds(1);
            var hours = elapsed.TotalHours;
            var rated = entry.Info.RatedOutputKgPerHour;

            var rate = message.OutputKg / hours;
            var efficiency = Math.Clamp(rate / rated, 0, 1.5);
            var breaksPerHour = message.Breaks / hours;

            if (entry.HasData)
            {
                entry.Efficiency = Ema.Next(entry.Efficiency, efficiency, elapsed, _options.EfficiencyWindow);
                entry.OutputKgPerHour = Ema.Next(entry.OutputKgPerHour, rate, elapsed, _options.EfficiencyWindow);
                entry.BreaksPerHour = Ema.Next(entry.BreaksPerHour, breaksPerHour, elapsed, _options.BreaksWindow);
            }
            else
            {
                // The interval before the first reading is unknown, so estimate from speed instead of guessing it.
                var speedRatio = entry.Info.RatedSpeed > 0 ? message.Speed / entry.Info.RatedSpeed : 0;
                entry.Efficiency = message.State == MachineState.Running ? Math.Clamp(speedRatio, 0, 1.5) : 0;
                entry.OutputKgPerHour = entry.Efficiency * rated;
            }

            if (entry.State != message.State || entry.StopCode != message.StopCode)
            {
                entry.StateSince = message.Timestamp;
            }

            entry.State = message.State;
            entry.StopCode = message.StopCode;
            entry.Speed = message.Speed;
            entry.TemperatureC = message.TemperatureC;
            entry.HumidityPct = message.HumidityPct;
            entry.LastSampleAt = message.Timestamp;
            entry.ReceivedAt = receivedAt;
            entry.HasData = true;
        }

        if (entry.Info.Kind == MachineKind.RingFrame)
        {
            AddShiftYarn(message.Timestamp, message.OutputKg);
        }

        return true;
    }

    /// <summary>
    /// Returns the machines that changed noticeably since they were last returned, or that are due a heartbeat,
    /// and marks machines that stopped reporting as offline.
    /// </summary>
    public IReadOnlyList<MachineSnapshot> CollectChanges()
    {
        var now = time.GetUtcNow();
        var changes = new List<MachineSnapshot>();
        foreach (var entry in _entries.Values)
        {
            lock (entry.Gate)
            {
                MarkOfflineIfStale(entry, now);
                var snapshot = entry.ToSnapshot();
                if (entry.LastSent is null
                    || IsSignificant(entry.LastSent, snapshot, entry.Info)
                    || now - entry.LastSentAt >= _options.Heartbeat)
                {
                    changes.Add(snapshot);
                    entry.LastSent = snapshot;
                    entry.LastSentAt = now;
                }
            }
        }

        return changes;
    }

    /// <summary>Every machine's current state, for a client that has just connected.</summary>
    public IReadOnlyList<MachineSnapshot> Snapshot()
    {
        var now = time.GetUtcNow();
        var all = new List<MachineSnapshot>(_entries.Count);
        foreach (var entry in _entries.Values)
        {
            lock (entry.Gate)
            {
                MarkOfflineIfStale(entry, now);
                all.Add(entry.ToSnapshot());
            }
        }

        return all;
    }

    public FloorTotals Totals()
    {
        var now = time.GetUtcNow();
        int running = 0, idle = 0, stopped = 0, offline = 0;
        double efficiencySum = 0, yarnKgPerHour = 0;

        foreach (var entry in _entries.Values)
        {
            lock (entry.Gate)
            {
                MarkOfflineIfStale(entry, now);
                switch (entry.State)
                {
                    case MachineState.Running: running++; break;
                    case MachineState.Idle: idle++; break;
                    case MachineState.Stopped: stopped++; break;
                    default: offline++; continue;
                }

                efficiencySum += entry.Efficiency;
                if (entry.Info.Kind == MachineKind.RingFrame)
                {
                    yarnKgPerHour += entry.OutputKgPerHour;
                }
            }
        }

        var reporting = running + idle + stopped;
        ShiftWindow shift;
        double shiftYarnKg;
        lock (_shiftGate)
        {
            RollShiftIfDue(now);
            shift = _shift!;
            shiftYarnKg = _shiftYarnKg;
        }

        return new FloorTotals(
            now,
            running,
            idle,
            stopped,
            offline,
            reporting == 0 ? 0 : Math.Round(efficiencySum / reporting, 4),
            Math.Round(yarnKgPerHour, 1),
            shift.Name,
            shift.Start,
            shift.End,
            Math.Round(shiftYarnKg, 1));
    }

    /// <summary>
    /// Whether a machine has changed enough since it was last sent to send it again. Speed has the widest margin,
    /// 2.5% of rated: the controllers' readings wander about 1% either way, and at 1% that jitter alone made up most
    /// of every update (see docs/load-testing.md).
    /// </summary>
    internal static bool IsSignificant(MachineSnapshot before, MachineSnapshot after, MachineInfo machine) =>
        before.State != after.State
        || before.StopCode != after.StopCode
        || Math.Abs(after.Efficiency - before.Efficiency) >= 0.005
        || Math.Abs(after.Speed - before.Speed) >= machine.RatedSpeed * 0.025
        || Math.Abs(after.TemperatureC - before.TemperatureC) >= 0.5
        || Math.Abs(after.BreaksPerHour - before.BreaksPerHour) >= Math.Max(1, before.BreaksPerHour * 0.05);

    private void MarkOfflineIfStale(Entry entry, DateTimeOffset now)
    {
        if (entry.State == MachineState.Offline)
        {
            return;
        }

        if (now - entry.ReceivedAt > _options.StaleAfter)
        {
            entry.State = MachineState.Offline;
            entry.StopCode = StopCode.None;
            entry.Speed = 0;
            entry.OutputKgPerHour = 0;
            entry.StateSince = now;
        }
    }

    private void AddShiftYarn(DateTimeOffset timestamp, double kg)
    {
        lock (_shiftGate)
        {
            RollShiftIfDue(timestamp);
            if (_shift!.Contains(timestamp))
            {
                _shiftYarnKg += kg;
            }
        }
    }

    private void RollShiftIfDue(DateTimeOffset instant)
    {
        if (_shift is null || instant >= _shift.End)
        {
            _shift = shifts.ShiftAt(instant);
            _shiftYarnKg = 0;
        }
    }

    private static TimeSpan Clamp(TimeSpan value, TimeSpan min, TimeSpan max) =>
        value < min ? min : value > max ? max : value;

    private sealed class Entry(MachineInfo info, DateTimeOffset loadedAt)
    {
        public readonly MachineInfo Info = info;
        public readonly Lock Gate = new();

        public MachineState State = MachineState.Offline;
        public StopCode StopCode = StopCode.None;
        public DateTimeOffset StateSince = loadedAt;
        public double Speed;
        public double Efficiency;
        public double OutputKgPerHour;
        public double BreaksPerHour = MachineProfile.For(info.Kind).BreaksPerHour;
        public double TemperatureC;
        public double HumidityPct;
        public DateTimeOffset? LastSampleAt;
        public DateTimeOffset ReceivedAt = loadedAt;
        public bool HasData;
        public MachineSnapshot? LastSent;
        public DateTimeOffset LastSentAt;

        public MachineSnapshot ToSnapshot() => new(
            Info.Id,
            State,
            StopCode,
            StateSince,
            Math.Round(Speed, 1),
            Math.Round(Efficiency, 4),
            Math.Round(BreaksPerHour, 1),
            Math.Round(TemperatureC, 1),
            Math.Round(HumidityPct, 1));
    }
}
