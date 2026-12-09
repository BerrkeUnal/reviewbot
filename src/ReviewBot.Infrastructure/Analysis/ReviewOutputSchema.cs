using System.Text.Json;

namespace ReviewBot.Infrastructure.Analysis;

// Modelden istenen ham çıktı şeması. Ollama "format" ve OpenAI
// "json_schema" alanları aynı şemayı kullanır; asıl doğrulama
// ReviewResultValidator'da yapılır.
internal static class ReviewOutputSchema
{
    public static readonly JsonElement Schema = Create();

    private static JsonElement Create()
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
