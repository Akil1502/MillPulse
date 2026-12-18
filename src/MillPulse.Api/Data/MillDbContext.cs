using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace MillPulse.Api.Data;

/// <summary>
/// Master data (sections and machines), reporting rollups, downtime events, alerts, work orders, users and the audit
/// trail. Raw telemetry is not mapped here: it is
/// a time-partitioned table written with PostgreSQL COPY and read with SQL (see <see cref="TelemetryTable"/>), which
/// EF Core does not model well. The rollup tables are mapped so migrations create them, but they are filled with SQL.
/// </summary>
public sealed class MillDbContext(DbContextOptions<MillDbContext> options)
    : IdentityUserContext<User, int>(options), IDataProtectionKeyContext
{
    public DbSet<Section> Sections => Set<Section>();
    public DbSet<Machine> Machines => Set<Machine>();
    public DbSet<MachineMinute> MachineMinutes => Set<MachineMinute>();
    public DbSet<MachineShift> MachineShifts => Set<MachineShift>();
    public DbSet<DowntimeEvent> DowntimeEvents => Set<DowntimeEvent>();
    public DbSet<JobWatermark> JobWatermarks => Set<JobWatermark>();
    public DbSet<Alert> Alerts => Set<Alert>();
    public DbSet<WorkOrder> WorkOrders => Set<WorkOrder>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    /// <summary>The keys that protect sign-in cookies, shared by every API instance.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<User>(user =>
        {
            user.ToTable("users");
            user.Property(u => u.DisplayName).HasMaxLength(80);
            user.Property(u => u.Role).HasConversion<short>();
        });
        modelBuilder.Entity<IdentityUserClaim<int>>().ToTable("user_claims");
        modelBuilder.Entity<IdentityUserLogin<int>>().ToTable("user_logins");
        modelBuilder.Entity<IdentityUserToken<int>>().ToTable("user_tokens");
        modelBuilder.Entity<DataProtectionKey>().ToTable("data_protection_keys");

        modelBuilder.Entity<AuditEntry>(entry =>
        {
            entry.ToTable("audit_entries");
            entry.Property(e => e.Action).HasConversion<short>();
            entry.Property(e => e.Target).HasMaxLength(80);
            entry.Property(e => e.Details).HasMaxLength(300);
            entry.HasOne(e => e.User).WithMany().OnDelete(DeleteBehavior.Restrict);
            entry.HasIndex(e => e.At);
            entry.HasIndex(e => new { e.UserId, e.At });
        });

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

        // Who did what. Users are deactivated, never deleted, so these always resolve.
        modelBuilder.Entity<DowntimeEvent>().HasOne(e => e.ConfirmedBy).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Alert>().HasOne(a => a.AcknowledgedBy).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Alert>().HasOne(a => a.EscalatedBy).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WorkOrder>().HasOne(w => w.CreatedBy).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WorkOrder>().HasOne(w => w.StartedBy).WithMany().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<WorkOrder>().HasOne(w => w.CompletedBy).WithMany().OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<JobWatermark>(watermark =>
        {
            watermark.HasKey(w => w.Name);
            watermark.Property(w => w.Name).HasMaxLength(32);
        });

        modelBuilder.Entity<Alert>(alert =>
        {
            alert.Property(a => a.Rule).HasConversion<short>();
            alert.Property(a => a.Severity).HasConversion<short>();
            alert.Property(a => a.SubjectKey).HasMaxLength(24);
            alert.Property(a => a.Message).HasMaxLength(200);
            alert.HasOne(a => a.Section).WithMany().OnDelete(DeleteBehavior.Restrict);
            alert.HasOne(a => a.Machine).WithMany().OnDelete(DeleteBehavior.Cascade);
            alert.HasIndex(a => a.RaisedAt);
            // One open alert per rule and subject; the alert service relies on this.
            alert.HasIndex(a => new { a.Rule, a.SubjectKey }).IsUnique().HasFilter("resolved_at IS NULL")
                .HasDatabaseName("ux_alerts_open");
        });

        modelBuilder.Entity<WorkOrder>(order =>
        {
            order.Property(w => w.Status).HasConversion<short>();
            order.Property(w => w.Priority).HasConversion<short>();
            order.Property(w => w.Title).HasMaxLength(120);
            order.Property(w => w.Description).HasMaxLength(500);
            order.Property(w => w.Notes).HasMaxLength(500);
            order.HasOne(w => w.Section).WithMany().OnDelete(DeleteBehavior.Restrict);
            order.HasOne(w => w.Machine).WithMany().OnDelete(DeleteBehavior.Cascade);
            order.HasOne(w => w.Alert).WithOne(a => a.WorkOrder).HasForeignKey<WorkOrder>(w => w.AlertId)
                .OnDelete(DeleteBehavior.SetNull);
            order.HasIndex(w => new { w.Status, w.CreatedAt });
            order.HasIndex(w => w.MachineId);
        });
    }
}
