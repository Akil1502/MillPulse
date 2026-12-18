using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MillPulse.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase4Replay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<float>(
                name: "humidity_pct",
                table: "machine_minutes",
                type: "real",
                nullable: true);

            migrationBuilder.AddColumn<float>(
                name: "max_temperature_c",
                table: "machine_minutes",
                type: "real",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "humidity_pct",
                table: "machine_minutes");

            migrationBuilder.DropColumn(
                name: "max_temperature_c",
                table: "machine_minutes");
        }
    }
}
