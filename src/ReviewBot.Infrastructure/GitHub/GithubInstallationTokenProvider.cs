using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ReviewBot.Application.GitHub;

namespace ReviewBot.Infrastructure.GitHub;

public sealed class GitHubInstallationTokenProvider(
    IHttpClientFactory httpClientFactory,
    GitHubAppJwtFactory jwtFactory,
    TimeProvider timeProvider,
    GitHubAppOptions options)
    : IGitHubInstallationTokenProvider
{
    private readonly ConcurrentDictionary<long, CachedToken> _tokens = new();
    private readonly ConcurrentDictionary<long, SemaphoreSlim> _gates = new();

    public async Task<string> GetTokenAsync(
        long installationId,
        CancellationToken cancellationToken)
    {
        if (installationId <= 0)
            throw new ArgumentOutOfRangeException(nameof(installationId));

        var cached = GetFreshToken(installationId);
        if (cached is not null)
            return cached;

        var gate = _gates.GetOrAdd(
            installationId,
            static _ => new SemaphoreSlim(1, 1));

        await gate.WaitAsync(cancellationToken);

        try
        {
            cached = GetFreshToken(installationId);
            if (cached is not null)
                return cached;

            var hasPem = !string.IsNullOrWhiteSpace(options.PrivateKeyPem);

            if (string.IsNullOrWhiteSpace(options.ClientId) ||
                (!hasPem && string.IsNullOrWhiteSpace(options.PrivateKeyPath)))
            {
                throw new InvalidOperationException(
                    "GitHub:ClientId veya GitHub:PrivateKey/PrivateKeyPath eksik.");
            }

            // PEM içeriği (GITHUB_APP_PRIVATE_KEY) varsa dosya okunmaz.
            var privateKeyPem = hasPem
                ? options.PrivateKeyPem!
                : await File.ReadAllTextAsync(
                    options.PrivateKeyPath,
                    cancellationToken);

            var jwt = jwtFactory.Create(
                options.ClientId,
                privateKeyPem);

            using var client =
                httpClientFactory.CreateClient("GitHubAppToken");

            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"app/installations/{installationId}/access_tokens");

            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", jwt);

            request.Content = new StringContent(
                "{}",
                Encoding.UTF8,
                "application/json");

            using var response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            response.EnsureSuccessStatusCode();

            await using var stream =
                await response.Content.ReadAsStreamAsync(cancellationToken);

            using var document = await JsonDocument.ParseAsync(
                stream,
                cancellationToken: cancellationToken);

            var root = document.RootElement;

            var token = root.GetProperty("token").GetString();
            var expiresAt = root.GetProperty("expires_at")
                .GetDateTimeOffset();

            if (string.IsNullOrWhiteSpace(token) ||
                expiresAt <= timeProvider.GetUtcNow().AddMinutes(5))
            {
                throw new InvalidOperationException(
                    "GitHub geçerli bir installation token döndürmedi.");
            }

            _tokens[installationId] = new CachedToken(
                token,
                expiresAt);

            return token;
        }
        finally
        {
            gate.Release();
        }
    }

    private string? GetFreshToken(long installationId)
    {
        if (_tokens.TryGetValue(installationId, out var cached) &&
            cached.ExpiresAtUtc >
                timeProvider.GetUtcNow().AddMinutes(5))
        {
            return cached.Value;
        }

        return null;
    }

    private sealed record CachedToken(
        string Value,
        DateTimeOffset ExpiresAtUtc);
}