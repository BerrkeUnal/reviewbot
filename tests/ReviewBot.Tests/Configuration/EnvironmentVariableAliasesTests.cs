using Microsoft.Extensions.Configuration;
using ReviewBot.Infrastructure.Configuration;

namespace ReviewBot.Tests.Configuration;

public sealed class EnvironmentVariableAliasesTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(v => v.Key, v => (string?)v.Value))
            .Build();

    [Fact]
    public void Resolve_MapsReportVariablesToConfigKeys()
    {
        var env = new Dictionary<string, string>
        {
            ["MYSQL_CONNECTION_STRING"] = "server=db",
            ["GITHUB_WEBHOOK_SECRET"] = "hook",
            ["GITHUB_APP_ID"] = "12345",
            ["GITHUB_APP_PRIVATE_KEY"] = "-----BEGIN KEY-----\\nabc\\n-----END KEY-----",
            ["OPENAI_API_KEY"] = "sk-test",
            ["APP_PUBLIC_URL"] = "https://reviewbot.example.com/"
        };

        var values = EnvironmentVariableAliases.Resolve(Config(), env.GetValueOrDefault);

        Assert.Equal("server=db", values["ConnectionStrings:ReviewBot"]);
        Assert.Equal("hook", values["GitHub:WebhookSecret"]);
        Assert.Equal("12345", values["GitHub:ClientId"]);
        Assert.Equal("-----BEGIN KEY-----\nabc\n-----END KEY-----", values["GitHub:PrivateKey"]);
        Assert.Equal("sk-test", values["OpenAI:ApiKey"]);
        Assert.Equal(
            "https://reviewbot.example.com/reviews/{reviewId}",
            values["Worker:ReviewDetailsUrlTemplate"]);
    }

    [Fact]
    public void Resolve_DoesNotOverrideExplicitConfiguration()
    {
        var config = Config(
            ("ConnectionStrings:ReviewBot", "server=explicit"),
            ("Worker:ReviewDetailsUrlTemplate", "https://other/{reviewId}"));

        var env = new Dictionary<string, string>
        {
            ["MYSQL_CONNECTION_STRING"] = "server=env",
            ["APP_PUBLIC_URL"] = "https://reviewbot.example.com"
        };

        var values = EnvironmentVariableAliases.Resolve(config, env.GetValueOrDefault);

        Assert.Empty(values);
    }
}
