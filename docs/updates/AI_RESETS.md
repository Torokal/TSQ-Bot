# TSQ Bot Updates — yapay zekâ limit resetleri (Codex, Claude, Antigravity)

OpenAI Codex, Anthropic Claude ve Google Antigravity için duyurulan **ek limit resetlerini** (otomatik reset ve elle
kullanılan ücretsiz reset hakkı) mevcut Updates modülünün içinden, her olay için **bir kart** olarak bildirir. Ayrı modül,
poller, webhook, outbox veya servis yoktur; ortak işleyiş için bkz. [TSQ_UPDATES.md](TSQ_UPDATES.md).

Kişisel kota izlenmez. Kart, okuyanın hesabının yenilendiğini söylemez; yalnızca **duyurulanı** söyler.

| Ürün | Anahtar | Kaynaktaki dal (A / B) | Kabul edilen hesaplar |
|---|---|---|---|
| OpenAI Codex | `codex-limits` | `codex` / `codex` | `thsottiaux`, `OpenAI`, `OpenAIDevs` |
| Anthropic Claude | `claude-limits` | `claude` / `claude` | `ClaudeDevs`, `claudeai`, `lydiahallie`, `bcherny` |
| Google Antigravity | `antigravity` | `antigravity` / `gemini` | `antigravity`, `_mohansolo` |

Üçü de varsayılan **kapalıdır**, ayrı ayrı açılır ve **yalnız kendi kanalına** gider: kanal seçilmeden açılamaz, ortak
güncelleme kanalına alınamaz, kanalı kaybolursa hiçbir şey gönderilmez.

## Kaynaklar

İkisi de bağımsız derleyicidir; OpenAI, Anthropic veya Google ile bağlantılı değildir. TSQ olayın **özgün duyuru
bağlantısını** gösterir, verinin kaynağını kartın altında adıyla yazar.

| | A — reset-tracker.com | B — claude-resets.com |
|---|---|---|
| Adresler (sabit) | `/api/v1/resets.json`; ön duyuru açıksa `/api/v1/status.json` | `/api/resets` |
| Verdiği | ürün, tür, özgün gönderi, ilişkili gönderiler, tamamlanma zamanı | tür, kapsam, planlar, son kullanım, koşullar, tekrar yazılmış metin |
| Önbellek | `ETag`, `max-age=300` → koşullu istek (304); bildirdiği süre dolmadan yeniden sorulmaz (en çok 30 dakika) | `no-store` → yalnızca aynı turda kullanılır |
| Tazelik | `checkedAt` 60 dakikadan eskiyse o turda **kullanılmaz** | dalın kendi tazelik alanı `fresh` değilse **kullanılmaz** |
| Lisans | ayrı bir lisans metni yayımlanmıyor; `summary` metni kopyalanmaz | CC BY 4.0, kaynak belirtilir (`/bot about` ve kart altı) |

Anahtar, oturum, çerez, yönlendirme takibi yok. Verideki bağlantılar hiçbir zaman istek adresi olmaz. X API'si, tarayıcı
otomasyonu veya dil modeli kullanılmaz; ham metin saklanmaz ve loglanmaz.

### Hesapların dayanağı (2026-12-26)

- **Resmî sayfadan bağlantılı / resmî sayfada adı geçen:** `OpenAI`, `OpenAIDevs` (openai.com, developers.openai.com),
  `claudeai` (claude.com), `ClaudeDevs` (Anthropic'in 2026-04-23 tarihli mühendislik yazısı), `antigravity`
  (antigravity.google).
- **Dolaylı dayanaklı çalışan hesapları:** `thsottiaux`, `_mohansolo`, `lydiahallie`, `bcherny`. Kişilerin görevi resmî
  sayfalarda doğrulandı; hesap adları basın haberleri ve GitHub profilleriyle eşleşiyor, ancak resmî bir sayfadan
  bağlantılı değil. Codex olaylarının tamamına yakını `thsottiaux`, Antigravity olaylarının tamamı `_mohansolo` hesabına
  dayanır.
- X profilleri okunamadı (HTTP 402); aşılmadı. Özgün gönderiler X üzerinde okunmadı: içerik bilgisi iki derleyiciye dayanır.
- Listede olmayan bir hesaba dayanan satır kullanılmaz ve "atlanan" sayılır.

## Ne bildirilir

| Aşama | Kartın söylediği |
|---|---|
| duyuruldu | "Reset duyuruldu" — hesaplara ulaştığı söylenmez. Yalnızca hemen beklenen reset; "yarın", "bu gece", gün veya tarih söyleyen duyuru bekletilir |
| dağıtım başladı | "Limitler/Kota yenileniyor" — kademeli |
| çoğu hesaba ulaştı | aynı başlık; tüm hesapları kapsadığının söylenmediği yazılır |
| tamamlandı | "Limitler/Kota yenilendi" |
| ücretsiz hak | "Ücretsiz reset hakkı" — kendiliğinden uygulanmaz; son kullanım, planlar ve koşullar varsa yazılır |

Aşama ilerledikçe **aynı mesaj sessizce düzenlenir**; yeni kart ve etiketleme olmaz. Bilinmeyen kapsam veya son tarih
**yazılmaz**, tahmin edilmez. İki kaynak farklı güçte konuşuyorsa **zayıf olan** esas alınır ("çoğu hesap", tamamlanma
saatinden önce gelir). Reset ve hak birlikte duyurulduysa ikisinin aşaması ayrı yazılır. Yalnızca gün olarak bilinen son
tarih **gün olarak** gösterilir ("kesin saat duyurulmadı") ve o günün Pasifik saatiyle bitişine kadar geçerli sayılır.

Metin yalnızca sabit kalıplarla, cümlecik cümlecik okunur (`ResetText`): söz, ileri tarih, koşul veya olumsuzluk taşıyan
cümlecik "yapıldı" sayılmaz; "haftalık limit sıfırlanmayacak" veya "gecikme için özür" iptal sayılmaz. Gecikmiş ama başlamış
reset iptal değildir; "resetting limits Friday" gibi kısa zaman söyleyişi ileri tarih sayılır. Reset dışında bir
şeyin (yeni model, düzeltme) "ulaştığını" söyleyen cümle reset kanıtı değildir. Kartta kaynaktan
gelen serbest metin bulunmaz: plan ve model adları sabit listelerden, zamanlar doğrulanmış alanlardan gelir. Kapsamdaki
bilinmeyen plan veya modeller adlandırılmaz, "ayrıntısı özgün duyuruda" diye belirtilir. Pasifik saatleri yaz saati dahil çevrilir; kartta Türkiye saati
gösterilir.

**Bekletilen veya gönderilmeyen satırlar** (`updates check`, `status`, `doctor` gösterir; kart üretmez):

| Kod | Anlamı |
|---|---|
| `planned_not_applied` | metin gelecekteki bir reseti anlatıyor |
| `only_considered` | metin yalnızca olasılıktan söz ediyor |
| `unclear_wording` | tek ve gözden geçirilmemiş kaynak, anlamı açık değil |
| `sources_disagree_kind` / `_stage` | kaynaklar tür veya iptal konusunda çelişiyor |
| `possible_duplicate` | öteki kaynağın 12 saat içindeki bir olayıyla aynı olabilir; ilişki kanıtlanırsa ona katılır. O kaynak o sırada okunamıyorsa da bekler |
| `possible_confirmation` | açık bir plan var; ilişki en fazla 3 saat beklenir |
| `completion_in_future` | kaynak tamamlanma için ileri bir saat veriyor; saatin geçmesi yetmez, kaynağın bunu doğrulaması gerekir |
| `unclear_deadline` | son tarih okunamıyor |
| `other_product` | Gemini dalındaki satır Antigravity'yi adıyla anmıyor |

## Kimlik ve tekrar önleme

Bir olay, özgün **gönderi kimliğiyle** tanınır; kaynağın kendi satır kimliği, sırası, metni veya adresi kimlik değildir. İki
kaynağın satırları yalnızca **kanıtlanmış** ilişkiyle birleşir (aynı gönderi veya "ilişkili gönderi" listesi). Yakın zaman,
benzer metin veya aynı yazar birleştirme nedeni değildir. Verilen kimlik sonraki turlarda değişmez; kaynaklardan biri
sonradan gelirse, sıra değişirse veya bot yeniden başlarsa ikinci kart çıkmaz. A satırını olayın daha yeni bir gönderisine
taşırsa (yalnızca duyurulmuş olayda 48, gerçekleştiği görülmüş olayda 18 saat içinde) kart aynı olayda kalır. B'nin söz
satırı ile gerçekleşme satırı yan yana durduğunda kart sözü değil gerçekleşmeyi izler.

Aynı gönderi iki reset anlatabilir ("çoğu tamam, ikincisi yarın"): ikincisi ancak kaynak ayrı bir tamamlanma zamanı veya
yeni bir gönderi verince ayrı olay olur. İptal, aynı gönderinin metninden veya kaynağın o olayla ilişkilendirdiği yeni
gönderiden okunur ve gönderilmiş kartı düzeltir; gerçekleştiği görülmüş bir reseti geri almaz. İptal edilmiş bir planın
satırı "duyuruldu" kartı üretmez; reset yine de olursa kendi kartını alır.

İlk geçerli okumada bütün geçmiş baseline'dır. Ürün açılmadan önce duyurulan bir olay sonradan da gönderilmez. İlk
görüldüğünde 24 saatten eski olan duyuru da geçmiştir; bot izlerken gerçekleştiği sonradan kanıtlanırsa haber sayılır.

## Seçenekler (`Updates:AiResets`)

| Ayar | Varsayılan | Etki |
|---|---|---|
| `Announcements` | `false` | Tarihi belli **planlanan** resetleri de bildirir ("Reset planlandı"). Gerçekleştiği duyurulunca aynı kart düzenlenir; saat geçti diye gerçekleşmiş sayılmaz; hedeften 24 saat sonra hâlâ doğrulanmadıysa kart "doğrulanmadı" olarak düzenlenir. Sonraki planlar bundan etkilenmez. |
| `Boosts` | `false` | Bitiş zamanı belli **geçici artışları** (ör. 2×) bildirir; reset denmez. "En fazla 2×" ve hesap koşulları kartta belirtilir; başlangıcı ileride olan artış bekletilir. |
| `PollIntervalMinutes` | `5` | 5–240 dakika. |

Ortam değişkeni: `TOROSQUAD_Updates__AiResets__Announcements=true`, `TOROSQUAD_Updates__AiResets__Boosts=true`. Seçenek
açılmadan önce duyurulmuş planlar ve artışlar geçmiştir. Seçenekler bütün ürünler için geçerlidir.

## İstek maliyeti

Tur bütün ürünler ve sunucular için ortaktır: turda **2** GET, ön duyuru açıksa **3**. Beş dakikada bir → saatte 24 (36),
günde 576 (864) istek; A'ya gidenlerin değişmeyeni 304'tür. Ürün veya sunucu sayısı isteği artırmaz. Yeniden başlatma tek
bir ek tam tur üretebilir. Hatalı adres 5 → 10 → 20 → 40 → 60 dakika aralıkla, `Retry-After` daha uzunsa ona uyularak
tekrar denenir; bekleme süresi saklandığı için yeniden başlatma onu kısaltmaz. Aynı sunucunun iki adresi birlikte bekler.

## Hata davranışı

- Bir kaynak bozuksa öteki yeterlidir; durum "kısmi" görünür, bozuk kaynağın adı ve nedeni `doctor`'da yazılır.
- İki kaynak da konuşamıyorsa tur **başarısızdır**; "yeni bir şey yok" sayılmaz, hiçbir olay silinmez.
- A yokken yalnızca B'de bulunan ve ertesi güne ait bir reseti anlatan satır, A dönene kadar bekler.
- Bozuk bir satır (geçersiz metin dahil) yalnızca kendisini düşürür. Ürün başına kaynak başına en yeni 60 satır okunur, 40'ı
  kullanılır; yanıtın uzunluğu turu uzatmaz.
- Ürün bir kaynaktan kaybolursa `doctor` o kaynağın ürün için **son iyi zamanını** göstermeyi sürdürür.
- Kuyrukta bekleyen kart gönderilmeden hemen önce yeniden hazırlanır: süresi geçmiş hak satırı çıkarılır; bütün haklar
  geçmişse kart gönderilmez.
- Kart silinmişse yerine yenisi konmaz. Aynı olay için ikinci mesaj yalnızca iki durumda ve bir kez çıkar: kanal **yalnızca
  planı** görmüşse ve o kart artık düzenlenemiyorsa (silindi, kanal değişti), ya da kart kaynaklar çeliştiği için
  gönderilmeden iptal edilmişse. Reseti göstermiş bir kartın ardından ikincisi gelmez.
- Discord'un reddettiği bir düzenleme her turda yinelenmez; yeni bir değişiklikte yeniden denenir. Kesinti yüzünden
  ulaşmayan düzenleme ise 24 saat içinde yeniden istenir.
- Plan kartının ulaşıp ulaşmadığı hiç öğrenilemediyse gerçekleşme tek bir yeni kartla bildirilir; belirsiz kalan kart zaten
  gerçekleşmeyi gösteriyorsa ikincisi gönderilmez.

## Kurulum (sahibinin onayıyla; bu sürümde uygulanmadı)

Hedef kanal kimliği **kodda, ayarlarda ve migration'da yoktur**; kullanıcı komutla seçer.

1. Modülün açık, `Updates:Mode=Live` ve **ortak** güncelleme kanalının seçili olduğunu doğrula (`islem:status`). Ortak kanal
   yoksa ürünler açılamaz; ortak kanalı yapay zekâ kanalı yapma.
2. Ürünler **kapalıyken** her biri için bir kez: `/tsq-admin modul:updates islem:game-channel`, ürünü ve
   `987667902280912926` kimlikli kanalı seç.
3. `islem:games`, `islem:status`, `islem:doctor` ve `islem:preview` ile kanalı ve izinleri kontrol et; sonra üç ürün için
   ayrı ayrı `islem:game-enable`.
4. İlk geçerli okumada geçmiş kart **gelmediğini**, sonraki gerçek resetin bir kez geldiğini gözle.

**Geri alma:** yalnızca ilgili ürün için `islem:game-disable`. Diğer oyunlar etkilenmez; kuyruktaki kart iptal edilir. Kod geri
alınırsa `UpdatesNotices` migration'ı kalabilir (eski sürüm iki yeni sütunla da çalışır) veya geri alınabilir.

## Veritabanı

Migration `UpdatesNotices` iki sütun ekler, veri dönüştürmez:

- `updates_source_state.ProviderState` (boş bırakılabilir, en çok 1000 karakter): kaynak başına son iyi zaman, bekleme süresi,
  seçeneklerin açıldığı an. Yeniden başlatmada `Retry-After` süresinin ve geçmiş sınırının korunması için gerekir.
- `updates_delivery.PlanCard` (varsayılan 0): kartın kanala yalnızca planı mı, gerçekleşmeyi de mi gösterdiği. İkinci kartı
  önlemek için gerekir.

Olayın normalize edilmiş bilgisi mevcut `Highlights` sütununda
tutulur. Mevcut oyunların satırları değişmez.

## Gerçek kaynaklarda gözlenen (2026-12-26 14:44 UTC, yerel ağ, salt-okuma)

`updates check --game …`, üçü de HTTP 200, iki kaynak da kullanılabilir:

| Ürün | A / B satırı | Kart olabilecek | Bekletilen / dışarıda | En yeni güvenilir olay (UTC) |
|---|---|---|---|---|
| `codex-limits` | 60 / 60 (okunan üst sınır) | 43 (kaynak başına en yeni 40 satır) | — | 2026-12-25 22:49, çoğu hesaba ulaştı |
| `claude-limits` | 17 / 17 | 17 | 1 `possible_duplicate` | 2026-12-21 19:45, ücretsiz hak, 25 Aralık 10:59 TSİ'ye kadar |
| `antigravity` | 7 / 19 (1 atlandı) | 14 | 1 `planned_not_applied`, 4 `other_product` | 2026-12-24 22:51, Gemini, dağıtım |

## Sınırlar

- Kapsam derleyicilerin gördüğü kadardır; A eksik olabileceğini kendisi belirtir. Kaynakta olmayan reset bildirilmez.
- Gecikme: derleyicinin kendi gecikmesi + en fazla bir yoklama aralığı.
- Belirsiz olan bekletilir; bu yüzden gerçek bir reset hiç bildirilmeyebilir. Yanlış kart, kaçan karttan kötü sayılır.
- İki kaynak aynı olayı ilişkisiz iki gönderiyle veriyorsa ikincisi `possible_duplicate` olarak bekler.
- `Announcements` kapalıyken takvim okunmaz. A ileri tarihli bir reseti gerçekleşmeden listeler ve B onu henüz
  anlatmıyorsa kart "Reset duyuruldu" der; gerçekleşme ayrı bir gönderiyle ve A ilişkiyi yazmadan önce gelirse kendi kartını
  alır.
- A bir gönderinin iki resetinden ilkini hiç listelememişse ve ikincisi 18 saat içinde olmuşsa yeni kart yerine ilk kart
  düzenlenir.
- İki durumda aynı olay için ikinci kart çıkabilir; ikisi de gerçek kayıtlarda görülmedi. (1) Bir dağıtımın iki gönderisini
  A ilişkilendirmiş, B ise yalnızca birincisini listelemişken A okunamaz olur ve B o sırada ikincisini de ekler. (2)
  `Announcements` açıkken A ileri tarihli reseti listeler ama takvimi o turda okunamaz. Bunları kapatmayı denedik: birincisi
  gerçek bir ilk reseti bildirilmeden bırakabiliyor, ikincisi seçenek sonradan açıldığında yeni çift kartlar üretiyordu.
- Çalışan hesaplarından dördünün dayanağı dolaylıdır (yukarıda).
- Railway ağından erişim ve gerçek Discord teslimi: **NOT_VERIFIED**. Durum: `IMPLEMENTED` + `TESTED_OFFLINE`.
