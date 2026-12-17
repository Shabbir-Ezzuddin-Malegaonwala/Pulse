using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pulse.Web.Migrations
{
    /// <inheritdoc />
    public partial class ThresholdHasBothEnds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_check_threshold_min",
                table: "Check");

            // Brought into range first, for the same reason as the timeout bound before it: adding a
            // check constraint to a column that was previously unbounded aborts on the first row that
            // violates it, and a migration that only works on the data that happens to exist is not a
            // migration.
            migrationBuilder.Sql("""UPDATE "Check" SET "FailureThreshold" = 100 WHERE "FailureThreshold" > 100""");

            migrationBuilder.AddCheckConstraint(
                name: "ck_check_threshold_range",
                table: "Check",
                sql: "\"FailureThreshold\" BETWEEN 1 AND 100");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_check_threshold_range",
                table: "Check");

            migrationBuilder.AddCheckConstraint(
                name: "ck_check_threshold_min",
                table: "Check",
                sql: "\"FailureThreshold\" >= 1");
        }
    }
}
