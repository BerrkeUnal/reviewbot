using Microsoft.EntityFrameworkCore;
using ReviewBot.Application.GitHub;
using ReviewBot.Application.Persistence;
using ReviewBot.Domain.GitHub;
using ReviewBot.Domain.Reviews;

namespace ReviewBot.Infrastructure.Persistence;

public sealed class EfPullRequestIngestionStore(
    ReviewBotDbContext dbContext,
    IWebhookDeliveryStore deliveryStore) : IPullRequestIngestionStore
{
    public async Task<PullRequestIngestionResult> IngestAsync(
        WebhookDelivery delivery,
        GitHubPullRequestEvent pullRequestEvent,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        ArgumentNullException.ThrowIfNull(pullRequestEvent);

        await using var transaction =
            await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var registration = await deliveryStore.TryRegisterAsync(
            delivery, cancellationToken);

        if (registration != WebhookRegistrationResult.Added)
        {
            await transaction.RollbackAsync(cancellationToken);

            return registration == WebhookRegistrationResult.Duplicate
                ? PullRequestIngestionResult.DuplicateDelivery
                : PullRequestIngestionResult.PayloadMismatch;
        }

        var repository = await dbContext.GitHubRepositories
            .SingleOrDefaultAsync(
                x => x.GitHubRepositoryId ==
                     pullRequestEvent.GitHubRepositoryId,
                cancellationToken);

        var pullRequest = repository is null
            ? null
            : await dbContext.PullRequests.SingleOrDefaultAsync(
                x => x.RepositoryId == repository.Id &&
                     x.Number == pullRequestEvent.Number,
                cancellationToken);

        var now = DateTime.UtcNow;

        if (pullRequest is not null &&
            pullRequestEvent.UpdatedAtUtc < pullRequest.UpdatedAtUtc)
        {
            delivery.ProcessedAtUtc = now;
            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return PullRequestIngestionResult.StaleEvent;
        }

        var installation = await dbContext.GitHubInstallations
            .SingleOrDefaultAsync(
                x => x.Id == pullRequestEvent.InstallationId,
                cancellationToken);

        if (installation is null)
        {
            installation = new GitHubInstallation
            {
                Id = pullRequestEvent.InstallationId,
                AccountLogin = pullRequestEvent.AccountLogin,
                IsActive = true,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            dbContext.GitHubInstallations.Add(installation);
        }
        else
        {
            installation.AccountLogin = pullRequestEvent.AccountLogin;
            installation.IsActive = true;
            installation.UpdatedAtUtc = now;
        }

        if (repository is null)
        {
            repository = new GitHubRepository
            {
                Id = Guid.NewGuid(),
                GitHubRepositoryId =
                    pullRequestEvent.GitHubRepositoryId,
                InstallationId = installation.Id,
                Owner = pullRequestEvent.Owner,
                Name = pullRequestEvent.RepositoryName,
                DefaultBranch = pullRequestEvent.DefaultBranch,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            dbContext.GitHubRepositories.Add(repository);
        }
        else
        {
            repository.InstallationId = installation.Id;
            repository.Owner = pullRequestEvent.Owner;
            repository.Name = pullRequestEvent.RepositoryName;
            repository.DefaultBranch = pullRequestEvent.DefaultBranch;
            repository.UpdatedAtUtc = now;
        }

        if (pullRequest is null)
        {
            pullRequest = new PullRequest
            {
                Id = Guid.NewGuid(),
                RepositoryId = repository.Id,
                Number = pullRequestEvent.Number,
                HeadSha = pullRequestEvent.HeadSha,
                BaseSha = pullRequestEvent.BaseSha,
                Author = pullRequestEvent.Author,
                State = pullRequestEvent.State,
                UpdatedAtUtc = pullRequestEvent.UpdatedAtUtc
            };

            dbContext.PullRequests.Add(pullRequest);
        }
        else
        {
            pullRequest.HeadSha = pullRequestEvent.HeadSha;
            pullRequest.BaseSha = pullRequestEvent.BaseSha;
            pullRequest.Author = pullRequestEvent.Author;
            pullRequest.State = pullRequestEvent.State;
            pullRequest.UpdatedAtUtc = pullRequestEvent.UpdatedAtUtc;
        }

        var alreadyScheduled = await dbContext.ReviewRuns.AnyAsync(
            x => x.PullRequestId == pullRequest.Id &&
                 x.HeadSha == pullRequestEvent.HeadSha,
            cancellationToken);

        if (!alreadyScheduled)
        {
            dbContext.ReviewRuns.Add(new ReviewRun
            {
                Id = Guid.NewGuid(),
                PullRequestId = pullRequest.Id,
                HeadSha = pullRequestEvent.HeadSha,
                Status = ReviewStatus.Queued,
                Stage = ReviewStage.None,
                CreatedAtUtc = now
            });
        }

        delivery.ProcessedAtUtc = now;

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return alreadyScheduled
            ? PullRequestIngestionResult.AlreadyScheduled
            : PullRequestIngestionResult.Queued;
    }
}