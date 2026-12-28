using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class AlarmLatencyAndPathFilters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ExcludedPathPatterns",
                table: "AlarmRules",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true
            );

            migrationBuilder.AddColumn<int>(
                name: "MinSampleCount",
                table: "AlarmRules",
                type: "int",
                nullable: false,
                defaultValue: 1
            );

            migrationBuilder.AddColumn<string>(
                name: "TargetPathPattern",
                table: "AlarmRules",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true
            );

            migrationBuilder.AddColumn<bool>(
                name: "UseMedianLatency",
                table: "AlarmRules",
                type: "bit",
                nullable: false,
                defaultValue: false
            );

            migrationBuilder.Sql(
                "UPDATE [AlarmRules] SET [MinSampleCount] = 5 WHERE [IsBuiltInDefault] = 1 AND [RuleType] = 4 AND [MinSampleCount] <= 1;"
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "ExcludedPathPatterns", table: "AlarmRules");

            migrationBuilder.DropColumn(name: "MinSampleCount", table: "AlarmRules");

            migrationBuilder.DropColumn(name: "TargetPathPattern", table: "AlarmRules");

            migrationBuilder.DropColumn(name: "UseMedianLatency", table: "AlarmRules");
        }
    }
}
