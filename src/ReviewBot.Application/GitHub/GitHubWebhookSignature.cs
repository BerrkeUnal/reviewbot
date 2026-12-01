using System.Security.Cryptography;
using System.Text;

namespace ReviewBot.Application.GitHub;

public static class GitHubWebhookSignature
{
    public static bool IsValid(
        ReadOnlySpan<byte> payload,
        string? signatureHeader,
        string? secret)
    {
        const string prefix = "sha256=";

        if (string.IsNullOrEmpty(secret) ||
            signatureHeader is null ||
            !signatureHeader.StartsWith(prefix, StringComparison.Ordinal) ||
            signatureHeader.Length != prefix.Length + 64)
        {
            return false;
        }

        byte[] suppliedHash;

        try
        {
            suppliedHash = Convert.FromHexString(
                signatureHeader.AsSpan(prefix.Length));
        }
        catch (FormatException)
        {
            return false;
        }

        var expectedHash = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(secret),
            payload);

        return CryptographicOperations.FixedTimeEquals(
            expectedHash,
            suppliedHash);
    }
}