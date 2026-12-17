using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pulse.Web.Migrations
{
    /// <inheritdoc />
    public partial class IncidentsCanBeAcknowledged : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AcknowledgedAt",
                table: "Incident",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AcknowledgedBy",
                table: "Incident",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AcknowledgedNote",
                table: "Incident",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Incident_TenantId_StartedAt",
                table: "Incident",
                columns: new[] { "TenantId", "StartedAt" },
                descending: new[] { false, true });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Incident_TenantId_StartedAt",
                table: "Incident");

            migrationBuilder.DropColumn(
                name: "AcknowledgedAt",
                table: "Incident");

            migrationBuilder.DropColumn(
                name: "AcknowledgedBy",
                table: "Incident");

            migrationBuilder.DropColumn(
                name: "AcknowledgedNote",
                table: "Incident");
        }
    }
}
