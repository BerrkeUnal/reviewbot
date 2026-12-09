using System.Net;
using System.Text;
using System.Text.Json;
using ReviewBot.Infrastructure.GitHub;

namespace ReviewBot.Tests.GitHub;

public sealed class GitHubInstallationTokenProviderTests
{
    [Fact]
    public async Task GetTokenAsync_CachesAndRefreshesToken()
    {
        var clock = new AdjustableTimeProvider(
            new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero));

        using var rsa = System.Security.Cryptography.RSA.Create();
        rsa.KeySize = 2048;

        var keyPath = Path.GetTempFileName();
        await File.WriteAllTextAsync(
            keyPath,
            rsa.ExportRSAPrivateKeyPem());

        try
        {
            using var handler = new RecordingHandler(clock);

            var provider = new GitHubInstallationTokenProvider(
                new TestHttpClientFactory(handler),
                new GitHubAppJwtFactory(clock),
                clock,
                new GitHubAppOptions("Iv1.test-client", keyPath));

            var tokens = await Task.WhenAll(
                Enumerable.Range(0, 8).Select(_ =>
                    provider.GetTokenAsync(
                        42,
                        CancellationToken.None)));

            Assert.All(tokens, token =>
                Assert.Equal("token-1", token));

            Assert.Equal(1, handler.CallCount);
            Assert.Equal(HttpMethod.Post, handler.LastMethod);
            Assert.Equal(
                "/app/installations/42/access_tokens",
                handler.LastPath);
            Assert.Equal("Bearer", handler.LastAuthorizationScheme);
            Assert.Equal(
                3,
                handler.LastAuthorizationParameter!.Split('.').Length);

            clock.Advance(TimeSpan.FromMinutes(54));

            Assert.Equal(
                "token-1",
                await provider.GetTokenAsync(
                    42, CancellationToken.None));
            Assert.Equal(1, handler.CallCount);

            clock.Advance(TimeSpan.FromMinutes(2));

            Assert.Equal(
                "token-2",
                await provider.GetTokenAsync(
                    42, CancellationToken.None));
            Assert.Equal(2, handler.CallCount);
        }
        finally
        {
            File.Delete(keyPath);
        }
    }

    [Fact]
    public async Task GetTokenAsync_UsesPemContentWithoutKeyFile()
    {
        var clock = new AdjustableTimeProvider(
            new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero));

        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        using var handler = new RecordingHandler(clock);

        var provider = new GitHubInstallationTokenProvider(
            new TestHttpClientFactory(handler),
            new GitHubAppJwtFactory(clock),
            clock,
            new GitHubAppOptions(
                "12345",
                PrivateKeyPath: string.Empty,
                PrivateKeyPem: rsa.ExportRSAPrivateKeyPem()));

        Assert.Equal("token-1", await provider.GetTokenAsync(42, CancellationToken.None));
        Assert.Equal(1, handler.CallCount);
    }

    private sealed class AdjustableTimeProvider(DateTimeOffset initial)
        : TimeProvider
    {
        private DateTimeOffset _now = initial;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan duration) =>
            _now = _now.Add(duration);
    }

    private sealed class TestHttpClientFactory(
        HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            Assert.Equal("GitHubAppToken", name);

            return new HttpClient(handler, disposeHandler: false)
            {
                BaseAddress = new Uri("https://api.github.com/")
            };
        }
    }

    private sealed class RecordingHandler(
        AdjustableTimeProvider clock) : HttpMessageHandler
    {
        private int _callCount;

        public int CallCount => Volatile.Read(ref _callCount);
        public HttpMethod? LastMethod { get; private set; }
        public string? LastPath { get; private set; }
        public string? LastAuthorizationScheme { get; private set; }
        public string? LastAuthorizationParameter { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref _callCount);

            LastMethod = request.Method;
            LastPath = request.RequestUri?.AbsolutePath;
            LastAuthorizationScheme =
                request.Headers.Authorization?.Scheme;
            LastAuthorizationParameter =
                request.Headers.Authorization?.Parameter;

            var body = JsonSerializer.Serialize(new
            {
                token = $"token-{call}",
                expires_at = clock.GetUtcNow().AddHours(1)
            });

            return Task.FromResult(new HttpResponseMessage(
                HttpStatusCode.Created)
            {
                Content = new StringContent(
                    body,
                    Encoding.UTF8,
                    "application/json")
            });
        }
    }
}