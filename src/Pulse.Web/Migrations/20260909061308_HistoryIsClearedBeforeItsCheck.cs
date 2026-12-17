using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pulse.Web.Migrations
{
    /// <inheritdoc />
    public partial class HistoryIsClearedBeforeItsCheck : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CheckResult_Check_CheckId",
                table: "CheckResult");

            migrationBuilder.AddForeignKey(
                name: "FK_CheckResult_Check_CheckId",
                table: "CheckResult",
                column: "CheckId",
                principalTable: "Check",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CheckResult_Check_CheckId",
                table: "CheckResult");

            migrationBuilder.AddForeignKey(
                name: "FK_CheckResult_Check_CheckId",
                table: "CheckResult",
                column: "CheckId",
                principalTable: "Check",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
