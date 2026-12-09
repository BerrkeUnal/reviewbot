using Microsoft.EntityFrameworkCore;
using ReviewBot.Application.Persistence;
using ReviewBot.Contracts;

namespace ReviewBot.Infrastructure.Persistence;

public sealed class EfReviewRunContextStore(
    IDbContextFactory<ReviewBotDbContext> dbContextFactory)
    : IReviewRunContextStore
{
    public async Task<ReviewRunContext?> GetAsync(
        Guid reviewRunId,
        CancellationToken cancellationToken)
    {
        if (reviewRunId == Guid.Empty)
            throw new ArgumentException("Review run ID gerekli.", nameof(reviewRunId));

        await using var db =
            await dbContextFactory.CreateDbContextAsync(cancellationToken);

        var row = await (
                from run in db.ReviewRuns.AsNoTracking()
                join pullRequest in db.PullRequests.AsNoTracking()
                    on run.PullRequestId equals pullRequest.Id
                join repository in db.GitHubRepositories.AsNoTracking()
                    on pullRequest.RepositoryId equals repository.Id
                where run.Id == reviewRunId
                select new
                {
                    run.Id,
                    run.HeadSha,
                    run.CheckRunId,
                    run.CheckRunUrl,
                    repository.InstallationId,
                    repository.Owner,
                    repository.Name,
                    repository.DefaultBranch,
                    pullRequest.Number,
                    pullRequest.BaseSha,
                    pullRequest.Author,
                    CurrentHeadSha = pullRequest.HeadSha
                })
            .SingleOrDefaultAsync(cancellationToken);

        if (row is null)
            return null;

        return new ReviewRunContext(
            row.Id,
            row.InstallationId,
            new RepositoryReference(row.Owner, row.Name, row.DefaultBranch),
            new PullRequestReference(row.Number, row.HeadSha, row.BaseSha, row.Author),
            row.CurrentHeadSha,
            row.CheckRunId,
            row.CheckRunUrl);
    }
}
