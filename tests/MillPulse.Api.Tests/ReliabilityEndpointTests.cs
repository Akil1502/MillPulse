using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MillPulse.Api.Data;
using MillPulse.Api.Maintenance;
using MillPulse.Core.Floor;
using MillPulse.Core.Shifts;

namespace MillPulse.Api.Tests;

/// <summary>
/// AC-40 ran 15 hours in the last two shifts and had three failures: a 10-minute mechanical fault, a stop the
/// operator corrected to an electrical fault (20 minutes), and a mechanical fault still going on. The other stops
/// (a power cut, a doffing, a stop corrected to waiting for material) are not failures.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ReliabilityEndpointTests(ApiFactory factory) : IAsyncLifetime
{
    private readonly HttpClient _client = factory.CreateClient();
    private int _machineId;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MillDbContext>();
        _machineId = await db.Machines.Where(m => m.Code == "AC-40").Select(m => m.Id).SingleAsync(Ct);
        await db.MachineShifts.Where(s => s.MachineId == _machineId).ExecuteDeleteAsync(Ct);
        await db.DowntimeEvents.Where(e => e.MachineId == _machineId).ExecuteDeleteAsync(Ct);
        await db.WorkOrders.Where(w => w.MachineId == _machineId).ExecuteDeleteAsync(Ct);

        var calendar = factory.Services.GetRequiredService<ShiftCalendar>();
        var previous = calendar.Previous(calendar.ShiftAt(DateTimeOffset.UtcNow));
        foreach (var (shift, runSeconds) in new[] { (previous, 28_000), (calendar.Previous(previous), 26_000) })
        {
            db.MachineShifts.Add(new MachineShift
            {
                ShiftStart = shift.Start.ToUniversalTime(),
                ShiftEnd = shift.End.ToUniversalTime(),
                MachineId = _machineId,
                ProductionDate = calendar.ProductionDate(shift),
                ShiftName = shift.Name,
                ReportedSeconds = 28_800,
                RunSeconds = runSeconds,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
        }

        var start = previous.Start.ToUniversalTime();
        void Stop(int minute, int? minutes, StopCode reported, StopCode? confirmed = null) => db.DowntimeEvents.Add(new DowntimeEvent
        {
            MachineId = _machineId,
            StartedAt = start.AddMinutes(minute),
            EndedAt = minutes is { } m ? start.AddMinutes(minute + m) : null,
            State = StopCodes.StateFor(confirmed ?? reported),
            ReportedCode = reported,
            ConfirmedCode = confirmed,
        });
        Stop(10, 10, StopCode.Mechanical);
        Stop(60, 20, StopCode.QualityStop, StopCode.Electrical);
        Stop(100, 5, StopCode.PowerFailure);
        Stop(120, 4, StopCode.Doffing);
        Stop(150, 8, StopCode.Mechanical, StopCode.MaterialShortage);
        Stop(200, null, StopCode.Mechanical);
        db.WorkOrders.Add(new WorkOrder
        {
            SectionId = await db.Machines.Where(m => m.Id == _machineId).Select(m => m.SectionId).SingleAsync(Ct),
            MachineId = _machineId,
            Title = "AC-40: drum motor",
            Status = WorkOrderStatus.Open,
            Priority = WorkOrderPriority.Normal,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MillDbContext>();
        await db.DowntimeEvents.Where(e => e.MachineId == _machineId).ExecuteDeleteAsync(CancellationToken.None);
        await db.WorkOrders.Where(w => w.MachineId == _machineId).ExecuteDeleteAsync(CancellationToken.None);
        _client.Dispose();
    }

    [Fact]
    public async Task Mtbf_and_mttr_count_only_equipment_failures_by_their_confirmed_reason()
    {
        var report = await _client.GetFromJsonAsync<ReliabilityReportDto>("/api/maintenance/reliability?days=7", FloorEndpointTests.Json, Ct);

        var machine = Assert.Single(report!.Machines, m => m.Id == _machineId);
        Assert.Equal("AC-40", machine.Code);
        Assert.Equal("AC", machine.SectionCode);
        Assert.Equal(3, machine.Failures);
        Assert.Equal(15, machine.RunHours);
        Assert.Equal(5, machine.MtbfHours);
        Assert.Equal(15, machine.MttrMinutes);
        Assert.Equal(0.5, machine.RepairHours);
        Assert.Equal(1, machine.OpenWorkOrders);
        Assert.True(report.OpenWorkOrders >= 1);
        Assert.Equal(7, report.Days);
    }

    [Fact]
    public async Task The_least_reliable_machines_come_first()
    {
        var report = await _client.GetFromJsonAsync<ReliabilityReportDto>("/api/maintenance/reliability", FloorEndpointTests.Json, Ct);

        var mtbf = report!.Machines.Select(m => m.MtbfHours ?? double.MaxValue).ToList();
        Assert.Equal(mtbf.Order(), mtbf);
    }

    [Fact]
    public async Task The_period_is_kept_between_one_and_thirty_days()
    {
        var report = await _client.GetFromJsonAsync<ReliabilityReportDto>("/api/maintenance/reliability?days=400", FloorEndpointTests.Json, Ct);

        Assert.Equal(30, report!.Days);
    }
}
