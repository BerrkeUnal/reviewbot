using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ReviewBot.Application.GitHub;
using ReviewBot.Contracts;

namespace ReviewBot.Infrastructure.GitHub;

public sealed class GitHubCheckRunPublisher(
    IHttpClientFactory httpClientFactory,
    IGitHubInstallationTokenProvider tokenProvider,
    TimeProvider timeProvider) : IGitHubCheckRunPublisher
{
    private const int AnnotationBatchSize = 50;

    public async Task<GitHubCheckRunReference> StartAsync(
        long installationId,
        string owner,
        string repository,
        string headSha,
        Guid reviewRunId,
        CancellationToken cancellationToken)
    {
        ValidateRepository(installationId, owner, repository);

        if (string.IsNullOrWhiteSpace(headSha))
            throw new ArgumentException("Head SHA gerekli.", nameof(headSha));

        if (reviewRunId == Guid.Empty)
            throw new ArgumentException("Review run ID gerekli.", nameof(reviewRunId));

        var token = await tokenProvider.GetTokenAsync(
            installationId, cancellationToken);

        using var client = httpClientFactory.CreateClient("GitHubApi");
        var existing = await FindExistingAsync(
            client,
            token,
            owner,
            repository,
            headSha,
            reviewRunId,
            cancellationToken);

        if (existing is not null)
            return existing;
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            CheckRunsPath(owner, repository));

        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        request.Content = JsonContent.Create(new
        {
            name = "ReviewBot",
            head_sha = headSha,
            status = "in_progress",
            external_id = reviewRunId.ToString("D"),
            started_at = timeProvider.GetUtcNow(),
            output = new
            {
                title = "ReviewBot kod incelemesi",
                summary = "Pull request inceleniyor."
            }
        });

        using var response = await client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(
            cancellationToken);

        using var document = await JsonDocument.ParseAsync(
            stream,
            cancellationToken: cancellationToken);

        var root = document.RootElement;
        var id = root.GetProperty("id").GetInt64();
        var url = root.GetProperty("html_url").GetString();

        if (id <= 0 || string.IsNullOrWhiteSpace(url))
            throw new JsonException("GitHub geçerli Check Run bilgisi döndürmedi.");

        return new GitHubCheckRunReference(id, url);
    }

    public async Task CompleteAsync(
        long installationId,
        string owner,
        string repository,
        long checkRunId,
        ReviewResult result,
        GitHubCheckConclusion conclusion,
        CancellationToken cancellationToken)
    {
        ValidateRepository(installationId, owner, repository);
        ArgumentNullException.ThrowIfNull(result);

        if (checkRunId <= 0)
            throw new ArgumentOutOfRangeException(nameof(checkRunId));

        var annotations = result.Findings
            .Select(CreateAnnotation)
            .ToArray();

        var title = $"ReviewBot: {annotations.Length} bulgu";
        var summary = Limit(
            string.IsNullOrWhiteSpace(result.Summary)
                ? "İnceleme tamamlandı."
                : result.Summary,
            60_000);

        var token = await tokenProvider.GetTokenAsync(
            installationId, cancellationToken);

        using var client = httpClientFactory.CreateClient("GitHubApi");

        var batchCount = Math.Max(
            1,
            (annotations.Length + AnnotationBatchSize - 1) /
                AnnotationBatchSize);

        for (var batch = 0; batch < batchCount; batch++)
        {
            var isLast = batch == batchCount - 1;

            var currentAnnotations = annotations
                .Skip(batch * AnnotationBatchSize)
                .Take(AnnotationBatchSize)
                .ToArray();

            var body = new Dictionary<string, object?>
            {
                ["output"] = new
                {
                    title,
                    summary,
                    annotations = currentAnnotations
                }
            };

            if (isLast)
            {
                body["status"] = "completed";
                body["conclusion"] = conclusion switch
                {
                    GitHubCheckConclusion.Success => "success",
                    GitHubCheckConclusion.Neutral => "neutral",
                    GitHubCheckConclusion.Failure => "failure",
                    _ => throw new ArgumentOutOfRangeException(
                        nameof(conclusion))
                };
                body["completed_at"] = timeProvider.GetUtcNow();
            }

            using var request = new HttpRequestMessage(
                HttpMethod.Patch,
                $"{CheckRunsPath(owner, repository)}/{checkRunId}");

            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", token);

            request.Content = JsonContent.Create(body);

            using var response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            response.EnsureSuccessStatusCode();
        }
    }

    private static object CreateAnnotation(Finding finding)
    {
        if (string.IsNullOrWhiteSpace(finding.FilePath) ||
            finding.StartLine <= 0 ||
            finding.EndLine < finding.StartLine)
        {
            throw new ArgumentException(
                "Bulgunun dosya yolu veya satır aralığı geçersiz.");
        }

        var level = finding.Severity.ToLowerInvariant() switch
        {
            "critical" or "high" => "failure",
            "medium" => "warning",
            _ => "notice"
        };

        return new
        {
            path = finding.FilePath,
            start_line = finding.StartLine,
            end_line = finding.EndLine,
            annotation_level = level,
            title = Limit(finding.Title, 200),
            message = Limit(
                $"{finding.Explanation}\n\n" +
                $"Öneri: {finding.Recommendation}",
                60_000),
            raw_details = Limit(finding.Evidence, 60_000)
        };
    }

    private static async Task<GitHubCheckRunReference?> FindExistingAsync(
    HttpClient client,
    string token,
    string owner,
    string repository,
    string headSha,
    Guid reviewRunId,
    CancellationToken cancellationToken)
    {
        const int pageSize = 100;
        const int maxPages = 10;

        var expectedExternalId = reviewRunId.ToString("D");

        for (var page = 1; page <= maxPages; page++)
        {
            var path =
                $"repos/{Uri.EscapeDataString(owner)}/" +
                $"{Uri.EscapeDataString(repository)}/" +
                $"commits/{Uri.EscapeDataString(headSha)}/check-runs" +
                $"?check_name=ReviewBot&filter=all" +
                $"&per_page={pageSize}&page={page}";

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

            using var document = await JsonDocument.ParseAsync(
                stream,
                cancellationToken: cancellationToken);

            var runs = document.RootElement.GetProperty("check_runs");

            if (runs.ValueKind != JsonValueKind.Array)
                throw new JsonException(
                    "GitHub check_runs alanını dizi olarak döndürmedi.");

            foreach (var run in runs.EnumerateArray())
            {
                if (!run.TryGetProperty(
                        "external_id", out var externalId) ||
                    externalId.ValueKind != JsonValueKind.String ||
                    !string.Equals(
                        externalId.GetString(),
                        expectedExternalId,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var id = run.GetProperty("id").GetInt64();
                var url = run.GetProperty("html_url").GetString();

                if (id <= 0 || string.IsNullOrWhiteSpace(url))
                    throw new JsonException(
                        "Mevcut Check Run kimliği veya URL'si geçersiz.");

                return new GitHubCheckRunReference(id, url);
            }

            if (runs.GetArrayLength() < pageSize)
                return null;
        }

        // Arama sınırına ulaştığımızda yeni kayıt oluşturup
        // olası bir kopyaya yol açmıyoruz.
        throw new InvalidOperationException(
            "ReviewBot Check Run arama sınırına ulaşıldı.");
    }

    private static void ValidateRepository(
        long installationId,
        string owner,
        string repository)
    {
        if (installationId <= 0)
            throw new ArgumentOutOfRangeException(nameof(installationId));

        if (string.IsNullOrWhiteSpace(owner))
            throw new ArgumentException("Owner gerekli.", nameof(owner));

        if (string.IsNullOrWhiteSpace(repository))
            throw new ArgumentException(
                "Repository gerekli.", nameof(repository));
    }

    private static string CheckRunsPath(
        string owner,
        string repository) =>
        $"repos/{Uri.EscapeDataString(owner)}/" +
        $"{Uri.EscapeDataString(repository)}/check-runs";

    private static string Limit(string value, int length) =>
        value.Length <= length ? value : value[..length];
}