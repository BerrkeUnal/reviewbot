using System.Net.Http.Headers;
using System.Text.Json;
using ReviewBot.Application.GitHub;

namespace ReviewBot.Infrastructure.GitHub;

public sealed class GitHubPullRequestReader(
    IHttpClientFactory httpClientFactory,
    IGitHubInstallationTokenProvider tokenProvider)
    : IGitHubPullRequestReader
{
    private const int PageSize = 100;
    private const int MaxPages = 30;

    public async Task<GitHubPullRequestSnapshot> ReadAsync(
        long installationId,
        string owner,
        string repository,
        int pullNumber,
        string expectedHeadSha,
        CancellationToken cancellationToken)
    {
        if (installationId <= 0)
            throw new ArgumentOutOfRangeException(nameof(installationId));

        if (string.IsNullOrWhiteSpace(owner))
            throw new ArgumentException("Owner gerekli.", nameof(owner));

        if (string.IsNullOrWhiteSpace(repository))
            throw new ArgumentException("Repository gerekli.", nameof(repository));

        if (pullNumber <= 0)
            throw new ArgumentOutOfRangeException(nameof(pullNumber));

        if (string.IsNullOrWhiteSpace(expectedHeadSha))
            throw new ArgumentException("Head SHA gerekli.", nameof(expectedHeadSha));

        var path =
            $"repos/{Uri.EscapeDataString(owner)}/" +
            $"{Uri.EscapeDataString(repository)}/pulls/{pullNumber}";

        var token = await tokenProvider.GetTokenAsync(
            installationId, cancellationToken);

        using var client = httpClientFactory.CreateClient("GitHubApi");

        var before = await ReadMetadataAsync(
            client, path, token, cancellationToken);

        EnsureReviewable(before, expectedHeadSha);

        var files = new List<GitHubChangedFile>();

        for (var page = 1; page <= MaxPages; page++)
        {
            using var document = await GetJsonAsync(
                client,
                $"{path}/files?per_page={PageSize}&page={page}",
                token,
                cancellationToken);

            if (document.RootElement.ValueKind != JsonValueKind.Array)
                throw new JsonException("PR dosyaları dizi olmalı.");

            var items = document.RootElement;

            foreach (var item in items.EnumerateArray())
            {
                var filePath = item.GetProperty("filename").GetString();

                if (string.IsNullOrWhiteSpace(filePath))
                    throw new JsonException("GitHub boş dosya yolu döndürdü.");

                var status = item.GetProperty("status").GetString()
                    ?? throw new JsonException("Dosya durumu eksik.");

                var patch =
                    item.TryGetProperty("patch", out var patchValue) &&
                    patchValue.ValueKind == JsonValueKind.String
                        ? patchValue.GetString()
                        : null;

                var previousPath =
                    item.TryGetProperty(
                        "previous_filename", out var previousValue) &&
                    previousValue.ValueKind == JsonValueKind.String
                        ? previousValue.GetString()
                        : null;

                files.Add(new GitHubChangedFile(
                    filePath,
                    status,
                    previousPath,
                    patch,
                    item.GetProperty("additions").GetInt32(),
                    item.GetProperty("deletions").GetInt32()));
            }

            if (items.GetArrayLength() < PageSize)
                break;
        }

        var after = await ReadMetadataAsync(
            client, path, token, cancellationToken);

        EnsureReviewable(after, expectedHeadSha);

        return new GitHubPullRequestSnapshot(
            after.HeadSha,
            files,
            files.Count == PageSize * MaxPages);
    }

    private static async Task<PullMetadata> ReadMetadataAsync(
        HttpClient client,
        string path,
        string token,
        CancellationToken cancellationToken)
    {
        using var document = await GetJsonAsync(
            client, path, token, cancellationToken);

        var root = document.RootElement;

        return new PullMetadata(
            root.GetProperty("head")
                .GetProperty("sha")
                .GetString()
                ?? throw new JsonException("PR head SHA eksik."),
            root.GetProperty("state")
                .GetString()
                ?? throw new JsonException("PR state eksik."),
            root.TryGetProperty("draft", out var draft) &&
            draft.ValueKind == JsonValueKind.True);
    }

    private static void EnsureReviewable(
        PullMetadata metadata,
        string expectedHeadSha)
    {
        if (!string.Equals(
            metadata.HeadSha,
            expectedHeadSha,
            StringComparison.OrdinalIgnoreCase))
        {
            throw new GitHubPullRequestReadException("PR_HEAD_CHANGED");
        }

        if (!string.Equals(
            metadata.State, "open",
            StringComparison.OrdinalIgnoreCase))
        {
            throw new GitHubPullRequestReadException("PR_NOT_OPEN");
        }

        if (metadata.IsDraft)
            throw new GitHubPullRequestReadException("PR_DRAFT");
    }

    private static async Task<JsonDocument> GetJsonAsync(
        HttpClient client,
        string path,
        string token,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get, path);

        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        response.EnsureSuccessStatusCode();

        await using var stream =
            await response.Content.ReadAsStreamAsync(
                cancellationToken);

        return await JsonDocument.ParseAsync(
            stream,
            cancellationToken: cancellationToken);
    }

    private sealed record PullMetadata(
        string HeadSha,
        string State,
        bool IsDraft);
}