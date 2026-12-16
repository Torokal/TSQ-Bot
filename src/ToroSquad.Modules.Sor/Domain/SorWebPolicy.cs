using System.Globalization;
using System.Text.RegularExpressions;

namespace ToroSquad.Modules.Sor.Domain;

/// <summary>
/// Whether one question is offered DeepSeek's web search, decided by the application (never by the model).
/// <paramref name="UseWeb"/>: the request carries the web tool and the web prompt (no history, names, ids or notes).
/// <paramref name="RequiresFresh"/>: the question asks for current data (today, price, latest, score…): without a verified
/// source the answer gets the application's "could not verify" line. <paramref name="FollowUp"/>: the question only makes
/// sense with the previous web question, which is sent along (its own privacy checks passed). <paramref name="Reason"/>: a
/// short fixed code for logs (never question text).
/// </summary>
public sealed record SorWebDecision(bool UseWeb, bool RequiresFresh, bool FollowUp, string Reason)
{
    public static SorWebDecision No(string reason) => new(false, false, false, reason);
}

/// <summary>
/// The automatic web decision (Turkish and English signals). Privacy first: a question that names or mentions a member, asks
/// about the member themself, carries a link or something secret-looking, or talks about memory is NEVER searched — whatever
/// else it says. Then a question is searched only when it asks for current, public information: news, prices and rates,
/// scores and results, patches and versions, drivers, release dates, "araştır"/"search". Greetings in front of a question do
/// not hide it ("Selam, dolar bugün kaç TL?"). A short follow-up ("peki euro?") is searched when the previous question of
/// the same conversation was. Deterministic: no model, no randomness.
/// </summary>
public static partial class SorWebPolicy
{
    /// <summary>The longest question that can be a follow-up of the previous web question.</summary>
    public const int MaxFollowUpLength = 80;

    public static SorWebDecision Decide(string question, bool aboutMember, string? previousQuestion = null, int currentYear = 0)
    {
        var text = Normalize(question);
        if (aboutMember)
            return SorWebDecision.No("member");
        if (Blocked(question, text) is { } blocked)
            return SorWebDecision.No(blocked);

        var body = Greeting().Replace(text, "").Trim();
        if (body.Length == 0)
            return SorWebDecision.No("greeting");

        // Both lower-case forms: Turkish rules ("İ"→"i", "I"→"ı") for Turkish words, invariant rules for English capitals ("PRICE").
        var invariant = Greeting().Replace(NormalizeInvariant(question), "").Trim();
        bool Any(Regex r) => r.IsMatch(body) || r.IsMatch(invariant);
        var fresh = Any(Fresh()) || Any(Price()) || Any(Score()) || RecentYear(body, currentYear);

        // "Peki euro?" right after "Dolar bugün kaç TL?": searched WITH the previous question, so the search has its topic.
        if (previousQuestion is not null && body.Length <= MaxFollowUpLength && FollowUpStart().IsMatch(body))
        {
            var previous = Decide(previousQuestion, false, null, currentYear);
            if (previous.UseWeb)
                return new SorWebDecision(true, previous.RequiresFresh || fresh, true, "follow_up");
        }

        if (fresh || Any(Topic()) || Any(Research()))
            return new SorWebDecision(true, fresh, false, fresh ? "fresh" : "topic");

        return SorWebDecision.No("no_signal");
    }

    /// <summary>"my build", "buildim", "build önerisi ver" without a game named in the question — the member's own game notes may help the search.</summary>
    public static bool FirstPersonBuild(string question) => BuildQuestion().IsMatch(Normalize(question));

    /// <summary>The privacy refusal code of a question, or null when nothing blocks the web.</summary>
    public static string? Blocked(string raw, string normalized)
    {
        if (raw.Contains('@', StringComparison.Ordinal) || RawMention().IsMatch(raw))
            return "mention";
        if (Link().IsMatch(raw))
            return "link";
        var invariant = NormalizeInvariant(raw);
        if (Secret().IsMatch(normalized) || Secret().IsMatch(invariant) || SecretShape().IsMatch(raw))
            return "secret";
        if (Memory().IsMatch(normalized) || Memory().IsMatch(invariant))
            return "memory";
        if (Personal().IsMatch(normalized) || Personal().IsMatch(invariant))
            return "personal";
        return null;
    }

    /// <summary>Lower case (Turkish rules), one space, no surrounding punctuation.</summary>
    public static string Normalize(string text) =>
        Spaces().Replace(text.ToLower(CultureInfo.GetCultureInfo("tr-TR")), " ").Trim();

    /// <summary>Lower case by invariant rules ("API" → "api", not "apı"), one space.</summary>
    private static string NormalizeInvariant(string text) => Spaces().Replace(text.ToLowerInvariant(), " ").Trim();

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

    [GeneratedRegex(@"\b(hatırla\w*|unut\w*|hafıza\w*|aklında tut|not al|remember|forget|bana \S+ de\b|bana \S+ diye hitap|adım \S+|ismim \S+)")]
    private static partial Regex Memory();

    [GeneratedRegex(@"\b(ben kimim|beni tanı\w*|hakkımda|benim hakkımda|benim adım|kim olduğumu|who am i|about me)\b")]
    private static partial Regex Personal();

    [GeneratedRegex(@"\b(güncel(?!le)\w*|en son\b|en sonuncu\w*|en yeni\w*|son durum\w*|bugün\w*|bu gün\w*|şu an\b|şu anda\b|şuan\b|bu hafta\w*|bu ay\b|dün\b|dünkü\w*|geçen hafta\w*|yeni çıkan|son çıkan|latest|current\w*|today|this week|yesterday|right now|recent\w*)")]
    private static partial Regex Fresh();

    [GeneratedRegex(@"\b(fiyat\w*|kaç tl|kaç lira|kaç dolar|kaç euro|kur\b|kuru\b|döviz\w*|dolar\w*|euro\w*|sterlin\w*|altın\b|altının\b|altını\b|bitcoin\w*|btc\b|borsa\w*|bist\b|price\w*|exchange rate)")]
    private static partial Regex Price();

    [GeneratedRegex(@"\b(skor\w*|maç\w* sonuc\w*|maç\w* kaç|kaç kaç|kim kazan\w*|kazanan\w*|puan durum\w*|fikstür\w*|score\w*|match result\w*|who won|standings)")]
    private static partial Regex Score();

    [GeneratedRegex(@"\b(haber\w*|duyuru\w*|patch\w*|yama\w*|güncelleme\w*|sürüm\w*|versiyon\w*|driver\w*|sürücü\w*|çıkış tarihi|ne zaman çık\w*|release date|release notes|news|update\w*|version\w*|changelog|hotfix\w*|sezon\w*|season\w*|meta\b|tier list|build\w*|nerf\w*|buff\w*)")]
    private static partial Regex Topic();

    [GeneratedRegex(@"\b(araştır\w*|internette\w*|webde|web'de|google\w*|kaynak\w* (ver|göster|bul)\w*|search\w*|look up|research\w*)")]
    private static partial Regex Research();

    [GeneratedRegex(@"^(peki|ya\b|bir de|birde|o zaman|ayrıca|and\b|what about|how about|ne olacak|onun|bunun|şunun)")]
    private static partial Regex FollowUpStart();

    [GeneratedRegex(@"\b(buildim\w*|benim build\w*|build\w* öner\w*|hangi build|my build|build for me|karakterim\w*|sınıfım\w*|classım\w*)")]
    private static partial Regex BuildQuestion();

    [GeneratedRegex(@"\b20\d\d\b")]
    private static partial Regex Year();
}
