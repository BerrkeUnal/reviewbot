namespace ReviewBot.Application.GitHub;

public interface IGitHubPullRequestCommentPublisher
{
    // Gövdesinde marker bulunan yorumu günceller; yoksa yeni yorum açar.
    // Böylece her PR'da tek bir ReviewBot özet yorumu kalır.
    Task UpsertAsync(
        long installationId,
        string owner,
        string repository,
        int pullNumber,
        string marker,
        string body,
        CancellationToken cancellationToken);
}
