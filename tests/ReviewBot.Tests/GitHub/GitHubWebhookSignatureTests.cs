using System.Text;
using ReviewBot.Application.GitHub;
using Xunit;

namespace ReviewBot.Tests.GitHub;

public sealed class GitHubWebhookSignatureTests
{
    private const string Secret = "It's a Secret to Everybody";

    private const string Signature =
        "sha256=757107ea0eb2509fc211221cce984b8a37570b6d7586c22c46f4379c8b043e17";

    [Fact]
    public void AcceptsGitHubsPublishedTestVector()
    {
        var payload = Encoding.UTF8.GetBytes("Hello, World!");

        Assert.True(GitHubWebhookSignature.IsValid(
            payload, Signature, Secret));
    }

    [Fact]
    public void RejectsChangedPayload()
    {
        var payload = Encoding.UTF8.GetBytes("Hello, World?");

        Assert.False(GitHubWebhookSignature.IsValid(
            payload, Signature, Secret));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("sha1=757107ea0eb2509fc211221cce984b8a37570b6d7586c22c46f4379c8b043e17")]
    [InlineData("sha256=invalid")]
    public void RejectsMissingOrInvalidSignature(string? signature)
    {
        var payload = Encoding.UTF8.GetBytes("Hello, World!");

        Assert.False(GitHubWebhookSignature.IsValid(
            payload, signature, Secret));
    }
}