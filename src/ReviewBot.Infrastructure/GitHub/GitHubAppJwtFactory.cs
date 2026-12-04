using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ReviewBot.Infrastructure.GitHub;

public sealed class GitHubAppJwtFactory(TimeProvider timeProvider)
{
    public string Create(string clientId, string privateKeyPem)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            throw new ArgumentException("GitHub App Client ID gerekli.", nameof(clientId));

        if (string.IsNullOrWhiteSpace(privateKeyPem))
            throw new ArgumentException("GitHub App özel anahtarı gerekli.", nameof(privateKeyPem));

        var now = timeProvider.GetUtcNow().ToUnixTimeSeconds();

        var header = Base64Url(
            Encoding.UTF8.GetBytes("""{"alg":"RS256","typ":"JWT"}"""));

        var payload = Base64Url(
            JsonSerializer.SerializeToUtf8Bytes(new
            {
                iat = now - 60,
                exp = now + 9 * 60,
                iss = clientId
            }));

        var signingInput = $"{header}.{payload}";

        using var rsa = RSA.Create();
        rsa.ImportFromPem(privateKeyPem);

        var signature = rsa.SignData(
            Encoding.ASCII.GetBytes(signingInput),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        return $"{signingInput}.{Base64Url(signature)}";
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
}