# ReviewBot API sözleşmesi

Tüm JSON alanları camelCase, enum değerleri lowercase_snake_case kullanır.
Kimlikler UUID, zaman damgaları UTC ISO-8601 biçimindedir.
Örnek dosyalar sentetiktir; gerçek analiz veya veri kümesi sayılmaz.

## Endpointler

| Endpoint                                | Yanıt                       |
| --------------------------------------- | --------------------------- |
| GET /api/dashboard/summary              | DashboardSummaryResponse    |
| GET /api/dashboard/trends               | DashboardTrendsResponse     |
| GET /api/dashboard/categories           | DashboardCategoriesResponse |
| GET /api/dashboard/risky-files          | RiskyFilesResponse          |
| GET /api/reviews                        | ReviewListResponse          |
| GET /api/reviews/{reviewId}             | ReviewDetailResponse        |
| POST /api/findings/{findingId}/feedback | FindingFeedbackResponse     |

Dashboard summary, trends ve categories için `from` ve `to` UTC ISO-8601
sorgu parametreleridir. Aralık `[from, to)` biçimindedir: başlangıç dahil,
bitiş hariç. Parametre verilmezse son 30 gün kullanılır.

Trends, aralıktaki her UTC günü için bir nokta döndürür; veri olmayan günün
sayıları sıfırdır. Categories ve severities bulgu sayısıdır. Languages,
incelenen değişmiş dosya sayısıdır; çok dilli bir PR birden çok dile katkı
yapabilir.

Risky-files için `limit` varsayılan 20, en fazla 100'dür. Sadece açık ve
sonraki incelemeyle kapanışı henüz doğrulanmamış bulgular sayılır. Risk skoru:
`min(100, 10*critical + 5*high + 2*medium + low)`; info skora katkı yapmaz.
Sonuçlar skora göre azalan sıradadır.

Summary içindeki `openHighRiskFindings`, sorgu aralığından bağımsız olarak
şu anda açık olan critical ve high bulguların sayısıdır.
`falsePositiveRate = false_positive / (true_positive + false_positive)`.
Hiç doğrulanmış feedback yoksa oran null'dır.
`meanTimeToRemediateHours` yalnızca kapanışı sonraki incelemede doğrulanmış
bulgulardan hesaplanır; böyle bulgu yoksa null'dır.
`averageReviewDurationMs`, tamamlanan/kısmi incelemelerin oluşturulmasından
sonuçlanmasına kadar geçen sürenin ortalamasıdır.

## Review listesi

GET /api/reviews: `page` varsayılan 1; `pageSize` varsayılan 20, en fazla 100.
İsteğe bağlı filtreler: `repository=owner/name`, `language`, `severity`,
`status`, `from`, `to`. Severity filtresi, belirtilen seviyede en az bir
bulgusu olan incelemeleri seçer. `sortBy`: createdAt, completedAt veya
findingCount; `sortDirection`: asc veya desc. Varsayılan createdAt desc.

queued/running incelemede findingCount ve result null'dır. Tamamlanmış temiz
incelemede findingCount 0, result.findings [] olur. partial sonucunda
result.warnings boş olamaz. failed incelemede result null, errorCode doludur.
Bulgu içeren sonuçtaki findingId feedback için kullanılır.

## Feedback ve hata

POST /api/findings/{findingId}/feedback gövdesi:
`{"label":"true_positive","reason":"Kısa açıklama"}`.
Label: true_positive, false_positive veya unsure. Reason null olabilir;
doluysa en fazla 500 karakterdir. Aynı label ve reason tekrar gönderilirse
mevcut kayıt ve updatedAt değişmeden döner.

Hatalar application/problem+json biçiminde ProblemDetails döner.
`errorCode` kararlı bir ek alandır. Örnek kodlar: review_not_found,
finding_not_found, invalid_filter, invalid_feedback, analysis_unavailable.
İstemci yalnızca HTTP durum koduna değil, errorCode'a da bakar.

Evaluation ekranının verisi Kişi 2'nin ölçüm hattından üretilir ve
`wwwroot/data/evaluation-metrics.json` üzerinden sunulur. Veri henüz yoksa
arayüz bunu boş durum olarak gösterir.
