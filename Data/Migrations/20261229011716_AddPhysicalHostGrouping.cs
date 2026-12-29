using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPhysicalHostGrouping : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PhysicalHostName",
                table: "HostNodes",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true
            );

            migrationBuilder.CreateIndex(
                name: "IX_HostNodes_PhysicalHostName",
                table: "HostNodes",
                column: "PhysicalHostName"
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_HostNodes_PhysicalHostName", table: "HostNodes");

            migrationBuilder.DropColumn(name: "PhysicalHostName", table: "HostNodes");
        }
    }
}
