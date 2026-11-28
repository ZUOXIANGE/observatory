using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ObservePlatform.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAlertOperations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Comparison",
                table: "alert_rules",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "gt");

            migrationBuilder.AddColumn<int>(
                name: "ForSeconds",
                table: "alert_rules",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "LabelsJson",
                table: "alert_rules",
                type: "jsonb",
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<string>(
                name: "LastError",
                table: "alert_rules",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastEvaluatedAt",
                table: "alert_rules",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "LastValue",
                table: "alert_rules",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NotificationChannelsJson",
                table: "alert_rules",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "QuerySql",
                table: "alert_rules",
                type: "character varying(20000)",
                maxLength: 20000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "State",
                table: "alert_rules",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "ok");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "StateChangedAt",
                table: "alert_rules",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "Threshold",
                table: "alert_rules",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0);

            migrationBuilder.CreateTable(
                name: "alert_instances",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    RuleId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Value = table.Column<double>(type: "double precision", nullable: false),
                    Summary = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_alert_instances", x => x.Id);
                    table.ForeignKey(
                        name: "FK_alert_instances_alert_rules_RuleId",
                        column: x => x.RuleId,
                        principalTable: "alert_rules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_alert_instances_tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "alert_silences",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    RuleId = table.Column<Guid>(type: "uuid", nullable: true),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    StartsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EndsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_alert_silences", x => x.Id);
                    table.ForeignKey(
                        name: "FK_alert_silences_alert_rules_RuleId",
                        column: x => x.RuleId,
                        principalTable: "alert_rules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_alert_silences_tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "notification_channels",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    ConfigJson = table.Column<string>(type: "jsonb", nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notification_channels", x => x.Id);
                    table.ForeignKey(
                        name: "FK_notification_channels_tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "notification_deliveries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    AlertInstanceId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: true),
                    Status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    AttemptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notification_deliveries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_notification_deliveries_alert_instances_AlertInstanceId",
                        column: x => x.AlertInstanceId,
                        principalTable: "alert_instances",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_notification_deliveries_tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_alert_rules_Enabled_LastEvaluatedAt",
                table: "alert_rules",
                columns: new[] { "Enabled", "LastEvaluatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_alert_instances_RuleId_Status",
                table: "alert_instances",
                columns: new[] { "RuleId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_alert_instances_TenantId_Status_StartedAt",
                table: "alert_instances",
                columns: new[] { "TenantId", "Status", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_alert_silences_RuleId",
                table: "alert_silences",
                column: "RuleId");

            migrationBuilder.CreateIndex(
                name: "IX_alert_silences_TenantId_StartsAt_EndsAt",
                table: "alert_silences",
                columns: new[] { "TenantId", "StartsAt", "EndsAt" });

            migrationBuilder.CreateIndex(
                name: "IX_notification_channels_TenantId_Name",
                table: "notification_channels",
                columns: new[] { "TenantId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_notification_deliveries_AlertInstanceId",
                table: "notification_deliveries",
                column: "AlertInstanceId");

            migrationBuilder.CreateIndex(
                name: "IX_notification_deliveries_TenantId_AttemptedAt",
                table: "notification_deliveries",
                columns: new[] { "TenantId", "AttemptedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "alert_silences");

            migrationBuilder.DropTable(
                name: "notification_channels");

            migrationBuilder.DropTable(
                name: "notification_deliveries");

            migrationBuilder.DropTable(
                name: "alert_instances");

            migrationBuilder.DropIndex(
                name: "IX_alert_rules_Enabled_LastEvaluatedAt",
                table: "alert_rules");

            migrationBuilder.DropColumn(
                name: "Comparison",
                table: "alert_rules");

            migrationBuilder.DropColumn(
                name: "ForSeconds",
                table: "alert_rules");

            migrationBuilder.DropColumn(
                name: "LabelsJson",
                table: "alert_rules");

            migrationBuilder.DropColumn(
                name: "LastError",
                table: "alert_rules");

            migrationBuilder.DropColumn(
                name: "LastEvaluatedAt",
                table: "alert_rules");

            migrationBuilder.DropColumn(
                name: "LastValue",
                table: "alert_rules");

            migrationBuilder.DropColumn(
                name: "NotificationChannelsJson",
                table: "alert_rules");

            migrationBuilder.DropColumn(
                name: "QuerySql",
                table: "alert_rules");

            migrationBuilder.DropColumn(
                name: "State",
                table: "alert_rules");

            migrationBuilder.DropColumn(
                name: "StateChangedAt",
                table: "alert_rules");

            migrationBuilder.DropColumn(
                name: "Threshold",
                table: "alert_rules");
        }
    }
}
