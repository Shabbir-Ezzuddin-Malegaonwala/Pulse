using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pulse.Web.Migrations
{
    /// <inheritdoc />
    public partial class DropRetryDelayAndBoundTimeout : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_check_retry_le_interval",
                table: "Check");

            migrationBuilder.DropCheckConstraint(
                name: "ck_check_timeout_lt_retry",
                table: "Check");

            migrationBuilder.DropColumn(
                name: "RetryDelaySeconds",
                table: "Check");

            // Brought into range before the constraint is added. The constraints being dropped above
            // bounded the timeout against the retry delay, which never implied 1000..60000 - so a row
            // written under the old rules could violate the new one, and adding the constraint would
            // abort the migration and stop the application starting. This database has no such row,
            // but a migration that only works on the data that happens to exist is not a migration.
            migrationBuilder.Sql(
                """
                UPDATE "Check"
                SET "TimeoutMs" = LEAST(GREATEST("TimeoutMs", 1000), LEAST(60000, "IntervalSeconds" * 1000))
                WHERE "TimeoutMs" NOT BETWEEN 1000 AND 60000
                   OR "TimeoutMs" > "IntervalSeconds" * 1000
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_check_timeout_bounds",
                table: "Check",
                sql: "\"TimeoutMs\" BETWEEN 1000 AND 60000 AND \"TimeoutMs\" <= \"IntervalSeconds\" * 1000");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_check_timeout_bounds",
                table: "Check");

            migrationBuilder.AddColumn<int>(
                name: "RetryDelaySeconds",
                table: "Check",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddCheckConstraint(
                name: "ck_check_retry_le_interval",
                table: "Check",
                sql: "\"RetryDelaySeconds\" <= \"IntervalSeconds\"");

            migrationBuilder.AddCheckConstraint(
                name: "ck_check_timeout_lt_retry",
                table: "Check",
                sql: "\"TimeoutMs\" < \"RetryDelaySeconds\" * 1000");
        }
    }
}
