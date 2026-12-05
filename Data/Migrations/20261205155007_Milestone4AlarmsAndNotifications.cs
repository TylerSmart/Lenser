using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class Milestone4AlarmsAndNotifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AlarmRules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    HostNodeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Name = table.Column<string>(
                        type: "nvarchar(200)",
                        maxLength: 200,
                        nullable: false
                    ),
                    RuleType = table.Column<int>(type: "int", nullable: false),
                    Severity = table.Column<int>(type: "int", nullable: false),
                    ThresholdValue = table.Column<double>(type: "float", nullable: false),
                    WindowMinutes = table.Column<int>(type: "int", nullable: false),
                    CooldownMinutes = table.Column<int>(type: "int", nullable: false),
                    IsBuiltInDefault = table.Column<bool>(type: "bit", nullable: false),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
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
                    table.PrimaryKey("PK_AlarmRules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AlarmRules_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id"
                    );
                    table.ForeignKey(
                        name: "FK_AlarmRules_HostNodes_HostNodeId",
                        column: x => x.HostNodeId,
                        principalTable: "HostNodes",
                        principalColumn: "Id"
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "NotificationChannels",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(
                        type: "nvarchar(150)",
                        maxLength: 150,
                        nullable: false
                    ),
                    ChannelType = table.Column<int>(type: "int", nullable: false),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    EndpointUrl = table.Column<string>(
                        type: "nvarchar(1000)",
                        maxLength: 1000,
                        nullable: true
                    ),
                    AccessTokenOrKey = table.Column<string>(
                        type: "nvarchar(500)",
                        maxLength: 500,
                        nullable: true
                    ),
                    RecipientOrUserKey = table.Column<string>(
                        type: "nvarchar(320)",
                        maxLength: 320,
                        nullable: true
                    ),
                    SmtpHost = table.Column<string>(
                        type: "nvarchar(255)",
                        maxLength: 255,
                        nullable: true
                    ),
                    SmtpPort = table.Column<int>(type: "int", nullable: true),
                    SmtpUsername = table.Column<string>(
                        type: "nvarchar(255)",
                        maxLength: 255,
                        nullable: true
                    ),
                    SmtpFromAddress = table.Column<string>(
                        type: "nvarchar(320)",
                        maxLength: 320,
                        nullable: true
                    ),
                    SmtpUseSsl = table.Column<bool>(type: "bit", nullable: false),
                    MinSeverity = table.Column<int>(type: "int", nullable: false),
                    EnableScheduledDigest = table.Column<bool>(type: "bit", nullable: false),
                    DigestDayOfWeek = table.Column<int>(type: "int", nullable: false),
                    DigestHourUtc = table.Column<int>(type: "int", nullable: false),
                    LastTriggeredAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: true
                    ),
                    LastDeliveryStatus = table.Column<string>(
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
                    table.PrimaryKey("PK_NotificationChannels", x => x.Id);
                }
            );

            migrationBuilder.CreateTable(
                name: "AlarmIncidents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AlarmRuleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    HostNodeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DeduplicationKey = table.Column<string>(
                        type: "nvarchar(320)",
                        maxLength: 320,
                        nullable: false
                    ),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Severity = table.Column<int>(type: "int", nullable: false),
                    Title = table.Column<string>(
                        type: "nvarchar(500)",
                        maxLength: 500,
                        nullable: false
                    ),
                    Summary = table.Column<string>(
                        type: "nvarchar(2000)",
                        maxLength: 2000,
                        nullable: false
                    ),
                    EvidenceJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    TriggeredAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    AcknowledgedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: true
                    ),
                    AcknowledgedByUserId = table.Column<Guid>(
                        type: "uniqueidentifier",
                        nullable: true
                    ),
                    ResolvedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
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
                    table.PrimaryKey("PK_AlarmIncidents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AlarmIncidents_AlarmRules_AlarmRuleId",
                        column: x => x.AlarmRuleId,
                        principalTable: "AlarmRules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                    table.ForeignKey(
                        name: "FK_AlarmIncidents_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id"
                    );
                    table.ForeignKey(
                        name: "FK_AlarmIncidents_HostNodes_HostNodeId",
                        column: x => x.HostNodeId,
                        principalTable: "HostNodes",
                        principalColumn: "Id"
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "NotificationDeliveryLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EventType = table.Column<int>(type: "int", nullable: false),
                    Subject = table.Column<string>(
                        type: "nvarchar(500)",
                        maxLength: 500,
                        nullable: false
                    ),
                    MessageBody = table.Column<string>(
                        type: "nvarchar(4000)",
                        maxLength: 4000,
                        nullable: false
                    ),
                    Success = table.Column<bool>(type: "bit", nullable: false),
                    ResponseSummary = table.Column<string>(
                        type: "nvarchar(500)",
                        maxLength: 500,
                        nullable: true
                    ),
                    DeliveredAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NotificationDeliveryLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_NotificationDeliveryLogs_NotificationChannels_ChannelId",
                        column: x => x.ChannelId,
                        principalTable: "NotificationChannels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateIndex(
                name: "IX_AlarmIncidents_AlarmRuleId_DeduplicationKey_TriggeredAt",
                table: "AlarmIncidents",
                columns: new[] { "AlarmRuleId", "DeduplicationKey", "TriggeredAt" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_AlarmIncidents_ApplicationId_TriggeredAt",
                table: "AlarmIncidents",
                columns: new[] { "ApplicationId", "TriggeredAt" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_AlarmIncidents_HostNodeId",
                table: "AlarmIncidents",
                column: "HostNodeId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_AlarmIncidents_Status_TriggeredAt",
                table: "AlarmIncidents",
                columns: new[] { "Status", "TriggeredAt" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_AlarmRules_ApplicationId_IsEnabled",
                table: "AlarmRules",
                columns: new[] { "ApplicationId", "IsEnabled" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_AlarmRules_HostNodeId",
                table: "AlarmRules",
                column: "HostNodeId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_AlarmRules_RuleType_IsBuiltInDefault",
                table: "AlarmRules",
                columns: new[] { "RuleType", "IsBuiltInDefault" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_NotificationChannels_IsEnabled_MinSeverity",
                table: "NotificationChannels",
                columns: new[] { "IsEnabled", "MinSeverity" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_NotificationDeliveryLogs_ChannelId_DeliveredAt",
                table: "NotificationDeliveryLogs",
                columns: new[] { "ChannelId", "DeliveredAt" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_NotificationDeliveryLogs_DeliveredAt",
                table: "NotificationDeliveryLogs",
                column: "DeliveredAt"
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "AlarmIncidents");

            migrationBuilder.DropTable(name: "NotificationDeliveryLogs");

            migrationBuilder.DropTable(name: "AlarmRules");

            migrationBuilder.DropTable(name: "NotificationChannels");
        }
    }
}
