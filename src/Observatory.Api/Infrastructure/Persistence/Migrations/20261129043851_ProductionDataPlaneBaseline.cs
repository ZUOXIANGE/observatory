using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Observatory.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ProductionDataPlaneBaseline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ProvisioningError",
                table: "tenants",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProvisioningStatus",
                table: "tenants",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "ready");

            migrationBuilder.AddColumn<Guid>(
                name: "EventId",
                table: "audit_logs",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE audit_logs
                SET "EventId" = gen_random_uuid()
                WHERE "EventId" IS NULL;
                """);

            migrationBuilder.AlterColumn<Guid>(
                name: "EventId",
                table: "audit_logs",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_collector_configs_Status",
                table: "collector_configs",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_audit_logs_EventId",
                table: "audit_logs",
                column: "EventId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_collector_configs_Status",
                table: "collector_configs");

            migrationBuilder.DropIndex(
                name: "IX_audit_logs_EventId",
                table: "audit_logs");

            migrationBuilder.DropColumn(
                name: "ProvisioningError",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "ProvisioningStatus",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "EventId",
                table: "audit_logs");
        }
    }
}
