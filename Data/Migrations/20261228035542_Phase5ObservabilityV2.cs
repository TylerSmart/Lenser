using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase5ObservabilityV2 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AutoResolve",
                table: "AlarmRules",
                type: "bit",
                nullable: false,
                defaultValue: false
            );

            migrationBuilder.AddColumn<int>(
                name: "AutoResolveConsecutiveHealthyChecks",
                table: "AlarmRules",
                type: "int",
                nullable: false,
                defaultValue: 0
            );

            migrationBuilder.AddColumn<int>(
                name: "ConsecutiveHealthyChecks",
                table: "AlarmIncidents",
                type: "int",
                nullable: false,
                defaultValue: 0
            );

            migrationBuilder.AddColumn<bool>(
                name: "IsAutoResolved",
                table: "AlarmIncidents",
                type: "bit",
                nullable: false,
                defaultValue: false
            );

            migrationBuilder.AddColumn<string>(
                name: "ResolutionNote",
                table: "AlarmIncidents",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true
            );

            migrationBuilder.CreateTable(
                name: "AlarmSilenceWindows",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(
                        type: "nvarchar(200)",
                        maxLength: 200,
                        nullable: false
                    ),
                    ApplicationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    HostNodeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AlarmRuleId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    StartsAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    EndsAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Reason = table.Column<string>(
                        type: "nvarchar(500)",
                        maxLength: 500,
                        nullable: true
                    ),
                    CreatedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    CreatedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                    ModifiedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    ModifiedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlarmSilenceWindows", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AlarmSilenceWindows_AlarmRules_AlarmRuleId",
                        column: x => x.AlarmRuleId,
                        principalTable: "AlarmRules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                    table.ForeignKey(
                        name: "FK_AlarmSilenceWindows_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id"
                    );
                    table.ForeignKey(
                        name: "FK_AlarmSilenceWindows_HostNodes_HostNodeId",
                        column: x => x.HostNodeId,
                        principalTable: "HostNodes",
                        principalColumn: "Id"
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "ApplicationReleases",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AppVersion = table.Column<string>(
                        type: "nvarchar(100)",
                        maxLength: 100,
                        nullable: false
                    ),
                    FirstSeenAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    LastSeenAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    Notes = table.Column<string>(
                        type: "nvarchar(500)",
                        maxLength: 500,
                        nullable: true
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationReleases", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApplicationReleases_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "SyntheticMonitors",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Name = table.Column<string>(
                        type: "nvarchar(200)",
                        maxLength: 200,
                        nullable: false
                    ),
                    MonitorType = table.Column<int>(type: "int", nullable: false),
                    TargetUrlOrHost = table.Column<string>(
                        type: "nvarchar(1000)",
                        maxLength: 1000,
                        nullable: false
                    ),
                    ExpectedStatusCode = table.Column<int>(type: "int", nullable: false),
                    ExpectedBodySubstring = table.Column<string>(
                        type: "nvarchar(500)",
                        maxLength: 500,
                        nullable: true
                    ),
                    IntervalSeconds = table.Column<int>(type: "int", nullable: false),
                    TimeoutSeconds = table.Column<int>(type: "int", nullable: false),
                    SslWarningDays = table.Column<int>(type: "int", nullable: true),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    LastStatus = table.Column<int>(type: "int", nullable: true),
                    LastCheckedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: true
                    ),
                    LastLatencyMs = table.Column<double>(type: "float", nullable: true),
                    LastStatusCode = table.Column<int>(type: "int", nullable: true),
                    LastError = table.Column<string>(
                        type: "nvarchar(1000)",
                        maxLength: 1000,
                        nullable: true
                    ),
                    SslExpiresAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: true
                    ),
                    ConsecutiveFailures = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    CreatedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                    ModifiedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    ModifiedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SyntheticMonitors", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SyntheticMonitors_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id"
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "SyntheticCheckResults",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SyntheticMonitorId = table.Column<Guid>(
                        type: "uniqueidentifier",
                        nullable: false
                    ),
                    Timestamp = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    Status = table.Column<int>(type: "int", nullable: false),
                    StatusCode = table.Column<int>(type: "int", nullable: true),
                    LatencyMs = table.Column<double>(type: "float", nullable: false),
                    ErrorMessage = table.Column<string>(
                        type: "nvarchar(1000)",
                        maxLength: 1000,
                        nullable: true
                    ),
                    SslExpiresAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: true
                    ),
                    SslDaysRemaining = table.Column<int>(type: "int", nullable: true),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SyntheticCheckResults", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SyntheticCheckResults_SyntheticMonitors_SyntheticMonitorId",
                        column: x => x.SyntheticMonitorId,
                        principalTable: "SyntheticMonitors",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateIndex(
                name: "IX_AlarmSilenceWindows_AlarmRuleId",
                table: "AlarmSilenceWindows",
                column: "AlarmRuleId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_AlarmSilenceWindows_ApplicationId",
                table: "AlarmSilenceWindows",
                column: "ApplicationId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_AlarmSilenceWindows_HostNodeId",
                table: "AlarmSilenceWindows",
                column: "HostNodeId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_AlarmSilenceWindows_StartsAt_EndsAt",
                table: "AlarmSilenceWindows",
                columns: new[] { "StartsAt", "EndsAt" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationReleases_ApplicationId_AppVersion",
                table: "ApplicationReleases",
                columns: new[] { "ApplicationId", "AppVersion" },
                unique: true
            );

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationReleases_ApplicationId_FirstSeenAt",
                table: "ApplicationReleases",
                columns: new[] { "ApplicationId", "FirstSeenAt" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_SyntheticCheckResults_SyntheticMonitorId_Timestamp",
                table: "SyntheticCheckResults",
                columns: new[] { "SyntheticMonitorId", "Timestamp" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_SyntheticCheckResults_Timestamp",
                table: "SyntheticCheckResults",
                column: "Timestamp"
            );

            migrationBuilder.CreateIndex(
                name: "IX_SyntheticMonitors_ApplicationId",
                table: "SyntheticMonitors",
                column: "ApplicationId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_SyntheticMonitors_IsEnabled_LastCheckedAt",
                table: "SyntheticMonitors",
                columns: new[] { "IsEnabled", "LastCheckedAt" }
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "AlarmSilenceWindows");

            migrationBuilder.DropTable(name: "ApplicationReleases");

            migrationBuilder.DropTable(name: "SyntheticCheckResults");

            migrationBuilder.DropTable(name: "SyntheticMonitors");

            migrationBuilder.DropColumn(name: "AutoResolve", table: "AlarmRules");

            migrationBuilder.DropColumn(
                name: "AutoResolveConsecutiveHealthyChecks",
                table: "AlarmRules"
            );

            migrationBuilder.DropColumn(name: "ConsecutiveHealthyChecks", table: "AlarmIncidents");

            migrationBuilder.DropColumn(name: "IsAutoResolved", table: "AlarmIncidents");

            migrationBuilder.DropColumn(name: "ResolutionNote", table: "AlarmIncidents");
        }
    }
}
