# ReviewBot ortak sözleşmeleri

Bu klasör backend, AI değerlendirmesi ve dashboard arasındaki JSON anlaşmasıdır.

- `taxonomy.v1.json`: izin verilen dil, kategori, severity, durum ve feedback değerleri.
- `schemas/`: AnalysisRequest ve ReviewResult yapıları.
- `examples/`: sentetik istek, sonuç ve dashboard/API yanıtları.
- `API.md`: endpointler, filtreler, hesaplama ve durum kuralları.

C# modelleri `src/ReviewBot.Contracts` içindedir. JSON alanları camelCase
biçimindedir. Kişi 2 mock arayüzü `examples/` dosyalarıyla geliştirebilir;
canlı API aynı alan adlarını döndürmelidir.

`reviewId` aynı inceleme için istek, sonuç, veritabanı, GitHub Check ve
dashboard boyunca korunur. `findingId` doğrulanan bulguya backend tarafından
verilir; modelden üretilmesi istenmez.

`startLine` ve `endLine` yeni dosyanın değişen diff satırlarına ait olmalıdır.
Şema nesnelerin yapısını tanımlar; gerçek diff satırı eşleşmesi, dosya yolu,
tekrarlı bulgular ve durum geçişleri backend tarafından ayrıca doğrulanacaktır.

Tamamlanmış temiz inceleme: `status=completed`, `findings=[]`, `warnings=[]`.
Kısmi inceleme: `status=partial`, açıklayıcı `warnings` içerir.
Başarısız inceleme: review detayında `result=null` ve `errorCode` bulunur.

Ölçülemeyen token veya süre değeri `null` olur; sebebi `measurementNote`
alanında açıklanır. Zaman damgaları UTC saklanır, arayüz yerel saate çevirir.

Örnekler tamamen sentetiktir; 10.000+ ham kayıt veya etiketli benchmark
sayımına dahil edilmez.

Alan ekleme, silme veya anlam değiştirme durumunda C# modeli, şema,
örnek JSON, testler ve Kişi 2'nin mock adaptörü birlikte güncellenir.
