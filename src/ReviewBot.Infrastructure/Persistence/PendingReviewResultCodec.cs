using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ReviewBot.Contracts;

namespace ReviewBot.Infrastructure.Persistence;

internal static class PendingReviewResultCodec
{
    private static readonly JsonSerializerOptions Options =
        new(JsonSerializerDefaults.Web);

    public static string Serialize(ReviewResult result) =>
        JsonSerializer.Serialize(result, Options);

    public static ReviewResult Deserialize(string json) =>
        JsonSerializer.Deserialize<ReviewResult>(json, Options)
        ?? throw new JsonException("Geçici sonuç boş.");

    public static string Hash(string json) =>
        Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(json)))
            .ToLowerInvariant();
}