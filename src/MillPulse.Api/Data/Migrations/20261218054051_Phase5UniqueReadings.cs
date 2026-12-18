using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MillPulse.Api.Data.Migrations
{
    /// <summary>One row per machine per second, so writing a reading twice stores it once (see ADR 0007).</summary>
    public partial class Phase5UniqueReadings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql(TelemetryTable.UniqueReadingsSql);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql(TelemetryTable.NonUniqueReadingsSql);
    }
}
