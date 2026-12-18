using Microsoft.EntityFrameworkCore;
using MillPulse.Api.Data;
using MillPulse.Api.Maintenance;
using MillPulse.Api.Reporting;
using MillPulse.Core.Floor;
using MillPulse.Core.Shifts;
using Npgsql;

namespace MillPulse.Api.Replay;

/// <summary>
/// Builds a shift's replay from the minute rollups (kept two weeks) and the stop events, not from raw telemetry
/// (kept three days, and six million rows a shift).
/// </summary>
public sealed class ReplayService(
    MillDbContext db,
    NpgsqlDataSource dataSource,
    ShiftCalendar shifts,
    RollupJob rollup,
    TimeProvider time)
{
    private const string MinutesSql = """
        SELECT machine_id, bucket, reported_seconds, output_kg, breaks, max_temperature_c, humidity_pct
        FROM machine_minutes
        WHERE bucket >= $1 AND bucket < $2
        """;

    /// <summary>The shift containing an instant, as a production date and shift name.</summary>
    public (DateOnly Date, string Shift) ShiftAt(DateTimeOffset instant)
    {
        var shift = shifts.ShiftAt(instant);
        return (shifts.ProductionDate(shift), shift.Name);
    }

    /// <summary>The replay of one shift, or null if the shift has not started.</summary>
    public async Task<ReplayDto?> GetAsync(DateOnly date, string shiftName, CancellationToken cancellationToken)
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
        var dataUntil = watermark < start ? start : watermark > end ? end : watermark;
        var minutes = (int)Math.Floor((dataUntil - start).TotalMinutes);

        var machines = await db.Machines.AsNoTracking()
            .OrderBy(m => m.Section.DisplayOrder).ThenBy(m => m.Position)
            .Select(m => new { m.Id, m.RatedOutputKgPerHour, SectionCode = m.Section.Code })
            .ToListAsync(cancellationToken);
        var index = machines.Select((m, i) => (m.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var efficiency = machines.Select(_ => new int?[minutes]).ToArray();
        var breaks = machines.Select(_ => new int[minutes]).ToArray();
        var temperature = machines.Select(_ => new double?[minutes]).ToArray();
        var sectionCodes = machines.Select(m => m.SectionCode).Distinct().ToList();
        var humiditySum = sectionCodes.ToDictionary(c => c, _ => new double[minutes]);
        var humidityCount = sectionCodes.ToDictionary(c => c, _ => new int[minutes]);
        var hasData = false;

        await using (var command = dataSource.CreateCommand(MinutesSql))
        {
            command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = start });
            command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = start.AddMinutes(minutes) });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var reported = reader.GetInt16(2);
                if (!index.TryGetValue(reader.GetInt32(0), out var i) || reported <= 0)
                {
                    continue;
                }

                var minute = (int)Math.Round((reader.GetFieldValue<DateTimeOffset>(1) - start).TotalMinutes);
                if (minute < 0 || minute >= minutes)
                {
                    continue;
                }

                var rated = machines[i].RatedOutputKgPerHour;
                efficiency[i][minute] = rated > 0
                    ? (int)Math.Round(reader.GetDouble(3) * 3600 / reported / rated * 1000)
                    : 0;
                breaks[i][minute] = reader.GetInt32(4);
                temperature[i][minute] = reader.IsDBNull(5) ? null : Math.Round(reader.GetFloat(5), 1);
                if (!reader.IsDBNull(6))
                {
                    humiditySum[machines[i].SectionCode][minute] += reader.GetFloat(6);
                    humidityCount[machines[i].SectionCode][minute]++;
                }

                hasData = true;
            }
        }

        var replayUntil = start.AddMinutes(minutes);
        var stops = await db.DowntimeEvents.AsNoTracking()
            .Where(e => e.StartedAt < replayUntil && (e.EndedAt == null || e.EndedAt > start))
            .OrderBy(e => e.StartedAt)
            .Select(e => new { e.MachineId, e.StartedAt, e.EndedAt, e.ReportedCode, e.ConfirmedCode })
            .ToListAsync(cancellationToken);

        var alerts = await db.Alerts.AsNoTracking()
            .Where(a => a.RaisedAt < replayUntil && (a.ResolvedAt == null || a.ResolvedAt > start))
            .OrderBy(a => a.RaisedAt)
            .ToDtos()
            .ToListAsync(cancellationToken);

        int Seconds(DateTimeOffset instant) => (int)Math.Clamp((instant - start).TotalSeconds, 0, minutes * 60);

        return new ReplayDto(
            date,
            shift.Name,
            shift.Start,
            shift.End,
            dataUntil,
            minutes,
            now < end,
            hasData,
            machines.Select((m, i) => new ReplayMachineDto(m.Id, efficiency[i], breaks[i], temperature[i])).ToList(),
            sectionCodes.Select(code => new ReplaySectionDto(
                code,
                humiditySum[code].Select((sum, minute) => humidityCount[code][minute] > 0
                    ? (double?)Math.Round(sum / humidityCount[code][minute], 1)
                    : null).ToArray())).ToList(),
            stops
                .Where(s => index.ContainsKey(s.MachineId))
                .Select(s =>
                {
                    var reason = s.ConfirmedCode ?? s.ReportedCode;
                    return new ReplayStopDto(
                        s.MachineId,
                        Seconds(s.StartedAt),
                        s.EndedAt is { } ended && ended < replayUntil ? Seconds(ended) : null,
                        StopCodes.StateFor(reason),
                        reason);
                })
                .ToList(),
            alerts);
    }
}
