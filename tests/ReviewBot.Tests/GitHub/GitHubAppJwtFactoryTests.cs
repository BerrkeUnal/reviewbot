using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ReviewBot.Infrastructure.GitHub;

namespace ReviewBot.Tests.GitHub;

public sealed class GitHubAppJwtFactoryTests
{
    [Fact]
    public void Create_ProducesValidRs256Jwt()
    {
        var fixedTime = new DateTimeOffset(
            2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

        using var rsa = RSA.Create();
        rsa.KeySize = 2048;

        var factory = new GitHubAppJwtFactory(
            new FixedTimeProvider(fixedTime));

        var jwt = factory.Create(
            "Iv1.test-client",
            rsa.ExportRSAPrivateKeyPem());

        var parts = jwt.Split('.');
        Assert.Equal(3, parts.Length);

        using var header = JsonDocument.Parse(Decode(parts[0]));
        using var payload = JsonDocument.Parse(Decode(parts[1]));

        Assert.Equal(
            "RS256",
            header.RootElement.GetProperty("alg").GetString());

        Assert.Equal(
            "Iv1.test-client",
            payload.RootElement.GetProperty("iss").GetString());

        Assert.Equal(
            fixedTime.ToUnixTimeSeconds() - 60,
            payload.RootElement.GetProperty("iat").GetInt64());

        Assert.Equal(
            fixedTime.ToUnixTimeSeconds() + 540,
            payload.RootElement.GetProperty("exp").GetInt64());

        Assert.True(rsa.VerifyData(
            Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"),
            Decode(parts[2]),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1));
    }

    private static byte[] Decode(string value)
    {
        var base64 = value.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(
            base64.PadRight((base64.Length + 3) / 4 * 4, '='));
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}