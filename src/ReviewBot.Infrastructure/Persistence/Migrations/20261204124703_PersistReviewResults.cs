using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReviewBot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PersistReviewResults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "InputTokens",
                table: "review_runs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "LatencyMs",
                table: "review_runs",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OutputTokens",
                table: "review_runs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ResultRunAtUtc",
                table: "review_runs",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UsageMeasurementNote",
                table: "review_runs",
                type: "longtext",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WarningsJson",
                table: "review_runs",
                type: "longtext",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "review_findings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    ReviewRunId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Category = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    Severity = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    CweId = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true),
                    FilePath = table.Column<string>(type: "varchar(1024)", maxLength: 1024, nullable: false),
                    StartLine = table.Column<int>(type: "int", nullable: false),
                    EndLine = table.Column<int>(type: "int", nullable: false),
                    Title = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: false),
                    Explanation = table.Column<string>(type: "longtext", nullable: false),
                    Recommendation = table.Column<string>(type: "longtext", nullable: false),
                    Confidence = table.Column<double>(type: "double", nullable: false),
                    Evidence = table.Column<string>(type: "longtext", nullable: false),
                    FeedbackLabel = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true),
                    FeedbackReason = table.Column<string>(type: "longtext", nullable: true),
                    FeedbackUpdatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_review_findings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_review_findings_review_runs_ReviewRunId",
                        column: x => x.ReviewRunId,
                        principalTable: "review_runs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_review_findings_ReviewRunId",
                table: "review_findings",
                column: "ReviewRunId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "review_findings");

            migrationBuilder.DropColumn(
                name: "InputTokens",
                table: "review_runs");

            migrationBuilder.DropColumn(
                name: "LatencyMs",
                table: "review_runs");

            migrationBuilder.DropColumn(
                name: "OutputTokens",
                table: "review_runs");

            migrationBuilder.DropColumn(
                name: "ResultRunAtUtc",
                table: "review_runs");

            migrationBuilder.DropColumn(
                name: "UsageMeasurementNote",
                table: "review_runs");

            migrationBuilder.DropColumn(
                name: "WarningsJson",
                table: "review_runs");
        }
    }
}
