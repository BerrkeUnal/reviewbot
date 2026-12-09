using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

using ReviewBot.Tests.Support;

namespace ReviewBot.Tests.Api;

public sealed class HealthEndpointTests
    : IClassFixture<ReviewBotApiFactory>
{
    private readonly WebApplicationFactory<Program> _factory;

    public HealthEndpointTests(ReviewBotApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task LiveHealth_ReturnsHealthy()
    {
        using var client = _factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });

        using var response = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }
}