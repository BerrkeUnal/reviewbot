using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ReviewBot.Application.Dashboard;
using ReviewBot.Contracts;

using ReviewBot.Tests.Support;

namespace ReviewBot.Tests.Api;

public sealed class ApiEndpointTests : IClassFixture<ReviewBotApiFactory>
{
    private static readonly Guid KnownFinding = Guid.NewGuid();
    private readonly WebApplicationFactory<Program> _factory;

    public ApiEndpointTests(ReviewBotApiFactory factory)
    {
        _factory = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.AddScoped<IReviewQueryService, FakeQueries>();
                services.AddScoped<IFindingFeedbackStore, FakeFeedback>();
            }));
    }

    private HttpClient Client() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });

    [Fact]
    public async Task UnknownReview_ReturnsProblemWithErrorCode()
    {
        using var response = await Client().GetAsync($"/api/reviews/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("review_not_found", await ErrorCode(response));
    }

    [Theory]
    [InlineData("/api/reviews?pageSize=500")]
    [InlineData("/api/reviews?repository=only-owner")]
    [InlineData("/api/reviews?severity=urgent")]
    [InlineData("/api/reviews?sortBy=title")]
    [InlineData("/api/dashboard/summary?from=not-a-date")]
    [InlineData("/api/dashboard/summary?from=2026-12-02T00:00:00Z&to=2026-12-01T00:00:00Z")]
    [InlineData("/api/dashboard/risky-files?limit=0")]
    public async Task InvalidFilters_ReturnInvalidFilter(string url)
    {
        using var response = await Client().GetAsync(url);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_filter", await ErrorCode(response));
    }

    [Fact]
    public async Task ValidListRequest_PassesParsedQuery()
    {
        using var response = await Client().GetAsync(
            "/api/reviews?repository=octo/repo&language=python&pageSize=5&sortBy=findingCount&sortDirection=asc");

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<ReviewListResponse>();

        Assert.Equal(5, body!.PageSize);
        Assert.Equal("octo|repo|python|findingCount|asc", FakeQueries.LastQuery);
    }

    [Fact]
    public async Task Feedback_ValidatesAndSaves()
    {
        var client = Client();

        using var invalid = await client.PostAsJsonAsync(
            $"/api/findings/{KnownFinding}/feedback", new { label = "maybe" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal("invalid_feedback", await ErrorCode(invalid));

        using var tooLong = await client.PostAsJsonAsync(
            $"/api/findings/{KnownFinding}/feedback",
            new { label = "unsure", reason = new string('x', 501) });
        Assert.Equal("invalid_feedback", await ErrorCode(tooLong));

        using var missing = await client.PostAsJsonAsync(
            $"/api/findings/{Guid.NewGuid()}/feedback", new { label = "true_positive" });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("finding_not_found", await ErrorCode(missing));

        using var saved = await client.PostAsJsonAsync(
            $"/api/findings/{KnownFinding}/feedback",
            new { label = "false_positive", reason = "  Test kodu.  " });
        saved.EnsureSuccessStatusCode();

        var body = await saved.Content.ReadFromJsonAsync<FindingFeedbackResponse>();
        Assert.Equal("false_positive", body!.Label);
        Assert.Equal("Test kodu.", body.Reason);
    }

    [Fact]
    public async Task ReadyHealth_FailsWithoutDatabaseConfiguration_LiveStaysHealthy()
    {
        // Makinedeki user-secrets/MySQL durumundan bağımsız olsun diye
        // zorunlu ayarlar boşaltılır.
        var client = _factory.WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, config) =>
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:ReviewBot"] = ""
                    })))
            .CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });

        using var ready = await client.GetAsync("/health/ready");
        using var live = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
    }

    [Fact]
    public void Startup_FailsWithoutWebhookSecret()
    {
        using var factory = _factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["GitHub:WebhookSecret"] = ""
                })));

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("GitHub:WebhookSecret", error.ToString());
    }

    private static async Task<string?> ErrorCode(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("errorCode").GetString();
    }

    private sealed class FakeQueries : IReviewQueryService
    {
        public static string? LastQuery;

        public Task<DashboardSummaryResponse> GetSummaryAsync(DateTimeOffset f, DateTimeOffset t, CancellationToken c) =>
            Task.FromResult(new DashboardSummaryResponse(f, t, 0, 0, 0, 0, 0, 0, null, null, null));

        public Task<DashboardTrendsResponse> GetTrendsAsync(DateTimeOffset f, DateTimeOffset t, CancellationToken c) =>
            Task.FromResult(new DashboardTrendsResponse(f, t, Array.Empty<TrendPoint>()));

        public Task<DashboardCategoriesResponse> GetCategoriesAsync(DateTimeOffset f, DateTimeOffset t, CancellationToken c) =>
            Task.FromResult(new DashboardCategoriesResponse(
                Array.Empty<CategoryCount>(), Array.Empty<SeverityCount>(), Array.Empty<LanguageCount>()));

        public Task<RiskyFilesResponse> GetRiskyFilesAsync(int limit, CancellationToken c) =>
            Task.FromResult(new RiskyFilesResponse(Array.Empty<RiskyFileItem>(), "x"));

        public Task<ReviewListResponse> GetReviewsAsync(ReviewListQuery q, CancellationToken c)
        {
            LastQuery = $"{q.RepositoryOwner}|{q.RepositoryName}|{q.Language}|{q.SortBy}|{q.SortDirection}";
            return Task.FromResult(new ReviewListResponse(Array.Empty<ReviewListItem>(), q.Page, q.PageSize, 0));
        }

        public Task<ReviewDetailResponse?> GetReviewAsync(Guid id, CancellationToken c) =>
            Task.FromResult<ReviewDetailResponse?>(null);
    }

    private sealed class FakeFeedback : IFindingFeedbackStore
    {
        public Task<(FeedbackOutcome Outcome, FindingFeedbackResponse? Response)> SaveAsync(
            Guid findingId, string label, string? reason, DateTime nowUtc, CancellationToken c) =>
            Task.FromResult(findingId == KnownFinding
                ? (FeedbackOutcome.Saved, (FindingFeedbackResponse?)new FindingFeedbackResponse(
                    findingId, label, reason, new DateTimeOffset(nowUtc)))
                : (FeedbackOutcome.FindingNotFound, null));
    }
}
