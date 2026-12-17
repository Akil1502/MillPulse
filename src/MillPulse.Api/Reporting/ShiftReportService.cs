using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MillPulse.Api.Data;
using MillPulse.Api.Downtime;
using MillPulse.Api.Plant;
using MillPulse.Core.Downtime;
using MillPulse.Core.Floor;
using MillPulse.Core.Oee;
using MillPulse.Core.Shifts;
using Npgsql;

namespace MillPulse.Api.Reporting;

/// <summary>Builds shift reports from the shift and minute rollups and the downtime events.</summary>
public sealed class ShiftReportService(
    MillDbContext db,
    NpgsqlDataSource dataSource,
    ShiftCalendar shifts,
    RollupJob rollup,
    TimeProvider time,
    IOptions<PlantOptions> plant,
    IOptions<DowntimeOptions> downtime)
{
    private sealed record MachineRow(
        int Id, string Code, MachineKind Kind, double RatedKgPerHour, string SectionCode, string SectionName, int SectionOrder);

    private sealed record HourRow(int MachineId, int Hour, double Reported, double Run, double OutputKg, double WasteKg);

    private sealed record StopRow(int MachineId, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, MachineState State,
        StopCode ReportedCode, StopCode? ConfirmedCode);

    /// <summary>The most recent shifts, newest first, with plant OEE where there is data.</summary>
    public async Task<IReadOnlyList<ShiftSummaryDto>> RecentAsync(int count, CancellationToken cancellationToken)
    {
        var current = shifts.ShiftAt(time.GetUtcNow());
        var windows = new List<ShiftWindow> { current };
        while (windows.Count < count)
        {
            windows.Add(shifts.Previous(windows[^1]));
        }

        await using var command = dataSource.CreateCommand("""
            SELECT s.shift_start,
                   sum(s.reported_seconds)::float8,
                   sum(s.run_seconds)::float8,
                   sum(s.output_kg * 3600 / m.rated_output_kg_per_hour),
                   sum(greatest(s.output_kg - s.waste_kg, 0) * 3600 / m.rated_output_kg_per_hour)
            FROM machine_shifts s
            JOIN machines m ON m.id = s.machine_id
            WHERE s.shift_start >= $1
            GROUP BY s.shift_start
            """);
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = windows[^1].Start.ToUniversalTime() });
        var oee = new Dictionary<DateTimeOffset, double>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var times = new OeeTimes(reader.GetDouble(1), reader.GetDouble(2), reader.GetDouble(3), reader.GetDouble(4));
                oee[reader.GetFieldValue<DateTimeOffset>(0)] = Math.Round(times.Oee, 4);
            }
        }

        return windows
            .Select(w => new ShiftSummaryDto(
                shifts.ProductionDate(w), w.Name, w.Start, w.End,
                oee.TryGetValue(w.Start.ToUniversalTime(), out var value) ? value : null))
            .ToList();
    }

    /// <summary>The report for one shift, or null if the shift has not started yet.</summary>
    public async Task<ShiftReportDto?> GetAsync(DateOnly date, string shiftName, CancellationToken cancellationToken)
    {
        var shift = shifts.Shift(date, shiftName);
        var now = time.GetUtcNow();
        if (shift.Start > now)
        {
            return null;
        }

        var start = shift.Start.ToUniversalTime();
        var end = shift.End.ToUniversalTime();
        var watermark = await rollup.ReadWatermarkAsync(cancellationToken) ?? start;
        var dataUntil = Clamp(watermark, start, end);
        var stopsUntil = now < end ? now : end;

        var machines = await db.Machines.AsNoTracking()
            .OrderBy(m => m.Section.DisplayOrder).ThenBy(m => m.Position)
            .Select(m => new MachineRow(m.Id, m.Code, m.Kind, m.RatedOutputKgPerHour, m.Section.Code, m.Section.Name, m.Section.DisplayOrder))
            .ToListAsync(cancellationToken);
        var rows = await db.MachineShifts.AsNoTracking()
            .Where(s => s.ShiftStart == start)
            .ToDictionaryAsync(s => s.MachineId, cancellationToken);
        var stops = await db.DowntimeEvents.AsNoTracking()
            .Where(e => e.StartedAt < end && (e.EndedAt == null || e.EndedAt > start))
            .Select(e => new StopRow(e.MachineId, e.StartedAt, e.EndedAt, e.State, e.ReportedCode, e.ConfirmedCode))
            .ToListAsync(cancellationToken);
        var hours = await HourRowsAsync(start, end, cancellationToken);

        var threshold = downtime.Value.ReasonRequiredAfter;
        var clipped = stops
            .Select(s =>
            {
                var from = s.StartedAt > start ? s.StartedAt : start;
                var to = s.EndedAt is { } e && e < stopsUntil ? e : stopsUntil;
                var seconds = Math.Max(0, (to - from).TotalSeconds);
                var fullDuration = (s.EndedAt ?? now) - s.StartedAt;
                return (Stop: s, Reason: s.ConfirmedCode ?? s.ReportedCode, Seconds: seconds,
                    NeedsAsking: ReasonPolicy.RequiresReason(s.State, s.ReportedCode, fullDuration, threshold));
            })
            .Where(s => s.Seconds > 0)
            .ToList();

        OeeTimes TimesFor(MachineRow machine) => rows.TryGetValue(machine.Id, out var r)
            ? OeeTimes.ForMachine(r.ReportedSeconds, r.RunSeconds, r.OutputKg, r.WasteKg, machine.RatedKgPerHour)
            : OeeTimes.Zero;

        var machineReports = machines.Select(machine =>
        {
            rows.TryGetValue(machine.Id, out var r);
            var own = clipped.Where(c => c.Stop.MachineId == machine.Id).ToList();
            var mainReason = own.GroupBy(c => c.Reason).OrderByDescending(g => g.Sum(c => c.Seconds)).Select(g => (StopCode?)g.Key).FirstOrDefault();
            return new MachineReportDto(
                machine.Id, machine.Code, machine.SectionCode, OeeDto.From(TimesFor(machine)),
                Math.Round(r?.OutputKg ?? 0, 2), Math.Round(r?.WasteKg ?? 0, 3), r?.Breaks ?? 0,
                own.Count, Math.Round(own.Sum(c => c.Seconds) / 60, 1), mainReason);
        }).ToList();

        var sections = machines
            .GroupBy(m => (m.SectionOrder, m.SectionCode, m.SectionName, m.Kind))
            .OrderBy(g => g.Key.SectionOrder)
            .Select(g => new SectionReportDto(
                g.Key.SectionCode, g.Key.SectionName, g.Key.Kind, g.Count(),
                OeeDto.From(OeeTimes.Sum(g.Select(TimesFor))),
                Math.Round(g.Sum(m => rows.GetValueOrDefault(m.Id)?.OutputKg ?? 0), 1),
                Math.Round(g.Sum(m => rows.GetValueOrDefault(m.Id)?.WasteKg ?? 0), 2)))
            .ToList();

        // Of the stop time operators were asked to explain, the share they did; none asked means nothing to show.
        static double? ConfirmedShare(IEnumerable<(StopRow Stop, StopCode Reason, double Seconds, bool NeedsAsking)> stops)
        {
            var asked = stops.Where(c => c.NeedsAsking).ToList();
            var askedSeconds = asked.Sum(c => c.Seconds);
            return askedSeconds > 0
                ? Math.Round(asked.Sum(c => c.Stop.ConfirmedCode is null ? 0 : c.Seconds) / askedSeconds, 4)
                : null;
        }

        var losses = clipped
            .GroupBy(c => c.Reason)
            .Select(g => new LossReportDto(
                g.Key, StopCodes.IsPlanned(g.Key), Math.Round(g.Sum(c => c.Seconds) / 60, 1), g.Count(), ConfirmedShare(g)))
            .OrderByDescending(l => l.Minutes)
            .ToList();

        var reasonsConfirmed = ConfirmedShare(clipped);

        var byId = machines.ToDictionary(m => m.Id);
        var hourReports = Enumerable.Range(0, (int)Math.Round((end - start).TotalHours))
            .Select(hour =>
            {
                var inHour = hours.Where(h => h.Hour == hour && byId.ContainsKey(h.MachineId)).ToList();
                var times = OeeTimes.Sum(inHour.Select(h => OeeTimes.ForMachine(
                    h.Reported, h.Run, h.OutputKg, h.WasteKg, byId[h.MachineId].RatedKgPerHour)));
                var yarn = inHour.Where(h => byId[h.MachineId].Kind == MachineKind.RingFrame).Sum(h => Math.Max(0, h.OutputKg - h.WasteKg));
                return new HourReportDto(
                    hour, start.AddHours(hour),
                    times.PlannedSeconds > 0 ? Math.Round(times.Oee, 4) : null,
                    times.PlannedSeconds > 0 ? Math.Round(times.Availability, 4) : null,
                    Math.Round(yarn, 1));
            })
            .ToList();

        var plantTimes = OeeTimes.Sum(machines.Select(TimesFor));
        var yarnKg = machines.Where(m => m.Kind == MachineKind.RingFrame)
            .Sum(m => rows.GetValueOrDefault(m.Id) is { } r ? Math.Max(0, r.OutputKg - r.WasteKg) : 0);

        return new ShiftReportDto(
            plant.Value.Name, plant.Value.TimeZone, date, shift.Name, shift.Start, shift.End, now < end, dataUntil,
            OeeDto.From(plantTimes), Math.Round(yarnKg, 1), Math.Round(rows.Values.Sum(r => r.WasteKg), 1),
            reasonsConfirmed, sections, hourReports, losses, machineReports);
    }

    private async Task<List<HourRow>> HourRowsAsync(DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken)
    {
        // Hours are counted from the start of the shift, so a +05:30 plant gets 14:00–15:00, not 14:30–15:30.
        await using var command = dataSource.CreateCommand("""
            SELECT machine_id,
                   floor(extract(epoch FROM bucket - $1) / 3600)::int,
                   sum(reported_seconds)::float8, sum(run_seconds)::float8, sum(output_kg), sum(waste_kg)
            FROM machine_minutes
            WHERE bucket >= $1 AND bucket < $2
            GROUP BY 1, 2
            """);
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = start });
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = end });
        var result = new List<HourRow>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(new HourRow(reader.GetInt32(0), reader.GetInt32(1), reader.GetDouble(2), reader.GetDouble(3),
                reader.GetDouble(4), reader.GetDouble(5)));
        }

        return result;
    }

    private static DateTimeOffset Clamp(DateTimeOffset value, DateTimeOffset min, DateTimeOffset max) =>
        value < min ? min : value > max ? max : value;
}
