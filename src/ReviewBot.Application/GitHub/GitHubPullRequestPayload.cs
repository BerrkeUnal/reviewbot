using System.Globalization;
using System.Text.Json;

namespace ReviewBot.Application.GitHub;

public sealed record GitHubPullRequestEvent(
    string Action,
    long InstallationId,
    string AccountLogin,
    long GitHubRepositoryId,
    string Owner,
    string RepositoryName,
    string DefaultBranch,
    int Number,
    string HeadSha,
    string BaseSha,
    string Author,
    string State,
    bool IsDraft,
    DateTime UpdatedAtUtc);

public static class GitHubPullRequestPayload
{
    public static bool TryParse(
        ReadOnlyMemory<byte> payload,
        out GitHubPullRequestEvent? result)
    {
        result = null;

        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;

            var installation = Object(root, "installation");
            var repository = Object(root, "repository");
            var pullRequest = Object(root, "pull_request");

            if (installation.ValueKind != JsonValueKind.Object ||
                repository.ValueKind != JsonValueKind.Object ||
                pullRequest.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var ownerObject = Object(repository, "owner");
            var accountObject = Object(installation, "account");
            var head = Object(pullRequest, "head");
            var baseBranch = Object(pullRequest, "base");
            var user = Object(pullRequest, "user");

            var action = Text(root, "action");
            var installationId = Long(installation, "id");
            var repositoryId = Long(repository, "id");
            var owner = Text(ownerObject, "login");
            var accountLogin = Text(accountObject, "login") ?? owner;
            var repositoryName = Text(repository, "name");
            var defaultBranch = Text(repository, "default_branch");
            var number = Integer(root, "number");
            var headSha = Text(head, "sha");
            var baseSha = Text(baseBranch, "sha");
            var author = Text(user, "login");
            var state = Text(pullRequest, "state");
            var updatedAtText = Text(pullRequest, "updated_at");

            if (installationId <= 0 ||
                repositoryId <= 0 ||
                number <= 0 ||
                string.IsNullOrWhiteSpace(action) ||
                string.IsNullOrWhiteSpace(owner) ||
                string.IsNullOrWhiteSpace(accountLogin) ||
                string.IsNullOrWhiteSpace(repositoryName) ||
                string.IsNullOrWhiteSpace(defaultBranch) ||
                string.IsNullOrWhiteSpace(headSha) ||
                string.IsNullOrWhiteSpace(baseSha) ||
                string.IsNullOrWhiteSpace(author) ||
                string.IsNullOrWhiteSpace(state) ||
                headSha.Length > 64 ||
                baseSha.Length > 64 ||
                !DateTimeOffset.TryParse(
                    updatedAtText,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal,
                    out var updatedAt))
            {
                return false;
            }

            var draftElement = Property(pullRequest, "draft");
            var isDraft = draftElement.ValueKind == JsonValueKind.True;

            result = new GitHubPullRequestEvent(
                action,
                installationId,
                accountLogin,
                repositoryId,
                owner,
                repositoryName,
                defaultBranch,
                number,
                headSha,
                baseSha,
                author,
                state,
                isDraft,
                updatedAt.UtcDateTime);

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static JsonElement Object(JsonElement parent, string name)
    {
        var value = Property(parent, name);
        return value.ValueKind == JsonValueKind.Object ? value : default;
    }

    private static JsonElement Property(JsonElement parent, string name)
    {
        return parent.ValueKind == JsonValueKind.Object &&
               parent.TryGetProperty(name, out var value)
            ? value
            : default;
    }

    private static string? Text(JsonElement parent, string name)
    {
        var value = Property(parent, name);
        return value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static long Long(JsonElement parent, string name)
    {
        var value = Property(parent, name);
        return value.ValueKind == JsonValueKind.Number &&
               value.TryGetInt64(out var number)
            ? number
            : 0;
    }

    private static int Integer(JsonElement parent, string name)
    {
        var value = Property(parent, name);
        return value.ValueKind == JsonValueKind.Number &&
               value.TryGetInt32(out var number)
            ? number
            : 0;
    }
}