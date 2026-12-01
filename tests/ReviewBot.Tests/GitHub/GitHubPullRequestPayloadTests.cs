using System.Text;
using ReviewBot.Application.GitHub;
using Xunit;

namespace ReviewBot.Tests.GitHub;

public sealed class GitHubPullRequestPayloadTests
{
    private const string Payload = """
        {
          "action": "opened",
          "number": 17,
          "installation": {
            "id": 1001,
            "account": { "login": "example-owner" }
          },
          "repository": {
            "id": 2002,
            "owner": { "login": "example-owner" },
            "name": "example-repo",
            "default_branch": "main"
          },
          "pull_request": {
            "head": { "sha": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" },
            "base": { "sha": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb" },
            "user": { "login": "contributor" },
            "state": "open",
            "draft": false,
            "updated_at": "2026-12-01T12:00:00Z"
          }
        }
        """;

    [Fact]
    public void ReadsPullRequestAndInstallation()
    {
        var success = GitHubPullRequestPayload.TryParse(
            Encoding.UTF8.GetBytes(Payload),
            out var result);

        Assert.True(success);
        Assert.NotNull(result);
        Assert.Equal(1001, result.InstallationId);
        Assert.Equal(2002, result.GitHubRepositoryId);
        Assert.Equal(17, result.Number);
        Assert.Equal("example-owner", result.Owner);
        Assert.Equal("contributor", result.Author);
        Assert.Equal(DateTimeKind.Utc, result.UpdatedAtUtc.Kind);
    }

    [Fact]
    public void RejectsPayloadWithoutRequiredFields()
    {
        var success = GitHubPullRequestPayload.TryParse(
            Encoding.UTF8.GetBytes("""{"action":"opened","number":17}"""),
            out var result);

        Assert.False(success);
        Assert.Null(result);
    }
}