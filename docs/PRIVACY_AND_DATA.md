# Gizlilik ve veri saklama (teknik kayıt)

TSQ Bot mesaj akışı okumaz (mesaj olayları dinlenmez; gateway intent'i yalnızca Guilds), üye listesi indirmez (Guild
Members intent kapalı), presence izlemez. Profil, avatar, kullanıcı adı **saklanmaz**. İlk istisna TSQ Quote'tur: uygulama
bunun için Message Content erişimini (Developer Portal) kullanır ve `/quote` bir üyenin açıkça verdiği **tek** mesajı
(erişim denetimlerinden sonra) bir kez REST ile okur, yazarının görünen adını, kullanıcı adını ve profil fotoğrafını
(Discord CDN) alır, görseli üretip kanala gönderir. Akış: oku → düz metne çevir → çiz → at. Mesaj metni, isim, avatar URL'si
ve baytları yalnızca o isteğin belleğinde yaşar; veritabanına, önbelleğe ve loglara yazılmaz (loglarda yalnızca
kimlikler ve sonuç) ([quote/TSQ_QUOTE.md](quote/TSQ_QUOTE.md)).

İkinci istisna TSQ Özet'tir: `/ozetle` çalıştırıldığı anda o kanalın (thread'de yalnızca thread'in) son üye mesajlarını REST
ile okur. Görünen adları ve okunur hale getirilmiş metni ("Ad: mesaj"; ID yok, bağlantılar yalnızca alan adı, ekler
indirilmeden yer tutucu) **tek bir istekle üçüncü taraf AI işleyicisine**, yani doğrudan **DeepSeek**'e (resmî API,
`api.deepseek.com`) gönderir (Grounded modunda en fazla iki istek). Özet **asla web araması yapmaz**. Gelen özet kanala
normal mesaj olarak, başlığın altında "Yapay zekâ tarafından oluşturuldu; hata içerebilir." satırıyla yazılır. Mesajlar,
transcript, prompt ve cevap bizim tarafımızda yalnızca o isteğin belleğinde yaşar; veritabanına, dosyaya, önbelleğe ve
loglara yazılmaz. Loglarda yalnızca kimlikler, sayılar, token kullanımı, süre ve sonuç bulunur
([summary/TSQ_SUMMARY.md](summary/TSQ_SUMMARY.md)).

Üçüncü durum TSQ Sor'dur: `/sor` sorusunu, o üyenin aynı kanal/thread ve görünürlükteki son (en fazla 8) soru-cevabını,
izin verilen kısa notlarını, görünen adını ve — `kisi`/etiketle sorulan üye için — o üyenin **açıkça paylaştığı** notları
**tek bir istekle** aynı üçüncü taraf AI işleyicisine (doğrudan DeepSeek, resmî API) gönderir. Discord ID'si gönderilmez.
Sor kendi sınırlı verisini **saklar** (aşağıda); Özet'in saklamama sözleşmesi değişmez ve Özet çıktıları, kanal
geçmişleri veya diğer modüllerin kayıtları Sor hafızasına kaynak olmaz ([sor/TSQ_SOR.md](sor/TSQ_SOR.md)).

**DeepSeek'in işlemesi.** Sor ve Özet metni DeepSeek'e resmî API üzerinden gider; DeepSeek bu veriyi kendi kullanım
koşulları ve gizlilik politikasına göre işler ve saklar (bot bunu denetleyemez; veritabanımızdan silmek DeepSeek'teki
kopyaları silmez). Her istekte DeepSeek'in içerik denetimi açıktır. Bu bölüm DeepSeek koşullarının §3.3 maddesi gereği son
kullanıcıyı kişisel verilerin işlenmesi hakkında bilgilendirir.

**Sor'un otomatik web araştırması.** Güncel/herkese açık bilgi gereken sorularda (kur, fiyat, skor, yama/sürüm, haber…)
hangi soruda web'e çıkılacağına model değil uygulama karar verir; arama **DeepSeek'in kendi arama aracıyla, DeepSeek
içinde** yapılır (bot başka bir arama servisine bağlanmaz, sayfa indirmez). Web isteği yalnızca bugünün tarihini, soruyu
(etiketler etkisizleştirilmiş), gerekirse bir önceki web sorusunu, cevap uzunluğuna dair sabit bir cümleyi ve birinci tekil
bir build sorusunda üyenin kendi oyun notlarından **yalnızca çıkarılan oyun/build adlarını** (ör. "Path of Exile 2,
Permafrost Tactician"; notun kendisi, ad, alışkanlık veya arkadaş bilgisi değil) taşır. **Asla gönderilmez**: ham not, sohbet
geçmişi, görünen adlar, Discord ID'leri, diğer notlar, başka bir üye. Bir üye hakkındaki (`kisi`/etiketli), link, gizli bilgi
(şifre, token, IBAN…), iletişim bilgisi (e-posta, telefon, adres), özel konuşma/DM/profil, hafıza veya kişisel soru içeren
sorulara web aracı hiç sunulmaz. Aracın sunulduğu soruda da arama yapıp yapmamaya DeepSeek karar verir. Gösterilen kaynaklar yalnızca aramanın
gerçekten döndürdüğü, herkese açık HTTPS adresleridir; sohbet geçmişine ve kayda kaynaksız temiz cevap yazılır. İlk
kullanımda üyeye yalnızca sorunun genel konusunun web'de arandığı söylenir.

**Yapay zekâ çıktısı bildirimi.** Her `/sor` kartında "🤖 Yapay zekâ tarafından oluşturuldu; hata içerebilir.", her özette
başlığın altında aynı uyarı bulunur (DeepSeek koşulları §8.1).

TSQ Profil Görseli (`/pfp`, `/banner`) istenen üyenin profilini komut anında Discord REST ile okur (Get Guild ve Get Guild
Member; genel banner için Get User) ve görseli Discord CDN bağlantısıyla gösterir. Görsel indirilmez, işlenmez; profil, URL veya
kullanım geçmişi veritabanına, diske, önbelleğe veya loglara yazılmaz (loglarda yalnızca kimlikler ve sonuç; cooldown için
5 saniye boyunca bellekte sunucu + komutu kullanan üyenin ID'si). Kanala gönderilen kart normal bir Discord mesajıdır ve kanal geçmişinde kalır;
Discord'un kendi CDN/önbellek davranışı ayrıca geçerlidir ([pfp/TSQ_PFP.md](pfp/TSQ_PFP.md)).

TSQ Ajanda (`/ajanda`, `/gundem`) yeni veri tutmaz: F1, CS2, voleybol, LFG ve Öngörü modüllerinin zaten tuttuğu kayıtları komut
anında okur ve tek bir kartta gösterir (tablo, dosya, önbellek, sorgu geçmişi yok; bellekte yalnızca kart başına son
tıklama anı, 3 saniye). LFG ilanı başka bir kanalda yalnızca kartın kanalını okuyabilen herkesin ilanın kanalını da
okuyabildiği kanıtlanırsa gösterilir; daha dar okur kitlesi olan, thread veya yaş sınırlı kanaldaki ilan hiçbir iz
bırakmadan dışarıda kalır. Öngörülerden yalnızca başlık, son tahmin saati ve açık/kapalı durumu çıkar; kimin ne tahmin
ettiği, coin ve sonuç çıkmaz. Öngörüler yapılandırmadaki tek öngörü kanalında yayınlandığı için bu kanal kuralına tabi
değildir: başlık ve saat, o kanalı göremeyen üyenin okuduğu kanaldaki kartta da görünebilir. Karta katılımcı adı,
ilan ayrıntısı veya ses odası çıkmaz ([agenda/TSQ_AGENDA.md](agenda/TSQ_AGENDA.md)).

## Tutulan kayıtlar

| Tablo | İçerik | Kimin | Silinme |
|---|---|---|---|
| `guild_settings`, `guild_module_state`, `esports_guild_config`, `esports_filter`, `esports_role_mapping` | Sunucu ayarları; değiştiren yöneticinin kullanıcı ID'si | sunucu | bot sunucudan çıkarıldıktan 30 gün sonra |
| `esports_team_follow`, `esports_user_pref` | Kullanıcı ID + takip edilen takım / spoiler tercihi | kullanıcı | `/privacy delete`, sunucu verisiyle birlikte |
| `esports_role_grant` | Kullanıcı ID + rol ID + botun verip vermediği | kullanıcı | takip bitince / `/privacy delete` |
| `outbox` | Sunucu kanalına gönderilen bildirimlerin içeriği ve durumu (kişisel veri içermez; rol ping ID'leri) | sunucu | sunucu verisiyle birlikte |
| `confirmation` | Kısa ömürlü silme onayı (kullanıcı ID, 5 dk) | kullanıcı | tüketilince / süresi dolunca |
| `esports_match_snapshot`, `esports_known_team`, `esports_provider_state` | Herkese açık maç/takım/sıralama verisi | — | 14 gün görülmeyen maçlar silinir |
| `f1_guild_config` | Formula 1 sunucu ayarları; değiştiren yöneticinin kullanıcı ID'si | sunucu | bot sunucudan çıkarıldıktan 30 gün sonra |
| `f1_session_snapshot`, `f1_result_snapshot`, `f1_standings_snapshot`, `f1_provider_state` | Herkese açık F1 takvim, seans durumu, sonuç ve puan durumu verisi (kişisel veri yok) | — | — |
| `lfg_listing` | TSQ LFG ekip ilanı: ilan sahibinin kullanıcı ID'si, kendi yazdığı oyun adı ve detay, kanal/mesaj ID, durum ve zamanlar; başkasının ilanını kapatan moderatörün kullanıcı ID'si | kullanıcı (sahip; kapatan moderatör) | `/privacy delete` (sahip: ilan oyuncularıyla silinir; moderatör: yalnızca "kapatan" kaydı temizlenir), sunucu verisiyle birlikte |
| `lfg_participant` | İlan ID + oyuncunun kullanıcı ID'si + cevabı (Katıldı / Belki / Bekleme listesinde) + cevap zamanı + bekleme listesindeyken sıra değeri (görünen ad saklanmaz) | kullanıcı | ayrılınca / `/privacy delete`, sunucu verisiyle birlikte |
| `outbox` (LFG etkinlik bildirimleri) | Etiketlenen Joined oyuncuların kullanıcı ID'leri (bildirim içeriği) | kullanıcı | teslimden/bitişten 24 saat sonra; `/privacy delete` ile hemen — o an Discord'a gönderilmekte olan (in-flight) ya da teslimi henüz uzlaştırılan satır hariç: o satır bittikten 24 saat sonra silinir |
| `lfg_guild_config` | İsteğe bağlı LFG kanalı; değiştiren yöneticinin kullanıcı ID'si | sunucu | bot sunucudan çıkarıldıktan 30 gün sonra |
| *(bellek, tablo değil)* LFG form taslakları | `/ekip` / Düzenle formunun adımları arasında: kullanıcı, sunucu, kanal ID'si, yazılan metinler ve seçimler | kullanıcı | **veritabanına hiç yazılmaz**; son kullanımdan 30 dk sonra, kayıt/iptal anında ya da restart'ta silinir; bu kısa ömür nedeniyle `/privacy export/delete` kapsamında değildir |
| `birthday_registration` | TSQ Doğum Günü: kullanıcı ID + **gün ve ay** (yıl yok) + kayıt/güncelleme zamanı; üyenin kendisi veya bir Administrator/sunucu sahibi (`/tsq-admin modul:birthday islem:set`, logda denetim izi: yönetici ID, gün, ay) yazar; üye kendi kaydını `/birthday show` ile, bir Administrator/sunucu sahibi tek bir üyeninkini `/tsq-admin modul:birthday islem:show` ile görür (denetim logu: yönetici ve hedef ID, bulundu mu; tarih yok). Toplu/herkese açık liste yok | kullanıcı | `/birthday remove` / `/privacy delete`, sunucu verisiyle birlikte |
| `birthday_celebration` | Kutlama kaydı: kullanıcı ID, yıl ve kutlanan yerel tarih, duyuruda adı geçti mi, botun verdiği rolün durumu (botun vermediği rol hiç kaldırılmaz) | kullanıcı | ertesi yıl sonunda; `/privacy delete` (botun verdiği rol de geri alınır), sunucu verisiyle birlikte |
| `birthday_announcement`, `birthday_guild_config` | Günlük duyurunun durumu (kişi sayısı, kullanıcı ID'si yok); duyuru kanalı ve değiştiren yöneticinin kullanıcı ID'si | sunucu | 30 gün sonra / bot sunucudan çıkarıldıktan 30 gün sonra |
| `outbox` (Doğum Günü duyurusu) | Duyuru metni: kutlananların mention'ları (kullanıcı ID'leri) | kullanıcı | teslimden/bitişten 2 gün sonra |
| `giveaway` | TSQ Çekiliş: başlatanın kullanıcı ID'si ve o anki görünen adı, ödül ve açıklama metni, kanal/mesaj ID, süre, durum, **katılımcı sayısı** (katılımcı listesi saklanmaz: katılım karttaki 🎉 tepkisidir), bitiren/iptal eden yöneticinin ID'si | kullanıcı (başlatan; bitiren/iptal eden) | `/privacy delete` (ad ve ID'ler kaldırılır, çekiliş kalır), sunucu verisiyle birlikte |
| `giveaway_winner` | Çekiliş ID + tur (0 = çekiliş, N = N. reroll) + sıra + kazananın kullanıcı ID'si | kullanıcı | `/privacy delete`, sunucu verisiyle birlikte |
| `outbox` (Çekiliş kazanan duyurusu) | Duyuru metni: kazananların mention'ları (kullanıcı ID'leri) | kullanıcı | teslimden/bitişten 24 saat sonra |
| `prediction_tournament` | TSQ Öngörü turnuvası: numara, durum, zamanlar, final katılımcı/öngörü sayıları, kapatan yöneticinin ID'si | sunucu (kapatan: kullanıcı) | `/privacy delete` (kapatan ID'si temizlenir), sunucu verisiyle birlikte |
| `prediction_wallet` | Turnuva başına cüzdan: kullanıcı ID, o anki görünen ad, kullanılabilir ve bekleyen TSQ Coin (sanal), doğru/sonuçlanan sayısı | kullanıcı | `/privacy delete` yalnızca görünen adı temizler (oyun kaydı kalır); sunucu verisiyle birlikte silinir |
| `prediction`, `prediction_outcome` | Öngörü: oluşturanın ID'si ve o anki görünen adı, başlık, seçenekler, oranlar, kural, kanal/mesaj ID, durum, zamanlar, sayılar; kilitleyen/sonuçlandıran/iptal eden yöneticinin ID'si ve iptal gerekçesi | kullanıcı (oluşturan; yöneten) | `/privacy delete` oluşturanın görünen adını temizler (kartta "—"), öngörü kalır; sunucu verisiyle birlikte silinir |
| `prediction_entry` | Katılım: kullanıcı ID, öngörü, seçilen sonuç, yatırılan coin, oran ve olası ödeme snapshot'ı, durum (aktif, geri çekildi, kazandı, kaybetti, iade), revizyon, zamanlar, ödeme | kullanıcı | oyun kaydı: `/privacy delete` ile **silinmez**; sunucu verisiyle birlikte silinir |
| `prediction_ledger` | Coin hareketleri (başlangıç, günlük, katılım, tutar artışı/azalışı, geri çekme, kazanç, iade): kullanıcı ID, tutar, sonrası bakiye | kullanıcı | oyun kaydı: `/privacy delete` ile **silinmez**; sunucu verisiyle birlikte silinir |
| `prediction_daily_claim` | Günlük ödül: kullanıcı ID, Türkiye yerel günü, tutar | kullanıcı | oyun kaydı: `/privacy delete` ile **silinmez**; sunucu verisiyle birlikte silinir |
| `prediction_auto_event` | Otomatik futbol: sağlayıcı maç kimliği, organizasyon, takım adları, planlanan başlama (ilk/son), seçilen bookmaker ve sabit oranlar (ham ve ×100), durum/deneme/neden, bağlı öngörü | yok (kullanıcı verisi içermez) | sunucu verisiyle birlikte silinir |
| `prediction_auto_provider` | Sağlayıcının bildirdiği kredi kullanımı, duraklama ve son hata sınıfı | yok | kalıcı işletim verisi |
| `prediction_standing` | Kapanmış turnuvanın ilk 3'ü (coin ve doğru tablosu): kullanıcı ID, o anki görünen ad, final değerler | kullanıcı | `/privacy delete` yalnızca görünen adı temizler; sunucu verisiyle birlikte silinir |
| `outbox` (Öngörü turnuva duyurusu) | Duyuru: ilk 3'ün görünen adları (mention yok) ve final değerleri | kullanıcı | teslimden/bitişten 2 gün sonra |
| `outbox` (Öngörü sonuç duyurusu) | Sonuç duyurusu: öngörü başlığı, kazanan sonuç, kazananların kullanıcı ID'si (mention, yalnız onlara bildirim) ve net kazançları, toplam ödeme | kullanıcı | teslimden/bitişten 2 gün sonra (gönderilen Discord mesajı kanalda kalır) |
| `outbox` (Öngörü haftalık liderlik) | Haftalık liderlik mesajı: ilk 10 üyenin kullanıcı ID'si (embed mention'ı, ping yok) ve coin/doğru değerleri | kullanıcı | teslimden/bitişten 2 gün sonra |
| `prediction_weekly_board` | Haftalık otomatik liderlik kararı: sunucu, hafta anahtarı, planlanan/değerlendirme zamanı, durum (gönderildi/atlandı), turnuva ID'si, katılımcı sayısı | yok (kullanıcı verisi içermez) | sunucu verisiyle birlikte silinir |
| *(bellek, tablo değil)* Öngörü taslak ve onayları | Oluşturma formu değerleri, iptal gerekçesi, turnuva bitirme onayı; kullanıcı ve sunucu ID'si (tahmin formu bellekte hiçbir şey tutmaz) | kullanıcı | **veritabanına hiç yazılmaz**; 5–30 dk sonra, kullanımda veya restart'ta silinir |

TSQ Döviz & Altın kendi tablosunu kullanmaz ve kullanıcı verisi tutmaz: fiyatlar yalnızca bellekte kısa süre önbelleklenir,
komut kullanımları ve sağlayıcı yanıtları kaydedilmez; sağlayıcılara kullanıcıya ait hiçbir bilgi gönderilmez. Günlük 09:00
kartı ortak `outbox` tablosuna yazılır (yalnızca fiyatlar, kullanıcı ID'si yok).

TSQ Randomizer tablo kullanmaz ve hiçbir şey saklamaz: zar, sayı, seçim ve yazı/tura sonuçları ile `/sec` seçenek metinleri
kaydedilmez ve loglanmaz (yalnızca Debug düzeyinde komut/sunucu/kullanıcı ID'si/aralık gibi meta veri; üretimde yazılmaz).

TSQ Öngörü silmesinin sonucu: `/privacy delete` Öngörü ekonomisini **silmez ve sıfırlamaz**. Bakiye, katılım, coin hareketi,
günlük ödül ve derece kayıtları ortak bir yarışmanın oyun kayıtlarıdır (diğer üyelerin sıralaması onlara bağlıdır) ve
silinmeleri "kaybet → sil → yeniden 1000 al" açığını açardı; bu yüzden korunur, önizlemede ve silme sonrası uyarıda "silinmedi"
olarak bildirilir. Yalnızca kayıtlı görünen adlar (cüzdan, derece, oluşturulan öngörü) kaldırılır. Oyun dışı gerçek bir silme
talebi operatör tarafından ayrıca ele alınır (sahip/hukuki karar). Bot sunucudan ayrılınca modülün o sunucudaki tüm verisi
silinir. Sonuçlanmış/iptal edilmiş öngörü kartının 12 saat sonra Discord kanalından kaldırılması bir veri silme işlemi
**değildir**: yalnızca herkese açık mesaj gider; öngörü, katılımlar, coin hareketleri ve istatistikler veritabanında aynen kalır
(yukarıdaki saklama kuralları geçerlidir). Ayrıntı: [predictions/TSQ_PREDICTIONS.md](predictions/TSQ_PREDICTIONS.md).

TSQ Quote tablo kullanmaz; `/privacy export/delete` kapsamında kaydı yoktur (gönderilen alıntı görseli normal bir kanal
mesajıdır; kanaldan Discord'da silinir).

TSQ Özet tablo kullanmaz; `/privacy export/delete` kapsamında kaydı yoktur. Cooldown'lar yalnızca bellekte tutulan
kullanıcı/kanal ID'si ve süreden ibarettir ve yeniden başlatmada silinir. Gönderilen özet normal bir kanal mesajıdır;
Discord'da silinir.

TSQ Sor kişisel veri tutar, hepsi (sunucu, üye) ile sınırlıdır ve `/privacy export/delete` kapsamındadır:
`sor_user` (hafıza açık/kapalı, ilk kullanım notu), `sor_conversation` + `sor_turn` (teslim edilmiş soru-cevaplar; son
etkinlikten **24 saat** sonra silinir, en fazla 8 tur), `sor_memory_use` (konuşma ↔ not), `sor_memory` (üyenin kendisi
hakkındaki en fazla 30 kısa not, kapsamı ve asgari kaynak kimlikleri; üye silene veya `/privacy delete`'e kadar),
`sor_request` (interaction benzersizliği, durum, hata sınıfı, token sayıları; bekleyen cevap en fazla 15 dakika; kayıt
48 saat). `sor_guild_usage` sunucu günlük toplamlarıdır (üye ID'si yok, 35 gün) ve kişisel silmeyle sunucu sınırı
yenilenmesin diye kalır. `/privacy delete` üyenin bu sunucudaki tüm Sor kayıtlarını (istek kayıtları dahil) siler ve
üyenin paylaşılmış notunu kullanmış diğer konuşmaları geçersizleştirir; `/hafizam`'daki "Sohbetlerimi ve hafızamı sil"
ise içerikleri siler ama günlük kullanım kayıtlarını (yalnız sayı) bırakır. Veritabanından silmek, Discord'a gönderilmiş
cevapları ve sağlayıcıdaki (DeepSeek)/yedeklerdeki kopyaları silmez. Loglarda soru, cevap, not, isim, arama sorgusu veya
URL yoktur.

TSQ Haber kişisel veri tutmaz: `news_guild_config` (sunucu, kanal, duraklatma, zamanlar — kullanıcı ID'si yok), `news_article`
(HLTV haber kimliği, bağlantı, başlık — başlık 30 gün sonra silinir —, yayın zamanı, eşleşme nedeni; açıklama, makale metni
veya görsel yok), `news_delivery` (sunucu + haber + kanal, 365 gün) ve `news_feed_state` (akış durumu ve oyuncu adlarından
oluşan güncel kadro). `/privacy export/delete` kapsamında kaydı yoktur.

TSQ Letterboxd Discord kullanıcı verisi tutmaz; yapılandırmada adı geçen tek bir herkese açık Letterboxd hesabını izler:
`letterboxd_guild_config` (sunucu, hesap, kanal, duraklatma, pencere zamanları — kullanıcı ID'si yok), `letterboxd_entry`
(viewing id, film adı/yılı ve slug/TMDB id, bu kaydın puanı, rewatch, izleme/yayın zamanı, en çok 800 karakterlik inceleme
alıntısı — akışta son görülmesinden 30 gün sonra silinir —, spoiler işareti, bağlantı, poster adresi; ham XML/HTML, tam
inceleme veya geçmişi yok), `letterboxd_delivery` (sunucu + kayıt + kanal, 365 gün) ve `letterboxd_source_state` (akış
durumu). İnceleme metni loglanmaz. `/privacy export/delete` kapsamında kaydı yoktur.

TSQ Bot Updates kişisel veri tutmaz: `updates_guild_config` (sunucu, kanal, duraklatma, pencere zamanları, son planlanan mod
— kullanıcı ID'si yok), `updates_subscription` (sunucu + oyun, açık/kapalı), `updates_item` (sağlayıcının duyuru kimliği,
bağlantı, başlık ve varsa sınırlı kart alıntısı — ikisi de 90 gün sonra silinir —, yayın zamanı, sınıflandırma kararı;
duyurunun tam metni, yazar, etiket veya ham cevap yok), `updates_delivery` (sunucu + duyuru + kanal, 365 gün) ve `updates_source_state` (kaynak yoklama durumu). Sunucudan
ayrılma sonrası saklama süresi dolunca sunucuya ait üç tablo satırı (kanal, oyun, teslim) silinir. Limit reseti
duyurularında yalnızca normalize edilmiş bilgi (tür, aşama, plan ve model adları, zamanlar, gönderi kimliği) ve özgün
duyurunun bağlantısı tutulur; bağlantı, duyuruyu yapan herkese açık hesabın adını içerir. Kullanıcı hesabı, kota veya oturum
bilgisi okunmaz. Ayrıntı: [updates/TSQ_UPDATES.md](updates/TSQ_UPDATES.md), [updates/AI_RESETS.md](updates/AI_RESETS.md).

Discord ID'leri kayıpsız (64-bit) saklanır.

## Kullanıcı hakları
- `/privacy export`: yalnızca çağıranın, yalnızca o sunucudaki kayıtları (JSON).
- `/privacy delete`: önizleme → onay (5 dk, tek kullanımlık, aynı kullanıcı + aynı sunucu). Takipler ve tercihler silinir;
  **botun verdiği** bildirim rolleri geri alınır; kullanıcının önceden sahip olduğu roller korunur. Rol geri alınamazsa
  uyarı gösterilir ve arka planda yeniden denenir.

## Sunucudan çıkarılma
Bot sunucudan çıkarıldığında zaman damgası tutulur; **30 gün** (`Bot:GuildDataRetentionDays`) sonra o sunucuya ait tüm
kayıtlar silinir. Bot bu süre içinde geri eklenirse silme iptal olur.

## Yedekler
Yedekler aynı verileri içerir; işletmeci yedekleri güvenli tutmalı ve saklama süresini (öneri 14 gün) uygulamalıdır.
Silinen bir kullanıcının verisi eski yedeklerde süre dolana kadar kalabilir — gizlilik politikasında belirtilir.

## Secret'lar
Token ve API anahtarları yalnızca env/user-secrets'tan okunur; loglarda maskelenir; repo testi token/anahtar desenlerini
tarar; kaynak arşivi (`Export-Source.ps1`) yalnızca git'teki dosyaları içerir.

Kullanıcıya yönelik taslak metinler: [policies/privacy-policy.md](policies/privacy-policy.md),
[policies/terms-of-service.md](policies/terms-of-service.md) — **hukuki inceleme gerektiren taslaklardır**.
