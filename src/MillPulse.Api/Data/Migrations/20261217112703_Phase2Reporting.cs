using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MillPulse.Api.Data;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MillPulse.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase2Reporting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "downtime_events",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    machine_id = table.Column<int>(type: "integer", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    state = table.Column<short>(type: "smallint", nullable: false),
                    reported_code = table.Column<short>(type: "smallint", nullable: false),
                    confirmed_code = table.Column<short>(type: "smallint", nullable: true),
                    confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_downtime_events", x => x.id);
                    table.ForeignKey(
                        name: "fk_downtime_events_machines_machine_id",
                        column: x => x.machine_id,
                        principalTable: "machines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "job_watermarks",
                columns: table => new
                {
                    name = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    watermark = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_job_watermarks", x => x.name);
                });

            migrationBuilder.CreateTable(
                name: "machine_minutes",
                columns: table => new
                {
                    bucket = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    machine_id = table.Column<int>(type: "integer", nullable: false),
                    reported_seconds = table.Column<short>(type: "smallint", nullable: false),
                    run_seconds = table.Column<short>(type: "smallint", nullable: false),
                    planned_stop_seconds = table.Column<short>(type: "smallint", nullable: false),
                    breakdown_seconds = table.Column<short>(type: "smallint", nullable: false),
                    output_kg = table.Column<double>(type: "double precision", nullable: false),
                    waste_kg = table.Column<double>(type: "double precision", nullable: false),
                    breaks = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_machine_minutes", x => new { x.bucket, x.machine_id });
                    table.ForeignKey(
                        name: "fk_machine_minutes_machines_machine_id",
                        column: x => x.machine_id,
                        principalTable: "machines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "machine_shifts",
                columns: table => new
                {
                    shift_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    machine_id = table.Column<int>(type: "integer", nullable: false),
                    shift_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    production_date = table.Column<DateOnly>(type: "date", nullable: false),
                    shift_name = table.Column<string>(type: "character(1)", fixedLength: true, maxLength: 1, nullable: false),
                    reported_seconds = table.Column<int>(type: "integer", nullable: false),
                    run_seconds = table.Column<int>(type: "integer", nullable: false),
                    planned_stop_seconds = table.Column<int>(type: "integer", nullable: false),
                    breakdown_seconds = table.Column<int>(type: "integer", nullable: false),
                    output_kg = table.Column<double>(type: "double precision", nullable: false),
                    waste_kg = table.Column<double>(type: "double precision", nullable: false),
                    breaks = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_machine_shifts", x => new { x.shift_start, x.machine_id });
                    table.ForeignKey(
                        name: "fk_machine_shifts_machines_machine_id",
                        column: x => x.machine_id,
                        principalTable: "machines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_downtime_events_machine_id_started_at",
                table: "downtime_events",
                columns: new[] { "machine_id", "started_at" });

            migrationBuilder.CreateIndex(
                name: "ix_downtime_events_started_at",
                table: "downtime_events",
                column: "started_at");

            migrationBuilder.CreateIndex(
                name: "ux_downtime_events_open",
                table: "downtime_events",
                column: "machine_id",
                unique: true,
                filter: "ended_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_machine_minutes_machine_id",
                table: "machine_minutes",
                column: "machine_id");

            migrationBuilder.CreateIndex(
                name: "ix_machine_shifts_machine_id",
                table: "machine_shifts",
                column: "machine_id");

            migrationBuilder.CreateIndex(
                name: "ix_machine_shifts_production_date_shift_name",
                table: "machine_shifts",
                columns: new[] { "production_date", "shift_name" });

            migrationBuilder.Sql(TelemetryTable.AddWasteSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(TelemetryTable.DropWasteSql);

            migrationBuilder.DropTable(
                name: "downtime_events");

            migrationBuilder.DropTable(
                name: "job_watermarks");

            migrationBuilder.DropTable(
                name: "machine_minutes");

            migrationBuilder.DropTable(
                name: "machine_shifts");
        }
    }
}
