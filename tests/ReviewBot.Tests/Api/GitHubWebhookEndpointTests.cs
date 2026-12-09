using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ReviewBot.Application.GitHub;
using ReviewBot.Application.Persistence;
using ReviewBot.Domain.GitHub;

namespace ReviewBot.Tests.Api;

public sealed class GitHubWebhookEndpointTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Secret = "test-webhook-secret";
    private readonly WebApplicationFactory<Program> _factory;
    private readonly FakeDeliveries _deliveries = new();
    private readonly FakeIngestion _ingestion = new();

    public GitHubWebhookEndpointTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["GitHub:WebhookSecret"] = Secret
                }));

            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IWebhookDeliveryStore>(_deliveries);
                services.AddSingleton<IPullRequestIngestionStore>(_ingestion);
            });
        });
    }

    [Theory]
    [InlineData("issues", """{"action":"opened"}""")]
    [InlineData("pull_request", """{"action":"closed"}""")]
    public async Task UnsupportedEvent_Returns202Ignored(string eventName, string body)
    {
        using var response = await Send(eventName, body, Sign(body));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(0, _ingestion.Calls);
    }

    [Fact]
    public async Task DuplicateDelivery_Returns202WithoutNewJob()
    {
        _deliveries.Result = WebhookRegistrationResult.Duplicate;
        const string body = """{"action":"created"}""";

        using var response = await Send("issue_comment", body, Sign(body));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Contains("duplicate", await response.Content.ReadAsStringAsync());
        Assert.Equal(0, _ingestion.Calls);
    }

    [Fact]
    public async Task InvalidSignature_Returns401WithoutWrites()
    {
        const string body = """{"action":"opened"}""";

        using var response = await Send("pull_request", body, "sha256=" + new string('0', 64));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, _deliveries.Calls);
        Assert.Equal(0, _ingestion.Calls);
    }

    private async Task<HttpResponseMessage> Send(string eventName, string body, string signature)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/webhooks/github")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };

        request.Headers.Add("X-GitHub-Delivery", Guid.NewGuid().ToString());
        request.Headers.Add("X-GitHub-Event", eventName);
        request.Headers.Add("X-Hub-Signature-256", signature);

        return await client.SendAsync(request);
    }

    private static string Sign(string body) =>
        "sha256=" + Convert.ToHexString(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), Encoding.UTF8.GetBytes(body)))
            .ToLowerInvariant();

    private sealed class FakeDeliveries : IWebhookDeliveryStore
    {
        public WebhookRegistrationResult Result { get; set; } = WebhookRegistrationResult.Added;
        public int Calls { get; private set; }

        public Task<WebhookRegistrationResult> TryRegisterAsync(
            WebhookDelivery delivery, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Result);
        }
    }

    private sealed class FakeIngestion : IPullRequestIngestionStore
    {
        public int Calls { get; private set; }

        public Task<PullRequestIngestionResult> IngestAsync(
            WebhookDelivery delivery,
            GitHubPullRequestEvent pullRequestEvent,
            CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(PullRequestIngestionResult.Queued);
        }
    }
}
