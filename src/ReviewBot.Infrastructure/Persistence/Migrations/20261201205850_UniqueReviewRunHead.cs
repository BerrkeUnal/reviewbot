using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReviewBot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UniqueReviewRunHead : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_review_runs_pull_requests_PullRequestId",
                table: "review_runs");

            migrationBuilder.DropIndex(
                name: "IX_review_runs_PullRequestId_HeadSha",
                table: "review_runs");

            migrationBuilder.CreateIndex(
                name: "IX_review_runs_PullRequestId_HeadSha",
                table: "review_runs",
                columns: new[] { "PullRequestId", "HeadSha" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_review_runs_pull_requests_PullRequestId",
                table: "review_runs",
                column: "PullRequestId",
                principalTable: "pull_requests",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_review_runs_pull_requests_PullRequestId",
                table: "review_runs");

            migrationBuilder.DropIndex(
                name: "IX_review_runs_PullRequestId_HeadSha",
                table: "review_runs");

            migrationBuilder.CreateIndex(
                name: "IX_review_runs_PullRequestId_HeadSha",
                table: "review_runs",
                columns: new[] { "PullRequestId", "HeadSha" });

            migrationBuilder.AddForeignKey(
                name: "FK_review_runs_pull_requests_PullRequestId",
                table: "review_runs",
                column: "PullRequestId",
                principalTable: "pull_requests",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
