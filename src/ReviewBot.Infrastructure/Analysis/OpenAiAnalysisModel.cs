using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ReviewBot.Application.Analysis;
using ReviewBot.Contracts;

namespace ReviewBot.Infrastructure.Analysis;

public sealed record OpenAiOptions(string ModelId, string ApiKey);

// OpenAI Chat Completions + structured output (json_schema, strict).
// Ham yanıtı döndürür; şema, satır ve kanıt doğrulaması
// ReviewResultValidator'da yapılır.
public sealed class OpenAiAnalysisModel(
    IHttpClientFactory clientFactory,
    OpenAiOptions options) : IReviewAnalysisModel
{
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);

    public async Task<RawModelAnalysis> AnalyzeAsync(
        AnalysisRequest request,
        string systemPrompt,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(options.ModelId))
            throw new InvalidOperationException("OpenAI:Model ayarı bulunamadı.");

        // Anahtar yoksa istek atmadan yapılandırma hatası veriyoruz;
        // anahtar değeri hiçbir mesaja yazılmaz.
        if (string.IsNullOrWhiteSpace(options.ApiKey))
        {
            throw new ReviewAnalysisException(
                "CONFIGURATION_ERROR",
                retryable: false,
                "OpenAI API anahtarı yapılandırılmamış.");
        }

        if (string.IsNullOrWhiteSpace(systemPrompt))
            throw new ArgumentException("Sistem promptu boş olamaz.", nameof(systemPrompt));

        var userMessage =
            "Aşağıdaki AnalysisRequest içindeki değişiklikleri incele. " +
            "Yalnızca belirtilen dosya ve değişen satırlara dayan.\n\n" +
            JsonSerializer.Serialize(request, JsonOptions);

        var payload = new
        {
            model = options.ModelId,
            messages = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userMessage }
            },
            response_format = new
            {
                type = "json_schema",
                json_schema = new
                {
                    name = "review_result",
                    strict = true,
                    schema = ReviewOutputSchema.Schema
                }
            }
        };

        using var httpRequest = new HttpRequestMessage(
            HttpMethod.Post, "v1/chat/completions")
        {
            Content = JsonContent.Create(payload, options: JsonOptions)
        };

        httpRequest.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", options.ApiKey);

        var started = Stopwatch.GetTimestamp();
        var client = clientFactory.CreateClient("OpenAI");

        using var response = await client.SendAsync(httpRequest, cancellationToken);

        // Durum kodu HttpRequestException.StatusCode ile retry matrisine gider.
        response.EnsureSuccessStatusCode();

        await using var stream =
            await response.Content.ReadAsStreamAsync(cancellationToken);

        using var document = await JsonDocument.ParseAsync(
            stream, cancellationToken: cancellationToken);

        var root = document.RootElement;

        if (!root.TryGetProperty("choices", out var choices) ||
            choices.ValueKind != JsonValueKind.Array ||
            choices.GetArrayLength() == 0)
        {
            throw new InvalidOperationException("OpenAI yanıtında choices yok.");
        }

        var choice = choices[0];

        if (choice.TryGetProperty("finish_reason", out var finish) &&
            finish.ValueKind == JsonValueKind.String &&
            finish.GetString() != "stop")
        {
            throw new InvalidOperationException(
                $"OpenAI yanıtı tamamlanmadı: {finish.GetString()}.");
        }

        var message = choice.GetProperty("message");

        if (message.TryGetProperty("refusal", out var refusal) &&
            refusal.ValueKind == JsonValueKind.String)
        {
            throw new ReviewAnalysisException(
                "MODEL_REFUSED",
                retryable: false,
                "Model analizi reddetti.");
        }

        var content = message.TryGetProperty("content", out var contentElement) &&
                      contentElement.ValueKind == JsonValueKind.String
            ? contentElement.GetString()
            : null;

        if (string.IsNullOrWhiteSpace(content))
            throw new InvalidOperationException("OpenAI boş analiz yanıtı verdi.");

        int? inputTokens = null;
        int? outputTokens = null;

        if (root.TryGetProperty("usage", out var usage) &&
            usage.ValueKind == JsonValueKind.Object)
        {
            inputTokens = ReadOptionalInt(usage, "prompt_tokens");
            outputTokens = ReadOptionalInt(usage, "completion_tokens");
        }

        return new RawModelAnalysis(
            content,
            root.TryGetProperty("model", out var model) &&
            model.ValueKind == JsonValueKind.String
                ? model.GetString() ?? options.ModelId
                : options.ModelId,
            inputTokens,
            outputTokens,
            (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    private static int? ReadOptionalInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) &&
        value.TryGetInt32(out var number)
            ? number
            : null;
}
