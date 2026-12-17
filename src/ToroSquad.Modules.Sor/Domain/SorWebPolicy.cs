using System.Globalization;
using System.Text.RegularExpressions;

namespace ToroSquad.Modules.Sor.Domain;

/// <summary>
/// Whether one question is OFFERED DeepSeek's web search tool, decided by the application. Offering is not searching: with
/// the tool in the request, DeepSeek itself decides whether to run a search (the tool can not be forced, and is not).
/// <paramref name="UseWeb"/>: the request carries the web tool and the web prompt (no history, names, ids or raw notes).
/// <paramref name="RequiresFresh"/>: the question asks for current data (now, latest, price, score, standings, status,
/// schedule, who is where now…): without a verified source the model's answer is NOT shown — the application's controlled
/// "could not verify" reply is. <paramref name="FollowUp"/>: the question only makes sense with the previous question of the
/// same conversation, which is sent along (after passing the same privacy checks). <paramref name="Reason"/>: a short fixed
/// code for logs (never question text), e.g. <c>fresh:status</c>, <c>topic:research</c>, <c>private_data</c>.
/// </summary>
public sealed record SorWebDecision(bool UseWeb, bool RequiresFresh, bool FollowUp, string Reason)
{
    public static SorWebDecision No(string reason) => new(false, false, false, reason);
}

/// <summary>
/// The automatic web decision — deterministic rules, no model, no second request. Two stages, in this order:
/// <list type="number">
/// <item><b>Privacy first.</b> A question asked about a member (the <c>kisi</c> option), with a raw mention or an @, a link,
/// something secret-looking or contact data (password, token, key, e-mail, phone, IBAN, long digit runs), a request about
/// private conversations or someone's profile, a memory request ("hatırla", "unut", "bana X de") or a question about the
/// asker themself is NEVER offered the tool — whatever else it says.</item>
/// <item><b>Intent.</b> Otherwise the tool is offered when the question asks for public information that changes over time.
/// The signals are FAMILIES of wording, not example questions: present-time words (bugün, şu an, hâlâ, still…), "son/en
/// yeni" + a versioned thing (model, sürüm, yama…), prices, rates and sales, scores and results, standings and rankings,
/// yes/no questions about a public event or service ("çıktı mı", "açıldı mı", "çalışıyor mu", "is it down"), schedules
/// ("ne zaman" + a future/ongoing verb, "sonraki maç", "next sale", "when does"), current affiliations ("hangi takımda", "CEO
/// kim"), a recent year; and — without needing fresh data — game meta (patch, build, nerf, tier list…), news, versions and
/// explicit research requests ("araştır", "search"). Turkish suffixes, punctuation, letter case (Turkish and invariant
/// rules) and circumflexes are normalized; greetings in front of a question do not hide it.</item>
/// </list>
/// Plain chat, writing, maths, code and timeless definitions carry none of these signals and are not offered the tool. A
/// short follow-up ("peki euro?", "Peki Tactician etkilendi mi?") inherits the web decision of the previous question of the
/// same conversation, which must itself pass every privacy check.
/// </summary>
public static partial class SorWebPolicy
{
    /// <summary>The longest question that can be a follow-up of the previous web question.</summary>
    public const int MaxFollowUpLength = 80;

    public static SorWebDecision Decide(string question, bool aboutMember, string? previousQuestion = null, int currentYear = 0)
    {
        if (aboutMember)
            return SorWebDecision.No("member");
        var text = Normalize(question);
        if (Blocked(question, text) is { } blocked)
            return SorWebDecision.No(blocked);

        var body = Greeting().Replace(text, "").Trim();
        if (body.Length == 0)
            return SorWebDecision.No("greeting");

        // Both lower-case forms: Turkish rules ("İ"→"i", "I"→"ı") for Turkish words, invariant rules for English capitals ("PRICE").
        var invariant = Greeting().Replace(NormalizeInvariant(question), "").Trim();
        var fresh = FreshSignal(body, invariant, currentYear);

        // "Peki euro?" right after "Dolar bugün kaç TL?": searched WITH the previous question, so the search has its topic.
        if (previousQuestion is not null && body.Length <= MaxFollowUpLength && FollowUpStart().IsMatch(body))
        {
            var previous = Decide(previousQuestion, false, null, currentYear);
            if (previous.UseWeb)
                return new SorWebDecision(true, previous.RequiresFresh || fresh is not null, true, "follow_up");
        }

        if (fresh is not null)
            return new SorWebDecision(true, true, false, "fresh:" + fresh);
        if (TopicSignal(body, invariant) is { } topic)
            return new SorWebDecision(true, false, false, "topic:" + topic);
        return SorWebDecision.No("no_signal");
    }

    /// <summary>
    /// A first-person question about the member's own build or character without which the search may lack its game ("Benim
    /// build nerf yedi mi?", "karakterim için…", "my build"). Only then may a topic taken from the member's own game notes help.
    /// </summary>
    public static bool FirstPersonBuild(string question) => BuildQuestion().IsMatch(Normalize(question));

    /// <summary>The privacy refusal code of a question, or null when nothing blocks the web.</summary>
    public static string? Blocked(string raw, string normalized)
    {
        var invariant = NormalizeInvariant(raw);
        bool Any(Regex r) => r.IsMatch(normalized) || r.IsMatch(invariant);
        // A raw Discord mention first (its id is a long digit run); then contact data and secrets — an e-mail address also
        // contains an @, but it is personal data; then any other @.
        if (RawMention().IsMatch(raw))
            return "mention";
        if (SorMemoryRules.ContainsSecret(raw) || Any(Contact()))
            return "private_data";
        if (raw.Contains('@', StringComparison.Ordinal))
            return "mention";
        if (Link().IsMatch(raw))
            return "link";
        if (Any(Secret()) || SecretShape().IsMatch(raw))
            return "secret";
        if (Any(PrivateChat()))
            return "private_chat";
        if (Any(Memory()))
            return "memory";
        if (Any(Personal()))
            return "personal";
        return null;
    }

    /// <summary>Lower case (Turkish rules), circumflexes and curly apostrophes folded ("hâlâ" → "hala"), one space.</summary>
    public static string Normalize(string text) => Fold(Spaces().Replace(text.ToLower(CultureInfo.GetCultureInfo("tr-TR")), " ").Trim());

    /// <summary>Lower case by invariant rules ("API" → "api", not "apı"), folded, one space.</summary>
    private static string NormalizeInvariant(string text) => Fold(Spaces().Replace(text.ToLowerInvariant(), " ").Trim());

    private static string Fold(string text) =>
        text.Replace('â', 'a').Replace('î', 'i').Replace('û', 'u').Replace('’', '\'').Replace('‘', '\'').Replace('`', '\'');

    /// <summary>The first fresh-data family the question matches (a short code for logs), or null.</summary>
    private static string? FreshSignal(string body, string invariant, int currentYear)
    {
        foreach (var (code, regex) in FreshFamilies)
        {
            if (regex.IsMatch(body) || regex.IsMatch(invariant))
                return code;
        }

        return RecentYear(body, currentYear) ? "year" : null;
    }

    private static string? TopicSignal(string body, string invariant)
    {
        foreach (var (code, regex) in TopicFamilies)
        {
            if (regex.IsMatch(body) || regex.IsMatch(invariant))
                return code;
        }

        return null;
    }

    private static readonly (string Code, Regex Regex)[] FreshFamilies =
    [
        ("now", Now()),
        ("latest", Latest()),
        ("price", Price()),
        ("score", Score()),
        ("ranking", Ranking()),
        ("status", Status()),
        ("schedule", Schedule()),
        ("affiliation", Affiliation()),
    ];

    private static readonly (string Code, Regex Regex)[] TopicFamilies =
    [
        ("meta", Topic()),
        ("research", Research()),
    ];

    private static bool RecentYear(string body, int currentYear)
    {
        if (currentYear <= 0)
            return false;
        foreach (Match m in Year().Matches(body))
        {
            if (int.Parse(m.Value, CultureInfo.InvariantCulture) >= currentYear - 1)
                return true;
        }

        return false;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^((selam(lar)?|merhaba(lar)?|slm|sa|selamün aleyküm|hey|hi|hello|günaydın|iyi akşamlar|naber)[\s,!.:;-]*)+")]
    private static partial Regex Greeting();

    [GeneratedRegex(@"<@[!&]?\d+>|<#\d+>")]
    private static partial Regex RawMention();

    [GeneratedRegex(@"(?i)\b(https?://|www\.)|\b[a-z0-9-]+\.(com|net|org|io|gg|tv|tr|dev|app|co)(/\S*)?\b")]
    private static partial Regex Link();

    [GeneratedRegex(@"\b(şifre\w*|parola\w*|password\w*|token\w*|api ?key\w*|api anahtar\w*|secret\w*|gizli anahtar\w*|iban\w*|kredi kart\w*|tc kimlik\w*|kimlik no\w*|private key\w*|seed phrase\w*)")]
    private static partial Regex Secret();

    /// <summary>Long key-like strings (24+ letters/digits with mixed classes) — never sent to a search.</summary>
    [GeneratedRegex(@"\b(?=[A-Za-z0-9_\-]{24,}\b)(?=\S*\d)(?=\S*[A-Za-z])[A-Za-z0-9_\-]{24,}\b|\bsk-[A-Za-z0-9]{8,}")]
    private static partial Regex SecretShape();

    /// <summary>Contact and personal data asked for or given: phone, e-mail, address, "private/personal information".</summary>
    [GeneratedRegex(@"\b(telefon (no|numara\w*)|telefonum\w*|cep (no|numara\w*)|numaram\w*|e-?posta\w*|mail adres\w*|mailim\w*|e-?mail adres\w*|my e-?mail|adresim\w*|ev adres\w*|adresi ne|adresi nedir|nerede oturuyor\w*|kişisel bilgi\w*|özel bilgi\w*|phone number|home address|personal (info|information|data|details)|private (info|information|data|details)|whatsapp\w*)")]
    private static partial Regex Contact();

    /// <summary>Private conversations, messages and profiles are never researched on the web.</summary>
    [GeneratedRegex(@"\b(dm\b|dm'\w+|dmler\w*|özel mesaj\w*|özelden|özel konuşma\w*|sohbet geçmiş\w*|konuşma geçmiş\w*|yazışma\w*|mesajlarını|mesajlarım\w*|profil\w*|private message\w*|direct message\w*|chat history|conversation history|chat logs?|profile\w*)")]
    private static partial Regex PrivateChat();

    [GeneratedRegex(@"\b(hatırl\w*|unut\w*|hafıza\w*|aklında tut|not al|remember\w*|forget\w*|bana \S+ de\b|bana \S+ diye hitap|adım \S+|ismim \S+)")]
    private static partial Regex Memory();

    /// <summary>
    /// About the asker themself: identity, what the bot knows about them, or a question that ends in a first-person present
    /// verb ("Hangi oyunları seviyorum?", "Ne oynuyorum?") — answered from the conversation, never searched.
    /// </summary>
    [GeneratedRegex(@"\b(ben kimim|beni tanı\w*|hakkımda|benim hakkımda|benim adım|kim olduğumu|who am i|about me|what do i like)|\w+(iyorum|ıyorum|uyorum|üyorum)( mu)?\W*$")]
    private static partial Regex Personal();

    [GeneratedRegex(@"\b(güncel(?!le)\w*|en son\b|en sonuncu\w*|en yeni\w*|son durum\w*|bugün\w*|bu gün\w*|şu an\b|şu anda\b|şuan\b|şu sıra\w*|bu aralar\w*|son zamanlarda|son günlerde|hala\b|halen\b|bu hafta\w*|bu ay\b|bu sezon\w*|bu yıl\w*|dün\b|dünkü\w*|geçen hafta\w*|yeni çıkan|son çıkan|latest|newest|current\w*|today|tonight|this week|this season|yesterday|right now|these days|still\b|anymore|recent\w*)")]
    private static partial Regex Now();

    /// <summary>"son" + a thing that has versions or editions ("son modeli", "son yamada", "son çıkan kart").</summary>
    [GeneratedRegex(@"\bson (\w+ ){0,2}?(model\w*|sürüm\w*|versiyon\w*|yama\w*|güncelleme\w*|patch\w*|update\w*|haber\w*|duyuru\w*|açıklama\w*|gelişme\w*|maç\w*|yarış\w*|turnuva\w*|sezon\w*|ürün\w*|kart\w*|fragman\w*|trailer\w*|transfer\w*|release\w*|version\w*)")]
    private static partial Regex Latest();

    [GeneratedRegex(@"\b(fiyat\w*|kaç (tl|lira|dolar|euro|usd|eur|sterlin|para)\b|kur\b|kuru\b|döviz\w*|dolar\w*|euro\w*|sterlin\w*|altın\b|altının\b|altını\b|bitcoin\w*|btc\b|kripto\w*|borsa\w*|bist\b|hisse\w*|piyasa\w*|indirim\w*|kampanya\w*|price\w*|exchange rate|stock price|sale\b|sales\b|discount\w*)")]
    private static partial Regex Price();

    [GeneratedRegex(@"\b(skor\w*|maç\w* sonuc\w*|maç\w* kaç|kaç kaç|kim kazan\w*|kazanan\w*|fikstür\w*|score\w*|match result\w*|who won)")]
    private static partial Regex Score();

    [GeneratedRegex(@"\b(sıralama\w*|puan durum\w*|puan tablo\w*|klasman\w*|kaçıncı sıra\w*|lider kim|ranking\w*|leaderboard\w*|standings)")]
    private static partial Regex Ranking();

    /// <summary>
    /// A yes/no question about a public event or service: an event verb in the past, progressive or future tense followed by
    /// the question particle ("çıkardı mı", "açıldı mı", "başladı mı", "ertelendi mi"), a service state ("sunucuları
    /// çalışıyor mu"), or the English forms ("is X down", "has X released", "out yet").
    /// </summary>
    [GeneratedRegex(@"\b(çık|yayınlan|yayımlan|açıl|kapan|kapatıl|yasakla|yasaklan|engellen|duyur|başla|bit|ertelen|iptal edil|çök|düzel|güncellen|imzala|ayrıl|emekli ol)\w*?(d[ıiuü]|t[ıiuü]|m[ıiuü]ş|yor|acak|ecek)\w* m[ıiuü]\b|\b(sunucu\w*|server\w*|servis\w*|hizmet\w*|site\w*|platform\w*|uygulama\w*)\s+(\S+\s+)?(çalışıyor|çalışmıyor|açık|kapalı|bakımda|erişilebilir|erişilemiyor|down|up)\w*|\b(is|are)\s+\S+(\s+\S+)?\s+(down|offline|online|out|released|banned)\b|\b(has|have|did)\s+.{1,40}\b(release|launch|announce|come out|ban)\w*|\bout yet\b")]
    private static partial Regex Status();

    /// <summary>
    /// Upcoming events: "ne zaman" with a future or ongoing verb ("ne zaman çıkacak", "ne zaman başlıyor"), the next/upcoming
    /// match, sale, season…, "kaç gün kaldı", and the English "when does/will…", "next sale".
    /// </summary>
    [GeneratedRegex(@"\bne zaman\b.*\b\w+(acak|ecek|ıyor|iyor|uyor|üyor)\w*|\b\w+(acak|ecek|ıyor|iyor|uyor|üyor)\w* ne zaman\b|\b(bir sonraki|sonraki|yaklaşan|önümüzdeki|gelecek) (\w+ )?(maç\w*|yarış\w*|sezon\w*|etkinlik\w*|turnuva\w*|güncelleme\w*|yama\w*|bölüm\w*|indirim\w*|karşılaşma\w*|konser\w*|lig\w*|hafta\w*)|\bkaç gün kal\w*|\bupcoming\b|\bwhen (does|do|will|is|are)\b|\bnext (\w+ ){0,2}(match|game|sale|season|patch|update|race|event|episode|release|launch|tournament|fight)\w*")]
    private static partial Regex Schedule();

    /// <summary>Who plays for, leads or owns what right now ("hangi takımda", "teknik direktörü kim", "which team", "who is the CEO").</summary>
    [GeneratedRegex(@"\bhangi (takım|kulüp|ekip|şirket|organizasyon|lig)\w*|\b(ceo\w*|başkan\w*|teknik direktör\w*|antrenör\w*|koç\w*|kaptan\w*|sahib\w*|yönetici\w*) kim\b|\bwhich (team|club|company)\b|\bwho (is|'s) (the )?(ceo|coach|captain|president|owner|manager)\b|\b(plays|drives|races|signed) for\b")]
    private static partial Regex Affiliation();

    /// <summary>Game meta, news and versions: worth a search, but an answer without one is still shown.</summary>
    [GeneratedRegex(@"\b(haber\w*|duyuru\w*|patch\w*|yama\w*|güncelleme\w*|sürüm\w*|versiyon\w*|driver\w*|sürücü\w*|çıkış tarihi|ne zaman çık\w*|release date|release notes|news|update\w*|version\w*|changelog|hotfix\w*|sezon\w*|season\w*|meta\b|tier list|build\w*|nerf\w*|buff\w*)|(?<!nasıl )\boynan(ır|ıyor|malı)\w*|\b(en güçlü|en iyi|en popüler|best|strongest|top) (\w+ ){0,3}?(class\w*|sınıf\w*|karakter\w*|hero\w*|champion\w*|şampiyon\w*|silah\w*|weapon\w*|deste\w*|deck\w*|ajan\w*|agent\w*)")]
    private static partial Regex Topic();

    [GeneratedRegex(@"\b(araştır\w*|internette\w*|webde|web'de|google\w*|kaynak\w* (ver|göster|bul)\w*|search\w*|look up|research\w*)")]
    private static partial Regex Research();

    [GeneratedRegex(@"^(peki|ya\b|bir de|birde|o zaman|ayrıca|and\b|what about|how about|ne olacak|onun|bunun|şunun)")]
    private static partial Regex FollowUpStart();

    /// <summary>First person only: "my build", "buildim", "benim build", "karakterim", "classım" — not "hangi build" or "build öner".</summary>
    [GeneratedRegex(@"\b(buildim\w*|benim (\w+ )?build\w*|karakterim\w*|benim karakter\w*|sınıfım\w*|classım\w*|my (\w+ )?(build|character|class)\b)")]
    private static partial Regex BuildQuestion();

    [GeneratedRegex(@"\b20\d\d\b")]
    private static partial Regex Year();
}
