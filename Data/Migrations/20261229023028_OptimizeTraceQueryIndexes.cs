using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class OptimizeTraceQueryIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_InboundRequestEvents_ApplicationId_Timestamp",
                table: "InboundRequestEvents"
            );

            migrationBuilder.DropIndex(
                name: "IX_InboundRequestEvents_Timestamp",
                table: "InboundRequestEvents"
            );

            migrationBuilder.DropIndex(
                name: "IX_InboundRequestEvents_TraceId",
                table: "InboundRequestEvents"
            );

            migrationBuilder.DropIndex(
                name: "IX_DependencySpans_ApplicationId_Timestamp",
                table: "DependencySpans"
            );

            migrationBuilder
                .CreateIndex(
                    name: "IX_InboundRequestEvents_ApplicationId_Timestamp",
                    table: "InboundRequestEvents",
                    columns: new[] { "ApplicationId", "Timestamp" }
                )
                .Annotation("SqlServer:Include", new[] { "TraceId", "DurationMs", "StatusCode" });

            migrationBuilder
                .CreateIndex(
                    name: "IX_InboundRequestEvents_Timestamp",
                    table: "InboundRequestEvents",
                    column: "Timestamp"
                )
                .Annotation(
                    "SqlServer:Include",
                    new[] { "TraceId", "ApplicationId", "DurationMs", "StatusCode" }
                );

            migrationBuilder
                .CreateIndex(
                    name: "IX_InboundRequestEvents_TraceId",
                    table: "InboundRequestEvents",
                    column: "TraceId"
                )
                .Annotation("SqlServer:Include", new[] { "Timestamp", "ApplicationId" });

            migrationBuilder
                .CreateIndex(
                    name: "IX_DependencySpans_ApplicationId_Timestamp",
                    table: "DependencySpans",
                    columns: new[] { "ApplicationId", "Timestamp" }
                )
                .Annotation("SqlServer:Include", new[] { "TraceId", "DurationMs" });

            migrationBuilder
                .CreateIndex(
                    name: "IX_DependencySpans_Timestamp_TraceId",
                    table: "DependencySpans",
                    columns: new[] { "Timestamp", "TraceId" }
                )
                .Annotation("SqlServer:Include", new[] { "ApplicationId", "DurationMs" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_InboundRequestEvents_ApplicationId_Timestamp",
                table: "InboundRequestEvents"
            );

            migrationBuilder.DropIndex(
                name: "IX_InboundRequestEvents_Timestamp",
                table: "InboundRequestEvents"
            );

            migrationBuilder.DropIndex(
                name: "IX_InboundRequestEvents_TraceId",
                table: "InboundRequestEvents"
            );

            migrationBuilder.DropIndex(
                name: "IX_DependencySpans_ApplicationId_Timestamp",
                table: "DependencySpans"
            );

            migrationBuilder.DropIndex(
                name: "IX_DependencySpans_Timestamp_TraceId",
                table: "DependencySpans"
            );

            migrationBuilder.CreateIndex(
                name: "IX_InboundRequestEvents_ApplicationId_Timestamp",
                table: "InboundRequestEvents",
                columns: new[] { "ApplicationId", "Timestamp" }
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
                name: "IX_DependencySpans_ApplicationId_Timestamp",
                table: "DependencySpans",
                columns: new[] { "ApplicationId", "Timestamp" }
            );
        }
    }
}
