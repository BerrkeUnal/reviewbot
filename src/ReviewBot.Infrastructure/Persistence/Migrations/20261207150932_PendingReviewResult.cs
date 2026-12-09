using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReviewBot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PendingReviewResult : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "pending_review_results",
                columns: table => new
                {
                    ReviewRunId = table.Column<Guid>(type: "char(36)", nullable: false),
                    ResultJson = table.Column<string>(type: "longtext", nullable: false),
                    ResultSha256 = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pending_review_results", x => x.ReviewRunId);
                    table.ForeignKey(
                        name: "FK_pending_review_results_review_runs_ReviewRunId",
                        column: x => x.ReviewRunId,
                        principalTable: "review_runs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "pending_review_results");
        }
    }
}
