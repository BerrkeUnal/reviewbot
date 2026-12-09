# ReviewBot

LLM destekli otomatik kod inceleme ve güvenlik analizi bitirme projesi.

## Bileşenler

| Proje | Görev |
|---|---|
| `ReviewBot.Api` | GitHub webhook (`/api/webhooks/github`), dashboard ve inceleme API'si, `/health/live`, `/health/ready` |
| `ReviewBot.Worker` | DB kuyruğundan iş alır, PR diff'ini hazırlar, LLM ile analiz eder, Check Run ve PR özet yorumu yayınlar |
| `ReviewBot.Application` | İş kuralları: analiz, chunk'lama, secret maskeleme, retry sınıflandırma, conclusion kuralları |
| `ReviewBot.Infrastructure` | MySQL (EF Core), GitHub App istemcileri, Ollama/OpenAI adaptörleri |
| `contracts/` | Ortak JSON şemaları ve `taxonomy.v1.json` |

## Kurulum

Gerekenler: .NET 10 SDK, MySQL 8, GitHub App (Checks: write, Pull requests: read, Issues: write, Contents: read).

Gizli değerleri `appsettings.json` içine yazmayın; user-secrets veya ortam değişkeni kullanın:

```bash
dotnet user-secrets --project src/ReviewBot.Api set "ConnectionStrings:ReviewBot" "<mysql-bağlantı-dizesi>"
```

```bash
dotnet user-secrets --project src/ReviewBot.Api set "GitHub:WebhookSecret" "<webhook-secret>"
```

Worker için aynı bağlantı dizesi ve GitHub App bilgileri (`GitHub:ClientId`, `GitHub:PrivateKeyPath`) gerekir.

Çalışma raporundaki ortam değişkeni adları da desteklenir. Aynı anahtar config'te zaten tanımlıysa ortam değişkeni onu ezmez:

| Ortam değişkeni | Config anahtarı |
|---|---|
| `MYSQL_CONNECTION_STRING` | `ConnectionStrings:ReviewBot` |
| `GITHUB_WEBHOOK_SECRET` | `GitHub:WebhookSecret` |
| `GITHUB_APP_ID` | `GitHub:ClientId` (GitHub, App ID veya Client ID kabul eder) |
| `GITHUB_APP_PRIVATE_KEY` | `GitHub:PrivateKey` (PEM içeriği; `GitHub:PrivateKeyPath` yerine kullanılabilir) |
| `OPENAI_API_KEY` | `OpenAI:ApiKey` |
| `APP_PUBLIC_URL` | `Worker:ReviewDetailsUrlTemplate` = `{APP_PUBLIC_URL}/reviews/{reviewId}` |

Açılış kontrolleri ve güvenlik ayarları:

- API, `GitHub:WebhookSecret` olmadan başlamaz. Worker da bağlantı dizesi, GitHub App kimliği ve anahtarı ile seçili sağlayıcının ayarları (`ollama` için `Ollama:Model`, `openai` için `OpenAI:Model` ve `OpenAI:ApiKey`) eksikse başlamaz; hata mesajında yalnızca eksik anahtarların adı yazar.
- `GitHub:AllowedRepositories`: incelenecek repository listesi, örneğin `["octo/repo", "team/*"]`. Boşsa App'in kurulu olduğu her repo incelenir; listede olmayan repolardan gelen olaylar 202 `ignored` ile yanıtlanır.
- `GitHub:MaxWebhookPayloadBytes`: webhook gövdesi sınırı. Varsayılan 25 MB, yani GitHub'ın üst sınırı; aşılırsa 413 döner.

Veritabanı şeması:

```bash
dotnet ef database update --project src/ReviewBot.Infrastructure --startup-project src/ReviewBot.Api
```

## Worker yapılandırması

| Anahtar | Varsayılan | Açıklama |
|---|---|---|
| `Analysis:Provider` | `ollama` | `ollama`, `openai` veya `mock` (LLM'siz, deterministik demo) |
| `Analysis:MinConfidence` | `0.5` | Bu güvenin altındaki bulgular atılır |
| `Analysis:MaxFindings` | `50` | Bir incelemedeki en fazla bulgu |
| `Analysis:StrictMode` | `false` | `true` ise geçersiz bulgu tüm sonucu reddeder |
| `Analysis:MaxChunkChars` | `24000` | Diff bu boyuttan büyükse hunk sınırlarında parçalanır |
| `OpenAI:Model` / `OpenAI:ApiKey` | — | OpenAI sağlayıcısı için; anahtar `OPENAI_API_KEY` ortam değişkeninden de okunur |
| `Worker:LeaseMinutes` | `5` | Kuyruk kilidi süresi (heartbeat ile yenilenir) |
| `Worker:MaxAttempts` | `3` | Geçici hatalarda en fazla deneme |
| `Worker:BaseRetryDelaySeconds` | `30` | Üstel backoff başlangıcı (jitter'lı) |
| `Worker:ReviewDetailsUrlTemplate` | — | Check Run "details" bağlantısı, örn. `https://app/reviews/{reviewId}`; boşsa PR adresi kullanılır |

> `ollama` ve `openai` sağlayıcıları `prompts/10-taxonomy.md`, `prompts/20-output-schema.md` ve `prompts/languages/*.md` dosyalarına ihtiyaç duyar. Bu dosyalar eklenene kadar inceleme `CONFIGURATION_ERROR` ile başarısız olur; uçtan uca deneme için `Analysis:Provider=mock` kullanın.

## Metrikler

Worker, `ReviewBot.Worker` adlı Meter ile şu metrikleri üretir:

- `reviewbot.reviews.processed`
- `reviewbot.review.duration`
- `reviewbot.reviews.failures` (`error_code` etiketiyle)
- `reviewbot.analysis.latency`
- `reviewbot.analysis.tokens`
- `reviewbot.findings` (`severity` etiketiyle)

Ek bir paket gerekmeden izlemek için:

```bash
dotnet-counters monitor --name ReviewBot.Worker --counters ReviewBot.Worker
```

Loglar `reviewId`, `repository` ve `pullNumber` alanlarını taşır; webhook logları `deliveryId` ve `event` alanlarını taşır. Payload ve kaynak kod loglanmaz.

## Çalıştırma ve test

```bash
dotnet run --project src/ReviewBot.Api
```

```bash
dotnet run --project src/ReviewBot.Worker
```

```bash
dotnet test ReviewBot.sln
```

## API

- `GET /api/dashboard/summary|trends|categories?from=&to=` (varsayılan son 30 gün, en fazla 366 gün)
- `GET /api/dashboard/risky-files?limit=20`
- `GET /api/reviews?repository=owner/name&status=&severity=&language=&page=&pageSize=&sortBy=&sortDirection=`
- `GET /api/reviews/{reviewId}`
- `POST /api/findings/{findingId}/feedback` — `{ "label": "true_positive|false_positive|unsure", "reason": "..." }`

Hatalar `application/problem+json` olarak, `errorCode` alanıyla döner (`invalid_filter`, `review_not_found`, `finding_not_found`, `invalid_feedback`).
