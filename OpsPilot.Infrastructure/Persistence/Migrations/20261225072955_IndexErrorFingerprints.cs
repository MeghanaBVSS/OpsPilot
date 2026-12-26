using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OpsPilot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class IndexErrorFingerprints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ErrorFingerprint",
                table: "ApplicationLogs",
                type: "varchar(64)",
                unicode: false,
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationLogs_CreatedAt_Id_ErrorFingerprint",
                table: "ApplicationLogs",
                columns: new[] { "CreatedAt", "Id", "ErrorFingerprint" },
                filter: "[ErrorFingerprint] IS NULL AND [Level] >= 5");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationLogs_ErrorFingerprint_LoggedAt",
                table: "ApplicationLogs",
                columns: new[] { "ErrorFingerprint", "LoggedAt" },
                filter: "[ErrorFingerprint] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ApplicationLogs_CreatedAt_Id_ErrorFingerprint",
                table: "ApplicationLogs");

            migrationBuilder.DropIndex(
                name: "IX_ApplicationLogs_ErrorFingerprint_LoggedAt",
                table: "ApplicationLogs");

            migrationBuilder.DropColumn(
                name: "ErrorFingerprint",
                table: "ApplicationLogs");
        }
    }
}
