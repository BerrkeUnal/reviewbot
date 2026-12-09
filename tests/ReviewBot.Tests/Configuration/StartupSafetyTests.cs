using Microsoft.Extensions.Configuration;
using ReviewBot.Application.GitHub;
using ReviewBot.Infrastructure.Configuration;

namespace ReviewBot.Tests.Configuration;

public sealed class StartupSafetyTests
{
    [Theory]
    [InlineData("Octo", "Repo", true)]
    [InlineData("octo", "other", false)]
    [InlineData("team", "anything", true)]
    [InlineData("stranger", "repo", false)]
    public void AllowList_MatchesExactAndOwnerWildcard(string owner, string repository, bool expected)
    {
        var patterns = new[] { "octo/repo", "team/*", " ", "broken", "/x" };

        Assert.Equal(expected, RepositoryAllowList.IsAllowed(patterns, owner, repository));
    }

    [Fact]
    public void AllowList_EmptyMeansEveryRepository()
    {
        Assert.True(RepositoryAllowList.IsAllowed(Array.Empty<string>(), "any", "repo"));
        Assert.True(RepositoryAllowList.IsAllowed(null, "any", "repo"));
    }

    [Fact]
    public void WorkerValidator_ListsMissingKeyNamesOnly()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["GitHub:ClientId"] = "123",
                ["OpenAI:Model"] = "gpt-test"
            })
            .Build();

        var missing = WorkerConfigurationValidator.FindMissing(config, "openai");

        Assert.Equal(3, missing.Count);
        Assert.Contains(missing, item => item.StartsWith("ConnectionStrings:ReviewBot"));
        Assert.Contains(missing, item => item.StartsWith("GitHub:PrivateKey"));
        Assert.Contains(missing, item => item.StartsWith("OpenAI:ApiKey"));
    }

    [Fact]
    public void WorkerValidator_AcceptsCompleteMockConfiguration()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:ReviewBot"] = "server=db",
                ["GitHub:ClientId"] = "123",
                ["GitHub:PrivateKey"] = "pem"
            })
            .Build();

        Assert.Empty(WorkerConfigurationValidator.FindMissing(config, "mock"));
    }
}
