using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pulse.Web.Migrations
{
    /// <inheritdoc />
    public partial class ObservationCarriesItsInterval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Added nullable, backfilled, then tightened. A not-null column with a default of 0 would
            // have been written into every existing row and then rejected by the constraint below,
            // and a default of 0 that survived would make a window measure nothing at all.
            migrationBuilder.AddColumn<int>(
                name: "IntervalSeconds",
                table: "CheckResult",
                type: "integer",
                nullable: true);

            // Existing rows predate the column, so the check's current interval is the best that can
            // be known about them. It is an approximation, and the only one in this table: from here
            // on the value is recorded at the moment the observation is taken.
            migrationBuilder.Sql(
                """
                UPDATE "CheckResult" r
                SET "IntervalSeconds" = c."IntervalSeconds"
                FROM "Check" c
                WHERE c."Id" = r."CheckId" AND r."IntervalSeconds" IS NULL
                """);

            migrationBuilder.AlterColumn<int>(
                name: "IntervalSeconds",
                table: "CheckResult",
                type: "integer",
                nullable: false);

            migrationBuilder.AddCheckConstraint(
                name: "ck_result_interval_positive",
                table: "CheckResult",
                sql: "\"IntervalSeconds\" > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_result_interval_positive",
                table: "CheckResult");

            migrationBuilder.DropColumn(
                name: "IntervalSeconds",
                table: "CheckResult");
        }
    }
}
