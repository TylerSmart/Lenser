using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class Milestone3MetricsRollupsAndHosts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MetricRollups",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    HostNodeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Granularity = table.Column<int>(type: "int", nullable: false),
                    BucketStart = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    SampleCount = table.Column<int>(type: "int", nullable: false),
                    AvgCpuPercent = table.Column<double>(type: "float", nullable: false),
                    MaxCpuPercent = table.Column<double>(type: "float", nullable: false),
                    AvgProcessCpuPercent = table.Column<double>(type: "float", nullable: false),
                    AvgRamUsedMb = table.Column<double>(type: "float", nullable: false),
                    MaxRamUsedMb = table.Column<double>(type: "float", nullable: false),
                    RamTotalMb = table.Column<double>(type: "float", nullable: false),
                    AvgRamPercent = table.Column<double>(type: "float", nullable: false),
                    MaxRamPercent = table.Column<double>(type: "float", nullable: false),
                    AvgGcHeapMb = table.Column<double>(type: "float", nullable: false),
                    MaxThreadPoolQueueLength = table.Column<long>(type: "bigint", nullable: false),
                    AvgDiskUsedPercent = table.Column<double>(type: "float", nullable: false),
                    GpuMetricsJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RequestCount = table.Column<long>(type: "bigint", nullable: false),
                    Http4xxCount = table.Column<long>(type: "bigint", nullable: false),
                    Http5xxCount = table.Column<long>(type: "bigint", nullable: false),
                    AvgDurationMs = table.Column<double>(type: "float", nullable: false),
                    P50DurationMs = table.Column<double>(type: "float", nullable: false),
                    P95DurationMs = table.Column<double>(type: "float", nullable: false),
                    P99DurationMs = table.Column<double>(type: "float", nullable: false),
                    WebVitalSampleCount = table.Column<int>(type: "int", nullable: false),
                    AvgLcpMs = table.Column<double>(type: "float", nullable: true),
                    AvgInpMs = table.Column<double>(type: "float", nullable: true),
                    AvgClsScore = table.Column<double>(type: "float", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MetricRollups", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MetricRollups_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id"
                    );
                    table.ForeignKey(
                        name: "FK_MetricRollups_HostNodes_HostNodeId",
                        column: x => x.HostNodeId,
                        principalTable: "HostNodes",
                        principalColumn: "Id"
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "MetricSamples",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    HostNodeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Timestamp = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    CpuPercent = table.Column<double>(type: "float", nullable: false),
                    ProcessCpuPercent = table.Column<double>(type: "float", nullable: true),
                    RamUsedMb = table.Column<double>(type: "float", nullable: false),
                    RamTotalMb = table.Column<double>(type: "float", nullable: false),
                    RamPercent = table.Column<double>(type: "float", nullable: false),
                    ContainerMemoryLimitMb = table.Column<double>(type: "float", nullable: true),
                    ContainerCpuLimitCores = table.Column<double>(type: "float", nullable: true),
                    GcHeapMb = table.Column<double>(type: "float", nullable: true),
                    Gen0Collections = table.Column<long>(type: "bigint", nullable: true),
                    Gen1Collections = table.Column<long>(type: "bigint", nullable: true),
                    Gen2Collections = table.Column<long>(type: "bigint", nullable: true),
                    ThreadPoolQueueLength = table.Column<long>(type: "bigint", nullable: true),
                    DiskUsedPercent = table.Column<double>(type: "float", nullable: true),
                    GpuMetricsJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MetricSamples", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MetricSamples_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id"
                    );
                    table.ForeignKey(
                        name: "FK_MetricSamples_HostNodes_HostNodeId",
                        column: x => x.HostNodeId,
                        principalTable: "HostNodes",
                        principalColumn: "Id"
                    );
                }
            );

            migrationBuilder.CreateIndex(
                name: "IX_MetricRollups_ApplicationId_Granularity_BucketStart",
                table: "MetricRollups",
                columns: new[] { "ApplicationId", "Granularity", "BucketStart" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_MetricRollups_Granularity_BucketStart",
                table: "MetricRollups",
                columns: new[] { "Granularity", "BucketStart" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_MetricRollups_HostNodeId_Granularity_BucketStart",
                table: "MetricRollups",
                columns: new[] { "HostNodeId", "Granularity", "BucketStart" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_MetricSamples_ApplicationId_Timestamp",
                table: "MetricSamples",
                columns: new[] { "ApplicationId", "Timestamp" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_MetricSamples_HostNodeId_Timestamp",
                table: "MetricSamples",
                columns: new[] { "HostNodeId", "Timestamp" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_MetricSamples_Timestamp",
                table: "MetricSamples",
                column: "Timestamp"
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "MetricRollups");

            migrationBuilder.DropTable(name: "MetricSamples");
        }
    }
}
