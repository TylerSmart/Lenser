using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class DeduplicateAndEnforceUniqueMetricRollups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                WITH RankedRollups AS (
                    SELECT
                        [Id],
                        ROW_NUMBER() OVER (
                            PARTITION BY [ApplicationId], [HostNodeId], [Granularity], [BucketStart]
                            ORDER BY [UpdatedAt] DESC, [WebVitalSampleCount] DESC, [RequestCount] DESC, [SampleCount] DESC, [Id] ASC
                        ) AS rn
                    FROM [MetricRollups]
                )
                DELETE FROM [MetricRollups]
                WHERE [Id] IN (SELECT [Id] FROM RankedRollups WHERE rn > 1);
                """
            );

            migrationBuilder.CreateIndex(
                name: "IX_MetricRollups_ApplicationId_HostNodeId_Granularity_BucketStart",
                table: "MetricRollups",
                columns: new[] { "ApplicationId", "HostNodeId", "Granularity", "BucketStart" },
                unique: true
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MetricRollups_ApplicationId_HostNodeId_Granularity_BucketStart",
                table: "MetricRollups"
            );
        }
    }
}
