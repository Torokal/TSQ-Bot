# TSQ Sor — yapay zekâ soru-cevap, sohbet hafızası ve kişi tanıma

Modül kimliği `sor` (`ToroSquad.Modules.Sor`). Varsayılan **kapalı**: `/modules enable sor`. Açıldıktan sonra normal
üyeler kullanabilir; yönetici kanal/rol sınırı koyabilir (`/tsq-admin modul:sor`).

## Komutlar

| Komut | Ne yapar |
|---|---|
| `/sor soru:<metin> [gizli:evet/hayır] [yeni:evet/hayır] [kisi:<üye>]` | Her konuda soru. `gizli:evet` cevabı yalnız sorana gösterir (varsayılan: kanalda). `yeni:evet` yeni sohbet başlatır, kalıcı notları silmez. `kisi` soru bir üyeyle ilgiliyse doğru kimliği seçer; o üyenin notlarına erişim yetkisi **vermez**. |
| `/hafizam` | Çağıranın bu sunucudaki kendi hafızası (özel ekran). |
| `/tsq-admin modul:sor islem:<işlem>` | `status`, `limits`, `context`, `allow-channel`, `remove-channel`, `allow-role`, `remove-role`, `usage`, `doctor` (Sunucuyu Yönet; servis tarafında `Authorize.Require`). |

Örnekler:

```
/sor soru:Strateji oyunlarını seviyorum, bana kısa cevap ver. Ne önerirsin?
/sor soru:Peki ikincisi?                      → aynı sohbet devam eder
/sor soru:Fotosentez nedir? yeni:evet         → yeni konu, tercihler korunur
/sor soru:Bunu gizli sorayım gizli:evet
/sor soru:Mert ne oynamayı sever? kisi:@Mert  → yalnız Mert'in paylaştığı notlar
/sor soru:Bunu unut: satranç notu
```

`/sor hafiza` gibi bir alt komut **yoktur**: Discord'da alt komut kullanan bir komutun kendisi çağrılamaz ("Using
subcommands or subcommand groups will make your base command unusable", discord-api-docs → Application Commands). Bu
yüzden `/sor soru:…` düz kalır ve hafıza ekranı ayrı `/hafizam` komutudur (adı mevcut komutlarla çakışmıyor).

Cevap kartı: küçük "TSQ Sor" başlığı, cevap ve sorunun kısa bir alıntısı (uzun soru tekrar basılmaz; model adı, token,
durum kodu, hafıza JSON'u gösterilmez). Her kartın altbilgisinde "🤖 Yapay zekâ tarafından oluşturuldu; hata içerebilir."
satırı vardır (kart sonradan düzenlenince de korunur). Web araştırmalı cevaplarda doğrulanmış kaynaklar son parçanın altında
"🌐 Kaynaklar" alanında gösterilir (bkz. [Otomatik web araştırması](#otomatik-web-araştırması)). Altında üç düğme vardır:

- **Devam et**: takip sorusu için form. Yalnız konuşmanın sahibi açabilir; başkasına "kendi /sor sorunu başlat" denir.
- **Yeni sohbet**: yeni soru formu. Eski konu ancak geçerli bir soru gönderildiğinde kapanır; formu kapatmak hiçbir şeyi
  değiştirmez. Görünürlük konuşmanınkiyle aynı kalır.
- **Hafızam**: her zaman **tıklayanın** kendi hafızasını yeni bir özel mesajda açar; mesaj sahibininkini asla açmaz.

Form (modal) düğmeye verilen **ilk** cevap olarak açılır: Discord'da MODAL bir etkileşimin ilk cevabı olmalıdır ve
MODAL_SUBMIT'e modal açılamaz (discord-api-docs → Receiving and Responding). Gönderilen form yeni bir etkileşim olarak
baştan doğrulanır (sahip, sunucu, kanal, görünürlük, modül kapısı).

## Akış (tek üretim isteği)

1. AI isteğinden **önce** ve yalnız kullanana görünür retler: boş/çok uzun soru, anahtar yok veya desteklenmeyen sağlayıcı
   ayarı, kanal/rol sınırı, bekleme süresi, üye/sunucu günlük sınırı, aynı sohbette süren üretim, eşzamanlılık dolu (istek
   ve kota harcanmaz), sağlayıcının istediği bekleme (429).
2. Discord'un 3 saniyesi içinde **son görünürlükle** defer (gizli → ephemeral). Görünürlük sonradan değişmez; gizli cevabı
   kanala çeviren bir yol yoktur. Etkileşim token'ı 15 dakika geçerlidir; Sor'un sohbet süreleri bundan bağımsızdır.
3. Kabul + kota rezervasyonu tek `BEGIN IMMEDIATE` işleminde: interaction ID benzersizdir (aynı olay ikinci üretim, çift
   kota veya çift kayıt üretmez), son günlük hakka gelen iki istekten yalnız biri geçer.
4. Bağlam seçimi (sahiplik ve kapsam **sorguda** uygulanır; yetkisiz bilgi modele hiç verilmez) ve sürümlerin kaydı.
5. **Tek** `chat/completions` isteği (resmî DeepSeek API'si). Uygulama soruya göre web araştırmasının gerekip gerekmediğine
   karar verir; gerekiyorsa aynı tek istek DeepSeek'in kendi arama aracıyla gider (ikinci model çağrısı yok). Hafıza
   çıkarma, sohbet özeti, reviewer, JSON tamiri, otomatik yeniden deneme veya yedek model yoktur. 429/zaman aşımı/5xx yeni
   istek veya model değişikliği başlatmaz.
6. Cevap ayrıştırılır, bekleyen sonuç olarak saklanır.
7. Teslimden önce sürüm kontrolü: soranın ve sorulan üyenin hafıza damgası/anahtarı, kullanılan her not, konuşma, modül
   kapısı ve kanal/rol erişimi. Arada silme, kapatma, paylaşımı geri alma olduysa cevap **gösterilmez** ("bayat").
8. Teslim: kart + düğmeler (gerekirse en fazla 2 devam mesajı, aynı görünürlükle). Discord reddederse cevap yeniden
   üretilmez, sohbete eklenmez, not kaydedilmez. Onaylanamayan teslimde bir kez orijinal cevaba bakılır.
9. Teslim doğrulandıktan sonra tek işlemde (idempotent, `Generated → Completed`): sürüm kontrolü tekrar, izinli not
   değişiklikleri, tur, eski turların budanması, not kullanım kayıtları, sayaçlar. **"🧠 1 not kaydedildi"** satırı yalnız
   bu yazım başarılıysa uygulama tarafından eklenir; model "kaydettim" diyemez. Teslimden sonra DB hatası olursa kayıt
   adımı (AI çağrısı olmadan) en fazla iki kez denenir; Discord ile veritabanı arasında atomik işlem veya uçtan uca
   exactly-once garantisi **yoktur**.

## Cevap sözleşmesi

`response_format` (JSON/şema modu) gönderilmez. Model önce yalnız
cevabı düz metin yazar; üye son mesajında kendisi hakkında kalıcı bir şey söylediyse ardından `<<<HAFIZA>>>` ve tek
satırlık `{"memory":[{"op":"add|update|forget","kind":"…","text":"…","evidence":"…","target":"…"}]}` gelir. Çıktı bütçesi
(1.200 token) cevap ve önerileri birlikte kapsar. Gramer (`SorAnswerFormat`):

| Durum | Sonuç |
|---|---|
| Ayıraç kod bloğu dışında ve ondan sonra ya metnin sonuna kadar yalnız boşluk var ya da ilk boşluk dışı karakter `{` veya ``` | **Protokol ayıracı**: cevap orada biter, sonrası hafıza bloğudur ve hiç gösterilmez |
| Ayıraç metnin ortasında (ardından boşluk + normal metin gelir), alıntıda veya kod örneğinde | Cevabın parçası; `‹‹‹HAFIZA›››` olarak etkisizleştirilip gösterilir (cevap kesilmez). Örnek: "Bu örnekte <<<HAFIZA>>> ifadesi bir ayıraç adıdır. …" `stop` ile tamamı gösterilir, `length` ile protokol ayıracı olmadığı için **eksik** sayılır |
| Blok: tek JSON nesnesi (isteğe bağlı ``` içinde), `memory` dizisi | Bilinmeyen alanlar yok sayılır; ilk 3 geçerli öğe alınır |
| Blokta ikinci ayıraç, JSON sonrası metin, bozuk/kesik JSON, 4.000 karakterden uzun blok | Öneri yok; cevap gösterilir |
| `finish_reason=length` + protokol ayıracı var | Cevap ayıraçtan önce bittiği için gösterilir; blok atılır |
| `finish_reason=length` + ayıraç yok | **Eksik** (`Truncated`): gösterilmez, kotadan düşer |
| Ayıraçtan önce metin yok / yalnız hafıza bölümü / boş içerik | **Boş**: gösterilmez |
| Sağlayıcı boş içerik veya geçersiz gövde döndü | `EmptyOutput` / `InvalidResponse`: gösterilmez |
| Üye sorusunda ayıraç | Prompta girmeden etkisizleştirilir (`SorText.Inert`), model bunu protokol sanmaz |

Hiçbir durumda ikinci istek, JSON tamiri veya gizli yeniden deneme yapılmaz; ayıraç ve hafıza JSON'u hata yolundan da
Discord'a gitmez.

## Kimlik

- Kalıcı kimlik **(GuildId, UserId)**: ad değişince hafıza devam eder, aynı adlı iki kişi birleşmez, aynı hesabın başka
  sunucudaki hafızası ayrı kalır. Kimlik ve roller interaction'dan gelir; model çıktısından hiçbir kimlik/kapsam alınmaz.
- Konuşma: sahip + kanal/thread + görünürlük + durum. Başka üyenin sorusu bu geçmişe eklenmez; sahte bir konuşma ID'si
  (düğme) sahibi olmayan kişiye başkasının geçmişini açmaz.
- Görünen ad interaction'dan; `kisi` seçeneği veya sorudaki ilk ham `<@id>` için **tek** üye çözümlemesi (REST). Üye
  listesi indirilmez, presence izlenmez, yeni intent yok (gateway: yalnız Guilds). Modele Discord ID'si gitmez; adlar ve
  bahsedilen üye "B" olarak, veri bloğunda verilir. Yalnız adıyla anılan belirsiz biri için model tahmin etmez,
  `kisi`/etiket ister.

## Hafıza

### Kısa sohbet

Yalnız `/sor` soru-cevapları; kullanıcı ve asistan rolleri ayrı mesajlar olarak gönderilir (asistanın iddiası üyenin
beyanı sayılmaz). Bağlamda en fazla **8** tamamlanmış çift + yaklaşık **6.000** token girdi bütçesi (kesin tokenizer yok:
3 karakter/token muhafazakâr tahmin; önce en eski turlar, sonra en az ilgili notlar çıkarılır). **60 dakika**
hareketsizlikte yeni sohbet; sohbetler son etkinlikten **24 saat** sonra silinir. Yeni tur yazılırken eski turlar silinir
(veritabanında 8'den fazla birikmez). Uzun sohbet ayrıca özetlenmez.

### Kalıcı notlar

Üyenin **kendisi hakkında** doğrudan söylediği kısa bilgiler: hitap, kısa/ayrıntılı cevap tercihi, oyun, hobi, ilgi alanı,
devam eden hedef, kalıcı tercih. En fazla **30** not, not başına **240** karakter; istek başına en fazla **6** not.
Seçim deterministiktir (`SorPrompt.Rank`) ve **kapsam süzgecinden sonra** (veritabanı sorgusu) yapılır: önce hitap ve
cevap tarzı, sonra soruyla ortak içerik kelimesi (Türkçe ekler için ilk dört harf) daha çok olan, sonra en son
güncellenen, sonra büyük ID. Rastgele seçim veya embedding yok; ilgili eski bir tercih, ilgisiz yeni notların önüne geçer.
Sorulan başka üyenin paylaşılmış notları bu altı notun en fazla üçünü alır. Bir istek en fazla **bir** başka üyeyi
(`kisi` veya sorudaki ilk etiket) kapsar.

Uygulamanın kuralları (model yalnız önerir):

- Dayanak (`evidence`) üyenin **o anki** mesajından birebir alıntı olmalı; eski turlardan yeniden çıkarım yapılmaz.
- Birebir alıntı tek başına öz-beyan değildir. Yüzeysel ve **muhafazakâr** ek denetimler (`SorMemoryRules`) şüpheli
  öneriyi kaydetmez:

  | Örnek | Ret |
  |---|---|
  | "Mert, ‘Ben strateji oyunlarını seviyorum’ dedi." | `Quoted` (dayanağın cümlesinde tırnak/‘…’ veya "dedi/diyor/söyledi…") |
  | "Farz et C# biliyorum." | `Hypothetical` ("farz et, varsay, diyelim, rol yap, sanki…" mesajın herhangi bir yerinde) |
  | "Şakaydı; beni Galatasaraylı diye kaydetme." | `NotToBeSaved` ("şaka, dalga geçiyorum, kaydetme, hatırlama…") |
  | Önceki iddiaya tek başına "aynen" | `Unsupported` (dayanak ile not arasında ortak içerik kelimesi yok) |
  | "kısa cevap istemiyorum" → "Kısa cevap istiyor." | `Negated` (olumsuz dayanak, olumlu not) |
  | "Strateji oyunları güzel bir tür." → oyun notu | `NotSelfStated` (oyun/hobi/ilgi/hedef/tercih için birinci tekil biçim yok) |

  "Artık kısa cevap istemiyorum; ayrıntılı anlat." mesajında `ayrıntılı anlat` dayanağıyla cevap tarzı güncellemesi
  geçer (hitap ve cevap tarzı bota yönelik istek olabileceği için birinci tekil biçim aranmaz). Bunlar Türkçe için birkaç
  kalıptır; anlamın tamamını çözmez, yanlış bir adayı her zaman yakalayamaz ve bazı doğru adayları da reddedebilir.
  Belirsiz aday kaydedilmez; ikinci bir model çağrısı yapılmaz. Gerçek modelin hatırlama kalitesi çevrimdışı
  fixture'larla **doğrulanamaz**.
- Parola, token, anahtar, kimlik/kart/hesap numarası, e-posta, telefon asla kaydedilmez (elle eklenen notlarda da).
- Sağlık, din, siyaset, cinsellik gibi hassas ayrıntılar otomatik kaydedilmez.
- Sorunun ilgili olduğu üyenin adını içeren öneri reddedilir; A'nın "B şunu sever" demesi B'nin hafızasını asla
  değiştirmez (sahip her zaman soran kişidir).
- Hitap ve cevap tarzı tek değerlidir: net yeni beyan eskisini günceller. Diğer türlerde aynı not tekrar yazılmaz; hafıza
  doluysa yeni not reddedilir (eski not rastgele silinmez) ve üyeye özel bilgi verilir.
- "Bunu hatırla" aynı kurallarla kaydedilir. "Bunu unut" tek nota kesin eşleşirse siler; birden fazla nota uyarsa hiçbir
  şey silinmez ve Hafızam'dan seçmesi için özel mesaj gider.

### Kapsamlar

| Kapsam | Nasıl oluşur | Kullanıldığı yer |
|---|---|---|
| 🔒 Yalnız bana özel | Gizli `/sor` ile öğrenilen notlar, Hafızam'dan elle eklenenler | Yalnız sahibinin gizli cevapları |
| #️⃣ Bu kanalda benim cevaplarımda | Kanal `/sor` ile öğrenilen notlar | Sahibinin **aynı kanal/thread**'deki kanal cevapları ve sahibinin gizli cevapları |
| 🌐 Sunucuda başkalarına da söylenebilir | Yalnız Hafızam'da, not bazında, önizleme + onayla | Sahibinin cevapları ve diğer üyelerin `kisi:`/etiketle sahibi hakkındaki soruları |

Herkese açık kanalda söylenmiş olmak sunucu geneli profil izni değildir; paylaşım her zaman ayrı ve açık bir eylemdir.
Başka biri hakkında soruda yalnız Discord'dan çözülen kimlik ve o kişinin paylaşılmış notları (hafızası açıksa)
kullanılır; özel notları ve konuşmaları yüklenmez, paylaşılmış bilgi yoksa kişilik/geçmiş uydurulmaz.

### Hafızam ekranı

Notlar ve kapsamları; not seçme → düzelt (form), sil, paylaş (önizleme) / paylaşımı geri al; not ekle; hafızayı aç/kapat;
"Sohbetlerimi ve hafızamı sil". Her işlemde not ID'si ve sürümü (rastgele damga) sunucuda sahip/sunucu/sürüm ile tekrar
denetlenir; 15 dakikadan eski ekran yeniden açılmalıdır. Tek ve açıkça seçilmiş bir notun silinmesi ikinci onay istemez.

- **Yeni sohbet**: yalnız konu geçmişini sıfırlar, notlar kalır.
- **Hafızayı kapat**: tüm notların okunması (paylaşılanlar dahil) ve yeni not yazılması durur; notlar silinmez, tekrar
  açılınca önceki paylaşım tercihleri geçerli olur; kısa sohbet devam eder. Eski turlara yansımış notlar dolaylı
  kullanılmasın diye üyenin mevcut sohbetleri sıfırlanır.
- **Sohbetlerimi ve hafızamı sil**: konuşmalar, turlar, notlar ve bekleyen içerikler silinir; tek kullanımlık, 5 dakikalık,
  üye + sunucu + işleme bağlı onay (`IConfirmationStore`). Günlük kullanım hakkını yenilemez (istek kayıtları yalnız sayı).
- **Bir not silinince** onu kullanan veya öğreten bütün konuşmalar (sahibininki dahil) silinir: not eski turlardan geri
  öğrenilemez. **Paylaşılan not değişince / paylaşım geri alınınca / silinince** onu kullanmış diğer üyelerin
  konuşmaları bütünüyle geçersizleştirilir (yalnız ilk tur değil). Düzeltilen paylaşılan not önizlenmediği için
  paylaşımdan çıkar.

## Yarış koruması

Üye ayarlarında, her notta ve her konuşmada rastgele bir **damga** vardır; her değişiklikte yenilenir. Silinip yeniden
oluşturulan bir kayıt yeni damga alır: eski bir istek bu yolla yeniden geçerli olamaz. İstek, başladığı damgaları
(soranın, sorulan üyenin, konuşmanın, kullanılan her notun) kaydeder; teslimden önce ve kayıt anında karşılaştırılır.
Model çağrısı hiçbir veritabanı işleminin içinde beklemez.

## Varsayılan ayarlar (ürün başlangıç ayarı; sağlayıcı kotası değildir)

| Ayar | Değer | Nerede değişir |
|---|---:|---|
| Üye bekleme süresi | 5 sn | `Sor:UserCooldownSeconds`, sunucu bazında `/tsq-admin … islem:limits` (0–3600) |
| Üye başına günlük üretim | 50 | `Sor:UserDailyLimit`, `limits` (1–500) |
| Sunucu başına günlük üretim | 1000 | `Sor:GuildDailyLimit`, `limits` (1–5000) |
| Eşzamanlı üretim (tüm sunuculardaki Sor çağrılarının toplamı; Özet ayrı) | 5 | `Sor:MaxConcurrentRequests` |
| Normal istek zaman aşımı (web'siz) | 25 sn | `Sor:RequestTimeoutSeconds` |
| Web araştırmalı istek zaman aşımı | 45 sn | `Sor:WebRequestTimeoutSeconds` |
| Otomatik web araştırması | açık | `Sor:WebSearchEnabled` (Railway: `TOROSQUAD_Sor__WebSearchEnabled`) |
| Soru uzunluğu | 4.000 karakter | `Sor:MaxQuestionLength` |
| Girdi bütçesi | ~6.000 token | `Sor:MaxInputTokens` |
| Çıktı bütçesi | 1.200 token | `Sor:MaxOutputTokens` |
| İstek başına not | 6 | `Sor:MaxMemoryItemsPerRequest` |
| Bağlamdaki tur | 8 | `Sor:MaxContextTurns`, `context` (0–8) |
| Yeni sohbet için hareketsizlik | 60 dk | `Sor:ConversationIdleMinutes`, `context` |
| Sohbet saklama | 24 saat | `Sor:HistoryRetentionHours`, `context` (yalnız kısaltılabilir) |
| Üye başına not / not uzunluğu | 30 / 240 | `Sor:MaxMemoryItems`, `Sor:MaxMemoryItemLength` |

Gün sınırı sunucunun `/setup` saat dilimine göredir (varsayılan Europe/Istanbul) ve yerel gece yarısı sıfırlanır. Kota ve
bekleme kalıcıdır (restart'ta sıfırlanmaz) ve yarışsız rezerve edilir. Bir etkileşim = bir istek = bir kota birimi; istek
içinde kaç web araması yapılırsa yapılsın fazladan kota düşmez. Kabul edilen her istek kotadan düşer (sağlayıcı hatası,
zaman aşımı ve kullanılamayan cevap dahil); yalnız AI isteğinden önce veritabanı hatasıyla biten istek geri bırakılır.
Eşzamanlılık sınırı (5) doluyken gelen altıncı soru hemen reddedilir: istek gönderilmez, kota düşmez.

`/tsq-admin … islem:limits` ile kaydedilmiş sunucu ayarları korunur; yeni ve daha büyük varsayılanlara **genişletilmez**.
Kayıtlı bir birleşim geçersizse yalnız **daraltılır** (üye sınırı sunucu sınırını, hareketsizlik süresi saklama süresini
aşamaz). Yönetici durum ekranı her sınır için değerin "sunucu ayarı" mı "varsayılan" mı olduğunu gösterir.

## Sağlayıcı ve model

- Sor ve Özet **resmî DeepSeek API'sini** doğrudan çağırır: `POST https://api.deepseek.com/chat/completions`, model
  `deepseek-flash`, başlık `Authorization: Bearer <DEEPSEEK_API_KEY>`. OpenCode Go kodu ve `x-opencode-session` başlığı
  tamamen kaldırıldı (`SorSession` yok). İki modül **tek** anahtarı paylaşır; yeni hesap veya başka ücretli servis yoktur.
- Anahtar yalnız yapılandırmadan okunur: Railway'de önek olmadan `DEEPSEEK_API_KEY` (ayrıca
  `TOROSQUAD_DEEPSEEK_API_KEY` veya Development user-secrets). `OPENCODE_GO_API_KEY` DeepSeek için **asla** okunmaz;
  geride kalırsa loglarda yine maskelenir ve canlı kontrolden sonra silinebilir.
- Paylaşılan katman `ToroSquad.Ai` (`DeepSeek`, `DeepSeekChatClient`, `DeepSeekApiKey`; TSQ'ya, EF'ye, Discord'a
  bağımlılığı yok): istek/cevap sözleşmesi, çağrı başına **tek** HTTP gönderimi, retry yok, yedek model yok, yönlendirme
  izlenmez, çerez yok, cevap en fazla 512 KiB, dürüst User-Agent `TSQBot/<sürüm> SorModule (+https://github.com/Torokal/TSQ-Bot)`.
  Anahtar yalnız son URI'nin tam olarak resmî uç nokta olduğu doğrulandıktan sonra eklenir. Özet'in promptları,
  kaynak/spoiler kuralları, rol/mesaj eşikleri, cooldown'ları ve legacy/grounded davranışı Özet modülünde kalır; Sor Özet'e
  referans vermez.
- Her istek: `thinking: {"type":"disabled"}` (API varsayılanı thinking açık olduğu için her zaman açıkça gönderilir),
  `safety_check: {"level":"high"}` (DeepSeek içerik denetimi), `stream: false`, `max_tokens` (Sor: 1200). **Hiç
  gönderilmez**: temperature, top_p, reasoning_effort, tool_choice, response_format, kullanıcı kimlikleri, oturum başlığı.
  Normal istek 25 sn, web araştırmalı istek 45 sn zaman aşımıyla çalışır. Üyeler ve yöneticiler modeli değiştiremez.
- Eski ayarlar (açılışta hiçbir zaman hata değildir): `Sor:BaseUrl` ve `Sor:Model` artık yalnız uyumluluk denetimidir.
  Boş veya resmî değer → sorun yok. Bilinen eski varsayılanlar (`https://opencode.ai/zen/go/v1/`, eğik çizgili/çizgisiz;
  `deepseek-v4.1-flash`, `glm-5.3-flash`) resmî uç noktaya/modele eşlenir ve **ayarın adını** (değerini değil) veren tek bir
  uyarı logu yazılır. Başka herhangi bir değer yalnız Sor'un AI yolunu kapatır: istek gönderilmez, anahtar gönderilmez;
  `/bot status` sağlığı ve `doctor` desteklenmeyen ayarın adını gösterir. `Temperature`, `TopP`, `ReasoningEffort` kabul
  edilir ama etkisizdir.
- Eşzamanlılık: paylaşılan katmanda (`ToroSquad.Ai`) sınırlayıcı **yoktur**. `SorThrottle` tüm sunuculardaki Sor
  çağrılarının toplamını 5 ile sınırlar; Özet kendi `SummaryThrottle` sınırlarıyla bundan bağımsız çalışır — bekleyen bir
  Sor çağrısı Özet'i durdurmaz. 429'dan sonra sağlayıcının Retry-After süresi (yoksa 30 sn, en fazla 1 saat) dolana kadar
  yeni istek gönderilmez. Bot, hesabın bütün tüketimini göremez; `usage` ekranı yalnız Sor'un kendi sayılarını gösterir.
  Dolar maliyeti hesaplanmaz.
- Link indirme (`deepseek_read_url`) veya başka araç yoktur; web araştırması yalnız aşağıdaki kurallarla ve yalnız
  DeepSeek'in kendi arama aracıyla yapılır. Model kaynak uyduramaz: gösterilen her kaynak uygulama tarafından doğrulanır.
  Kullanıcı mesajından komut, SQL, dosya işlemi, yönetici eylemi veya dış servis çağrısı çalıştırılmaz.

## Otomatik web araştırması

`Sor:WebSearchEnabled` (varsayılan **açık**). İki ayrı aşama vardır:

1. **Uygulama** (`SorWebPolicy`) soru başına, model veya ikinci bir istek olmadan, sorunun web aracına **uygun** olup
   olmadığına karar verir. Önce gizlilik denetimleri, sonra niyet.
2. Uygun sorularda isteğe DeepSeek'in `deepseek_web_search` aracı **sunulur**. Gerçekten arama yapıp yapmayacağına
   **DeepSeek** karar verir; araç `tool_choice` ile zorlanmaz (DeepSeek bunu zaten reddeder).

"Araç sunuldu" ile "arama yapıldı" ayrı şeylerdir; log ve teşhis beş durumu ayrı tutar (`webOutcome`): `not_offered`
(sunulmadı), `offered_unused` (sunuldu, arama yapılmadı), `search_failed` (arama denendi, hiçbiri tamamlanmadı),
`no_source` (arama tamamlandı ama kullanılabilir kaynak kalmadı), `sourced` (en az bir doğrulanmış kaynak gösterildi).

**Gizlilik önce gelir — bu sorulara araç asla sunulmaz** (neden kodu): `kisi` seçeneği (`member`); ham Discord etiketi veya
herhangi bir @ (`mention`); şifre, token, anahtar, e-posta, telefon, IBAN, uzun rakam dizisi, "telefon numarası", "ev adresi",
"özel/kişisel bilgi" (`private_data`); link veya alan adı (`link`); gizli bilgi kelimeleri (`secret`); DM, özel mesaj, özel
konuşma, sohbet geçmişi, profil (`private_chat`); hafıza istekleri — hatırla/hatırlıyor musun, unut, hafıza, "bana X de",
"adım…" (`memory`); kendisi hakkında sorular — ben kimim, hakkımda, "Hangi oyunları seviyorum?" gibi birinci tekil şimdiki
zamanla biten sorular (`personal`). Karışık bir soru ("Ben X, mail adresim …, güncel yamayı araştır") bütünüyle web dışı kalır:
kişisel veri aramalı modele hiç gitmez (soru, web aracı olmadan normal /sor isteğiyle cevaplanır).

**Niyet — sinyal aileleri** (örnek ezberi değil; Türkçe ekler, noktalama, büyük/küçük harf — Türkçe ve değişmez kurallarla —
ve şapkalı harfler normalize edilir, baştaki selam soruyu gizlemez). Güncel veri isteyenler (`fresh:*`, kaynaksız cevap
gösterilmez):

| Aile | Örnek kalıplar |
|---|---|
| `now` | bugün, şu an, güncel, hâlâ/halen, en yeni, bu sezon, latest, right now, still |
| `latest` | "son" + sürümü olan şey: son model, son yama, son sürüm, son maç, son transfer |
| `price` | fiyat, kur, döviz, dolar/euro/altın, kaç TL/dolar, bitcoin, kripto, borsa, indirim, kampanya, sale, discount |
| `score` | skor, maç sonucu, kaç kaç, kim kazandı, who won |
| `ranking` | sıralama, puan durumu/tablosu, klasman, ranking, leaderboard, standings |
| `status` | olay fiili + soru eki: çıktı/çıkardı mı, açıldı mı, başladı mı, ertelendi mi, çöktü mü; "sunucuları çalışıyor mu"; is X down, has X released |
| `schedule` | "ne zaman" + gelecek/süren zaman (çıkacak, başlıyor), bir sonraki maç/sezon/indirim, kaç gün kaldı, when does/will, next sale |
| `affiliation` | hangi takımda/kulüpte/şirkette, teknik direktörü/CEO'su kim, which team, who is the CEO |
| `year` | yakın bir yıl (geçen yıl veya sonrası) |

Güncel veri şart olmayanlar (`topic:*`, araç sunulur, aramasız cevap da gösterilir): `meta` — yama, patch, güncelleme,
sürüm, driver, haber, build, nerf, buff, meta, tier list, "en güçlü/en iyi … class/karakter", "oynanır mı" ("nasıl oynanır"
hariç); `research` — araştır, internette, search, look up.

Düz sohbet, şiir/yazı, matematik ("15 çarpı 38"), kod örneği ve zamansız tanımlar ("Fotosentez nedir?", "Osmanlı ne zaman
kuruldu?") bu sinyalleri taşımaz; araç sunulmaz (`no_signal`). Kabul listesi ve listede olmayan ek ifadeler
`SorWebTests` ve `SorWebHttpTests` içinde gerçek HTTP gövdesi üzerinden sınanır.

**Takip sorusu**: kısa bir takip ("Peki euro?", "Peki Tactician etkilendi mi?") aynı sohbetin bir önceki sorusu web'e
uygunsa onunla birlikte aranır. Önceki soru da aynı gizlilik denetimlerinden geçer; geçemezse gönderilmez ve takip tek başına
değerlendirilir. Önceki cevap ve daha eski turlar asla gönderilmez.

**Araç**: yalnız DeepSeek'in kendi `deepseek_web_search` aracı, seçeneksiz bildirilir; `tool_choice`, `deepseek_read_url`
veya ikinci model çağrısı yoktur. Web isteği her zaman thinking kapalı çalışır. Bir etkileşim, kaç arama yapılırsa yapılsın
tek istek ve tek kota birimidir; takip sorusu yeni bir sorudur ve yeni bir hak kullanır. Ayrı bir web kotası yoktur.

**Güvenli bağlam**: web isteği yalnız bugünün tarihini içeren bir web sistem promptu ve tek bir kullanıcı mesajı taşır
(etiketler değiştirilip etkisizleştirilir): soru; takipte önceki soru; üyenin cevap tarzı notundan türetilmiş **sabit** bir
cevap uzunluğu cümlesi (notun kendi kelimeleri değil); birinci tekil bir build sorusunda ("Benim build nerf yedi mi?",
"karakterim", "my build") ve soru kendi oyununu söylemiyorsa, üyenin **kendi oyun notlarından çıkarılan konu adları**.
**Asla**: ham not, geçmiş turlar, görünen adlar, Discord ID'leri, diğer notlar, başka üye.

**Nottan konu çıkarma** (`SorWebTopic`, model yok, oyun listesi yok): yalnız büyük harfle başlayan özel ad öbekleri alınır
(rakam ve "of/the/and" bağlayabilir; kesme işaretinden sonraki ek atılır: "2'de" → "2"). Atılanlar: cümle başındaki tek kelime
(hitap edilen ad, "Genellikle"), sorana ait ad, akraba/arkadaş kelimesinden sonra gelen ad, "ile/'le/'yla" ile biten veya
"adıyla/nickiyle/olarak" ile tanıtılan ad, gün/ay adları, baştaki alışkanlık kelimeleri ("Akşamları", "Her"), @, link, üç ve
daha fazla rakam ve gizli görünen her şey. Örnek: "Torokal, Path of Exile 2'de Permafrost Tactician oynuyor. Genellikle
akşamları arkadaşlarıyla oynuyor." → web isteğine giden satır:
`Oyun bağlamı (üyenin oyun notundan çıkarılan konu adları): Path of Exile 2, Permafrost Tactician`. Güvenli bir şey
kalmazsa nottan hiçbir şey gönderilmez. Notlar birden fazla oyunu gösteriyor ve soru hangisi olduğunu söylemiyorsa tahmin
edilmez: istek gönderilmeden "Hangi oyun ve build için soruyorsun?" sorulur ve kota hakkı iade edilir. Konusu kullanılan notlar
"kullanılan not" olarak kaydedilir: istek sürerken not silinir, değişir veya hafıza kapatılırsa cevap gösterilmez ve
kaydedilmez; silinen not sonraki sorularda geri gelmez.

Web cevapları hafıza önerisi üretmez (öneriler atılır, web içeriğindeki talimatlar hafızaya dokunamaz); modelin yazdığı
link/URL'ler web cevabından çıkarılır. `gizli:evet` web'i tek başına engellemez; gizli bir sorunun cevabı ve kaynakları da
gizli kalır.

**Kaynaklar**: bir kaynak yalnız şu koşulların hepsi sağlanırsa gösterilir (`SorCitations`):

- DeepSeek'in `url_citation` açıklaması (Unicode kod noktası aralıkları; C# UTF-16 indeksine çevrilir) bir URL'ye atıf yapar
  ve bu URL aynı isteğin `type=deepseek_web_search`, `kind=search`, `status=completed` olan bir aramasının `sources[]`
  listesindedir (URL ile eşlenir; başlık benzerliği, modelin "araştırdım" demesi, yazdığı URL, aracın sunulmuş olması veya
  kullanım sayacı tek başına kanıt değildir);
- atıf aralığı görünen cevabın içinde (`<<<HAFIZA>>>` ayracından önce) ve kod bloklarının dışındadır;
- atıf işareti Discord'a gerçekten gönderilen parçalarda kalmıştır (bölmede kesilen kuyruktaki atıfların kaynağı listelenmez);
- URL herkese açık HTTPS'tir: IP adresi yok, localhost/.local/.internal/.lan/home.arpa yok, kullanıcı bilgisi yok, açık port
  yok, gizli/imzalı sorgu parametresi yok (token, key, sig, signature, X-Amz-* …), en fazla 300 karakter.

En fazla 3 benzersiz kaynak, ilk atıf sırasıyla ¹²³ numaralanır; kartta son parçanın altında "🌐 Kaynaklar" alanında
`¹ [alan-adı](<url>)` satırlarıyla görünür. Geçmiş ve kayıt yalnız temiz cevabı tutar (işaret ve URL yok); arama sorguları,
snippet'ler, ham araç blokları ve reasoning alanları hiçbir yerde saklanmaz.

**Doğrulanmamış güncel bilgi**: soru güncel veri gerektiriyorsa (`fresh:*`) ve sonuç `sourced` değilse modelin cevabı
**gösterilmez ve geçmişe yazılmaz**; yerine kontrollü cevap gelir: "Güncel bilgiyi şu an doğrulayamadım." Güncel veri şart
olmayan (`topic:*`) bir soruda model arama yapmamışsa normal cevabı gösterilir.

**İlk kullanım notu**: üyeye ayrıca yalnız sorunun genel konusunun web'de arandığı; adının, notlarının ve sohbet geçmişinin
aramaya gönderilmediği söylenir.

**Loglar**: web bayrağı, neden kodu (`webReason`, ör. `fresh:status`, `private_data`), `webOutcome`, arama/atıf/gösterilen
kaynak sayıları (bkz. [Hata teşhisi](#hata-teşhisi)). Soru, cevap, arama sorguları ve URL'ler asla loglanmaz.

**Geri dönüş (yalnız web)**: Railway'de `TOROSQUAD_Sor__WebSearchEnabled=false` ve redeploy/restart. Hiçbir soruya web aracı
sunulmaz; normal cevaplar ve hafıza çalışmaya devam eder.

## Veri modeli ve saklama

| Tablo | İçerik | Saklama |
|---|---|---|
| `sor_guild_config` | izinli kanal/rol, sınır değerleri | sunucu purge'ü |
| `sor_user` | (sunucu, üye), hafıza açık/kapalı, ilk kullanım notu, damga | `/privacy delete`, purge |
| `sor_conversation` | sahip, kanal/thread, görünürlük, durum, damga, zamanlar | son etkinlikten 24 saat |
| `sor_turn` | teslim edilmiş soru-cevap (soru ≤ 4.000, cevap ≤ 12.000 karakter) | konuşmayla birlikte; en fazla 8 tur |
| `sor_memory_use` | konuşma ↔ kullanılan not | konuşmayla birlikte |
| `sor_memory` | sahip, tür, kısa metin, kapsam, kaynak kanal/konuşma/interaction ID'si, köken, sürüm, damga, zamanlar | üye silene, düzeltene, `/privacy delete` veya purge'e kadar |
| `sor_request` | interaction (benzersiz), gün, durum, hata sınıfı, izleme kodu, token sayıları; bekleyen cevap yalnız üretim ile kayıt arasında | bekleyen içerik en fazla 15 dk; kayıt 48 saat |
| `sor_guild_usage` | sunucu + gün toplamları (üye ID'si yok) | 35 gün |

Kaynak tur silindiğinde not CASCADE ile silinmez (yalnız asgari kaynak kimlikleri tutulur; ham kanıt metni veya ikinci
transcript arşivi yoktur). Temizlik (`SorCleanupWorker`, 10 dakikada bir) modül kapalıyken de çalışır: süresi dolan
konuşmalar, sonuç bekleyen eski istekler (restart'ta "üretiliyor" kalan istek **Unknown** olur — yeniden üretilmez, kotadan
düşmez), eski istek kayıtları ve eski günlük toplamlar. Özet'in transcript/prompt/yanıt saklamama sözleşmesi aynen
devam eder; Özet çıktıları, kanal geçmişleri ve diğer modüllerin kayıtları hafıza kaynağı değildir.

## `/privacy`

`IUserDataContributor` (`SorUserData`): export (ayarlar, notlar, konuşmalar + turlar, istek meta verisi), silme önizlemesi,
silme ve sunucu purge'ü — yalnız çağıran üye ve mevcut sunucu; modül kapalıyken de çalışır. Silme üyenin ayarlarını,
notlarını, konuşmalarını, turlarını ve istek kayıtlarını siler (bu yüzden kişisel günlük sayısı da gider); sunucu
toplamları üye ID'si taşımadığı için kalır ve sunucu sınırı silme yoluyla yenilenmez. Diğer üyelerin, bu üyenin paylaşılmış
notunu kullanmış konuşmaları geçersizleştirilir. Veritabanından silmek, daha önce Discord'a gönderilmiş cevapları,
sağlayıcıdaki veya yedeklerdeki kopyaları silmez.

## Discord teslimi

- Her gönderim, düzenleme ve follow-up `MentionPolicy.None` (allowed mentions boş); modelin yazdığı @everyone/@here ve
  kullanıcı/rol etiketleri bildirim üretmez.
- Tüm Discord çağrıları `SorInteractionResponder` üzerinden yapılır (`IDiscordInteraction` arayüzü; çağrı sırası ve
  payload'ı çevrimdışı testle gözlenir): ret ilk yanıt olarak ve gizli; defer son görünürlükle; cevap orijinal yanıtı
  düzenler; devam parçaları ve notlar aynı veya gizli görünürlükte follow-up'tır.
- Uzun cevap en fazla 3 parçaya (≤ 3.800 karakter, embed açıklaması 4.096) paragraf/satır sınırından bölünür; kod bloğu
  bölünürse kapatılıp aynı dille yeniden açılır, spoiler (`||`) bölünmez; sığmayan kısım "…" ile kesilir.
- Kanalda defer edildikten sonraki hata: orijinal cevap kısa, kişisel içerik taşımayan bir satırla kapanır, ayrıntı özel
  follow-up olarak gider. Gizli istekte ayrıntı doğrudan orijinal cevaptadır. Yükleniyor durumu açık bırakılmaz.

## Hata teşhisi

Üyeye kısa Türkçe açıklama ve `TS-XXXXXXXX` izleme kodu. Log satırı (yalnız kimlikler, kategoriler, sayılar ve süreler):

```
Sor [TS-…] <Outcome> guild=… private=… web=<true/false> webReason=<kod> webOutcome=<not_offered|offered_unused|search_failed|no_source|sourced> failure=<AiFailure> http=<status> provider=<kısa hata kodu> finish=… latencyMs=… in=… cached=… out=… reasoning=… safety=… searches=… failedSearches=… toolSearch=… toolFetch=… citations=… sources=…
```

Loglara **asla** girmez: soru, cevap, arama sorguları, URL'ler, sağlayıcının hata mesajları, `reasoning_content`, ret
ayrıntısı, istek/cevap gövdeleri, anahtar.

| Outcome / failure | Aşama | Anlamı |
|---|---|---|
| `NotConfigured` | yapılandırma | `DEEPSEEK_API_KEY` yok **veya** desteklenmeyen sağlayıcı ayarı (`Sor:BaseUrl`/`Sor:Model`); istek gönderilmez |
| `Provider` + `Unauthorized`/`Forbidden`/`Rejected` | yapılandırma/hesap | 401/403/diğer 4xx: anahtar, izin veya istek biçimi |
| `Provider` + `InsufficientBalance` | hesap | 402: sağlayıcı hesabının bakiyesi yetersiz (anahtar hatası değil); üyeye bakiye mesajı |
| `Provider` + `ContentRefused` | içerik denetimi | 400 "Content Exists Risk" veya `finish_reason=content_filter`; üyeye "içerik denetiminden geçmedi" mesajı |
| `Parse` + `Incomplete` | ayrıştırma | 200 ama normal bitmedi (gövdede hata nesnesi, `aborted`, `insufficient_system_resource`, bilinmeyen bitiş); boş cevap gibi "kullanılamadı" |
| `Provider` + `RateLimited` | sağlayıcı | 429 (Retry-After kadar bekleme) |
| `Provider` + `ServerError`/`Network` | sağlayıcı | 5xx veya bağlantı |
| `Timeout` | zaman aşımı | kullanım **bilinmiyor** olarak sayılır |
| `Parse:Empty`/`Parse:Truncated`, `InvalidResponse`/`EmptyOutput` | ayrıştırma | kullanılamaz/kesik cevap |
| `Stale` | sürüm | hafıza/erişim istek sırasında değişti |
| `Delivery:Failed`/`Delivery:Unknown` | teslim | Discord reddetti / doğrulanamadı |
| "database error …" | veritabanı | rezervasyon/bağlam/kayıt adımı |

Eşzamanlılık doluyken gelen soruya "TSQ Sor şu anda yoğun: aynı anda cevaplanabilecek soru sınırına ulaşıldı…" denir.

`/bot status` son sonucu (aşama, sınıf, HTTP, izleme kodu) ve desteklenmeyen sağlayıcı ayarının adını gösterir.

- `/tsq-admin modul:sor islem:status`: "DeepSeek resmî API", model, anahtar Tanımlı/Tanımsız (değeri asla), thinking, web
  açık/kapalı + zaman aşımları + başlangıçtan beri sayaçlar (web'li istek, arama, atıf), sınırlar ve kaynağı ("sunucu
  ayarı"/"varsayılan"), eşzamanlılık, sunucunun saat dilimine göre **bugünün** kullanımı (eskiden son kayıtlı günü
  gösteriyordu; düzeltildi), son isteğin sonucu/hata sınıfı/HTTP/izleme kodu.
- `/tsq-admin modul:sor islem:doctor`: anahtar tanımlı mı, sabit uç nokta (veya desteklenmeyen ayar), model/thinking/token/
  zaman aşımı/içerik denetimi, web açık/kapalı, eski/etkisiz ayarlar, tablolar. AI servisine veya internete **hiçbir istek
  göndermez**.
- `usage` son 7 günün toplamlarını ve hata sınıflarını gösterir.

Yönetim ekranları kimsenin sohbetini veya notunu göstermez.

## Teslim ve kayıt aralıkları

| Aralık | Davranış |
|---|---|
| AI döndü, Discord reddetti | `Failed`; tur ve not yok; özel bilgi; yeniden üretim yok |
| AI döndü, teslim doğrulanamadı | Orijinale bir kez bakılır; bulunamazsa `Unknown`; tur ve not yok |
| AI çalışırken / teslimden önce silme, kapatma, paylaşım daraltma | Damga değişir → `Discarded`; cevap gösterilmez |
| Teslim ile kayıt arasında silme | Cevap Discord'da kalır (daha önce görülmüş içeriğin geri alınması garanti edilemez); kayıtta damga kontrolü → tur ve not yazılmaz (`stale-after-delivery`) |
| Teslim sonrası DB hatası | Kayıt adımı en fazla 2 kez, modelsiz; olmazsa istek `Generated` kalır, 15 dk sonra temizlikte `Unknown` olur ve bekleyen içerik silinir; kotadan düşmüş kalır |
| "Kaydedildi" satırı düzenlemesi başarısız | Kayıt ve üretim tekrarlanmaz |
| Üretim sırasında restart | `Generating` istek en uzun zaman aşımı (45 sn, web) + 2 dk sonra temizlikte `Unknown`; yeni üretim yok, kota iade edilmez |
| Kullanıcı kaydı silinip yeniden oluşturuldu | Yeni rastgele damga: eski istek geçerli olmaz |

Discord'a gönderilmiş ve daha önce görülmüş içeriğin geri alınması garanti edilemez; Discord ile SQLite arasında atomiklik veya uçtan uca exactly-once
garantisi yoktur. Aynı interaction ikinci kez işlenmez (benzersiz anahtar), bir tur/not/kota iki kez kesinleşmez.

## Sağlayıcı kullanım koşulları (DeepSeek)

Sor ve Özet artık OpenCode Go üzerinden değil, resmî DeepSeek API'si üzerinden çalışır; önceki OpenCode Go koşulları
tartışması (Go'nun kodlama ajanlarına yönelik olması, "own internal use" hükmü) bu sağlayıcı için geçerli değildir ve
`docs/STATUS.md`'de geçmiş kayıt olarak durur. DeepSeek koşullarından bu modülleri doğrudan ilgilendirenler ve yaptıklarımız:

- **§8.1 — yapay zekâ çıktısının açıkça belirtilmesi**: çıktının yapay zekâ tarafından üretildiği ve hata içerebileceği son
  kullanıcıya açıkça söylenmelidir. Her `/sor` kartının altbilgisinde "🤖 Yapay zekâ tarafından oluşturuldu; hata
  içerebilir." satırı vardır (kart düzenlenince korunur); Özet'te başlığın hemen altında aynı uyarı satırı vardır.
- **§3.3 — kişisel verilerin işlenmesi hakkında son kullanıcıyı bilgilendirme**: [PRIVACY_AND_DATA.md](../PRIVACY_AND_DATA.md)
  Sor/Özet metninin DeepSeek'e (resmî API; DeepSeek'in kendi koşullarına göre işleme ve saklama) gittiğini, web
  araştırmasının DeepSeek içinde ve yalnız herkese açık konuyla yapıldığını ve neyin asla gönderilmediğini anlatır. Sor'un
  ilk kullanım notu da üyeye bunu kısaca söyler.
- Bot başka bir istemci gibi görünmez (dürüst User-Agent `SorModule`); her istekte DeepSeek içerik denetimi
  (`safety_check: high`) açıktır.

## Doğrulama durumu

Çevrimdışı testler: sahte sağlayıcı (betiklenmiş DeepSeek cevapları), gerçek SQLite, kontrol edilebilir saat, kayıt tutan
`IDiscordInteraction` (`tests/ToroSquad.Tests/**/Sor*`, `DeepSeekTransportTests`, `SorWebTests`, `SorWebFlowTests`).
Gerçek komut gövdesi (`SocketInteractionContext`) çevrimdışı çalıştırılamaz; testler yönlendirici + modül kapısını ve
adaptörün çağrılarını kapsar. DeepSeek geçişi, web araştırması ve kaynaklar **TESTED_OFFLINE**'dır: gerçek DeepSeek'e
hiçbir istek yapılmadı, hiçbir şey **VERIFIED_LIVE** değildir. Gerçek sağlayıcıyla cevap kalitesi, web kaynaklarının
kalitesi, kişilik, hatırlama kalitesi ve gecikme **denenmedi**; Discord'da canlı akış (defer, modal, düğmeler, ephemeral
paneller, görünüm) **gözlenmedi**.

## Canlıya hazırlık

### 10.1 Anahtar

- `DEEPSEEK_API_KEY`'i **sahip** Railway'e kendisi girer; değer stdin'den okunur, sohbette veya komut satırı argümanında
  asla yazılmaz:

  ```
  railway variable set DEEPSEEK_API_KEY --stdin --skip-deploys
  ```

- Tek anahtar Sor ve Özet tarafından paylaşılır. Bot geliştiricisi hesap açmaz, anahtar üretmez, anahtar değerini görmez
  veya taşımaz.

### 10.2 Dağıtım

- Merge ve deploy yalnız **sahip onayıyla** yapılır.
- Migration gerekmez: şema değişikliği yoktur.
- Discord komut senkronizasyonu gerekmez: komut biçimleri değişmedi.

### 10.3 Duman testi

1. `/tsq-admin modul:sor islem:doctor`: anahtar tanımlı, sabit uç nokta, desteklenmeyen ayar yok.
2. `/tsq-admin modul:sor islem:status`: "DeepSeek resmî API", model `deepseek-flash`, anahtar Tanımlı, web açık.
3. Web gerektirmeyen bir `/sor` sorusu (ör. genel bir bilgi sorusu): cevap ve "🤖 Yapay zekâ tarafından oluşturuldu" altbilgisi.
4. Bir web sorusu, ör. "Dolar bugün kaç TL?": "🌐 Kaynaklar" alanı (¹²³) ile cevap, ya da doğrulanmış kaynak yoksa yalnız
   "Güncel bilgiyi şu an doğrulayamadım." kontrollü cevabı; ikisinde de yapay zekâ altbilgisi. Logda `webOutcome` aracın
   sunulup sunulmadığını ve gerçekten arama yapılıp yapılmadığını ayrı gösterir.
5. Bir `/ozetle`: başlığın altında yapay zekâ uyarı satırı.
6. Bu sırada loglarda yalnız hata sınıflarına bakılır (`failure=`, `http=`, `web=`, `sources=`); içerik loglanmaz.

### 10.4 Gözlem

İlk gün: sağlayıcı hataları, 402 (bakiye) ve 429, içerik denetimi retleri (`ContentRefused`), web'li isteklerin payı
(`status` sayaçları) ve `usage` ekranındaki token kullanımı.

### 10.5 Geri dönüş

- **Yalnız web**: Railway'de `TOROSQUAD_Sor__WebSearchEnabled=false` ve redeploy/restart. Normal cevaplar ve hafıza
  çalışmaya devam eder.
- **Tam geri dönüş**: önceki `main` derlemesini yeniden dağıtmak. O derleme yeniden `OPENCODE_GO_API_KEY` ister; bu yüzden
  eski değişken canlı kontrol tamamlanana kadar silinmemelidir.

### Üye duyurusu (sahip isterse paylaşabilir)

> **TSQ Sor güncellendi** 🤖
> - Güncel bilgi gereken sorularda (kur, fiyat, skor, yama notu…) Sor artık internete bakıp cevap veriyor ve kullandığı
>   kaynakları cevabın altında gösteriyor.
> - Her cevapta "Yapay zekâ tarafından oluşturuldu; hata içerebilir." etiketi var: önemli bilgileri kaynağından kontrol et.
> - Yeni sınırlar: kişi başına günde 50 soru, sunucuda günde toplam 1000 soru, sorular arasında 5 saniye bekleme.
> - Gizlilik: internette yalnız sorunun konusu aranır; adın, notların ve sohbet geçmişin aramaya asla gönderilmez.
