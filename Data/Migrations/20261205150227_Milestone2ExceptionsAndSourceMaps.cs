using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class Milestone2ExceptionsAndSourceMaps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ExceptionIssues",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FingerprintHash = table.Column<string>(
                        type: "nvarchar(64)",
                        maxLength: 64,
                        nullable: false
                    ),
                    ExceptionType = table.Column<string>(
                        type: "nvarchar(300)",
                        maxLength: 300,
                        nullable: false
                    ),
                    Title = table.Column<string>(
                        type: "nvarchar(1000)",
                        maxLength: 1000,
                        nullable: false
                    ),
                    Culprit = table.Column<string>(
                        type: "nvarchar(500)",
                        maxLength: 500,
                        nullable: true
                    ),
                    SourceRole = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    IsRegressed = table.Column<bool>(type: "bit", nullable: false),
                    RegressionCount = table.Column<int>(type: "int", nullable: false),
                    OccurrenceCount = table.Column<long>(type: "bigint", nullable: false),
                    ResolvedInVersion = table.Column<string>(
                        type: "nvarchar(100)",
                        maxLength: 100,
                        nullable: true
                    ),
                    FirstSeenVersion = table.Column<string>(
                        type: "nvarchar(100)",
                        maxLength: 100,
                        nullable: true
                    ),
                    LastSeenVersion = table.Column<string>(
                        type: "nvarchar(100)",
                        maxLength: 100,
                        nullable: true
                    ),
                    FirstSeenAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    LastSeenAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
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
                    table.PrimaryKey("PK_ExceptionIssues", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExceptionIssues_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "SourceMapArtifacts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AppVersion = table.Column<string>(
                        type: "nvarchar(100)",
                        maxLength: 100,
                        nullable: false
                    ),
                    MinifiedFilePath = table.Column<string>(
                        type: "nvarchar(500)",
                        maxLength: 500,
                        nullable: false
                    ),
                    Sha256Hash = table.Column<string>(
                        type: "nvarchar(64)",
                        maxLength: 64,
                        nullable: false
                    ),
                    FileSizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    StoragePath = table.Column<string>(
                        type: "nvarchar(1000)",
                        maxLength: 1000,
                        nullable: false
                    ),
                    UploadedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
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
                    table.PrimaryKey("PK_SourceMapArtifacts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SourceMapArtifacts_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "ExceptionOccurrences",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExceptionIssueId = table.Column<Guid>(
                        type: "uniqueidentifier",
                        nullable: false
                    ),
                    ApplicationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TraceId = table.Column<string>(
                        type: "nvarchar(32)",
                        maxLength: 32,
                        nullable: true
                    ),
                    InboundRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SourceRole = table.Column<int>(type: "int", nullable: false),
                    ExceptionType = table.Column<string>(
                        type: "nvarchar(300)",
                        maxLength: 300,
                        nullable: false
                    ),
                    Message = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    StackTrace = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ResolvedFramesJson = table.Column<string>(
                        type: "nvarchar(max)",
                        nullable: true
                    ),
                    InnerExceptionsJson = table.Column<string>(
                        type: "nvarchar(max)",
                        nullable: true
                    ),
                    BreadcrumbsJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RequestPath = table.Column<string>(
                        type: "nvarchar(2048)",
                        maxLength: 2048,
                        nullable: true
                    ),
                    BrowserUrl = table.Column<string>(
                        type: "nvarchar(2048)",
                        maxLength: 2048,
                        nullable: true
                    ),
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
                    table.PrimaryKey("PK_ExceptionOccurrences", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExceptionOccurrences_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id"
                    );
                    table.ForeignKey(
                        name: "FK_ExceptionOccurrences_ExceptionIssues_ExceptionIssueId",
                        column: x => x.ExceptionIssueId,
                        principalTable: "ExceptionIssues",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                    table.ForeignKey(
                        name: "FK_ExceptionOccurrences_InboundRequestEvents_InboundRequestId",
                        column: x => x.InboundRequestId,
                        principalTable: "InboundRequestEvents",
                        principalColumn: "Id"
                    );
                }
            );

            migrationBuilder.CreateIndex(
                name: "IX_ExceptionIssues_ApplicationId_FingerprintHash",
                table: "ExceptionIssues",
                columns: new[] { "ApplicationId", "FingerprintHash" },
                unique: true
            );

            migrationBuilder.CreateIndex(
                name: "IX_ExceptionIssues_ApplicationId_Status_LastSeenAt",
                table: "ExceptionIssues",
                columns: new[] { "ApplicationId", "Status", "LastSeenAt" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_ExceptionOccurrences_ApplicationId_Timestamp",
                table: "ExceptionOccurrences",
                columns: new[] { "ApplicationId", "Timestamp" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_ExceptionOccurrences_ExceptionIssueId_Timestamp",
                table: "ExceptionOccurrences",
                columns: new[] { "ExceptionIssueId", "Timestamp" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_ExceptionOccurrences_InboundRequestId",
                table: "ExceptionOccurrences",
                column: "InboundRequestId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_ExceptionOccurrences_TraceId",
                table: "ExceptionOccurrences",
                column: "TraceId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_SourceMapArtifacts_ApplicationId_AppVersion_MinifiedFilePath",
                table: "SourceMapArtifacts",
                columns: new[] { "ApplicationId", "AppVersion", "MinifiedFilePath" },
                unique: true
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "ExceptionOccurrences");

            migrationBuilder.DropTable(name: "SourceMapArtifacts");

            migrationBuilder.DropTable(name: "ExceptionIssues");
        }
    }
}
