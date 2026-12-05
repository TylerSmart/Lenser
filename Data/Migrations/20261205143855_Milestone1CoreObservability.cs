using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class Milestone1CoreObservability : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "TodoItems");

            migrationBuilder.CreateTable(
                name: "Applications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(
                        type: "nvarchar(120)",
                        maxLength: 120,
                        nullable: false
                    ),
                    Slug = table.Column<string>(
                        type: "nvarchar(140)",
                        maxLength: 140,
                        nullable: false
                    ),
                    Environment = table.Column<int>(type: "int", nullable: false),
                    Description = table.Column<string>(
                        type: "nvarchar(500)",
                        maxLength: 500,
                        nullable: true
                    ),
                    IsSystemSelfMonitor = table.Column<bool>(type: "bit", nullable: false),
                    LogRetentionDays = table.Column<int>(type: "int", nullable: true),
                    RequestRetentionDays = table.Column<int>(type: "int", nullable: true),
                    IssueRetentionDays = table.Column<int>(type: "int", nullable: true),
                    LastSeenAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: true
                    ),
                    HealthStatus = table.Column<int>(type: "int", nullable: false),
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
                    table.PrimaryKey("PK_Applications", x => x.Id);
                }
            );

            migrationBuilder.CreateTable(
                name: "SystemRetentionSettings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LogRetentionDays = table.Column<int>(type: "int", nullable: false),
                    RequestRetentionDays = table.Column<int>(type: "int", nullable: false),
                    IssueRetentionDays = table.Column<int>(type: "int", nullable: false),
                    LastPurgeAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: true
                    ),
                    LastPurgeDeletedRows = table.Column<long>(type: "bigint", nullable: false),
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
                    table.PrimaryKey("PK_SystemRetentionSettings", x => x.Id);
                }
            );

            migrationBuilder.CreateTable(
                name: "DependencySpans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TraceId = table.Column<string>(
                        type: "nvarchar(32)",
                        maxLength: 32,
                        nullable: false
                    ),
                    SpanId = table.Column<string>(
                        type: "nvarchar(16)",
                        maxLength: 16,
                        nullable: false
                    ),
                    ParentSpanId = table.Column<string>(
                        type: "nvarchar(16)",
                        maxLength: 16,
                        nullable: true
                    ),
                    ApplicationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpanKind = table.Column<int>(type: "int", nullable: false),
                    Target = table.Column<string>(
                        type: "nvarchar(500)",
                        maxLength: 500,
                        nullable: false
                    ),
                    OperationName = table.Column<string>(
                        type: "nvarchar(1000)",
                        maxLength: 1000,
                        nullable: false
                    ),
                    DurationMs = table.Column<double>(type: "float", nullable: false),
                    StatusCode = table.Column<int>(type: "int", nullable: true),
                    Success = table.Column<bool>(type: "bit", nullable: false),
                    MetadataJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Timestamp = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DependencySpans", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DependencySpans_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "HostNodes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    HostName = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                    InstanceId = table.Column<string>(
                        type: "nvarchar(128)",
                        maxLength: 128,
                        nullable: false
                    ),
                    Role = table.Column<int>(type: "int", nullable: false),
                    OsDescription = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: true
                    ),
                    Architecture = table.Column<string>(
                        type: "nvarchar(64)",
                        maxLength: 64,
                        nullable: true
                    ),
                    CpuModel = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: true
                    ),
                    LogicalCores = table.Column<int>(type: "int", nullable: true),
                    TotalMemoryMb = table.Column<long>(type: "bigint", nullable: true),
                    GpuSummaryJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    SdkVersion = table.Column<string>(
                        type: "nvarchar(100)",
                        maxLength: 100,
                        nullable: true
                    ),
                    LastHeartbeatAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: true
                    ),
                    IsOnline = table.Column<bool>(type: "bit", nullable: false),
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
                    table.PrimaryKey("PK_HostNodes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HostNodes_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id"
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "IngestionKeys",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(
                        type: "nvarchar(120)",
                        maxLength: 120,
                        nullable: false
                    ),
                    KeyType = table.Column<int>(type: "int", nullable: false),
                    KeyPrefix = table.Column<string>(
                        type: "nvarchar(24)",
                        maxLength: 24,
                        nullable: false
                    ),
                    KeyHash = table.Column<string>(
                        type: "nvarchar(64)",
                        maxLength: 64,
                        nullable: false
                    ),
                    AllowedOrigins = table.Column<string>(
                        type: "nvarchar(1000)",
                        maxLength: 1000,
                        nullable: true
                    ),
                    RateLimitRps = table.Column<int>(type: "int", nullable: false),
                    RevokedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: true
                    ),
                    LastUsedAt = table.Column<DateTimeOffset>(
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
                    table.PrimaryKey("PK_IngestionKeys", x => x.Id);
                    table.ForeignKey(
                        name: "FK_IngestionKeys_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "InboundRequestEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TraceId = table.Column<string>(
                        type: "nvarchar(32)",
                        maxLength: 32,
                        nullable: false
                    ),
                    SpanId = table.Column<string>(
                        type: "nvarchar(16)",
                        maxLength: 16,
                        nullable: false
                    ),
                    ParentSpanId = table.Column<string>(
                        type: "nvarchar(16)",
                        maxLength: 16,
                        nullable: true
                    ),
                    ApplicationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    HostNodeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Timestamp = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    Method = table.Column<string>(
                        type: "nvarchar(16)",
                        maxLength: 16,
                        nullable: false
                    ),
                    RouteTemplate = table.Column<string>(
                        type: "nvarchar(500)",
                        maxLength: 500,
                        nullable: true
                    ),
                    Path = table.Column<string>(
                        type: "nvarchar(2048)",
                        maxLength: 2048,
                        nullable: false
                    ),
                    QueryString = table.Column<string>(
                        type: "nvarchar(2048)",
                        maxLength: 2048,
                        nullable: true
                    ),
                    StatusCode = table.Column<int>(type: "int", nullable: false),
                    DurationMs = table.Column<double>(type: "float", nullable: false),
                    ClientIp = table.Column<string>(
                        type: "nvarchar(64)",
                        maxLength: 64,
                        nullable: true
                    ),
                    UserAgent = table.Column<string>(
                        type: "nvarchar(1024)",
                        maxLength: 1024,
                        nullable: true
                    ),
                    AuthenticatedUserId = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: true
                    ),
                    RequestHeadersJson = table.Column<string>(
                        type: "nvarchar(max)",
                        nullable: true
                    ),
                    ResponseHeadersJson = table.Column<string>(
                        type: "nvarchar(max)",
                        nullable: true
                    ),
                    RequestBody = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ResponseBody = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RequestSizeBytes = table.Column<long>(type: "bigint", nullable: true),
                    ResponseSizeBytes = table.Column<long>(type: "bigint", nullable: true),
                    IsBodyTruncated = table.Column<bool>(type: "bit", nullable: false),
                    ThreatTags = table.Column<int>(type: "int", nullable: false),
                    AppVersion = table.Column<string>(
                        type: "nvarchar(100)",
                        maxLength: 100,
                        nullable: true
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InboundRequestEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InboundRequestEvents_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                    table.ForeignKey(
                        name: "FK_InboundRequestEvents_HostNodes_HostNodeId",
                        column: x => x.HostNodeId,
                        principalTable: "HostNodes",
                        principalColumn: "Id"
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "LogEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    HostNodeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SourceRole = table.Column<int>(type: "int", nullable: false),
                    Level = table.Column<int>(type: "int", nullable: false),
                    Category = table.Column<string>(
                        type: "nvarchar(500)",
                        maxLength: 500,
                        nullable: false
                    ),
                    Message = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    MessageTemplate = table.Column<string>(
                        type: "nvarchar(2000)",
                        maxLength: 2000,
                        nullable: true
                    ),
                    PropertiesJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    TraceId = table.Column<string>(
                        type: "nvarchar(32)",
                        maxLength: 32,
                        nullable: true
                    ),
                    SpanId = table.Column<string>(
                        type: "nvarchar(16)",
                        maxLength: 16,
                        nullable: true
                    ),
                    AppVersion = table.Column<string>(
                        type: "nvarchar(100)",
                        maxLength: 100,
                        nullable: true
                    ),
                    Timestamp = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LogEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LogEntries_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                    table.ForeignKey(
                        name: "FK_LogEntries_HostNodes_HostNodeId",
                        column: x => x.HostNodeId,
                        principalTable: "HostNodes",
                        principalColumn: "Id"
                    );
                }
            );

            migrationBuilder.CreateIndex(
                name: "IX_Applications_IsSystemSelfMonitor",
                table: "Applications",
                column: "IsSystemSelfMonitor"
            );

            migrationBuilder.CreateIndex(
                name: "IX_Applications_Name_Environment",
                table: "Applications",
                columns: new[] { "Name", "Environment" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_Applications_Slug",
                table: "Applications",
                column: "Slug",
                unique: true
            );

            migrationBuilder.CreateIndex(
                name: "IX_DependencySpans_ApplicationId_Timestamp",
                table: "DependencySpans",
                columns: new[] { "ApplicationId", "Timestamp" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_DependencySpans_TraceId",
                table: "DependencySpans",
                column: "TraceId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_HostNodes_ApplicationId",
                table: "HostNodes",
                column: "ApplicationId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_HostNodes_HostName_InstanceId",
                table: "HostNodes",
                columns: new[] { "HostName", "InstanceId" },
                unique: true
            );

            migrationBuilder.CreateIndex(
                name: "IX_HostNodes_LastHeartbeatAt",
                table: "HostNodes",
                column: "LastHeartbeatAt"
            );

            migrationBuilder.CreateIndex(
                name: "IX_InboundRequestEvents_ApplicationId_Timestamp",
                table: "InboundRequestEvents",
                columns: new[] { "ApplicationId", "Timestamp" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_InboundRequestEvents_ClientIp",
                table: "InboundRequestEvents",
                column: "ClientIp"
            );

            migrationBuilder.CreateIndex(
                name: "IX_InboundRequestEvents_HostNodeId",
                table: "InboundRequestEvents",
                column: "HostNodeId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_InboundRequestEvents_Timestamp",
                table: "InboundRequestEvents",
                column: "Timestamp"
            );

            migrationBuilder.CreateIndex(
                name: "IX_InboundRequestEvents_TraceId",
                table: "InboundRequestEvents",
                column: "TraceId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_IngestionKeys_ApplicationId_CreatedAt",
                table: "IngestionKeys",
                columns: new[] { "ApplicationId", "CreatedAt" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_IngestionKeys_KeyHash",
                table: "IngestionKeys",
                column: "KeyHash",
                unique: true
            );

            migrationBuilder.CreateIndex(
                name: "IX_LogEntries_ApplicationId_Timestamp",
                table: "LogEntries",
                columns: new[] { "ApplicationId", "Timestamp" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_LogEntries_HostNodeId",
                table: "LogEntries",
                column: "HostNodeId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_LogEntries_TraceId",
                table: "LogEntries",
                column: "TraceId"
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "DependencySpans");

            migrationBuilder.DropTable(name: "InboundRequestEvents");

            migrationBuilder.DropTable(name: "IngestionKeys");

            migrationBuilder.DropTable(name: "LogEntries");

            migrationBuilder.DropTable(name: "SystemRetentionSettings");

            migrationBuilder.DropTable(name: "HostNodes");

            migrationBuilder.DropTable(name: "Applications");

            migrationBuilder.CreateTable(
                name: "TodoItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    CreatedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                    Description = table.Column<string>(
                        type: "nvarchar(1000)",
                        maxLength: 1000,
                        nullable: true
                    ),
                    IsCompleted = table.Column<bool>(type: "bit", nullable: false),
                    ModifiedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    ModifiedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                    Title = table.Column<string>(
                        type: "nvarchar(200)",
                        maxLength: 200,
                        nullable: false
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TodoItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TodoItems_Users_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateIndex(
                name: "IX_TodoItems_OwnerId",
                table: "TodoItems",
                column: "OwnerId"
            );
        }
    }
}
