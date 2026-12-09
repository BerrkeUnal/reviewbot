namespace ReviewBot.Application.GitHub;

// GitHub:AllowedRepositories kuralı. Liste boşsa App'in kurulu olduğu
// her repository kabul edilir. Girdiler "owner/name" veya "owner/*"
// biçimindedir; karşılaştırma büyük/küçük harfe duyarsızdır.
public static class RepositoryAllowList
{
    public static bool IsAllowed(
        IReadOnlyCollection<string>? patterns,
        string owner,
        string repository)
    {
        if (patterns is null || patterns.Count == 0)
            return true;

        foreach (var raw in patterns)
        {
            var pattern = raw?.Trim();

            if (string.IsNullOrEmpty(pattern))
                continue;

            var slash = pattern.IndexOf('/');

            if (slash <= 0 || slash == pattern.Length - 1)
                continue;

            var patternOwner = pattern[..slash];
            var patternName = pattern[(slash + 1)..];

            if (!string.Equals(patternOwner, owner, StringComparison.OrdinalIgnoreCase))
                continue;

            if (patternName == "*" ||
                string.Equals(patternName, repository, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
