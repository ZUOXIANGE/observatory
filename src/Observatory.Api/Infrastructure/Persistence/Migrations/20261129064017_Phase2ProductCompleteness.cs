using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Observatory.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase2ProductCompleteness : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_saved_searches_TenantId_Signal_Name",
                table: "saved_searches");

            migrationBuilder.AddColumn<string>(
                name: "Visibility",
                table: "saved_searches",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "private");

            migrationBuilder.AddColumn<int>(
                name: "AttemptCount",
                table: "notification_deliveries",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeadLetteredAt",
                table: "notification_deliveries",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeliveredAt",
                table: "notification_deliveries",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GroupKey",
                table: "notification_deliveries",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "GroupedIntoDeliveryId",
                table: "notification_deliveries",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "NextAttemptAt",
                table: "notification_deliveries",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PayloadJson",
                table: "notification_deliveries",
                type: "jsonb",
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<Guid>(
                name: "RuleId",
                table: "notification_deliveries",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AssigneeUserId",
                table: "incidents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClosedReason",
                table: "incidents",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "MergedIntoIncidentId",
                table: "incidents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Postmortem",
                table: "incidents",
                type: "character varying(20000)",
                maxLength: 20000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Priority",
                table: "incidents",
                type: "character varying(5)",
                maxLength: 5,
                nullable: false,
                defaultValue: "P3");

            migrationBuilder.AddColumn<string>(
                name: "NoDataPolicy",
                table: "alert_rules",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "notify");

            migrationBuilder.CreateTable(
                name: "dashboard_versions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DashboardId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    DefinitionJson = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChangeSummary = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dashboard_versions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_dashboard_versions_dashboards_DashboardId",
                        column: x => x.DashboardId,
                        principalTable: "dashboards",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "incident_watchers",
                columns: table => new
                {
                    IncidentId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_incident_watchers", x => new { x.IncidentId, x.UserId });
                    table.ForeignKey(
                        name: "FK_incident_watchers_incidents_IncidentId",
                        column: x => x.IncidentId,
                        principalTable: "incidents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_incident_watchers_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_saved_searches_CreatedByUserId_Visibility",
                table: "saved_searches",
                columns: new[] { "CreatedByUserId", "Visibility" });

            migrationBuilder.CreateIndex(
                name: "IX_saved_searches_TenantId_Signal_Name",
                table: "saved_searches",
                columns: new[] { "TenantId", "Signal", "Name" });

            migrationBuilder.CreateIndex(
                name: "IX_notification_deliveries_GroupKey_ChannelId_Status",
                table: "notification_deliveries",
                columns: new[] { "GroupKey", "ChannelId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_notification_deliveries_Status_NextAttemptAt",
                table: "notification_deliveries",
                columns: new[] { "Status", "NextAttemptAt" });

            migrationBuilder.CreateIndex(
                name: "IX_incidents_MergedIntoIncidentId",
                table: "incidents",
                column: "MergedIntoIncidentId");

            migrationBuilder.CreateIndex(
                name: "IX_incidents_TenantId_AssigneeUserId_Status",
                table: "incidents",
                columns: new[] { "TenantId", "AssigneeUserId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_dashboard_versions_DashboardId_Version",
                table: "dashboard_versions",
                columns: new[] { "DashboardId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_incident_watchers_UserId",
                table: "incident_watchers",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "dashboard_versions");

            migrationBuilder.DropTable(
                name: "incident_watchers");

            migrationBuilder.DropIndex(
                name: "IX_saved_searches_CreatedByUserId_Visibility",
                table: "saved_searches");

            migrationBuilder.DropIndex(
                name: "IX_saved_searches_TenantId_Signal_Name",
                table: "saved_searches");

            migrationBuilder.DropIndex(
                name: "IX_notification_deliveries_GroupKey_ChannelId_Status",
                table: "notification_deliveries");

            migrationBuilder.DropIndex(
                name: "IX_notification_deliveries_Status_NextAttemptAt",
                table: "notification_deliveries");

            migrationBuilder.DropIndex(
                name: "IX_incidents_MergedIntoIncidentId",
                table: "incidents");

            migrationBuilder.DropIndex(
                name: "IX_incidents_TenantId_AssigneeUserId_Status",
                table: "incidents");

            migrationBuilder.DropColumn(
                name: "Visibility",
                table: "saved_searches");

            migrationBuilder.DropColumn(
                name: "AttemptCount",
                table: "notification_deliveries");

            migrationBuilder.DropColumn(
                name: "DeadLetteredAt",
                table: "notification_deliveries");

            migrationBuilder.DropColumn(
                name: "DeliveredAt",
                table: "notification_deliveries");

            migrationBuilder.DropColumn(
                name: "GroupKey",
                table: "notification_deliveries");

            migrationBuilder.DropColumn(
                name: "GroupedIntoDeliveryId",
                table: "notification_deliveries");

            migrationBuilder.DropColumn(
                name: "NextAttemptAt",
                table: "notification_deliveries");

            migrationBuilder.DropColumn(
                name: "PayloadJson",
                table: "notification_deliveries");

            migrationBuilder.DropColumn(
                name: "RuleId",
                table: "notification_deliveries");

            migrationBuilder.DropColumn(
                name: "AssigneeUserId",
                table: "incidents");

            migrationBuilder.DropColumn(
                name: "ClosedReason",
                table: "incidents");

            migrationBuilder.DropColumn(
                name: "MergedIntoIncidentId",
                table: "incidents");

            migrationBuilder.DropColumn(
                name: "Postmortem",
                table: "incidents");

            migrationBuilder.DropColumn(
                name: "Priority",
                table: "incidents");

            migrationBuilder.DropColumn(
                name: "NoDataPolicy",
                table: "alert_rules");

            migrationBuilder.CreateIndex(
                name: "IX_saved_searches_TenantId_Signal_Name",
                table: "saved_searches",
                columns: new[] { "TenantId", "Signal", "Name" },
                unique: true);
        }
    }
}
