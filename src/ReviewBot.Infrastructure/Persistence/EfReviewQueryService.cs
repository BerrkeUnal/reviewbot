using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ReviewBot.Application.Dashboard;
using ReviewBot.Contracts;
using ReviewBot.Domain.Reviews;

namespace ReviewBot.Infrastructure.Persistence;

// Satırları MySQL'den yükler, hesaplamayı DashboardCalculator'a bırakır.
// Açık/kapalı bulgu durumu PR geçmişine bağlı olduğundan dashboard
// sorguları tüm inceleme geçmişini okur; bitirme projesi ölçeği için
// yeterlidir, büyük veride özet tabloya taşınmalıdır.
public sealed class EfReviewQueryService(ReviewBotDbContext db) : IReviewQueryService
{
    public async Task<DashboardSummaryResponse> GetSummaryAsync(
        DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken)
    {
        var reviews = await LoadReviewsAsync(cancellationToken);
        var findings = await LoadFindingsAsync(cancellationToken);
        return DashboardCalculator.Summary(reviews, findings, fromUtc, toUtc);
    }

    public async Task<DashboardTrendsResponse> GetTrendsAsync(
        DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken)
    {
        var reviews = await LoadReviewsAsync(cancellationToken);
        var findings = await LoadFindingsAsync(cancellationToken);
        return DashboardCalculator.Trends(reviews, findings, fromUtc, toUtc);
    }

    public async Task<DashboardCategoriesResponse> GetCategoriesAsync(
        DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken)
    {
        var reviews = await LoadReviewsAsync(cancellationToken);
        var files = await LoadFilesAsync(cancellationToken);
        var findings = await LoadFindingsAsync(cancellationToken);
        return DashboardCalculator.Categories(reviews, files, findings, fromUtc, toUtc);
    }

    public async Task<RiskyFilesResponse> GetRiskyFilesAsync(
        int limit, CancellationToken cancellationToken)
    {
        var reviews = await LoadReviewsAsync(cancellationToken);
        var findings = await LoadFindingsAsync(cancellationToken);
        return DashboardCalculator.RiskyFiles(reviews, findings, limit);
    }

    public async Task<ReviewListResponse> GetReviewsAsync(
        ReviewListQuery query, CancellationToken cancellationToken)
    {
        var reviews = await LoadReviewsAsync(cancellationToken);
        var files = await LoadFilesAsync(cancellationToken);
        var findings = await LoadFindingsAsync(cancellationToken);
        return DashboardCalculator.ReviewList(reviews, files, findings, query);
    }

    public async Task<ReviewDetailResponse?> GetReviewAsync(
        Guid reviewId, CancellationToken cancellationToken)
    {
        var row = await (
                from reviewRun in db.ReviewRuns.AsNoTracking()
                join pr in db.PullRequests.AsNoTracking()
                    on reviewRun.PullRequestId equals pr.Id
                join repo in db.GitHubRepositories.AsNoTracking()
                    on pr.RepositoryId equals repo.Id
                where reviewRun.Id == reviewId
                select new { run = reviewRun, pullRequest = pr, repository = repo })
            .SingleOrDefaultAsync(cancellationToken);

        if (row is null)
            return null;

        var languages = await db.ReviewFiles
            .AsNoTracking()
            .Where(file => file.ReviewRunId == reviewId && !file.IsSkipped)
            .Select(file => file.Language)
            .Distinct()
            .OrderBy(language => language)
            .ToListAsync(cancellationToken);

        var run = row.run;
        var status = StatusText(run.Status);
        var repository = new RepositoryReference(
            row.repository.Owner, row.repository.Name, row.repository.DefaultBranch);

        ReviewResult? result = null;

        if (run.Status is ReviewStatus.Completed or ReviewStatus.Partial)
        {
            var findings = await db.ReviewFindings
                .AsNoTracking()
                .Where(finding => finding.ReviewRunId == reviewId)
                .OrderBy(finding => finding.FilePath)
                .ThenBy(finding => finding.StartLine)
                .ToListAsync(cancellationToken);

            var modelId = run.ModelId ?? "unknown";

            result = new ReviewResult(
                run.Id,
                status,
                run.Summary ?? string.Empty,
                findings.Select(finding => new Finding(
                    finding.Id,
                    finding.Category,
                    finding.Severity,
                    finding.CweId,
                    finding.FilePath,
                    finding.StartLine,
                    finding.EndLine,
                    finding.Title,
                    finding.Explanation,
                    finding.Recommendation,
                    finding.Confidence,
                    finding.Evidence)).ToList(),
                new ReviewUsage(
                    modelId,
                    run.InputTokens,
                    run.OutputTokens,
                    run.LatencyMs,
                    run.UsageMeasurementNote),
                ReadWarnings(run.WarningsJson),
                modelId,
                run.PromptVersion ?? "unknown",
                run.TaxonomyVersion ?? "unknown",
                DashboardCalculator.Utc(run.ResultRunAtUtc ?? run.CompletedAtUtc ?? run.CreatedAtUtc));
        }

        return new ReviewDetailResponse(
            run.Id,
            row.repository.InstallationId,
            repository,
            new PullRequestReference(
                row.pullRequest.Number,
                run.HeadSha,
                row.pullRequest.BaseSha,
                row.pullRequest.Author),
            DashboardCalculator.PullRequestUrl(repository, row.pullRequest.Number),
            status,
            languages,
            DashboardCalculator.Utc(run.CreatedAtUtc),
            run.CompletedAtUtc is { } completed ? DashboardCalculator.Utc(completed) : null,
            run.CheckRunUrl,
            result,
            run.Status == ReviewStatus.Failed ? run.ErrorCode?.ToLowerInvariant() : null,
            run.Status == ReviewStatus.Failed ? run.ErrorMessage : null);
    }

    private async Task<List<DashboardReviewRow>> LoadReviewsAsync(
        CancellationToken cancellationToken)
    {
        var rows = await (
                from run in db.ReviewRuns.AsNoTracking()
                join pullRequest in db.PullRequests.AsNoTracking()
                    on run.PullRequestId equals pullRequest.Id
                join repository in db.GitHubRepositories.AsNoTracking()
                    on pullRequest.RepositoryId equals repository.Id
                select new
                {
                    run.Id,
                    run.PullRequestId,
                    repository.Owner,
                    repository.Name,
                    repository.DefaultBranch,
                    pullRequest.Number,
                    run.HeadSha,
                    run.Status,
                    run.CreatedAtUtc,
                    run.CompletedAtUtc
                })
            .ToListAsync(cancellationToken);

        return rows
            .Select(row => new DashboardReviewRow(
                row.Id,
                row.PullRequestId,
                new RepositoryReference(row.Owner, row.Name, row.DefaultBranch),
                row.Number,
                row.HeadSha,
                StatusText(row.Status),
                row.CreatedAtUtc,
                row.CompletedAtUtc))
            .ToList();
    }

    private Task<List<DashboardFileRow>> LoadFilesAsync(
        CancellationToken cancellationToken) =>
        db.ReviewFiles
            .AsNoTracking()
            .Select(file => new DashboardFileRow(file.ReviewRunId, file.Language, file.IsSkipped))
            .ToListAsync(cancellationToken);

    private Task<List<DashboardFindingRow>> LoadFindingsAsync(
        CancellationToken cancellationToken) =>
        db.ReviewFindings
            .AsNoTracking()
            .Select(finding => new DashboardFindingRow(
                finding.Id,
                finding.ReviewRunId,
                finding.Category,
                finding.Severity,
                finding.FilePath,
                finding.FeedbackLabel,
                finding.CreatedAtUtc))
            .ToListAsync(cancellationToken);

    private static string StatusText(ReviewStatus status) =>
        status.ToString().ToLowerInvariant();

    private static IReadOnlyList<string> ReadWarnings(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return Array.Empty<string>();

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? new List<string>();
        }
        catch (JsonException)
        {
            return Array.Empty<string>();
        }
    }
}

public sealed class EfFindingFeedbackStore(ReviewBotDbContext db) : IFindingFeedbackStore
{
    public async Task<(FeedbackOutcome Outcome, FindingFeedbackResponse? Response)> SaveAsync(
        Guid findingId,
        string label,
        string? reason,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        if (!FeedbackRules.IsValid(label, reason))
            throw new ArgumentException("Geçersiz feedback.", nameof(label));

        if (nowUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("nowUtc UTC olmalı.", nameof(nowUtc));

        var finding = await db.ReviewFindings
            .SingleOrDefaultAsync(item => item.Id == findingId, cancellationToken);

        if (finding is null)
            return (FeedbackOutcome.FindingNotFound, null);

        // Aynı label+reason tekrar gelirse kayıt ve updatedAt değişmez.
        if (finding.FeedbackLabel == label &&
            finding.FeedbackReason == reason &&
            finding.FeedbackUpdatedAtUtc is { } existingAt)
        {
            return (FeedbackOutcome.Unchanged, new FindingFeedbackResponse(
                finding.Id, label, reason, DashboardCalculator.Utc(existingAt)));
        }

        finding.FeedbackLabel = label;
        finding.FeedbackReason = reason;
        finding.FeedbackUpdatedAtUtc = nowUtc;

        await db.SaveChangesAsync(cancellationToken);

        return (FeedbackOutcome.Saved, new FindingFeedbackResponse(
            finding.Id, label, reason, DashboardCalculator.Utc(nowUtc)));
    }
}
