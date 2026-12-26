# TSQ Bot Updates — oyun güncelleme bildirimleri

Ayrı modül (`updates`, `src/ToroSquad.Modules.Updates`). Takip edilen bir oyun **resmî bir güncelleme / yama notu**
yayımladığında yapılandırılmış **tek** güncelleme kanalına, her güncelleme için **bir kez**, sade bir kart gönderir. Elle
güncelleme veya bağlantı girişi yoktur.

Varsayılan **kapalıdır**: `Updates:Mode=Off` (kaynak isteği yok), her sunucuda modül kapısı kapalı
(`/modules enable updates`), kanal seçilmemiş ve **hiçbir oyun açık değil**. Dördü de sağlanmadan hiçbir şey gönderilmez.

## Desteklenen oyunlar ve sağlayıcılar

| Oyun | Anahtar | Sağlayıcı | Sağlayıcıdaki kimlik | Sınıflandırıcı |
|---|---|---|---|---|
| Counter-Strike 2 | `cs2` | Steam (`steam`) | AppID `730` | `Cs2UpdateClassifier` |
| Deadlock | `deadlock` | Steam (`steam`) | AppID `1422450` | `DeadlockUpdateClassifier` |
| Path of Exile 2 | `poe2` | All Patch Notes RSS (`allpatchnotes`) | `path-of-exile-2` | `PathOfExile2UpdateClassifier` |
| World of Warcraft: Forever | `wow-forever` | Blizzard forumu (`blizzard`) | forum kategorileri `347,352` (ayar) | `WowForeverUpdateClassifier` |

Aynı modül, aynı kurallarla üç yapay zekâ ürününün **limit resetlerini** de izler (`codex-limits`, `claude-limits`,
`antigravity`; sağlayıcı `ai-resets`). Bunlar yalnız kendi kanalına gider: [AI_RESETS.md](AI_RESETS.md).

Yalnızca gerçekten uygulanan oyunlar listelenir; arayüzde yer tutucu oyun yoktur. Her oyun sunucuda ayrı açılır.

## Genel mimari

```
Steam HTTP cevabı ─► SteamNewsParser ─► GameUpdateCandidate (normalize) ─► oyunun sınıflandırıcısı
                                                                               │
                          UpdatesPlanner ◄─────────────────────────────────────┘
                          tek SQLite transaction: duyurular + kaynak durumu + teslim kayıtları + outbox
                                   │
                          OutboxProcessor ─► UpdatesDeliveryPolicy (mod / kanal / duraklatma / oyun) ─► Discord
```

- **Oyun** bir `GameUpdateDefinition` kaydıdır: anahtar, ad, sağlayıcı, sağlayıcıdaki kimlik, sınıflandırıcı.
- **Sağlayıcı** bir `IGameUpdateProvider`'dır: yalnızca okur; sunucuları, outbox'ı ve Discord'u görmez.
- **Sınıflandırıcı** bir `IGameUpdateClassifier`'dır: saf fonksiyon (I/O ve saat yok).
- Alan modeli, planlayıcı, kalıcılık ve komutlar Steam'e veya CS2'ye özgü hiçbir tipi görmez; sağlayıcı DTO'ları
  renderer'a ulaşmaz (`UpdatesArchitectureTests`).

Yeni bir **Steam oyunu** eklemek: `Domain/Games/` altına bir tanım + sınıflandırıcı ve `UpdatesModule`'de tek satır kayıt.
Yeni bir **sağlayıcı** eklemek: `Providers/` altına bir `IGameUpdateProvider` ve kayıt; Steam kodu ve planlayıcı
değişmez. Testler bunu uydurma ikinci bir oyun + sağlayıcıyla kanıtlar. Kayıt hatası (yinelenen anahtar, kayıtsız
sağlayıcı, geçersiz anahtar) başlangıç hatasıdır.

## Kaynak: Steam Web API (ISteamNews)

| | |
|---|---|
| Uç nokta | `GET https://api.steampowered.com/ISteamNews/GetNewsForApp/v2/` (sabit adres; kullanıcı URL'si yok) |
| Parametreler | `appid=730`, `count=20` (`Updates:ItemsPerRequest`), `maxlength=0`, `feeds=steam_community_announcements`, `format=json` |
| API anahtarı | **Gerekmez.** Authorization başlığı, çerez, Steam girişi veya kimlik bilgisi yok |
| Kullanılmayan | `ISteamNews/GetNewsForAppAuthed` (`partner.steam-api.com`, yayıncı anahtarı ister) — hiç çağrılmaz |
| Resmî doküman | <https://partner.steamgames.com/doc/webapi/ISteamNews> ve API'nin kendi yöntem listesi `ISteamWebAPIUtil/GetSupportedAPIList` (okundu: 2026-10-05) |

İstek: `GET`, iletişim bilgili User-Agent (`TSQBot/… UpdatesModule (+https://github.com/Torokal/TSQ-Bot)`), gzip/br,
**yönlendirme takip edilmez** (3xx = hata), gövde sınırı (2 MiB), 15 sn zaman aşımı, satır içi yeniden deneme yok. Sorguya
yalnızca oyunun sayısal AppID'si ve sınırlı `count` girer.

`maxlength=0` tam duyuru metnini ister: başka her değerde Steam işaretlemesi sökülmüş bir özet üretir ve sınıflandırıcının
okuduğu yapı (`[ MAPS ]` gibi bölüm başlıkları, listeler) kaybolur. Metin yalnızca bellekte sınıflandırma girdisidir
(en fazla 16 000 karakter); **saklanmaz, loglanmaz, karta konmaz**.

### Gerçek cevapta gözlenenler (2026-10-05, yerel ağ, birkaç salt-okuma isteği)

- HTTP 200, `Content-Type: application/json; charset=UTF-8`, gzip; 20 duyuruluk tam metinli cevap ≈ 35 KB (gzip ≈ 9 KB).
- Biçim: `appnews { appid, newsitems [ … ], count }`. Duyuru alanları: `gid`, `title`, `url`, `is_external_url`, `author`,
  `contents`, `feedlabel`, `date` (Unix saniye), `feedname`, `feed_type`, `appid` ve — varsa — `tags`.
- `feeds` filtresi olmadan basın akışları da gelir (ör. `PC Gamer`, `GamingOnLinux`); filtreyle 150 duyurunun tamamı
  `feedname=steam_community_announcements` (oyunun kendi resmî duyuruları).
- `tags`: yama notlarında Steam'in kendi `patchnotes` etiketi. `GetSupportedAPIList` çıktısında belgelenen `tags`
  parametresi de bu etiketi örnek verir.
- `is_external_url` Steam'in kendi duyurularında da `true`: ayırt edici **değil**, kullanılmaz.
- `url`: `https://steamstore-a.akamaihd.net/news/externalpost/steam_community_announcements/<gid>` — Steam'in haber
  yönlendiricisi; `steamcommunity.com` üzerindeki duyuruya 302 ile gider. Aynı yol `store.steampowered.com` üzerinde de
  aynı yönlendirmeyi verir (bir duyuruyla denendi).
- Önbellek: cevap `Expires` başlığını `Date` + 60 dk olarak taşır; aynı adrese bir dakika sonra yapılan istekte `Expires`
  **değişmedi** (cevap kaynak tarafında yaklaşık bir saat önbellekli). `ETag`, `Last-Modified`, `Cache-Control` ve hız
  sınırı başlığı **yok**.
- Bilinmeyen AppID: HTTP 403 ve `{}` gövdesi (boş liste değil).
- 150 duyuruda `gid` yayın sırasıyla artıyordu; bu belgelenmiş bir garanti olmadığı için **hiçbir yerde varsayılmaz**.
- Railway ağından erişim: **NOT_VERIFIED**.

### Kullanım koşulları

Steam Web API Terms of Use (<https://steamcommunity.com/dev/apiterms>, 2026-10-05'te okundu): günde 100 000 çağrı sınırı;
Steam verisi uygulamanın Valve/Steam tarafından onaylandığı izlenimini vermemeli. Bu modül oyun başına saatte en fazla
12, kaynak önbelleği nedeniyle fiilen yaklaşık 1 istek yapar. Kart yalnızca **orijinal başlığı, Steam bağlantısını ve
yayın zamanını** "Kaynak: Steam" ile gösterir; yama metni, görsel veya Steam/Valve markası TSQ Bot'a aitmiş gibi
kullanılmaz. Bu değerlendirme bir hukuki uygunluk garantisi değildir.

## CS2 güncelleme sınıflandırıcısı

Yanlış bildirim, bir güncellemeyi kaçırmaktan **daha kötü** sayılır: kesin olmayan her şey `Ambiguous`'tur ve gönderilmez.
Kurallar resmî duyuru akışındaki 150 duyuruya (2024-11 → 2026-10) bakılarak yazıldı; 108'i "Counter-Strike 2 Update"ti.

1. **Güçlü başlık** (normalize edilmiş tam eşleşme): `Counter-Strike 2 Update`, `Counter-Strike 2 Pre-Release Update`
   → `Update` (`strong_title`).
2. Aksi halde üç bağımsız sinyal sayılır: **güncelleme benzeri başlık** (son kelimesi "Update", ya da "Release Notes" /
   "Patch Notes" ile başlar), Steam'in **`patchnotes` etiketi**, metnin **yama notu yapısı** (boşluklu ve büyük harfli en
   az bir `[ BÖLÜM ]` başlığı **ve** en az bir liste maddesi). İki veya daha fazlası `Update`; tam biri `Ambiguous`;
   hiçbiri `NotUpdate`.
3. Başlık bir **etkinlik, turnuva, eşya veya atölye** duyurusuna işaret ediyorsa (major, playoffs, champions, finals,
   tournament, sticker, capsule, case, collection, charm, music kit, pass, sale, merch, souvenir, medal, workshop,
   pick'em) 2. kural onu `Update` yapamaz: sinyal varsa `Ambiguous` (`conflicting_signals`), yoksa `NotUpdate`.

Başlıkta bir yerde "update" kelimesinin geçmesi sinyal **değildir**; tek bir köşeli parantez bölüm sayılmaz; `[p]`,
`[list]`, `[url=…]` gibi küçük harfli işaretleme etiketleri bölüm değildir. Kesik veya boş metin ikinci sinyali veremez.

| Gerçek akıştaki örnek başlık | Karar |
|---|---|
| Counter-Strike 2 Update · Counter-Strike 2 Pre-Release Update | `Update` (`strong_title`) |
| Rush Hour · Cologne 2026: Ranked Series | `NotUpdate` (`no_update_signal`) |
| Call II Arms-ory (yalnızca `patchnotes` etiketi, yama notu yapısı yok) | `Ambiguous` (`tagged_without_patch_notes`) |
| CS2 Workshop Update (etiketsiz) | `Ambiguous` (`conflicting_signals`) |

Karar ve kısa gerekçe kodu `updates_item`'da saklanır; `status`/`doctor` ve `updates check` gösterir. Kullanıcıya giden
kartta gerekçe **gösterilmez**. Baseline sonrası `Ambiguous` çıkan yeni bir duyuru bir kez Warning olarak loglanır.

## Deadlock (Steam, AppID 1422450)

Deadlock, Counter-Strike 2 ile **aynı** Steam sağlayıcısını kullanır (aynı adres, akış, sınırlar, önbellek, bağlantı
politikası); yalnızca AppID, sınıflandırıcı ve yama notu okuyucusu Deadlock'a özgüdür. Kimlik Steam'in duyuru kimliğidir
(`steam` + `deadlock` + GID; outbox anahtarı `steam:1422450:<gid>`), kart bağlantısı resmî Steam duyuru bağlantısıdır.

### Kaynak kararı: neden yalnızca Steam

Valve değişiklik günlüklerini ayrıca resmî forumda (`forums.playdeadlock.com`, "Changelog") yayımlıyor ve bazı küçük
düzeltmeleri oraya yalnızca **yanıt** olarak ekliyor. İki resmî kaynağı tek sağlayıcıda birleştirmek hedeflendi; ancak:

- Forumun `robots.txt` dosyası okunabiliyor ve `/forums/` ile `/threads/` yollarına izin veriyor (`/posts/` yasak).
- Buna rağmen forum, kendini açıkça tanıtan otomatik bir istemciye **her** istekte (konu listesi ve RSS dahil)
  `307` ile bir tarayıcı doğrulama sayfası döndürüyor ("Checking your browser"; geçmek çerez kabul edip doğrulama adımını
  tamamlamayı gerektiriyor). Gözlem: 2026-10-05, yerel ağ, birkaç salt-okuma isteği.
- Bu bir bot tespitidir. TSQ onu aşmaz, tamamlamaz ve tarayıcı gibi davranmaz. Forum bu yüzden **okunmuyor** (`BLOCKED`);
  yapısı, gönderi kimlikleri ve "Valve Developer" işareti doğrulanamadı.

Sonuç: Deadlock yalnızca Steam'den okunur. Steam'de duyurusu olmayan, foruma yalnızca yanıt olarak eklenen düzeltmeler
**görülmez** (bkz. Sınırlar). Forum bir gün doğrulamasız bir makine arayüzü sunarsa kaynak yeniden değerlendirilebilir.

Steam mağazasının olay listesi (`store.steampowered.com/events/ajaxgetpartnereventspageable`) Valve'ın kendi kategorisini
veriyor (14 = büyük güncelleme, 12 = yama notu, 13 = olağan güncelleme) ve `robots.txt` ile yasaklanmış değil; ancak
**belgelenmemiş** bir uç nokta ve kahraman tanıtımları da 13 olarak geliyor. Kullanılmıyor.

### Gerçek akışta gözlenenler (2026-10-05, 39 duyuru, 2024-10 → 2026-10)

| Tür | Örnek başlık | `patchnotes` etiketi | Metin |
|---|---|---|---|
| Küçük yama | "Minor Update - 09-16-2026" | var | "[ General ]" gibi bölümler + "- " ile başlayan satırlar |
| Oynanış güncellemesi | "Gameplay Update - 04-30-2026" | çoğunda **yok** | aynı düzen, yüzlerce satır |
| Başlıklı güncelleme | "Matchmaking Update" | **yok** | düz yazı ("This update includes …") |
| Adlandırılmış büyük güncelleme | "City Never Sleeps", "Old Gods, New Blood" | **yok** | düz yazı + oyunun kendi sitesindeki güncelleme sayfasına bağlantı |
| Kahraman tanıtımı | "Listen up, Crumbums! Your King is here." | yok | düz yazı; bazıları aynı güncelleme sayfasına bağlantı verir |

Yani ne etiket ne başlık tek başına yeterli: "City Never Sleeps" başlığında "update" yok, etiketi yok, değişiklik listesi
yok.

### Deadlock sınıflandırıcısı

Kapsamı sağlayıcı kurar (AppID 1422450'nin resmî duyurusu). TSQ'nun gönderdiği şey: oyunun oynanabilir hâlinde —
sistemlerinde, haritasında, modlarında, arayüzünde, eşleştirmesinde, kadrosunda, denge değerlerinde — gerçek değişiklik
yapan resmî duyuru. Tanıtım, kahraman hikâyesi, "yakında" duyurusu ve tek kahraman tanıtımı tek başına güncelleme değildir.
Sınıflandırıcı gönderinin kendisinden şu işaretleri okur (kahraman ya da güncelleme adı listesi yoktur):

| İşaret | Ne |
|---|---|
| etiket | Steam'in `patchnotes` etiketi |
| başlık | başlıkta kelime olarak "update", "patch", "hotfix" veya "changelog" |
| liste | Valve düzeninde en az 3 değişiklik satırı |
| beyan | metin sürümün kendisinden söz eder: "this update", "today's update", "today's … patch" (arada en çok 3 kelime) |
| sayfa | gönderi oyunun kendi sitesindeki (`https://www.playdeadlock.com/<sayfa>`) bir sayfaya bağlanır; başlık o sayfanın adıyla başlıyorsa gönderi **sayfasının adını taşır** ("Old Gods, New Blood" → `/oldgods`) |
| beyan edilen değişiklik | beyan, sürümün ne yaptığını söyleyerek devam eder: "today's update **adds** four new heroes to matchmaking", "this update **includes** …" |
| değişiklik cümleleri | oyundaki bir değişikliği yapılmış olarak bildiren cümleler: "has been updated", "has received a major overhaul", "replaces the existing …", "is now", "no longer" ("available to play now" bunlardan değildir) |
| başlıklı bölümler | gönderideki başlık satırları ("The Hideout", "Map Update", "[ General ]") |

| Karar | Koşul | Gerekçe kodu |
|---|---|---|
| `Update` | etiket + (başlık veya liste veya beyan) | `patch_notes` |
| `Update` | başlık + (liste veya beyan) | `titled_update` |
| `Update` | sayfasının adını taşıyor ve metinde "update" geçiyor — ya da beyan + sayfa bağlantısı | `named_update` |
| `Update` | beyan edilen değişiklik | `declared_update` |
| `Update` | en az 3 değişiklik cümlesi **ve** en az 2 başlıklı bölüm | `substantial_update` |
| `Ambiguous` | sayfasının adını taşıyor ama "coming soon" diyor | `named_but_upcoming` |
| `Ambiguous` | yalnızca bir işaret | `tagged_without_changes`, `update_title_only`, `declared_without_changes`, `list_only`, `change_statements_only` |
| `NotUpdate` | hiç işaret yok | `no_update_signal` |

**Gerçek akışta ölçüm (39 duyuru, 2024-10 → 2026-10; beklenen karar başlığa değil gönderi metnine bakılarak elle
belirlendi):**

| Beklenen | `Update` | `Ambiguous` | `NotUpdate` |
|---|---:|---:|---:|
| Güncelleme (27) | 27 | 0 | 0 |
| Güncelleme değil (12 kahraman tanıtımı) | 0 | 2 | 10 |

| İşaret (tek başına) | Güncellemede var | Güncelleme olmayanda var | Güncellemede yok |
|---|---:|---:|---:|
| etiket | 15 | 0 | 12 |
| başlık | 23 | 0 | 4 ("City Never Sleeps", "Old Gods, New Blood", "Six New Heroes", "Holliday, Vyper, Calico, and The Magnificent Sinclair") |
| liste | 20 | 2 (oy sayısı listeleri) | 7 |
| beyan | 6 | 0 | 21 |
| sayfa bağlantısı | 2 | 5 (kahraman tanıtımları aynı sayfaya bağlanıyor) | 25 |

Hiçbir işaret tek başına yetmiyor: başlık dört adlandırılmış güncellemeyi kaçırıyor, sayfa bağlantısı kahraman
tanıtımlarında da var, liste oy sayılarını da sayıyor. "Six New Heroes" başlıklı bölümler + değişiklik cümleleriyle,
"Holliday, Vyper, Calico, and The Magnificent Sinclair" beyan edilen değişiklikle yakalanır. İki `Ambiguous`: "Apollo - A
Cut Above" ve "You Can't Kill Victor" (oy sayısı listesi; gönderilmez). Yapay zekâ kullanılmaz.

Sınıflandırıcı gönderi metninin **sınırlı ilk bölümünü** (16.000 karakter) okur; adlandırılmış güncellemelerin işaretleri
metnin başındadır. Yalnızca bu sınırın ötesinde duran bir işaret görülmez (tahmin yürütülmez).

### Yama notu okuma ve kart alıntısı

Steam metni (BBCode) küçük, sınırlı bir ileri tarayıcıyla okunur: bilinen etiketler satır sonuna çevrilir ya da atılır,
görsel adresleri metin sayılmaz, bağlantı hedeflerine yalnızca **bakılır** (hiçbiri istenmez), `[ General ]` gibi satırlar
bölüm başlığı, "- " ile başlayan satırlar değişikliktir (hem yeni `[p]` düzeni hem eski düz satır düzeni). Girdi 400.000
karakter, bölüm 64, satır 2.000 karakterle sınırlıdır; bozuk işaretleme hata fırlatmaz.

Kart, mevcut `UpdateHighlights` modeliyle (yeni kolon/biçim yok) en çok 3 bölüm × 3 satır ve "… ve N değişiklik daha"
gösterir; değişiklik sayısı gönderinin **tamamından** sayılır. Değişiklik listesi olmayan bir güncellemede (adlandırılmış
büyük güncelleme, "Matchmaking Update") alıntı metnin ilk cümle benzeri satırıdır. Oyunun sitesindeki güncelleme sayfası
**istenmez** ve karta bağlantı olarak taşınmaz: karttaki tek bağlantı Steam duyurusudur.

Alıntı, gönderinin içerik özetine (`ContentHash`) dahildir: kartın gösterdiği bir şey değişirse — metnin sınırlı kopyasının
ötesindeki bir düzenleme değişiklik sayısını değiştirse bile — aynı kart düzenlenir. Alıntısı olmayan gönderilerin (CS2)
özeti eskisiyle birebir aynıdır.

### İstek maliyeti

Tur başına **1** istek (sakin, olağan, kesinti sonrası ve en kötü durum aynıdır; sayfalama yoktur). Steam cevabı ~60
dakika önbellekte tuttuğunu bildirdiği için fiilen saatte 1 istek; başlık yoksa modül aralığı (5 dk) geçerlidir. Kesinti
sonrası yetişme, cevabın her zaman en yeni 20 duyuruyu içermesiyle sağlanır (`CatchUpHours` içinde yayımlananlar gönderilir).

## Kaynak: Blizzard forumu (World of Warcraft: Forever)

Yalnızca **World of Warcraft: Forever** güncellemeleri: Blizzard'ın resmî World of Warcraft forumundaki (ABD, İngilizce)
kendi gönderileri. Retail, Classic ve diğer sürümler, genel haberler, oyuncu gönderileri, Known Issues, bakım ve tanıtım
içerikleri kart **üretmez**. Yapay zekâ kullanılmaz; her karar ve her özet deterministiktir.

| | |
|---|---|
| Taban adres | `https://us.forums.blizzard.com/en/wow` (sabit; Discourse JSON, anahtar ve giriş yok) |
| Yeni konular | `GET /latest.json?category=<kategori>&order=created[&page=N]` — her kategorinin konuları, en yeni önce, sayfa başına 30 |
| Konu | `GET /t/<konu>.json` (ilk gönderiler) ve gerekirse `GET /t/<konu>/<gönderi no>.json` (o gönderinin çevresi) |
| Kart bağlantısı | `https://us.forums.blizzard.com/en/wow/t/<konu>/<gönderi no>` — forumun başlıksız biçimi; konuya yönlenir, konu yeniden adlandırılsa da değişmez |
| Kullanılmayan | `/groups/blizzard-tracker/posts.json` (aşağıya bakın), arama, RSS, HTML sayfaları, Battle.net sürüm uç noktası, Blizzard News, üçüncü taraf siteler |

**Tracker neden kullanılmıyor:** Blizzard'ın mavi gönderi akışı (`/groups/blizzard-tracker/posts.json`) çalışıyor ve aynı
gönderileri listeliyor; ancak forumun `robots.txt` dosyası `/en/wow/g` önekini yasaklıyor ve bu adres o önekin altında
(2026-10-05'te okundu). Aynı bilgi, yasaklı olmayan yollardaki resmî işaretlerle alınıyor: konu listesindeki
`first_tracked_post` ve konu JSON'undaki `tracked_posts` — ikisi de forumun kendi Blizzard-gönderisi işaretidir. Bir
gönderi yalnızca bu işaretlerle "Blizzard'ın" sayılır.

### Üç giriş yolu, tek liste

1. **İzlenen konular** (`Updates:WowForever:WatchedTopicIds`, varsayılan `2403040` — "WoW: Forever Hotfixes", kategori
   352): Blizzard her hotfix gününü yeni konu açmadan bu konuya **yanıt olarak** ekliyor (#4, #5, …), aynı günü açılış
   gönderisinin (#1) en üstüne de yazıyor ve konu başlığının tarihini değiştiriyor. Konunun işaretli her Blizzard gönderisi
   her turda tam metniyle okunur. Gönderi başlığı olarak konunun tarih eki ("– Updated …", " - November 9, 2026") atılmış
   hâli kullanılır; böylece konu yeniden adlandırıldığında önceki kartlar değişmez (kartın zamanı gönderinin kendi
   zamanıdır). Ayrıntı: aşağıda "Çalışan hotfix konusu".
2. **Yeni konular:** yapılandırılmış kategorilerin her birinin en yeni konuları (`Updates:WowForever:ForumCategoryIds`,
   varsayılan `352` "WoW Forever Bug Report" ve `347` "World of Warcraft: Forever General Discussion"). **İlk gönderisi**
   Blizzard işaretli olan konu adaydır (ör. "Dungeon Enemy XP Increased - November 8"). Başlığı sınıflandırıcıya göre
   güncelleme olamayacak konular (Known Issues, bakım, "Incoming", başka WoW sürümü, …) **indirilmez**; yalnızca görüldü
   olarak kaydedilir. Başlığında tür adı olmayan Blizzard konusu artık **indirilir**: kararı metni verir. Oyuncu konuları
   ve oyuncu konusundaki Blizzard yanıtları aday bile olmaz. Sabitlenmiş (pinned) konular yaşlarından bağımsız listenin
   başında durduğu için listeyi erken bitirmez. Bir konu yalnızca **kendi** kategorisi listedeyse kapsamdadır: forum üst
   kategoride (346 "WoW Forever") alt kategorilerin konularını da listeler, ama 346'yı yazmak 347/352'yi kapsamaz — alt
   kategoriler tek tek yazılır; başka kategorideki listelenmiş konular ayrıntıda "N in other categories ignored" diye
   sayılır.

3. **Takip edilen konular:** içinde bir gönderi `Update` olarak **doğrulanmış** konular (ör. ayrı açılmış bir Client
   Update veya Hotfix konusu). Böyle bir konu, son doğrulanmış güncellemesinden sonra `FollowThreadDays` (7 gün) boyunca
   izlenen konu gibi her turda okunur: Blizzard'ın konuya sonradan eklediği yeni yanıtlar ve ilk gönderideki düzeltmeler,
   konu "en yeni konular"dan düşmüş olsa da görülür. Liste ayrı bir tabloda tutulmaz; her turda kayıtlı gönderilerden
   türetilir (en yeni güncellemesi olan en çok `MaxFollowedThreads` = 5 konu), süre dolunca konu kendiliğinden listeden
   çıkar. Yalnızca Blizzard'ın açtığı konular takip edilir; yanıtlar yine `tracked_posts` işaretinden ve aynı
   sınıflandırıcıdan geçer (oyuncu yanıtı aday bile olmaz, Blizzard'ın tek satırlık notu `Ambiguous` kalır). Konunun ilk
   gönderisi yeni-konu yolundakiyle birebir aynı üretilir; takip, daha önce gönderilmiş kartı değiştirmez.

Üç yol aynı kimliği üretir (`<konu>:<gönderi no>`, outbox anahtarı `blizzard:wow-forever:<konu>:<gönderi no>`): aynı
gönderi birden fazla yoldan bulunsa da **tek** gönderidir. Outbox anahtarı kategori listesini değil oyunu adlandırır
(`GameUpdateDefinition.OutboxScope`), böylece oyunun yeri sonradan değişse de kart kimliği ve düzeltmeler korunur. (Beta
döneminde anahtar `blizzard:349:…` idi; aşağıda "Kaynak geçişi".)

### Çalışan hotfix konusu (2026-11-10'da gözlenen biçim)

Açılış gönderisi (#1) bir "Hotfixes" başlığı ve altında **her gün** ("November 9, 2026", "November 6, 2026", "November 5,
2026" — en yeni üstte) toplar; her gün ayrıca kendi yanıtıyla da yayımlanır (#4 = November 6, #5 = November 9). #2 ve #3
moderatör işlem notudur (`post_type 3`, metinsiz) ve gönderi sayılmaz.

- Gönderi yalnızca tarih satırlarından oluşuyorsa (ilk tarih satırından önce yalnızca başlık varsa) "tarihli bölüm"
  biçimindedir; tarih satırı kalın paragraf veya başlıktır ve tam tarihtir ("November 9, 2026"; yıl şart). Bir duyurunun
  ortasındaki tarih bölüm sayılmaz.
- **Açılış gönderisi yalnızca kendi gününü temsil eder** — konu açıldığında yayımlandığı gün. Sonradan üste eklenen
  günler yanıtlarındır. Böylece "#1'e eklenen bölüm + aynı günün yanıtı" iki kart olmaz: yanıt yeni karttır, #1'in kartı
  (ve içerik özeti) değişmez. Kendi günü, #1'in en eski günüdür — ama yalnızca **kanıtlanabildiği sürece**: hiçbir yanıt
  aynı günü taşımamalı ve gün, gönderinin kendi yayın tarihinden (ABD günü; temkinli olarak UTC−8) sonra olmamalı. Blizzard
  ilk günü silerse, bir tarih okunamaz hâle gelirse ya da günler başka biçime girerse #1 o tur **dışarıda bırakılır**: kartı
  başka bir günün içeriğiyle düzenlenmez, yeniden tarihlenmez, yanıt kartıyla yinelenmez; ayrıntı `partial: 1 hotfix
  opening post left out (own day not provable)` der. Sıralama değişikliği bir şey değiştirmez; kendi gününün metni
  düzeltilirse aynı kart düzenlenir (yayın zamanı yine #1'in `created_at`'i).
- **Her yanıt kendi günüdür;** kart başlığı konunun sabit adı + gün: "WoW: Forever Hotfixes – November 9, 2026". Gün
  gönderinin içeriğinden gelir; kartın zamanı forumun `created_at` değeridir (ör. November 9 günü 10 Kasım 04:23 UTC'de
  yayımlandı). "November 9" için uydurma 00:00 üretilmez; `updated_at` eski günlerin yeni yayın zamanı sayılmaz.
- Konu başlığının tarihi değişmesi hiçbir kartı değiştirmez; aynı yanıtın düzeltilmesi aynı kartı düzenler.
- "Notlar güncellendi" gibi değişiklik listesi olmayan bir yanıt `Ambiguous` kalır, kart olmaz.
- **Yalnızca #1'e eklenen gün:** #1'de olup hiçbir yanıtta olmayan yeni bir gün kart **olmaz** (güvenilir bir gönderi
  kimliği yoktur) ve turun ayrıntısında `partial: hotfix day only in the opening post: November 12, 2026` diye gösterilir
  (`status`: `SuccessPartial`). Yanıtların hepsi okunamadıysa bu karşılaştırma yapılmaz.
- Aynı gün yayımlandı diye iki ayrı gönderi birleştirilmez; birleştirme yalnızca açılış gönderisinin kendi günü dışındaki
  bölümleri içindir.

### Hangi hata turu düşürür, hangisi düşürmez

| Ne okunamadı | Sonuç |
|---|---|
| Kategori listesi veya **izlenen** konu (oyunun ana kaynakları) | Tur kendi hata türüyle başarısız olur, hiçbir şey yazılmaz, geri çekilme başlar. (Artık var olmayan, başka kategoriye taşınmış veya Blizzard işareti taşımayan izlenen konu atlanır ve sayılır.) |
| **Takip edilen** bir konu (zaman aşımı, 5xx, JSON değil, konu şeklinde değil, çok büyük, yönlendirme) | Yalnızca o konu bu tur atlanır; izlenen konu, diğer takip edilen konular ve liste okunur. Tur **başarılıdır**, yetişme noktası ilerler. Sonraki turda yeniden denenir. |
| Listeden açılan **yeni** bir konu (aynı hata türleri) | Yalnızca o konu atlanır, diğer yeni konular okunur ve gönderilir. Tur başarılıdır ama **eksiktir**: yetişme noktası ilerlemez, böylece okunamayan konu sonraki turun baktığı pencereden düşemez. |
| Herhangi bir istekte **HTTP 429** | Forum ara istiyor: tur orada `RateLimited` olarak biter, o turda başka istek yapılmaz, `Retry-After` uygulanır. |
| Yapılandırılmış izlenen konuların **hiçbiri** kullanılamıyor (yok, kapsam dışı kategoride, Blizzard işareti yok) | Cevap var ama oyunun kurulduğu kaynak değil: tur `partial: no watched thread usable` der (`SuccessPartial`), HTTP 200 "tam sağlıklı" gösterilmez. Bir süre güncelleme gelmemesi tek başına arıza sayılmaz. |
| Turun istek tavanı (50) doldu | Tur o noktada sormayı bırakır; ayrıntı `request bound of 50 reached` der ve tur **eksiktir** (yetişme noktası ilerlemez). Doğrulanmış ayarlarla ulaşılamaz; çalışma anında da sayılır. |

Atlanan her şey sayılır ve turun ayrıntısının **başına** yazılır (`partial: 1 followed thread unreadable; …`); `status`
böyle bir turu `SuccessPartial` olarak adlandırır, `doctor` ayrıntıyı gösterir. Başarılı turlar için ek log yoktur (konu
başına yalnızca Debug satırı).

### Kesintiden sonra yetişme

Liste olağan turda `DiscoveryLookbackHours` (6 saat) geriye okunur. Son **eksiksiz** turdan beri daha uzun süre geçmişse
(bot kapalıydı, forum cevap vermedi, geri çekilme uzadı) o ana kadar geriye okunur; modül bu noktayı
`Updates:CatchUpHours` (24 saat) ile sınırlar — daha eskisi zaten gönderilemez:

| Son eksiksiz tur | Geriye bakış |
|---|---|
| 15 dk – 6 saat önce | 6 saat (olağan; ek istek yok) |
| 10 saat önce | 10 saat |
| 30 saat önce | 24 saat |

`MaxListPages` (kategori başına 3 sayfa = 90 konu) her durumda kesin sınırdır. Bir kategori o kadar hareketliyse ki üç
sayfa yetişme noktasına ulaşmıyor, tur yine başarılıdır ve ayrıntısı `partial: list page bound reached before the catch-up
point (347)` der (daha fazla sayfa hiçbir turda okunmayacağı için yetişme noktası bekletilmez). Birden fazla kategori varsa
ayrıntının sonu her listenin ne kadar geriye ulaştığını gösterir: `lists 347 4.5h, 352 6h+` ("+": geriye bakış penceresine
ulaştı). Ölçüm (2026-11-10): General Discussion'da (347) 30 konu ≈ 1,5 saat, 3 sayfa ≈ 4,5 saat; 15 dakikalık turlarla bu
yeter (her tur bir önceki eksiksiz turdan beri olanı görür), uzun bir kesintiden sonra yetmeyebilir — o zaman ayrıntı bunu
söyler. Yani 24 saatlik yetişme penceresi bir **üst sınırdır**, ayrı duyuruların keşfi için garanti değildir: sayfa
sınırı ondan önce gelebilir. Aktif hotfix konusu (izlenen konu) ise kategori listesinden bağımsız her turda baştan sona
okunur; günlük hotfix yanıtları bu sınırdan etkilenmez. Başarısız bir tur (429 dahil)
yetişme noktasını ilerletmez; nokta veritabanındadır, restart'ta korunur.

### Uzun konularda Blizzard gönderileri

Bir konu ilk isteğe yalnızca ilk ~20 gönderisiyle cevap verir. Forumun `tracked_posts` işaretleri de **tam liste
değildir**: bir cevap yalnızca konunun ilk Blizzard gönderisini, cevabın taşıdığı gönderiler arasındaki Blizzard
gönderilerini ve onlardan sonraki ilk Blizzard gönderisini adlandırır (gözlem 2026-12-12: 24 gönderili hotfix konusunun
ilk cevabı Blizzard gönderilerini #21'e kadar adlandırdı; #22–#24 yoktu — 9 Aralık'tan itibaren günlük kartların
gelmemesinin nedeni buydu). Bu yüzden konu ilk cevabın ötesine uzanıyorsa ayrıca **sonundan** okunur (yeni yanıtlar
oradadır) — en yeni adlandırılmış Blizzard gönderisi için yapılacak istek sona zaten ulaşıyorsa bu ayrı istek atlanır — ve
her cevabın işaretleri birleştirilir. Kalan eksikler en yenisi önce, bir cevap birden fazlasını getirebilecek şekilde
hedeflenerek, aynı yer iki kez sorulmadan istenir; konu başına **en çok 3 istek** (konu + 2). Tahminle sayfa taranmaz.
Adlandırılmış ama okunamamış gönderi sayılır ve ayrıntıya yazılır (`partial: 1 Blizzard post not read`); hiçbir cevabın
adlandırmadığı, konunun ortasında kalan bir Blizzard yanıtı görülmeyebilir. Gözlem (2026-10-05): N numaralı gönderinin
çevresi istenince forum N'den önceki 5 ve N'den itibaren 15 gönderiyi veriyor; sona yakın bir istekte son 20 gönderiyi.

### Gerçek cevapta gözlenenler (2026-10-05, yerel ağ, salt-okuma)

- HTTP 200, `application/json`; `Cache-Control: no-cache, no-store`; hız sınırı başlığı yok. Var olmayan konu: 404 + JSON.
- Liste: `topic_list.topics[]` — `id`, `title`, `category_id`, `created_at`, `first_tracked_post{group, post_number}`,
  `excerpt`, `archetype`, `visible`; 30 konu yaklaşık 7 saati kapsıyordu. `/c/349/…` adresi kategori adına 301 ile
  yönleniyor; `latest.json?category=` addan bağımsız.
- Konu: `id`, `title`, `category_id`, `tracked_posts[]{post_number}`, `post_stream.posts[]` — `post_number`, `cooked`
  (işlenmiş HTML), `created_at`, `updated_at`, `post_type` (3 = moderatör işlem notu, metinsiz), `hidden`, `deleted_at`.
- Development Notes gönderileri: giriş paragrafı, "Change Log" başlığı, sonra ya kalın paragraf + liste ya da kalın
  başlıklı liste maddesi + iç liste; 5 düzeye kadar iç içe liste; build numarası **yok**. Client Update gönderisi:
  "WoW Forever 1.60.1 Build 69977" satırı + kısa liste.
- `updates check --game wow-forever` gerçek forumda: 30 konu listelendi, izlenen konudan 2 Blizzard gönderisi okundu, ikisi
  de `Update (development_notes)`.
- Railway ağından erişim ve Blizzard'ın forum koşullarının bu kullanım için açık izni: **NOT_VERIFIED**.

**Çıkıştan sonra (2026-11-10, yerel ağ, botun User-Agent'ı, salt-okuma):**

- Beta yerleri sessiz: 349'un en yeni konusu 2026-11-04 23:05Z, 2360696'nın son Blizzard gönderisi #10 (2026-11-04).
- `2403040` kategori 352'de; `tracked_posts` #1, #4, #5 (`community-manager` grubu). `first_tracked_post` liste ve konu
  JSON'unda var. #1 birikimli (November 9 / 6 / 5), #4 = November 6 (2026-11-07 01:07Z), #5 = November 9 (2026-11-10
  04:23Z); #2/#3 `post_type 3` (pinned/closed notu).
- `2406595` (Dungeon Enemy XP Increased), `2408781` (PvP Faction Balance Updates), `2404092` (Class Tuning Incoming)
  kategori 347'de, ilk gönderileri Blizzard işaretli; 2408781'de #158 ayrıca bir Blizzard yanıtı (oyuncuya cevap).
- `latest.json?category=346` 347, 352 ve 348 konularını karışık listeliyor (üst kategori).
- `updates check --game wow-forever --threads 2406595,2408781,2404092`: 2403040:1/4/5 `Update (hotfix)` (doğru günlerle),
  2406595:1 ve 2408781:1 `Update (applied_change)`, 2404092:1 `NotUpdate (planned_change)`, 2408781:158
  `NotUpdate (untyped_title)`.

### Yoklama

Forum kendi önbellek ömrünü bildirmediği için sağlayıcının kendi alt sınırı geçerlidir:
`Updates:BlizzardForum:PollIntervalMinutes` (15 dk); modülün kendi aralığı daha uzunsa o geçerlidir. Aynı aralık bir
sonraki yoklama zamanını, geri çekilmeyi ve tur kaydedilemediğinde devreye giren bellek içi korumayı belirler (CS2: 5 dk,
WoW Forever: 15 dk). Liste sayfaları yalnızca geriye bakış penceresi içindeyken ve en çok `MaxListPages` (3) kadar
okunur; tur başına en çok `MaxThreadRequests` (6) aday konu açılır, kalanı sonraki tura kalır (özetinden hüküm verilmez).
Takip edilen konular (`MaxFollowedThreads` = 5) izlenen konulara **ek**tir; izlenen konu takip yeri harcamaz. Bunlar
proje tercihidir.

| Tur | İstek sayısı (varsayılan ayarlar, bir izlenen konu, iki kategori) |
|---|---|
| Sakin tur | 3 — izlenen konu + kategori başına bir liste sayfası (izlenen konu 20 gönderiyi aşınca +1, yaklaşık 35'i aşınca +2) |
| Olağan tur | 3 + takip edilen konu sayısı + yeni Blizzard konusu sayısı (genelde 0–3) |
| Kesinti sonrası yetişme turu | olağan tur + kategori başına 1–2 liste sayfası |
| En kötü durum (yetişme dahil) | **30** = izlenen konu 3 + takip edilen 5 × 3 + liste 2 × 3 sayfa + yeni konu 6 |
| Geçerli herhangi bir ayarla | **en çok 50** (doğrulama reddeder: `3 × (5 izlenen + MaxFollowedThreads) + MaxListPages × 3 kategori + MaxThreadRequests ≤ 50`; varsayılanlarla 45) ve tur içinde de sayılır |

15 dakikalık aralıkla en kötü durum saatte 120 istektir; olağan durumda saatte 12–24. İstekler arasında bekleme yoktur;
50'lik tavan, Discourse'un varsayılan IP sınırının (10 saniyede 50 istek) altında kalmak için konmuştur — Blizzard'ın kendi
sınırı belgelenmemiştir ve **NOT_VERIFIED**.

### İçerik okuma ve özet

`cooked` HTML'i küçük, sınırlı bir ileri tarayıcıyla okunur (genel bir HTML ayrıştırıcı değil, işaretleme üzerinde desen
eşleştirme de değil): başlıklar, paragraflar ve iç içe listeler düz metne çevrilir; alıntılar, gömüler, kod blokları,
tablolar ve betikler atlanır; varlıklar çözülür; hiçbir bağlantı veya görsel indirilmez. Bozuk işaretleme hata fırlatmaz.
Çıktı deterministiktir: aynı metnin farklı işaretlemeyle yeniden işlenmesi düzenleme sayılmaz.

Bölümler Blizzard'ın yazdığı gibi bulunur: kalın paragraf veya başlık + liste, ya da kendi metni ve iç listesi olan madde.
Sürüm ve build yalnızca "1.60.1 Build 69977" biçimindeki satırdan alınır; böyle bir satır yoksa gönderi yine geçerlidir.
Karttaki **özet** sınırlıdır ve gönderinin tamamı değildir (aşağıda "Kart").

### WoW Forever sınıflandırıcısı

Kapsamı sağlayıcı kurar (Blizzard işaretli gönderi + oyunun kategorisi); sınıflandırıcı gönderinin türünü birden fazla
sinyalle belirler:

1. **Başka bir şeyi adlandıran başlık** (known issues, maintenance, restart, downtime, service issue, feedback, bug
   report, podcast, deep dive, preview, interview, weekly, account actions, new realm, queue, …) `NotUpdate`
   (`excluded_topic`); **sonrası için duyuru** ("Incoming", "Upcoming", "Planned", "Coming Soon") `NotUpdate`
   (`planned_change`) — tarihi gelse de uygulanmış güncelleme sayılmaz (ayrı bir "planlanan değişiklik" özelliği yok). Bu
   adımlar metne bakmaz; böyle konular indirilmez.
2. Başlık başka bir WoW sürümünü anıyorsa (Midnight, Cataclysm, Mists of Pandaria, Season of Discovery, Classic Era,
   Hardcore, Retail, …): tür adı da varsa `Ambiguous`, yoksa `NotUpdate` (`other_version_title`).
3. Gönderi konusunu açan gönderi olmalı **ya da** gönderi gönderi okunan bir konuda (izlenen veya takip edilen) olmalı;
   başka yerdeki Blizzard yanıtı `Ambiguous`. Yalnızca özeti bilinen gönderi `Ambiguous` (`content_not_loaded`) — sağlayıcı
   bunu indirir.
4. **Başlık bir güncelleme türü adlandırıyorsa** (Development Notes → `development_notes`, Client Update →
   `client_update`, Patch/Update/Release Notes → `patch_notes`, Hotfix(es) → `hotfix`) metin desteklemeli: build numarası,
   en az 2 maddelik değişiklik listesi **veya** uygulanmış değişiklik beyanı (aşağıda). "Notlar yayımlandı / güncellendi"
   gibi bir işaret `Ambiguous` kalır.
5. **Başlıkta tür yoksa** ("Dungeon Enemy XP Increased", "PvP Faction Balance Updates") Blizzard'ın kendi sözüyle
   **uygulanmış** bir değişiklik söylemesi gerekir → `Update` (`applied_change`). Kural cümle cümle ve kelime kelimedir:
   "we" / "we've" / "we have" (+ en çok bir zarf: "we just …") ardından uygulama fiili (deployed, applied, adjusted,
   increased, reduced, lowered, raised, implemented, released, enabled, disabled, removed, added, fixed, changed,
   corrected, resolved, reverted, restored, rebalanced, tuned) veya edilgen "has been / have been / was / were" + aynı
   fiil. Geleceği anlatan cümle ("will", "plan", "intend", "going", "upcoming", "soon", "next", "investigating", …) asla
   uygulanmış sayılmaz; konuşan "we" ise plan sayılır → `NotUpdate` (`planned_change`). Hiçbiri yoksa `NotUpdate`
   (`untyped_title`). Tek başına "update", "fixed" veya "hotfix" kelimesi yetmez; "updated" bir uygulama fiili değildir
   ("we've updated the post above" notlarla ilgili bir açıklamadır). Alıntılar (oyuncu metni) okuyucu tarafından atılır.
   Yazar adı veya belirli başlıklar kodlanmamıştır.

Karar yine `Update` / `NotUpdate` / `Ambiguous`'tur ve yalnızca `Update` gönderilir; güncellemenin gerekçe kodu türüdür.
Kalan risk: türsüz başlıklı bir Blizzard duyurusu "we added new realms" gibi oyunla ilgisiz bir uygulama da söylerse
`Update` olur (yeni realm/kuyruk başlıkları hariç tutulur); uygulanmış değişikliği "we" ya da edilgen yapı olmadan anlatan
bir duyuru ("Dungeon experience is now 50% higher") `untyped_title` kalır ve gönderilmez.

### Kaynak geçişi: beta → çıkış (2026-11-10 olayı)

**Ne oldu:** WoW: Forever çıktıktan sonra Blizzard güncellemelerini 352'deki hotfix konusuna ve 347'deki kendi
duyurularına yazdı; bot hâlâ 349 + 2360696'yı (beta) okuyordu. Son kart 2026-11-04 19:41Z'deki 2360696:10'dur; sonraki
turlarda yeni bildirim adayı üretilmedi (logda "discovered" satırı yok; 349'da o tarihten sonra konu ve 2360696'da yeni
Blizzard gönderisi yok — forum 2026-11-10'da okundu). Aradaki tek tük 503/zaman aşımı bir sonraki turda düzeldi. Kaynak doğru olsaydı bile türsüz başlıklar (Dungeon XP, PvP) indirilmeden elenir, hotfix yanıtları izlenen
konu dışında `Ambiguous` kalırdı. Bu sürüm üçünü de düzeltir.

**Geçiş nasıl işler:** `ForumCategoryIds` değişip bot yeniden başlatılınca (ayar ancak restart ile değişir) bu **açık bir
kaynak geçişidir** ve başlangıçta, hiçbir istek yapılmadan önce kaydedilir: `ProviderGameId` "349" → "347,352",
geçmiş/yeni çizgisi (`PrunedThroughPublishedAt`) geçiş anı, eski geri çekilme sıfırlanır, yeni kaynak hemen sorulur.
O ana kadar yayımlanmış her şey (11-06…11-10 hotfix günleri dahil) **geçmiştir ve kendiliğinden gönderilmez** — kaçan
günler için aşağıdaki "Kurtarma" vardır. Geçişten sonra yayımlanan gerçek güncelleme, ilk başarılı cevap gecikse ya da
bot arada yeniden başlasa da gönderilir. İlk kurulum yine baseline'dır (spam yok). Aynı ayarla restart geçiş değildir;
kategori veya izlenen konu listesinin **sırası** geçiş değildir (kategoriler sıralanır; izlenen konular kimliğe girmez).
Abonelikler, oyunun kendi kanalı (`islem:game-channel`) ve gönderim kayıtları korunur; eski kayıtlar silinmez. Beta
kartlarının outbox anahtarı `blizzard:349:…` idi; yeni sürüm `blizzard:wow-forever:…` kullandığından ve 2360696 artık
okunmadığından beta kartları **donar** (düzenlenmez, yeniden gönderilmez). 2360696 son doğrulanmış güncellemesinden 7 gün
sonrasına kadar (2026-11-11) takip listesinde kalır; kategorisi kapsam dışı olduğu için her tur 1 istekle atlanır.

### Kurtarma (`Updates:Recovery`) — tek seferlik, açık, önizlemeli

Varsayılan olarak ayarlı değildir ve hiçbir örnek ayar `Apply`'ı açmaz. Ayarlanınca planlayıcı, oyunu **şu an** takip
eden her sunucu için (modül açık, kanal var, duraklatılmamış, oyun açık) bir plan çıkarır: hangi gönderiler, kaç kart,
hangi kanal — normal kartın gideceği kanal (oyunun kendi kanalı, yoksa sunucunun Updates kanalı). Sunucu, kanal ve oyun
koda yazılmaz; o anki abonelik ve kanal ayarından okunur. Plan baseline işaretini, ilk-görülme kuralını ve
`CatchUpHours`'u **bilerek** yok sayar; ama sunucunun zaten sahip olduğu kartı (aynı gönderim kayıtları), oyunu açmadan
önce yayımlanmış gönderiyi, `Update` olmayanı asla göndermez. Mod (Off'ta tur yok), duraklatma, modül, abonelik ve
gönderimdeki teslim politikası normal kartla aynıdır.

| Ayar | Anlamı |
|---|---|
| `Updates:Recovery:Game` | Oyun anahtarı (`wow-forever`); yoksa kurtarma yok |
| `Updates:Recovery:Items:0…` | Gönderilecek gönderi kimlikleri — **sabit liste**, en çok `MaxCards` tane. Yoksa yalnızca **önizleme önerisi:** izlenen konulardaki en yeni güncelleme (en yeni hotfix günü); arşiv asla önerilmez |
| `Updates:Recovery:MaxCards` | Sunucu başına toplam kart sınırı (varsayılan 1, en çok 3). `Items` bundan uzunsa başlangıç **reddedilir** (kesilmez, kaydırılmaz) |
| `Updates:Recovery:Apply` | `false` (varsayılan): yalnızca önizleme, hiçbir şey yazılmaz. `true`: **yalnızca `Items`'taki** hazır gönderiler normal kartla aynı kaynak anahtarı, tür ve gönderim kaydıyla bir kez kuyruğa alınır. `Items` olmadan `Apply=true` başlangıçta reddedilir; öneri asla uygulanmaz |
| `Updates:Recovery:AllowBeforeWindow` | `false` (varsayılan): sunucu oyunu açmadan önce yayımlanmış gönderi gönderilmez (`BeforeWindow`). `true`: **yalnızca `Items`'taki** gönderiler için bu kural atlanır — bir oyun açıldıktan hemen sonra en son yamayı paylaşmak için. `Items` olmadan başlangıçta reddedilir |

- **Önizleme** başlangıçtan sonraki ilk turda bir kez loglanır (`wow-forever recovery preview … cards=N: 2403040:5 Ready`)
  ve `islem:status` / `islem:doctor`'da "Kurtarma" satırı olarak görünür. Önizleme veritabanına yazmaz.
- **Seçim sabittir:** uygulanan küme `Items` listesinin kendisidir. Teslim durumu, yeni bir forum yanıtı, restart, günün
  değişmesi ya da herhangi bir sıralama onu değiştirmez; `Apply=true` her turda ve her restart'ta yeniden çalışsa da
  hiçbir şey iki kez gönderilmez ve listeden fazlası gönderilmez. Normal tur ile kurtarma aynı gönderiyi aynı turda
  görürse tek gönderim kaydı ve tek outbox satırı olur. Henüz teslim edilmemiş (outbox'ta bekleyen) bir kurtarma kartı
  restart'ta yeniden kuyruğa alınmaz; belirsiz bir Discord gönderimi outbox'ın kendi uzlaştırmasıyla çözülür, yeni bir
  kurtarma kartıyla değil.
- Kaynakta henüz görülmemiş bir adlandırılmış gönderinin konusu (ör. 3 sayfanın dışında kalan bir 347 duyurusu) sonraki
  turda takip edilen konu gibi okunur (takip yerlerini paylaşır).
- Bittikten sonra `Updates:Recovery` bölümü kaldırılır.

Durumlar: `Ready` (gönderilecek), `Delivered` (sunucuda zaten var), `NotSeen` (kaynak henüz göstermedi), `NotAnUpdate`,
`BeforeWindow` (oyun açılmadan önce yayımlanmış), `Unusable` (başlık/zaman/bağlantı yok).

### Ürün kodu ve CDN build izleyicisi

Battle.net sürüm uç noktası (`…/v2/products/wow_classic_beta/versions`) bugün Forever beta build'ini veriyor, ama **bu
sürümde okunmuyor**: build numarası neyin değiştiğini söylemez, tek başına kart üretemez ve yalnızca bir sonraki forum
yoklamasını öne çekmeye yarardı (en çok bir aralık kazanç). Ayrıca beta ürün kodunun canlıda aynı kalacağı garanti değil.
İleride eklenirse ürün kodu yapılandırma olmalı ve yalnızca forum yoklamasını tetiklemeli. Kodda ürün kodu yoktur.

## Kaynak: All Patch Notes RSS (Path of Exile 2)

**Path of Exile 2** yama notları, All Patch Notes'un (allpatchnotes.com) oyun için yayımladığı RSS akışından okunur:
`https://allpatchnotes.com/g/path-of-exile-2/feed.xml`. All Patch Notes, Grinding Gear Games'in resmî yama notlarını
indeksleyen **bağımsız** bir servistir; GGG'nin resmî RSS'i veya API'si değildir. Kartın kaynak etiketi bu yüzden
"All Patch Notes"tur ve kart onu resmî kaynak gibi sunmaz. APN'nin kendi Discord botu kullanılmaz; paylaşımı TSQ Bot yapar.

**Neden bu kaynak (2026-12-14):** GGG'nin yeni resmî yama notu kategorisi (`pathofexile2.com/community/patch-notes`) için
belgeli bir RSS/API doğrulanamadı; eski Early Access forumu güncel kaynak değil; Steam AppID 2694490'ın okunan son 30
resmî duyurusunda yeni hotfix'ler yoktu (Steam-only kapsamı karşılamıyor). GGG'nin iç API'si çözümlenmez, HTML kazınmaz,
headless tarayıcı yok, Steam'e sessiz geri düşüş yok.

| | |
|---|---|
| İstek | `GET https://allpatchnotes.com/g/path-of-exile-2/feed.xml` — tur başına **tek** istek, sunucu sayısından bağımsız; anahtar, giriş, çerez yok; yönlendirme izlenmez |
| robots.txt | `/` izinli; `/api/`, `/auth/`, `/design/`, `/telegram/` yasaklı; yalnızca adı geçen AI tarayıcıları tümden yasaklı (botun User-Agent'ı `TSQBot` o listede değil) — 2026-12-14'te okundu |
| Kabul edilen cevap | HTTP 200 ve `application/rss+xml` / `application/xml` / `text/xml`. 200 dönen HTML bir hata sayfası `Malformed`'dır, boş akış değildir |
| Yoklama | `Updates:AllPatchNotes:PollIntervalMinutes` (15 dk, `MinimumPollInterval`); cevap `max-age=0` diyor, kendi önbellek ömrü yok |
| Kart bağlantısı | APN'deki yazı sayfası `https://allpatchnotes.com/g/path-of-exile-2/<yazı>`; akıştaki bağlantılar hiçbir zaman ziyaret edilmez |

**Gerçek cevapta gözlenenler (2026-12-14, yerel ağ, salt-okuma):** HTTP 200, `application/rss+xml; charset=utf-8`, 38
öğe (1.0.0 ana yaması, 1.0.0 Hotfix 1–9, eski 0.5.x yamaları, birkaç Restart/Maintenance). Her öğede `title`, `link`,
`guid isPermaLink="true"` (yazının APN adresi, `link` ile aynı) ve `pubDate` (RFC 1123); `description` 38 öğenin 22'sinde
var. Ayrı bir resmî GGG bağlantısı veya kategori/tür alanı yok.

### Okuma ve güvenlik

XML DTD'siz okunur (DTD yasak: varlık genişletme ve dış varlık yok), çözücü yok; bayt (`Updates:MaxResponseBytes`),
karakter, derinlik (16) ve öğe (200) sınırları var. Kök `rss/channel` olmalı ve kanalın `link`'i oyunun APN sayfası olmalı
— başka bir oyunun akışı bu oyun diye okunmaz. Bir öğenin `guid`'i ve `link`'i HTTPS, `allpatchnotes.com`, portsuz,
kimlik bilgisiz, sorgusuz, parçasız ve `/g/path-of-exile-2/<yazı>` yolunda olmalı; başka host, başka oyun veya başka yol
reddedilir. Yalnızca açıkça aynı olan biçimler birleştirilir (hostun büyük/küçük harfi, tek sondaki eğik çizgi). Bozuk
tek öğe atlanır ve sayılır; diğerleri okunur. `pubDate` kültürden bağımsız okunur; eksik/okunamayan/gelecekteki tarih
bilinmiyordur (öyle bir yazı gönderilmez), asla "şimdi" yapılmaz.

**AI özetleri kullanılmaz:** APN'nin `description` alanı AI ile yazılmış bir özet olabiliyor ve bazı hotfix'lerde hiç
yok. Bu alan **hiç okunmaz** — sınıflandırıcıya, gövdeye, alıntıya, içerik özetine (hash) veya karta girmez. Açıklaması
olmayan bir hotfix tam geçerli bir yazıdır. Yeni bir AI çağrısı yapılmaz; yazılar ayrıca indirilmez.

### Sınıflandırma (`PathOfExile2UpdateClassifier`, yalnızca başlık)

| Karar | Ne zaman | Gerekçe |
|---|---|---|
| `NotUpdate` | mağaza, supporter pack, Twitch drops, oyuncu sayısı, yarışma, fragman, rehber, yayın, satış… | `excluded_topic` |
| `NotUpdate` | yalnızca restart/bakım ("0.5.5h Restart", "Server Maintenance") | `maintenance_or_restart` |
| `Ambiguous` | Path of Exile 1'i anan başlık | `other_game_title` |
| `Update` | "Hotfix" ("1.0.0 Hotfix", "1.0.0 Hotfix 9") | `hotfix` |
| `Update` | "Patch Notes" ("0.5.5h Patch Notes") | `patch_notes` |
| `Update` | "Content Update" ("Content Update 1.0.0 — Path of Exile 2: Full Release") | `content_update` |
| `Ambiguous` | diğer her şey — yalnızca sürüm numarası veya yalnızca "update" kelimesi tür değildir | `untyped_title` (status/log'da görünür, gönderilmez) |

Sürüm/hotfix listesi kodda yoktur; akış tam değişiklik metnini vermediği için madde sayısı veya build şartı da yoktur.
Gerçek akışta (38 öğe): 34 `Update` (hotfix, patch notes, content update), 4 `NotUpdate` (restart/bakım), 0 `Ambiguous`.

### Kimlik, düzeltme, tekrar

Kimlik RSS `guid`'idir: doğrulanmış kanonik GUID'in SHA-256'sı, küçük harf hex (64 karakter = modülün kimlik sınırı),
böylece uzun bir GUID asla kesilmez. Başlık ve sürüm kimlik değildir: 1.0.0 ana yaması ve her hotfix ayrı yazıdır. GUID'i
eksik veya geçersiz bir yazı atlanır; başlığa veya sürüme geri düşülmez. Aynı GUID ikinci turda veya restart'ta ikinci
kart üretmez; başlığı, bağlantısı veya tarihi değişirse yeni kimlik oluşmaz, mevcut mesaj sessizce düzenlenir. Yalnızca
AI açıklaması değişirse hash ve kart değişmez. Outbox kaynak anahtarı `allpatchnotes:path-of-exile-2:<kimlik>`.
Tekrar önleme mevcut gönderim kayıtları ve outbox'tır; ayrı bir tablo yoktur, migration yoktur.

### Kart

"🛠️ Path of Exile 2 Güncellemesi" · başlık (ör. **1.0.0 Hotfix 9**) · "Path of Exile 2 için yeni yama notları yayımlandı." ·
[Yama notlarını oku](APN yazısı) · "Kaynak: All Patch Notes" · RSS yayın zamanı. Alıntı yoktur (highlights `null`); tek
embed, mention kapalı, başlık güvenle kaçışlanır. Kart, yayımlanan notun oyuna "şimdi uygulandığını" söylemez — sağlayıcı
kendi cümlesini seçer (`IGameUpdateProvider.CardLineKey`); diğer oyunların cümlesi değişmez.

### Hatalar ve kapsam

429/Retry-After, zaman aşımı, 5xx, bozuk XML, HTML cevap ve boyut aşımı kendi türleriyle hatadır; "güncelleme yok"
sayılmaz ve diğer oyunları durdurmaz. Akış en yeni yazıların bir **penceresidir** (38 öğe); sayfalama ve tam arşiv
doğrulanmadı, bu yüzden 24 saatlik eksiksiz yetişme garantisi verilmez. Bir cevabın en eski yazısı modülün yetişme
noktasından yeniyse arada görülmemiş yazı olabilir: tur `partial: the feed no longer reaches back to the catch-up point`
der (`SuccessPartial`), eksik sayısı tahmin edilmez.

### Sınırlar

- **Aracı servis:** APN GGG'den bağımsızdır; yazıyı geç indeksleyebilir, kaçırabilir veya kapatabilir. Kartın gecikmesi
  APN'nin indeksleme süresi + en çok 15 dakikadır.
- **Tam metin yok:** akış yama gövdesini vermez; gövdede olup başlığa yansımayan düzeltmeler izlenmez, kart değişiklik
  listesi göstermez.
- **GUID değişimi:** APN bir yazının GUID'ini/slug'ını değiştirirse yeni bir kimlik oluşur ve aynı yama ikinci kez kart
  olabilir; hash bunu çözmez ve farklı hotfix'ler başlık benzerliğiyle birleştirilmez.
- **Pencere:** uzun bir kesintiden sonra akıştan düşmüş yazılar görülmez (ayrıntı bunu söyler).

### Hedef kanal kurulumu (sahibinin onayıyla; bu sürümde uygulanmadı)

Hedef: kanal `1402912090540347513`. Bu ID kodda **yoktur** (ortak Updates kanalı veya varsayılan değil); sunucunun `poe2`
aboneliğine oyun başına kanal olarak atanır.

1. Kanalın doğru sunucuda ve metin tabanlı olduğunu, botun **View Channel**, **Send Messages**, **Embed Links** izinlerine
   sahip olduğunu doğrula.
2. Oyun **kapalıyken** `/tsq-admin modul:updates islem:game-channel` → `kanal:` alanında ID'si `1402912090540347513` olan
   kanalı seç → listeden **Path of Exile 2**'yi seç. ("oyun henüz açık değil" yanıtı beklenir.)
3. `/tsq-admin modul:updates islem:game-enable` → yalnızca **Path of Exile 2**.
4. `islem:games`, `islem:status`, `islem:doctor` (kanal ve izinler, kaynak, baseline) ve `islem:preview` ile kontrol et.
   İlk geçerli cevap baseline'dır; mevcut arşiv kanala dökülmez.

Önce oyunu açıp sonra kanal değiştirme. Ortak Updates kanalına, diğer oyunların kanallarına, global `Updates:Mode`'a veya
duraklatmaya dokunulmaz. Kanal değişikliği geçmişi yeniden göndermez. Geri alma: `islem:game-disable` ile yalnızca
Path of Exile 2'yi kapatmak.

## Mod, akış ve hata davranışı

`Updates:Mode`: `Off` (varsayılan) / `DryRun` / `Live`. Restart ile değişir. Host'un genel `Delivery:Mode` ayarı `Send`
değilse `Live` fiilen `DryRun`'dır (planlamada **ve** gönderim anında: kuyruktaki canlı kart bekletilmez, iptal edilir).
Etkin mod, **kuyruktaki** kartlara da uygulanır:

| Mod | Kaynak isteği | Yeni kart | Kuyruktaki canlı kart / canlı düzenleme | Kuyruktaki DryRun kartı |
|---|---|---|---|---|
| `Off` | yok | yok | gönderilmez: gönderim **iptal** (`updates_mode_off`), bekleyen düzenleme **atılır** | iptal |
| `DryRun` | var | DryRun kartı (simüle) | gönderilmez: iptal (`updates_mode_dry_run`), bekleyen düzenleme atılır | simüle edilir |
| `Live` | var | canlı kart | gönderilir / düzenlenir | simüle edilir (Discord'a gitmez) |

Kontrol `UpdatesDeliveryPolicy`'dedir: outbox her gönderim, düzenleme ve uzlaştırma sonrası yeniden gönderimden hemen önce
çağırır. Aynı yerde sunucunun **o anki** durumu da denetlenir: kanal yok, duraklatılmış, oyun kapatılmış veya kanal
değişmişse kart iptal edilir. İptal kalıcıdır. Discord'a ulaşmış bir mesaj hiçbir durumda geri alınmaz veya silinmez.
Diğer modüller ve genel outbox etkilenmez.

**Mod değişikliği güvenlidir:** her sunucu en son hangi modda planlandığını saklar (`PlannedMode`). Çalışan mod farklıysa
o modun penceresi **şimdi** başlar (başlangıçta — `Off` iken de — ve her planlamadan önce). Mod kaydedilemezse
kaydedilene kadar yeniden denenir; o zamana kadar ne istek yapılır ne plan. Sonuç: DryRun'da görülmüş veya `Off` iken
yayımlanmış bir güncelleme, mod `Live` olduğunda **gönderilmez**. Aynı modla yeniden başlatma pencereyi değiştirmez;
kesinti telafisi çalışır.

- **Tek ortak istek:** oyun (sağlayıcı + kimlik) başına tek istek; sunucu başına istek yok. Sonuç o oyunu takip eden tüm
  sunuculara dağıtılır. Bir oyunu hiçbir sunucu almıyorsa (modül kapalı, kanal yok, duraklatılmış veya oyun kapalı) o oyun
  için istek de yapılmaz.
- **Aralık:** proje varsayılanı `Updates:PollIntervalMinutes` (5 dk) **veya** kaynağın cevabıyla bildirdiği önbellek ömrü
  (`Cache-Control: max-age`, yoksa `Expires − Date`), hangisi uzunsa — en çok 2 saat. Steam bugün yaklaşık 60 dk bildirir:
  daha erken sormak aynı önbellekli cevabı döndürür. Bu Steam'in belgelenmiş bir kotası değildir.
- **Hatalar asla "güncelleme yok" sayılmaz** ve ayrı tutulur: `RateLimited` (429, `Retry-After`'a uyulur, yoksa 30 dk),
  `Timeout`, `ServerError` (5xx), `HttpError` (diğer durumlar, yönlendirme dahil), `TransportError`, `TooLarge`,
  `Malformed` (JSON değil / bozuk / çok derin), `UnexpectedSchema` (beklenen biçim değil, başka AppID, kullanılabilir duyuru
  yok). Başarı: `SuccessItems`, `SuccessNoNewItems`, `SuccessEmpty`, `SuccessPartial` (geçerli tur, ama bir şey okunamadı —
  ayrıntı `partial: …` ile başlar). Ardışık hatalarda üstel geri çekilme (en çok 6 saat).
- Sonraki kontrol zamanı ve hata sayacı veritabanındadır: restart geri çekilmeyi sıfırlamaz, ek istek üretmez; turlar üst
  üste binmez. Bir oyunun veya sağlayıcının hatası diğer oyunu, diğer modülleri ve host'u etkilemez; kapanış iptali
  normal çalışır.
- **Tek transaction:** duyurular, sınıflandırma, kaynak durumu, teslim kayıtları ve outbox satırları birlikte yazılır.
  Kayıt başarısızsa hiçbiri yazılmaz ve tur bir sonraki aralıkta yinelenir.
- **Gecikme:** güncelleme, Steam cevabında göründükten sonraki kontrol turunda planlanır (kaynak önbelleğiyle en çok
  yaklaşık 1 saat). Yayın saniyesinde teslim garantisi yoktur.

## Güvenli okuma ve bağlantı politikası

JSON derinliği en çok 16, cevap başına en çok 100 duyuru, gövde boyutu sınırı. Cevap istenen AppID için olmalıdır (aksi
`UnexpectedSchema`). Bir duyuru ancak şu koşullarla kullanılır: `feedname` resmî duyuru akışı, kendi `appid`'i (varsa)
eşleşiyor, `gid` yalnızca rakam, başlık boş değil, bağlantı politikadan geçiyor. Diğerleri atlanır ve sayılır; hiç
kullanılabilir duyuru yoksa cevap hatadır. Gelecekteki (1 saatten fazla) veya eksik tarih "yok" sayılır.

Kabul edilen tek bağlantı biçimi: `https://{steamstore-a.akamaihd.net | store.steampowered.com}/news/externalpost/
steam_community_announcements/<gid>` — https, varsayılan port, kullanıcı bilgisi/sorgu/parça yok ve `<gid>` duyurunun
kendi kimliği. Kartta her zaman `store.steampowered.com` biçimi gösterilir. Başka host, başka akışın duyurusu veya başka
bir kimlik reddedilir; renderer da sağlayıcının tanımadığı bir bağlantıyı çizmez. Sayfa GET/HEAD ile **açılmaz**.

## Baseline, kimlik, düzeltme

- **Kimlik:** sağlayıcı + oyun + sağlayıcının duyuru kimliği (Steam `gid`; outbox anahtarı `steam:730:<gid>`). Başlık
  kimlik **değildir**: aynı başlıklı iki güncelleme iki ayrı karttır.
- **Baseline:** bir oyunun ilk geçerli ve boş olmayan cevabındaki tüm duyurular baseline işaretlenir ve **hiç
  gönderilmez** (hangi modda kurulursa kurulsun tektir). Başarısız, bozuk, başka AppID'ye ait veya boş ilk cevap baseline
  kurmaz.
- **Teslim kaydı:** sunucu + sağlayıcı + oyun + duyuru + tür (`update:<oyun>` / `update-dry:<oyun>`). Kanal kimliğe
  **dahil değildir**: kanal değişince eski güncellemeler yeniden gönderilmez, yeni güncellemeler yeni kanala gider, eski
  mesajlar taşınmaz/silinmez. Tekrar yoklama, restart ve redeploy ikinci kart üretmez.
- **Pencere:** bir sunucu yalnızca penceresi başladıktan sonra **hem ilk kez görülen hem yayımlanan** güncellemeleri alır.
  Pencere şunlarda yeniden başlar: kanalın ilk seçilmesi, `resume`, modülün yeniden açılması, mod değişikliği; ayrıca her
  oyunun açıldığı an o oyun için alt sınırdır. Duraklatma/kapalı dönemi telafi edilmez.
- **Yayın zamanı zorunlu:** sağlayıcı zamanı olmayan bir duyuru otomatik gönderilmez; ilk görülme zamanı yayın zamanı
  yerine kullanılmaz veya gösterilmez.
- **Düzeltme:** aynı kimlikte başlık, bağlantı veya yayın zamanı değişirse, sunucunun **şu anki kanalındaki** kartı aynı
  outbox anahtarıyla o turda yeniden planlanır → aynı mesaj **sessizce düzenlenir**. Yalnızca metin değiştiyse kart aynıdır
  ve düzenleme yapılmaz. Düzeltme hiçbir zaman yeni kart oluşturmaz: eski kanaldaki kart olduğu gibi kalır, moderatörün
  sildiği veya outbox kaydı kalmamış kart yeniden oluşturulmaz.
- **Sonradan güncelleme sayılan duyuru** (ör. etiket geç eklendi): baseline değilse ve pencere/catch-up kurallarını
  geçiyorsa **bir kez** gönderilir.
- **Artık güncelleme sayılmayan duyuru:** gönderilmiş kart düzenlenmez ve silinmez; durum kaydedilir, `doctor` gösterir.
- **Belirsiz gönderim:** mevcut outbox uzlaştırması; bağlantı açıklamada da yer aldığı için aynı başlıklı iki kart farklı
  parmak izi taşır.

## Kesinti sonrası ve tutma

- **Catch-up:** yalnızca son `Updates:CatchUpHours` (24 saat) içinde yayımlanmış güncellemeler, tur ve sunucu başına en
  fazla `Updates:MaxCardsPerRound` (3) kart; kalanlar sonraki turlarda. 3 saatlik kesintide yayımlanan iki güncellemenin
  ikisi de gelir; 3 aylık kesinti kanalı doldurmaz. Bunlar proje tercihidir, Steam kotası değildir.
- **Tutma:** başlıklar `Updates:TextRetentionDays` (90 gün) sonra silinir; kimlikler ve teslim kayıtları
  `Updates:DedupRetentionDays` (365 gün) sonra. Yalnızca catch-up penceresinde yayımlanmış duyurular planlandığı için
  silinmiş eski bir duyuru yeniden görünse de gönderilemez; ek olarak silinenlerin en yeni yayın zamanı filigran olarak
  tutulur ve o tarihe kadar yayımlanmış duyurular baseline sayılır. Kimliklerin sıralı olduğu varsayılmaz.

## Kart

```
🛠️ CS2 Güncellemesi                       (başlık → Steam bağlantısı)
**Counter-Strike 2 Update**                (sağlayıcının orijinal başlığı)

Yeni Counter-Strike 2 güncellemesi yayınlandı.

Steam'de Güncelleme Notlarını Gör          (aynı bağlantı)
Kaynak: Steam · <Discord native yayın zamanı>
```

Tek kart. Ping yok (`MentionPolicy.None`, düzenlemeler de ping'siz); `@everyone`, rol pingi yok. Yapay zekâ, çeviri,
görsel, debug kimliği, ham kimlik veya sağlayıcı cevabı yok. Sağlayıcıdan gelen her metin (başlık, bölüm adı, madde, sürüm)
Discord sınırına göre kısaltılır ve mention, markdown veya bağlantı üretemez (`DiscordText.Untrusted`). Sabit metinler
Türkçe (İngilizce yedek). CS2 kartı yalnızca başlık + cümle + bağlantıdır (Steam özet vermez; değişmedi).

Sağlayıcı özet veriyorsa (Blizzard forumu) kart ayrıca sürüm/build satırını ve değişiklik listesinden **kısa bir alıntıyı**
gösterir:

```
🛠️ WoW: Forever Güncellemesi               (başlık → Blizzard forum bağlantısı)
**Beta Client Update - September 22**
1.60.1 · Build 69977                       (yalnızca gönderide varsa)

**Bug Fixes**                              (en çok 3 bölüm)
• …                                        (bölüm başına en çok 3 madde, madde en çok 160 karakter)
_… ve 150 değişiklik daha_                 (gönderide kalan değişiklik sayısı)

Yeni World of Warcraft: Forever güncellemesi yayınlandı.

Blizzard Forumunda Güncelleme Notlarını Gör
Kaynak: Blizzard · <Discord native yayın zamanı>
```

Alıntı deterministik kesilir (yaklaşık 1100 karakteri aşmadan durur), gönderinin tamamı hiçbir zaman karta konmaz ve resmî
bağlantı her zaman yer alır.

## Komutlar (Sunucuyu Yönet; tüm cevaplar yalnızca kullanana görünür)

| Komut | Ne yapar |
|---|---|
| `/tsq-admin modul:updates islem:configure kanal:` | Güncelleme kanalı (bu sunucuda, botun görebildiği metin/duyuru kanalı; View Channel + Send Messages + Embed Links denetlenir) |
| `/tsq-admin modul:updates islem:games` | Kayıtlı oyunlar ve bu sunucuda açık/kapalı durumu |
| `/tsq-admin modul:updates islem:game-enable` / `game-disable` | Bir oyunu açar / kapatır: yalnızca kayıtlı oyunları listeleyen özel bir seçim açılır (seçilene kadar hiçbir şey değişmez) |
| `/tsq-admin modul:updates islem:game-channel [kanal:]` | Bir oyuna **kendi kanalını** verir. `kanal:` verilirse sonra oyun seçilir; verilmezse önce kanal seçimi açılır (içinde "Ortak güncelleme kanalını kullan" düğmesiyle), sonra oyun. Oyun seçilene kadar hiçbir şey kaydedilmez |
| `/tsq-admin modul:updates islem:pause` / `resume` | Gönderimi duraklatır / sürdürür (duraklatma dönemi telafi edilmez) |
| `/tsq-admin modul:updates islem:preview` | Seçilen oyunun kayıtlı en son gerçek güncellemesinin veya açıkça **sentetik** (bağlantısız) bir örneğin kartını yalnızca yöneticiye gösterir |
| `/tsq-admin modul:updates islem:status` | Mod, modül, kanal, açık oyunlar; oyun başına son başarılı kontrol, son sonuç, sonraki kontrol, son bulunan güncelleme, Discord'a gerçekten ulaşan son kart |
| `/tsq-admin modul:updates islem:doctor` | Mod, modül, kanal ve izinler, oyunlar, kaynak sağlığı, baseline, son cevap (güncelleme/belirsiz/atlanan), kapsama boşluğu, kayıt durumu |

### Oyun başına kanal

Sunucunun **ortak güncelleme kanalı** (`islem:configure`) her oyunun varsayılanıdır. Bir oyuna `islem:game-channel` ile kendi
kanalı verilebilir; kendi kanalı olmayan oyun ortak kanala gönderir.

- Önce ortak kanal ayarlanmalıdır (oyunların geri düşeceği yer ve gönderim penceresinin sahibi odur).
- Kanal, oyun açılmadan önce de seçilebilir; oyunu açıp kapatmak kanalını değiştirmez.
- Bir oyunun kanalını değiştirmek (ya da ortak kanala geri almak) **hiçbir güncellemeyi yeniden göndermez**: gönderim kaydı
  sunucu + oyun + gönderi başınadır, kanaldan bağımsızdır. Sonraki güncelleme yeni kanala gider; önceki kartlar yerinde
  kalır ve artık düzenlenmez (düzeltmeler yalnızca oyunun **güncel** kanalındaki kartı düzenler).
- Kanal değiştiği anda kuyrukta bekleyen kart iptal edilir (ne eski ne yeni kanala gönderilir).
- Ortak kanalı değiştirmek, kendi kanalı olan oyunu taşımaz. Duraklatma, modül anahtarı ve mod bütün oyunlar için ortaktır.
- `doctor` her oyunun kendi kanalını ve izinlerini (View Channel + Send Messages + Embed Links) ayrıca denetler; o kanaldaki
  kalıcı gönderim sorunu o oyunun satırında görünür. `status` ve `games` oyunun kanalını gösterir.

Genel kullanıcı komutu yoktur (ilk sürüm otomatik bildirim + yönetimdir). Komutlar modül kapalıyken de çalışır. Yeni slash
komutu eklenmez: `/tsq-admin` şeması değişmez, işlemler autocomplete ile görünür.

Salt-okuma CLI: `dotnet run --project src/ToroSquad.Bot -- updates check [--game cs2]` — gerçek kaynağı oyun başına bir
kez okur ve her duyuru için kimlik, yayın zamanı, karar + gerekçe ve başlığı yazar. Veritabanı açılmaz, Discord'a
bağlanılmaz, API anahtarı istenmez, duyuru metni yazdırılmaz. Otomatik test paketi internete çıkmaz.

## Gizlilik ve veri

Kişisel veri tutulmaz. Tablolar (yalnızca ekleme yapan `UpdatesModule` migration'ı):

| Tablo | İçerik |
|---|---|
| `updates_source_state` | Sağlayıcı + oyun başına yoklama durumu (baseline, son sonuç, hata sayacı, sonraki kontrol, filigran) |
| `updates_item` | Duyuru kimliği, bağlantı, başlık ve — sağlayıcı veriyorsa — sınırlı kart alıntısı (`Highlights`: sürüm, build, ilk bölümlerin ilk maddeleri; en çok 4000 karakter; ikisi de 90 gün), yayın zamanı, ilk/son görülme, içerik hash'i, karar + gerekçe |
| `updates_guild_config` | Sunucu, kanal, duraklatma, pencere zamanları, son planlanan mod — kullanıcı kimliği yok |
| `updates_subscription` | Sunucu + oyun, açık/kapalı, açılma zamanı |
| `updates_delivery` | Sunucu + duyuru + tür + kanal (365 gün) |

Duyurunun tam metni, yazar, etiketler ve ham API cevabı saklanmaz; saklanan tek türetilmiş metin yukarıdaki sınırlı kart
alıntısıdır (CS2 için boştur). Migration'lar: `UpdatesModule` (beş tablo) ve `UpdatesItemHighlights` (tek nullable kolon). Bot bir sunucudan ayrılıp saklama süresi dolduğunda o
sunucunun kanal, oyun ve teslim kayıtları diğer sunucu verileriyle birlikte silinir; duyurular ve kaynak durumu sunucu
verisi değildir.

## Canlıya alma (sahibinin onayıyla)

Migration ekleme yapar; yine de önce yedek doğrulanır.

1. Veritabanı yedeğini doğrula (`/data/backups`, son günlük yedek).
2. PR'ı merge et → Railway deploy eder. `Updates:Mode=Off` olduğu için davranış değişmez.
3. Loglarda migration'ın (`UpdatesModule`) başarıyla uygulandığını gör.
4. `scripts/Sync-Commands.ps1` ile önce dry-run: slash şeması değişmediği için "Nothing to change" beklenir.
5. `/tsq-admin modul:updates islem:configure kanal:#kanal` → `/modules enable updates` →
   `/tsq-admin modul:updates islem:game-enable` → `islem:doctor`.
6. `TOROSQUAD_Updates__Mode=DryRun` (restart). İlk geçerli cevap baseline'dır. `doctor`'da kaynak sağlığını ve baseline'ı,
   loglarda `[DRY-RUN]` kartlarını izle.
7. `/tsq-admin modul:updates islem:pause`.
8. `TOROSQUAD_Updates__Mode=Live` (restart). Duraklatılmış tek sunucu varken kaynak isteği de yapılmaz.
9. `/tsq-admin modul:updates islem:resume` → yalnızca bu andan sonra yayımlanan güncellemeler canlıya gider.

7–9 arası sıra temkinli yoldur; mod değişikliği kuralı sayesinde DryRun'dan doğrudan `Live`'a geçmek de DryRun'da
görülen güncellemeleri göndermez (`UpdatesModeTransitionTests`).

Geri alma: `/tsq-admin modul:updates islem:pause`, `/modules disable updates` veya `TOROSQUAD_Updates__Mode=Off`.

**WoW Forever kaynak onarımı (2026-11-10) — PLAN, uygulanmadı; her adım ayrı onay ister:**

1. Yedek ve sürüm: `/data/backups`'taki son günlük yedeğin tarihi; çalışan commit'in beklenen olduğu (başlangıç logu).
2. Kaynak onarımını `Updates:Recovery` **ayarsız** (Apply=false) deploy et. Ortak `Updates:Mode`'a dokunma (Off/DryRun'a
   almak diğer oyunların pencerelerini yeniden başlatır).
3. Kabul (normal tur):
   - Başlangıç logunda `wow-forever update source moved at its provider (349 -> 347,352)`.
   - `islem:doctor`: kapsam `347,352 · 2403040`, oyunun kanalı mevcut WoW kanalı, açıklanmamış hata yok.
   - Kurtarma kapalıyken geçişten önce yayımlanmış geçmiş otomatik gönderilmez.
   - Geçişten sonra yayımlanan yeni geçerli bir güncelleme, ilk başarılı cevaptan önce yayımlanmış olsa bile gönderilir —
     ilk turda gerçek bir kart çıkması hata değildir; aynı kayıt bir kez gönderilir ve mevcut WoW kanalına gider.
   - Beklenen kısmi/kapsam uyarıları açıkça görünür (ör. ilk turda `list page bound … (347)`, 2026-11-11'e kadar beta
     konusunun atlanması), açıklanmamış hata veya kapsam kaybı yoktur.
4. Gerçek production durumuyla önizleme: `TOROSQUAD_Updates__Recovery__Game=wow-forever` (+ istenirse `Items__0…` ve
   `MaxCards`), Apply yok → restart → log satırı ve `islem:doctor` "Kurtarma": hangi gönderiler, `Ready`/`Delivered`,
   hangi kanal.
5. Ayrı açık onayla: sabit seçili kimlik(ler) ve `TOROSQUAD_Updates__Recovery__Apply=true` → restart.
6. Teslim doğrulaması (kartlar WoW kanalında, tek sefer), sonra `TOROSQUAD_Updates__Recovery__*` değişkenlerinin hepsi
   birlikte silinir.

Geri alma: merge commit'i geri al ve deploy et; kaynak 349'a geri taşınır (yeni bir geçiş, spam yok), kurtarma
değişkenleri silinir.

**Sonradan bir oyun eklemek (ör. World of Warcraft: Forever):** yeni sürüm dağıtıldığında oyun kayıtlıdır ama hiçbir
sunucuda açık değildir; açılana kadar o oyunun kaynağına istek de yapılmaz ve mevcut oyunlar etkilenmez. Sıra: yedek →
merge/deploy (`UpdatesItemHighlights` migration'ı tek nullable kolon ekler; komut sync gerekmez) →
`/tsq-admin modul:updates islem:game-enable` → oyunu seç → `islem:doctor`. O oyunun ilk geçerli cevabı baseline'dır;
yalnızca açıldıktan sonra yayımlanan güncellemeler gönderilir. Mod zaten `Live` ise ayrıca DryRun gerekmez; temkinli yol
yine `pause` → aç → `doctor` ile baseline'ı gör → `resume`'dur (duraklatma tüm oyunları kapsar).

## Sınırlar

- Yalnızca resmî duyuru akışında yayımlanan güncellemeler görülür; duyurusu olmayan bir istemci güncellemesi görülmez.
- Gecikme en çok yaklaşık 1 saat (kaynak önbelleği) + bir yoklama aralığı.
- Sınıflandırıcı temkinlidir: alışılmadık başlıklı ve etiketsiz bir güncelleme `Ambiguous` kalıp gönderilmeyebilir
  (`doctor` ve loglar gösterir).
- Kuyruktayken iptal edilen (duraklatma, kanal değişikliği, oyun/modül kapatma, mod) veya outbox denemeleri tükenip
  kalıcı hataya düşen (ör. kanalda izin yok, uzun Discord kesintisi) bir kart sonradan yeniden gönderilmez; kanal sorunu
  `doctor`'da görünür.
- Düzeltme yalnızca değişikliğin görüldüğü turda ve sunucu o anda etkinken uygulanır; duraklatma sırasında gelen düzeltme
  sonradan uygulanmaz.
- Bir oyun açıldıktan sonra ama ilk başarılı cevaptan önce yayımlanan güncelleme baseline'da kalır ve gönderilmez.
- 24 saatten uzun kesintide daha eski güncellemeler gönderilmez.
- CS2 kartında yama notu alıntısı yoktur (Steam cevabından özet çıkarılmaz); çeviri yoktur. Oyun başına kanal vardır
  (`islem:game-channel`); oyun başına ayrı duraklatma veya ayrı mod yoktur.
- **WoW Forever:** yalnızca ABD/İngilizce forum okunur. Ayrı açılmış bir güncelleme konusu, son doğrulanmış
  güncellemesinden sonra 7 gün takip edilir; daha sonra eklenen bir Blizzard yanıtı veya düzeltme görülmez (izlenen
  konuda süre sınırı yoktur). Aynı anda en çok 5 konu takip edilir. Güncelleme olarak doğrulanmamış bir konudaki
  (ör. `Ambiguous` kalan) Blizzard yanıtları takip edilmez. Türsüz başlıklı bir duyuru ancak Blizzard uygulanmış bir
  değişikliği "we …" ya da edilgen yapıyla söylerse gönderilir.
- **WoW Forever — hotfix konusu:** yalnızca açılış gönderisine eklenen (yanıtı olmayan) bir gün gönderilmez, ayrıntıda
  gösterilir. Tarih satırı tam tarih olmalı ("November 9, 2026"); Blizzard biçimi değiştirirse (yılsız tarih, başka dil)
  açılış gönderisi bütün hâliyle tek gönderi gibi davranır ve her yeni gün onun kartını düzenler — günlük yanıtlar yine
  ayrı kartlardır. Blizzard yeni ay için yeni bir hotfix konusu açarsa o konu yeni konu olarak bulunur ve 7 gün takip
  edilir; kalıcı izleme için `WatchedTopicIds` güncellenmelidir.
- **WoW Forever — keşif penceresi:** General Discussion çok hareketli (3 sayfa ≈ 4,5 saat); 15 dakikalık turlarla yeter,
  4,5 saati aşan bir kesintiden sonra arada açılmış bir Blizzard duyurusu görülmeyebilir (ayrıntı `partial: list page
  bound …` der; gerekirse kurtarmayla adlandırılarak alınır).
- **Deadlock — forumdaki düzeltmeler görülmez:** Valve'ın resmî Changelog forumuna yalnızca yanıt olarak eklediği küçük
  düzeltmeler (Steam duyurusu olmayanlar) bildirilmez; forum otomatik istemcilere tarayıcı doğrulaması döndürdüğü için
  okunmuyor. Valve Steam duyurusunu düzenleyip değişikliği oraya eklerse mevcut kart düzenlenir.
- **Deadlock — sınıflandırıcı sezgiseldir (kalan riskler):** gerçek akıştaki 39 duyurunun hepsi doğru sınıflanıyor, ama
  kurallar bu akıştan çıkarıldı. Gönderilmeyebilecek: başlığında "update" olmayan, sayfasının adını taşımayan, "this /
  today's update …" demeyen ve bölümlerinde değişiklik cümlesi kurmayan bir güncelleme (`Ambiguous` ya da `NotUpdate`).
  Yanlışlıkla gönderilebilecek: başlığı bir güncelleme sayfasının adıyla başlayıp o sayfaya bağlanan bir tanıtım, "coming
  soon" demeden yapılan adlandırılmış bir ön duyuru, ya da "today's update adds <kahraman>" diye yazılmış tek kahraman
  tanıtımı (gerçek akışta örnekleri yok). Tek kahraman tanıtımları Steam'de de "güncelleme" olarak dosyalanıyor; TSQ
  bunları bilerek göndermez.
- **Sınıflandırıcı bilerek temkinli (bilinen risk):** hariç tutulan bir kelime türden önce gelir — "Hotfixes and
  Maintenance", "Weekly Hotfixes", "Patch Notes Preview", "Hotfixes Incoming" gibi karışık başlıklar `NotUpdate` olur ve
  uyarı üretmez; build'siz, listesiz ve "we …" diye uygulama söylemeyen tek satırlık bir hotfix `no_change_list`
  (Ambiguous) kalır. Bunlar kaçan gerçek güncelleme olabilir; politika değişikliği ayrı bir karardır.
- **Kategori geçişinden sonra eski konular (bilinen risk):** eski kategorinin son 7 günde doğrulanmış güncelleme konuları
  takip listesinde kalır; her tur en çok 5 boşa istek harcar ve "atlandı" olarak sayılır (başka kategoride oldukları için
  okunmazlar), 7 gün dolunca kendiliğinden çıkarlar. Bu sürümden önce gönderilmiş WoW kartlarının outbox anahtarı
  `blizzard:349:…` idi; yeni anahtar `blizzard:wow-forever:…` olduğundan o kartlar düzenlenmez (beta konusu zaten
  okunmuyor). Yinelenen kart oluşmaz (gönderim kaydı anahtardan bağımsızdır). Bundan sonraki kategori değişiklikleri kart
  kimliğini değiştirmez.
- İzlenen (ana) konunun kendisi veya kategori listesi okunamazsa tur bilerek başarısız olur: ana kaynağın kalıcı hatası
  "kısmi başarı" olarak gizlenmez. Bu sürede yeni konular da keşfedilmez; kaynak düzelince yetişme penceresi
  (`CatchUpHours`) içindekiler bulunur.
- Okunamayan **yeni** bir konu, yetişme noktasını en çok `CatchUpHours` kadar bekletir; bu sürede `status`'taki "son
  başarı" ilerlemez (tur sonucu `SuccessPartial`'dır). Konu `CatchUpHours`'tan eskiyince beklemeyi bırakır.
- **Kategori değişikliği:** `Updates:WowForever:ForumCategoryIds` (ve izlenen konu) güncellenip bot
  yeniden başlatıldığında bu **açık bir kaynak geçişidir** ve başlangıçta, hiçbir istek yapılmadan önce kaydedilir. Yeni
  kategoride ikinci bir "ilk cevap baseline'ı" alınmaz; çizgi geçiş anıdır: o ana kadar yayımlanmış her şey geçmiştir ve
  gönderilmez, o andan sonra yayımlanan gerçek güncelleme — ilk başarılı cevaptan önce yayımlanmış olsa bile —
  gönderilir. Eski kategorinin kayıtları ve baseline'ı korunur; eski kaynağın geri çekilmesi sıfırlanır ve yeni kategori
  hemen sorulur. Bu yüzden ayarı, yeni kategoride ilk güncelleme yayımlanmadan **önce** değiştirin: geçişten önce
  yayımlanmış olan gönderilmez (gerekirse `Updates:Recovery`). (Henüz hiç cevap almamış bir oyun taşınırsa olağan ilk
  baseline alınır.)
- Ayar notu: listeler (`ForumCategoryIds`, `WatchedTopicIds`) verilirse varsayılanın yerine geçer; verilmezse 352 + 347 ve
  hotfix konusu 2403040. Sınıfta liste varsayılanı yoktur (yapılandırma bağlama bir diziye ekler, ezmez). Eski tek
  kategori anahtarı `ForumCategoryId` artık **reddedilir** (başlangıç doğrulaması), sessizce yok sayılmaz. Etkin kapsam
  `islem:status` / `islem:doctor`'da ve `updates check`'te görünür; CLI ile bot aynı yapılandırma bağlamasını kullanır.

## Doğrulama durumu

- **TESTED_OFFLINE:** Steam isteği (adres, AppID, anahtar yok), tüm sonuç sınıfları, boyut/derinlik/şema/AppID
  doğrulaması, bağlantı politikası; sınıflandırıcı (güçlü, olumsuz, belirsiz, Unicode, kesik metin, yanıltıcı "update");
  baseline, tekrar/restart, düzeltme (yalnızca düzenler, eski kanala dokunmaz), silinen kart, yeniden sınıflandırma,
  duraklatma, kanal/oyun/modül değişiklikleri, tek ortak istek, catch-up, tutma (hâlâ listelenen duyuru silinmez), sunucu
  verisi temizliği, geri çekilmenin restart'ta korunması, atomik tur, hata yalıtımı; mod geçişleri (Off, DryRun, Live,
  kuyruktaki gönderim/düzenleme/uzlaştırma, DryRun→Live, pause→Live→resume, Off→Live, gönderimi kapalı host, mod
  kaydının yeniden denenmesi); kart güvenliği; ikinci uydurma oyun + sağlayıcı; yetki (`UpdatesSteamProviderTests`, `UpdatesClassifierTests`, `UpdatesTests`,
  `UpdatesModeTransitionTests`, `UpdatesArchitectureTests`, `TsqAdminCommandTests`).
- **Gerçek kaynak (yerel ağ, 2026-10-05):** `updates check` — HTTP 200, 20/20 duyuru kullanılabilir, 0 atlandı; 17
  `Update`, 1 `Ambiguous` (Call II Arms-ory), 2 `NotUpdate` (Rush Hour, Cologne 2026: Ranked Series).
- **WoW Forever — TESTED_OFFLINE:** HTML okuyucu (başlık/paragraf/iç içe liste, varlıklar, atlananlar, bozuk işaretleme,
  sınırlar), bölüm/sürüm/build çıkarımı, sınırlı alıntı ve saklama biçimi; sınıflandırıcı (türler, hariç tutulanlar, başka
  sürümler, izlenmeyen konudaki yanıt, yalnızca-özet, değişiklik listesi yok); sağlayıcı (istekler, izlenen konu, yeni
  konular, indirilmeyenler, iki yoldan tek gönderi, sayfalama, sınırlar, tüm hata türleri, bağlantı politikası); uçtan uca
  (ilk çalıştırma, izlenen konuya yeni Blizzard yanıtı, ayrı Client Update konusu, kart üretmeyenler, düzenleme, uzun
  liste, zararlı metin, hata sonrası kayıpsız devam, CS2 ile yan yana, alıntının saklanıp silinmesi; doğrulanmış konunun
  takibi — konu en yeni konulardan düştükten sonra gelen Blizzard yanıtı tek kart, oyuncu yanıtı hiç, sayı sınırı ve
  süre dolumu, izlenen konu takip yeri harcamaz; kategori geçişi — olağan restart, eski içerik gönderilmez, geçişten
  sonraki ilk güncelleme ilk başarılı cevaptan önce yayımlansa da gönderilir; hata yalıtımı — takip edilen konu 500 /
  zaman aşımı / bozuk JSON / çok büyük cevap verse de yeni güncelleme bulunur, bir hafta boyunca kalıcı hata keşfi
  durdurmaz, 429 turu düşürür ve yetişme noktasını ilerletmez, okunamayan yeni konu diğerlerini durdurmaz ve sonra
  gönderilir; yetişme — 8, 10 (restart ile) ve 20 saatlik aradan sonra açılmış konu bulunur, 30 saatte 24 saat ve 3
  sayfa sınırı, başarısız turlar yetişme noktasını ilerletmez; uzun konuda birbirinden uzak iki Blizzard yanıtı tek turda;
  en kötü tur 27 istek, geçerli hiçbir ayar 50'yi aşamaz; kaydedilemeyen tur oyunun kendi aralığından önce yinelenmez)
  (`UpdatesForumContentTests`, `UpdatesWowForeverClassifierTests`, `UpdatesBlizzardForumProviderTests`,
  `UpdatesWowForeverTests`). Gerçek kaynak (yerel ağ, 2026-10-05): `updates check --game wow-forever` başarılı.
- **WoW Forever çıkış kaynağı (2026-11-10) — TESTED_OFFLINE:** beta profili canlı gönderileri kaçırır / canlı profil
  bulur; 352 ↔ üst 346 ayrımı; Dungeon XP ve PvP düzyazı → `applied_change`; Class Tuning → `planned_change`; oyuncu /
  alıntı / başka sürüm / Known Issues / bakım / podcast yanlış pozitif yok; günlük yanıt tek kart, tekrar tur ve restart
  yinelemez; #1 + aynı günün yanıtı tek kart; konu adı değişince kart değişmez; yanıt düzeltmesi aynı kartı düzenler;
  gün içerikten, zaman `created_at`'ten; ilk kurulum spam yok, kurulu abonelikte geçiş eski içeriği göndermez; geçiş
  sonrası ilk istek hatası + restart veri kaybetmez; kurtarma önizlemesi yazmaz, öneri asla uygulanmaz, uygulama yalnızca
  sabit `Items` listesini bir kez gönderir (yeni yanıt, restart, gün değişimi seçimi değiştirmez; normal turla aynı turda
  tek kayıt; outbox'ta bekleyen kart restart'ta yinelenmez), başka oyuna/sunucuya ve duraklatılmış sunucuya dokunmaz;
  açılış gönderisinin ilk günü silinince/yeniden sıralanınca/tarihi okunamayınca kart başka güne dönmez; oyunun kanalı
  korunur; liste sırası geçiş değildir; 429 /
  bozuk / büyük cevap, okunamayan Blizzard gönderisi sayılır, kategori başına sayfa sınırı, sabitlenmiş konu listeyi erken
  bitirmez; gerçek HTTP sayacıyla tur başına en çok 50 istek (`UpdatesWowForeverLiveSourceTests`,
  `UpdatesWowForeverLiveTests`).
- **WoW Forever çıkış kaynağı — gerçek resmî kaynak, yerel (2026-11-10, salt-okuma):** `updates check` (yukarıda).
- **Yerel, production benzeri durumla doğrulandı (production DB değil):** loglardan çıkarılan durum (oyun 2026-10-05'te
  açık, kendi kanalı, son beta kartı 2360696:10) yerel bir test veritabanında kuruldu ve gerçek foruma karşı çalıştırıldı:
  geçiş eski hiçbir şeyi göndermedi, 2403040'ın üç günü doğru başlık/zamanla baseline oldu; kurtarma önerisi
  `2403040:5` (November 9, 2026) → oyunun kanalı, 1 kart; önizleme hiçbir şey yazmadı.
- **Gerçek production teslim kayıtlarıyla doğrulanmadı:** production'daki abonelik penceresi, etkin kanal, mod/duraklatma
  ve teslim/outbox kayıtları okunmadı (onaylı bir salt-okuma yolu yok). Teslim geçmişiyle karşılaştırılacak beş kurtarma
  adayı: 2403040:1 (November 5), 2403040:4 (November 6), 2406595:1 (Dungeon XP), 2403040:5 (November 9), 2408781:1 (PvP).
  Bu, kurtarma **uygulamasını** bloke eder (önce production'da önizleme); kaynak onarımının commit'ini değil.
  **Production'a alınmadı:** canlı sorun bu sürüm dağıtılana kadar sürer.
- **Deadlock — TESTED_OFFLINE:** sınıflandırıcı (küçük yama, oynanış/başlıklı güncelleme, adlandırılmış büyük
  güncelleme, yeni sistemlerle gelen kahraman dağıtımı, kadroya toplu ekleme, tek kahraman tanıtımları, adlandırılmış ama
  değişiklik içermeyen tanıtım, tek işaretli belirsizler, sahte site bağlantıları, bozuk/kesik metin, sınırlı kopya), yama notu
  okuyucusu (iki düzen, kaçışlı köşeli parantez, liste, görsel, bağlantı, sınırlar), kart alıntısı (tam metinden sayım),
  uçtan uca (ilk çalıştırma, yeni yama tek kart, adlandırılmış güncelleme kartı, kahraman tanıtımı kart değil, düzenleme
  aynı kartı düzenler, kozmetik işaretleme değişikliği düzenleme üretmez, çok uzun yamanın sonundaki düzenleme karttaki
  sayıyı günceller, uzun liste, zararlı metin, kesinti ve 429,
  tur başına tek istek, üç oyun yan yana ve her biri kendi kanalında, CS2 kartı birebir aynı)
  (`UpdatesDeadlockClassifierTests`, `UpdatesDeadlockTests`). Gerçek kaynak (yerel ağ, 2026-10-05, salt-okuma):
  `updates check --game deadlock` — 20/20 duyuru kullanılabilir; 17 `Update`, 1 `Ambiguous` (Apollo - A Cut Above),
  2 `NotUpdate`; akışın tamamı (39 duyuru) sınıflandırıcıdan geçirildi: 27 güncellemenin 27'si `Update`, 12 tanıtımın
  hiçbiri `Update` değil. Resmî forum: **BLOCKED** (tarayıcı doğrulaması). Canlıda **doğrulanmadı**.
- **NOT_VERIFIED:** Railway ağından erişim; canlı Discord kartı (ancak canlıya alındıktan sonra yayımlanan gerçek bir
  güncellemeyle doğrulanabilir — eski bir güncellemeyi test için göndermek bu doğrulama sayılmaz).
