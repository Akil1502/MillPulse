using Microsoft.EntityFrameworkCore;

namespace MillPulse.Api.Data;

/// <summary>
/// Master data: sections and machines. Telemetry is not mapped here: it is a time-partitioned table written with
/// PostgreSQL COPY and read with SQL (see <see cref="TelemetryTable"/>), which EF Core does not model well.
/// </summary>
public sealed class MillDbContext(DbContextOptions<MillDbContext> options) : DbContext(options)
{
    public DbSet<Section> Sections => Set<Section>();
    public DbSet<Machine> Machines => Set<Machine>();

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
    }
}
