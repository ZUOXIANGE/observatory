using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ObservePlatform.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAlertNotificationPolicy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "NotifyOnResolve",
                table: "alert_rules",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "RepeatIntervalSeconds",
                table: "alert_rules",
                type: "integer",
                nullable: false,
                defaultValue: 300);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "NotifyOnResolve",
                table: "alert_rules");

            migrationBuilder.DropColumn(
                name: "RepeatIntervalSeconds",
                table: "alert_rules");
        }
    }
}
