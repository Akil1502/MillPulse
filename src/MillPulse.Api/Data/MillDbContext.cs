using Microsoft.EntityFrameworkCore;

namespace MillPulse.Api.Data;

/// <summary>
/// Master data (sections and machines), reporting rollups and downtime events. Raw telemetry is not mapped here: it is
/// a time-partitioned table written with PostgreSQL COPY and read with SQL (see <see cref="TelemetryTable"/>), which
/// EF Core does not model well. The rollup tables are mapped so migrations create them, but they are filled with SQL.
/// </summary>
public sealed class MillDbContext(DbContextOptions<MillDbContext> options) : DbContext(options)
{
    public DbSet<Section> Sections => Set<Section>();
    public DbSet<Machine> Machines => Set<Machine>();
    public DbSet<MachineMinute> MachineMinutes => Set<MachineMinute>();
    public DbSet<MachineShift> MachineShifts => Set<MachineShift>();
    public DbSet<DowntimeEvent> DowntimeEvents => Set<DowntimeEvent>();
    public DbSet<JobWatermark> JobWatermarks => Set<JobWatermark>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Section>(section =>
        {
            section.Property(s => s.Code).HasMaxLength(8);
            section.Property(s => s.Name).HasMaxLength(64);
            section.Property(s => s.Kind).HasConversion<string>().HasMaxLength(20);
            section.HasIndex(s => s.Code).IsUnique();
        });

        modelBuilder.Entity<Machine>(machine =>
        {
            machine.Property(m => m.Code).HasMaxLength(16);
            machine.Property(m => m.Kind).HasConversion<string>().HasMaxLength(20);
            machine.HasIndex(m => m.Code).IsUnique();
            machine.HasIndex(m => new { m.SectionId, m.Position }).IsUnique();
            machine.HasOne(m => m.Section).WithMany(s => s.Machines).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<MachineMinute>(minute =>
        {
            // Bucket first: the rollups and charts read time ranges across all machines.
            minute.HasKey(m => new { m.Bucket, m.MachineId });
            minute.HasOne<Machine>().WithMany().HasForeignKey(m => m.MachineId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MachineShift>(shift =>
        {
            shift.HasKey(s => new { s.ShiftStart, s.MachineId });
            shift.Property(s => s.ShiftName).HasMaxLength(1).IsFixedLength();
            shift.HasIndex(s => new { s.ProductionDate, s.ShiftName });
            shift.HasOne<Machine>().WithMany().HasForeignKey(s => s.MachineId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DowntimeEvent>(stop =>
        {
            stop.Property(e => e.State).HasConversion<short>();
            stop.Property(e => e.ReportedCode).HasConversion<short>();
            stop.Property(e => e.ConfirmedCode).HasConversion<short?>();
            stop.Ignore(e => e.Reason);
            stop.HasOne(e => e.Machine).WithMany().OnDelete(DeleteBehavior.Cascade);
            stop.HasIndex(e => e.StartedAt);
            stop.HasIndex(e => new { e.MachineId, e.StartedAt });
            // At most one open stop per machine; the recorder relies on this.
            stop.HasIndex(e => e.MachineId).IsUnique().HasFilter("ended_at IS NULL").HasDatabaseName("ux_downtime_events_open");
        });

        modelBuilder.Entity<JobWatermark>(watermark =>
        {
            watermark.HasKey(w => w.Name);
            watermark.Property(w => w.Name).HasMaxLength(32);
        });
    }
}
