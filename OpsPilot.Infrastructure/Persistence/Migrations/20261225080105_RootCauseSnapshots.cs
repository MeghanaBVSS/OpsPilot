using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OpsPilot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RootCauseSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AnalysisKey",
                table: "RootCauseAnalyses",
                type: "varchar(64)",
                unicode: false,
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EvidenceCutoff",
                table: "RootCauseAnalyses",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_RootCauseAnalyses_IncidentId_AnalysisKey",
                table: "RootCauseAnalyses",
                columns: new[] { "IncidentId", "AnalysisKey" },
                unique: true,
                filter: "[AnalysisKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RootCauseAnalyses_IncidentId_EvidenceCutoff",
                table: "RootCauseAnalyses",
                columns: new[] { "IncidentId", "EvidenceCutoff" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RootCauseAnalyses_IncidentId_AnalysisKey",
                table: "RootCauseAnalyses");

            migrationBuilder.DropIndex(
                name: "IX_RootCauseAnalyses_IncidentId_EvidenceCutoff",
                table: "RootCauseAnalyses");

            migrationBuilder.DropColumn(
                name: "AnalysisKey",
                table: "RootCauseAnalyses");

            migrationBuilder.DropColumn(
                name: "EvidenceCutoff",
                table: "RootCauseAnalyses");
        }
    }
}
