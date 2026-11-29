using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Observatory.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTenantQuotaGovernance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "DailyIngestRowsLimit",
                table: "tenants",
                type: "bigint",
                nullable: false,
                defaultValue: 50_000_000L);

            migrationBuilder.AddColumn<int>(
                name: "IngestRowsPerSecondLimit",
                table: "tenants",
                type: "integer",
                nullable: false,
                defaultValue: 10_000);

            migrationBuilder.AddColumn<int>(
                name: "MaxConcurrentQueries",
                table: "tenants",
                type: "integer",
                nullable: false,
                defaultValue: 4);

            migrationBuilder.AddColumn<long>(
                name: "MetricSeriesLimit",
                table: "tenants",
                type: "bigint",
                nullable: false,
                defaultValue: 2_000_000L);

            migrationBuilder.AddColumn<long>(
                name: "ObservedDailyIngestRows",
                table: "tenants",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<double>(
                name: "ObservedIngestRowsPerSecond",
                table: "tenants",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0);

            migrationBuilder.AddColumn<long>(
                name: "ObservedMetricSeries",
                table: "tenants",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "ObservedStorageBytes",
                table: "tenants",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<int>(
                name: "QueryRequestsPerSecond",
                table: "tenants",
                type: "integer",
                nullable: false,
                defaultValue: 20);

            migrationBuilder.AddColumn<bool>(
                name: "QuotaEnforcementEnabled",
                table: "tenants",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "QuotaMessage",
                table: "tenants",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "QuotaStatus",
                table: "tenants",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "normal");

            migrationBuilder.AddColumn<long>(
                name: "StorageBytesLimit",
                table: "tenants",
                type: "bigint",
                nullable: false,
                defaultValue: 107_374_182_400L);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "UsageUpdatedAt",
                table: "tenants",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_tenants_QuotaStatus",
                table: "tenants",
                column: "QuotaStatus");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_tenants_QuotaStatus",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "DailyIngestRowsLimit",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "IngestRowsPerSecondLimit",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "MaxConcurrentQueries",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "MetricSeriesLimit",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "ObservedDailyIngestRows",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "ObservedIngestRowsPerSecond",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "ObservedMetricSeries",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "ObservedStorageBytes",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "QueryRequestsPerSecond",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "QuotaEnforcementEnabled",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "QuotaMessage",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "QuotaStatus",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "StorageBytesLimit",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "UsageUpdatedAt",
                table: "tenants");
        }
    }
}
