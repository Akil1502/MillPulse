using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MillPulse.Api.Data;

/// <summary>Lets `dotnet ef migrations add` build the model without starting the app or reaching a database.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<MillDbContext>
{
    public MillDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<MillDbContext>()
            .UseNpgsql("Host=localhost;Database=millpulse_design")
            .UseSnakeCaseNamingConvention()
            .Options);
}
