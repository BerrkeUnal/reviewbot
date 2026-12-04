using Microsoft.EntityFrameworkCore;
using ReviewBot.Application.GitHub;
using ReviewBot.Application.Persistence;
using ReviewBot.Application.Reviews;
using ReviewBot.Contracts;
using ReviewBot.Domain.GitHub;
using ReviewBot.Domain.Reviews;

namespace ReviewBot.Infrastructure.Persistence;

public sealed class EfReviewPreparationCoordinator(
    IDbContextFactory<ReviewBotDbContext> dbContextFactory,
    IGitHubPullRequestReader pullRequestReader,
    IReviewFileStore fileStore,
    TimeProvider timeProvider) : IReviewPreparationCoordinator
{
    public async Task<PreparedReview?> PrepareAsync(
        LeasedReviewRun leasedRun,
        AnalysisSettings settings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(leasedRun);
        ArgumentNullException.ThrowIfNull(settings);

        await using var db =
            await dbContextFactory.CreateDbContextAsync(cancellationToken);

        var run = await db.Set<ReviewRun>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.Id == leasedRun.ReviewRunId,
                cancellationToken);

        if (run is null ||
            run.PullRequestId != leasedRun.PullRequestId ||
            !string.Equals(
                run.HeadSha,
                leasedRun.HeadSha,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Kuyruktaki inceleme kaydı veritabanıyla uyuşmuyor.");
        }

        var pullRequest = await db.Set<PullRequest>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.Id == run.PullRequestId,
                cancellationToken);

        if (pullRequest is null)
        {
            throw new InvalidOperationException(
                "İncelemeye ait pull request kaydı bulunamadı.");
        }

        // Daha yeni bir webhook PR kaydını güncellemiş olabilir.
        if (!string.Equals(
            pullRequest.HeadSha,
            leasedRun.HeadSha,
            StringComparison.OrdinalIgnoreCase))
        {
            throw new GitHubPullRequestReadException("PR_HEAD_CHANGED");
        }

        var repository = await db.Set<GitHubRepository>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.Id == pullRequest.RepositoryId,
                cancellationToken);

        if (repository is null)
        {
            throw new InvalidOperationException(
                "Pull request'e ait repository kaydı bulunamadı.");
        }

        var snapshot = await pullRequestReader.ReadAsync(
            repository.InstallationId,
            repository.Owner,
            repository.Name,
            pullRequest.Number,
            leasedRun.HeadSha,
            cancellationToken);

        var prepared = ReviewPreparation.Create(
            leasedRun.ReviewRunId,
            repository.InstallationId,
            new RepositoryReference(
                repository.Owner,
                repository.Name,
                repository.DefaultBranch),
            new PullRequestReference(
                pullRequest.Number,
                leasedRun.HeadSha,
                pullRequest.BaseSha,
                pullRequest.Author),
            snapshot,
            settings);

        var saved = await fileStore.TrySaveAsync(
            leasedRun.ReviewRunId,
            leasedRun.LeaseToken,
            prepared.FileRecords,
            timeProvider.GetUtcNow().UtcDateTime,
            cancellationToken);

        return saved ? prepared : null;
    }
}