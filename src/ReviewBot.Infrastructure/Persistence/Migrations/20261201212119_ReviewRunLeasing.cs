using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReviewBot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReviewRunLeasing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "LastHeartbeatAtUtc",
                table: "review_runs",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LeaseExpiresAtUtc",
                table: "review_runs",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LeaseToken",
                table: "review_runs",
                type: "char(36)",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_review_runs_expired_lease",
                table: "review_runs",
                columns: new[] { "Status", "LeaseExpiresAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_review_runs_queue",
                table: "review_runs",
                columns: new[] { "Status", "NextAttemptAtUtc", "CreatedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_review_runs_expired_lease",
                table: "review_runs");

            migrationBuilder.DropIndex(
                name: "IX_review_runs_queue",
                table: "review_runs");

            migrationBuilder.DropColumn(
                name: "LastHeartbeatAtUtc",
                table: "review_runs");

            migrationBuilder.DropColumn(
                name: "LeaseExpiresAtUtc",
                table: "review_runs");

            migrationBuilder.DropColumn(
                name: "LeaseToken",
                table: "review_runs");
        }
    }
}
