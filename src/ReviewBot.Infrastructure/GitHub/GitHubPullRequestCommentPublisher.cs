using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ReviewBot.Application.GitHub;

namespace ReviewBot.Infrastructure.GitHub;

public sealed class GitHubPullRequestCommentPublisher(
    IHttpClientFactory httpClientFactory,
    IGitHubInstallationTokenProvider tokenProvider)
    : IGitHubPullRequestCommentPublisher
{
    private const int PageSize = 100;
    private const int MaxPages = 20;
    private const int MaxBodyLength = 65_000;

    public async Task UpsertAsync(
        long installationId,
        string owner,
        string repository,
        int pullNumber,
        string marker,
        string body,
        CancellationToken cancellationToken)
    {
        if (installationId <= 0)
            throw new ArgumentOutOfRangeException(nameof(installationId));

        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);

        if (pullNumber <= 0)
            throw new ArgumentOutOfRangeException(nameof(pullNumber));

        ArgumentException.ThrowIfNullOrWhiteSpace(marker);
        ArgumentException.ThrowIfNullOrWhiteSpace(body);

        if (!body.Contains(marker, StringComparison.Ordinal))
            throw new ArgumentException("Yorum gövdesi marker içermeli.", nameof(body));

        if (body.Length > MaxBodyLength)
            body = body[..MaxBodyLength];

        var token = await tokenProvider.GetTokenAsync(
            installationId, cancellationToken);

        using var client = httpClientFactory.CreateClient("GitHubApi");

        var existingId = await FindExistingAsync(
            client, token, owner, repository, pullNumber, marker,
            cancellationToken);

        var repositoryPath =
            $"repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repository)}";

        using var request = existingId is { } commentId
            ? new HttpRequestMessage(
                HttpMethod.Patch,
                $"{repositoryPath}/issues/comments/{commentId}")
            : new HttpRequestMessage(
                HttpMethod.Post,
                $"{repositoryPath}/issues/{pullNumber}/comments");

        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new { body });

        using var response = await client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        response.EnsureSuccessStatusCode();
    }

    private static async Task<long?> FindExistingAsync(
        HttpClient client,
        string token,
        string owner,
        string repository,
        int pullNumber,
        string marker,
        CancellationToken cancellationToken)
    {
        for (var page = 1; page <= MaxPages; page++)
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"repos/{Uri.EscapeDataString(owner)}/" +
                $"{Uri.EscapeDataString(repository)}/" +
                $"issues/{pullNumber}/comments?per_page={PageSize}&page={page}");

            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", token);

            using var response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            response.EnsureSuccessStatusCode();

            await using var stream =
                await response.Content.ReadAsStreamAsync(cancellationToken);

            using var document = await JsonDocument.ParseAsync(
                stream, cancellationToken: cancellationToken);

            var comments = document.RootElement;

            if (comments.ValueKind != JsonValueKind.Array)
                throw new JsonException("PR yorumları dizi olarak dönmedi.");

            foreach (var comment in comments.EnumerateArray())
            {
                // Marker'ı alıntılayan bir insan yorumunu güncellemeye
                // çalışmamak için yalnızca bot yorumlarına bakıyoruz.
                var isBot =
                    comment.TryGetProperty("user", out var user) &&
                    user.ValueKind == JsonValueKind.Object &&
                    user.TryGetProperty("type", out var type) &&
                    type.GetString() == "Bot";

                if (isBot &&
                    comment.TryGetProperty("body", out var text) &&
                    text.ValueKind == JsonValueKind.String &&
                    text.GetString()!.Contains(marker, StringComparison.Ordinal))
                {
                    return comment.GetProperty("id").GetInt64();
                }
            }

            if (comments.GetArrayLength() < PageSize)
                return null;
        }

        // Çok uzun yorum geçmişinde yeni yorum açmak, kopya riskine
        // rağmen sonucu hiç göstermemekten iyidir.
        return null;
    }
}
