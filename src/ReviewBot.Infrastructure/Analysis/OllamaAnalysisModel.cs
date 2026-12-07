using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using ReviewBot.Application.Analysis;
using ReviewBot.Contracts;

namespace ReviewBot.Infrastructure.Analysis;

public sealed record OllamaOptions(string ModelId);

public sealed class OllamaAnalysisModel(
    IHttpClientFactory clientFactory,
    OllamaOptions options) : IReviewAnalysisModel
{
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);

    private static readonly JsonElement OutputSchema = CreateOutputSchema();

    public async Task<RawModelAnalysis> AnalyzeAsync(
        AnalysisRequest request,
        string systemPrompt,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(options.ModelId))
            throw new InvalidOperationException(
                "Ollama:Model ayarı bulunamadı.");

        if (string.IsNullOrWhiteSpace(systemPrompt))
            throw new ArgumentException(
                "Sistem promptu boş olamaz.", nameof(systemPrompt));

        var userMessage =
            "Aşağıdaki AnalysisRequest içindeki değişiklikleri incele. " +
            "Yalnızca belirtilen dosya ve değişen satırlara dayan.\n\n" +
            JsonSerializer.Serialize(request, JsonOptions);

        var payload = new
        {
            model = options.ModelId,
            stream = false,
            format = OutputSchema,
            options = new { temperature = 0 },
            messages = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userMessage }
            }
        };

        using var httpRequest = new HttpRequestMessage(
            HttpMethod.Post, "api/chat")
        {
            Content = JsonContent.Create(payload, options: JsonOptions)
        };

        var started = Stopwatch.GetTimestamp();
        var client = clientFactory.CreateClient("Ollama");

        using var response = await client.SendAsync(
            httpRequest, cancellationToken);

        response.EnsureSuccessStatusCode();

        await using var stream =
            await response.Content.ReadAsStreamAsync(cancellationToken);

        using var document = await JsonDocument.ParseAsync(
            stream, cancellationToken: cancellationToken);

        var root = document.RootElement;

        if (!root.TryGetProperty("done", out var done) ||
            done.ValueKind != JsonValueKind.True)
        {
            throw new InvalidOperationException(
                "Ollama yanıtı tamamlanmadı.");
        }

        if (root.TryGetProperty("done_reason", out var reason) &&
            reason.ValueKind == JsonValueKind.String &&
            reason.GetString() != "stop")
        {
            throw new InvalidOperationException(
                $"Ollama yanıtı kesildi: {reason.GetString()}.");
        }

        if (!root.TryGetProperty("message", out var message) ||
            !message.TryGetProperty("content", out var contentElement))
        {
            throw new InvalidOperationException(
                "Ollama yanıtında message.content yok.");
        }

        var content = contentElement.GetString();

        if (string.IsNullOrWhiteSpace(content))
            throw new InvalidOperationException(
                "Ollama boş analiz yanıtı verdi.");

        // Bu aşamada ham yanıtı koruyoruz. Şema, satır ve kanıt
        // doğrulaması sonraki C# katmanında yapılacak.
        return new RawModelAnalysis(
            content,
            root.TryGetProperty("model", out var model)
                ? model.GetString() ?? options.ModelId
                : options.ModelId,
            ReadOptionalInt(root, "prompt_eval_count"),
            ReadOptionalInt(root, "eval_count"),
            (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    private static int? ReadOptionalInt(JsonElement root, string name)
    {
        return root.TryGetProperty(name, out var value) &&
               value.TryGetInt32(out var number)
            ? number
            : null;
    }

    private static JsonElement CreateOutputSchema()
    {
        using var document = JsonDocument.Parse(
            """
            {
              "type": "object",
              "additionalProperties": false,
              "required": ["summary", "findings"],
              "properties": {
                "summary": { "type": "string" },
                "findings": {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "additionalProperties": false,
                    "required": [
                      "category", "severity", "cweId", "filePath",
                      "startLine", "endLine", "title", "explanation",
                      "recommendation", "confidence", "evidence"
                    ],
                    "properties": {
                      "category": { "type": "string" },
                      "severity": { "type": "string" },
                      "cweId": { "type": ["string", "null"] },
                      "filePath": { "type": "string" },
                      "startLine": { "type": "integer" },
                      "endLine": { "type": "integer" },
                      "title": { "type": "string" },
                      "explanation": { "type": "string" },
                      "recommendation": { "type": "string" },
                      "confidence": { "type": "number" },
                      "evidence": { "type": "string" }
                    }
                  }
                }
              }
            }
            """);

        return document.RootElement.Clone();
    }
}