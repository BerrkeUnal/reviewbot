using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ReviewBot.Application.Persistence;
using ReviewBot.Contracts;
using ReviewBot.Domain.Reviews;

namespace ReviewBot.Infrastructure.Persistence;

public sealed class EfReviewResultStore(
    IDbContextFactory<ReviewBotDbContext> dbContextFactory)
    : IReviewResultStore
{
    public async Task<bool> TryCompleteAsync(
        ReviewResult result,
        Guid leaseToken,
        DateTime completedAtUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (completedAtUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException(
                "completedAtUtc UTC olmalı.",
                nameof(completedAtUtc));

        var finalStatus = ValidateResult(result);

        await using var dbContext =
            await dbContextFactory.CreateDbContextAsync(cancellationToken);

        await using var transaction =
            await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken);

        var matches = await dbContext.ReviewRuns
            .FromSqlInterpolated(
                $"SELECT * FROM review_runs WHERE Id = {result.ReviewId} FOR UPDATE")
            .ToListAsync(cancellationToken);

        var run = matches.SingleOrDefault();

        if (run is null ||
            run.Status != ReviewStatus.Running ||
            run.LeaseToken != leaseToken ||
            run.LeaseExpiresAtUtc is null ||
            run.LeaseExpiresAtUtc <= completedAtUtc)
        {
            return false;
        }

        if (run.Stage != ReviewStage.Publishing ||
    run.CheckRunId is null)
        {
            return false;
        }

        var pending = await dbContext.PendingReviewResults
            .SingleOrDefaultAsync(
                x => x.ReviewRunId == run.Id,
                cancellationToken);

        if (pending is null)
        {
            throw new InvalidOperationException(
                "Tamamlanacak geçici inceleme sonucu bulunamadı.");
        }

        var expectedJson = PendingReviewResultCodec.Serialize(result);

        if (pending.ResultSha256 !=
                PendingReviewResultCodec.Hash(pending.ResultJson) ||
            !string.Equals(
                pending.ResultJson,
                expectedJson,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Tamamlanacak sonuç geçici kayıttan farklı.");
        }

        if (!ReviewStatusRules.CanTransition(run.Status, finalStatus))
            throw new InvalidOperationException("Geçersiz inceleme durumu.");

        foreach (var finding in result.Findings)
        {
            dbContext.ReviewFindings.Add(new ReviewFinding
            {
                Id = finding.FindingId,
                ReviewRunId = run.Id,
                Category = finding.Category,
                Severity = finding.Severity,
                CweId = finding.CweId,
                FilePath = finding.FilePath,
                StartLine = finding.StartLine,
                EndLine = finding.EndLine,
                Title = finding.Title,
                Explanation = finding.Explanation,
                Recommendation = finding.Recommendation,
                Confidence = finding.Confidence,
                Evidence = finding.Evidence,
                CreatedAtUtc = result.RunAt.UtcDateTime
            });
        }

        run.Status = finalStatus;
        run.Stage = ReviewStage.Publishing;
        run.Summary = result.Summary;
        run.ModelId = result.ModelId;
        run.PromptVersion = result.PromptVersion;
        run.TaxonomyVersion = result.TaxonomyVersion;
        run.InputTokens = result.Usage.InputTokens;
        run.OutputTokens = result.Usage.OutputTokens;
        run.LatencyMs = result.Usage.LatencyMs;
        run.UsageMeasurementNote = result.Usage.MeasurementNote;
        run.WarningsJson = JsonSerializer.Serialize(result.Warnings);
        run.ResultRunAtUtc = result.RunAt.UtcDateTime;

        run.ErrorCode = null;
        run.ErrorMessage = null;
        run.Retryable = false;
        run.NextAttemptAtUtc = null;
        run.CompletedAtUtc = completedAtUtc;
        run.LeaseToken = null;
        run.LeaseExpiresAtUtc = null;

        dbContext.PendingReviewResults.Remove(pending);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return true;
    }

    internal static ReviewStatus ValidateResult(ReviewResult result)
    {
        if (result.ReviewId == Guid.Empty ||
            result.Findings is null ||
            result.Warnings is null ||
            result.Usage is null ||
            string.IsNullOrWhiteSpace(result.Summary) ||
            string.IsNullOrWhiteSpace(result.ModelId) ||
            result.ModelId.Length > 255 ||
            string.IsNullOrWhiteSpace(result.PromptVersion) ||
            result.PromptVersion.Length > 100 ||
            string.IsNullOrWhiteSpace(result.TaxonomyVersion) ||
            result.TaxonomyVersion.Length > 100 ||
            !string.Equals(
                result.ModelId,
                result.Usage.Model,
                StringComparison.Ordinal) ||
            result.Usage.InputTokens is < 0 ||
            result.Usage.OutputTokens is < 0 ||
            result.Usage.LatencyMs is < 0 ||
            result.RunAt.UtcDateTime.Year < 1000)
        {
            throw new ArgumentException("ReviewResult geçersiz.", nameof(result));
        }

        var status = result.Status.ToLowerInvariant() switch
        {
            "completed" => ReviewStatus.Completed,
            "partial" => ReviewStatus.Partial,
            _ => throw new ArgumentException(
                "Sonuç durumu completed veya partial olmalı.",
                nameof(result))
        };

        var ids = new HashSet<Guid>();

        foreach (var finding in result.Findings)
        {
            if (finding is null ||
                finding.FindingId == Guid.Empty ||
                !ids.Add(finding.FindingId) ||
                string.IsNullOrWhiteSpace(finding.Category) ||
                finding.Category.Length > 100 ||
                string.IsNullOrWhiteSpace(finding.Severity) ||
                finding.Severity.Length > 16 ||
                finding.CweId is { Length: > 32 } ||
                string.IsNullOrWhiteSpace(finding.FilePath) ||
                finding.FilePath.Length > 1024 ||
                finding.StartLine < 1 ||
                finding.EndLine < finding.StartLine ||
                string.IsNullOrWhiteSpace(finding.Title) ||
                finding.Title.Length > 512 ||
                !double.IsFinite(finding.Confidence) ||
                finding.Confidence is < 0 or > 1)
            {
                throw new ArgumentException(
                    "ReviewResult içinde geçersiz bulgu var.",
                    nameof(result));
            }
        }

        return status;
    }
}