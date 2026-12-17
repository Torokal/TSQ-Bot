using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using ToroSquad.Ai;

namespace ToroSquad.Modules.Sor.Domain;

/// <summary>One source shown under a web answer: its number (¹²³ in the text), the public HTTPS URL and its display domain.</summary>
public sealed record SorSource(int Number, string Url, string Domain);

/// <summary>
/// A web answer prepared for Discord: <paramref name="Marked"/> carries invisible markers where verified citations end (turned
/// into ¹²³ after splitting, <see cref="SorCitations.Render"/>); <paramref name="Clean"/> is the same text without markers
/// (what is stored as history); <paramref name="Sources"/> at most <see cref="SorCitations.MaxSources"/>.
/// </summary>
public sealed record SorWebAnswer(string Marked, string Clean, IReadOnlyList<SorSource> Sources);

/// <summary>
/// What happened to the web in one /sor answer — five separate cases, never merged: the tool was not offered; offered but
/// the model ran no search; searches were attempted and none completed; searches completed but no usable (cited, completed,
/// public, shown) source remained; or at least one verified source is shown. Only <see cref="Sourced"/> counts as a
/// web-backed answer: "I searched", a URL in the text, the tool in the request, a usage counter, a matching title or a URL
/// in <c>sources[]</c> alone prove nothing.
/// </summary>
public enum SorWebOutcome
{
    NotOffered = 0,
    OfferedUnused = 1,
    SearchFailed = 2,
    NoUsableSource = 3,
    Sourced = 4,
}

/// <summary>
/// Citations of a DeepSeek web answer, verified by the application. A source is shown only when ALL hold:
/// <list type="bullet">
/// <item>an <c>url_citation</c> annotation names it, with a range (Unicode code points, end exclusive) that lies inside the
/// visible answer (before the memory separator) and outside a ``` code block;</item>
/// <item>the same URL is among the sources of a COMPLETED web search of this request (a citation to anything else is
/// ignored, so a model can not invent one);</item>
/// <item>it is a public HTTPS address: no IP literal, no localhost or internal name, no user info, no explicit port, no
/// signed or secret-looking query parameter, at most <see cref="MaxDisplayUrlLength"/> characters.</item>
/// </list>
/// At most three unique sources, numbered in order of first citation. Links and bare URLs the model wrote itself are removed
/// from a web answer (only verified sources are linked, by the application).
/// </summary>
public static partial class SorCitations
{
    public const int MaxSources = 3;
    public const int MaxDisplayUrlLength = 300;

    /// <summary>Private-use characters marking "citation n ends here" (never typed by members, removed before storage).</summary>
    private const char MarkerBase = '\uE100';

    private static readonly string[] Superscripts = ["¹", "²", "³"];

    private static readonly string[] SecretParameters =
        ["token", "key", "apikey", "api_key", "secret", "sig", "signature", "auth", "password", "pass", "session", "sessionid", "code", "access_token", "credential", "x-amz-signature", "x-amz-credential", "x-goog-signature", "jwt"];

    public static SorWebAnswer Prepare(string content, AiWebEvidence evidence)
    {
        var visibleEnd = VisibleEnd(content);
        var fences = FenceRanges(content);
        var allowed = evidence.CompletedSearches.SelectMany(s => s.SourceUrls).Where(IsPublicHttps).ToHashSet(StringComparer.Ordinal);
        var sources = new List<SorSource>();
        var marks = new List<(int At, int Number)>();
        foreach (var citation in evidence.Citations.OrderBy(c => c.Start))
        {
            if (!allowed.Contains(citation.Url))
                continue;
            if (Utf16Index(content, citation.Start) is not { } start || Utf16Index(content, citation.End) is not { } end || end <= start || end > visibleEnd)
                continue;
            if (fences.Any(f => start < f.End && end > f.Start))
                continue;
            var source = sources.FirstOrDefault(s => s.Url == citation.Url);
            if (source is null)
            {
                if (sources.Count == MaxSources)
                    continue;
                source = new SorSource(sources.Count + 1, citation.Url, Domain(citation.Url));
                sources.Add(source);
            }

            if (!marks.Contains((end, source.Number)))
                marks.Add((end, source.Number));
        }

        var marked = new StringBuilder(content);
        foreach (var (at, number) in marks.OrderByDescending(m => m.At).ThenByDescending(m => m.Number))
            marked.Insert(at, (char)(MarkerBase + number));
        var withoutLinks = StripLinks(marked.ToString());
        return new SorWebAnswer(withoutLinks, RemoveMarkers(withoutLinks), sources);
    }

    /// <summary>The sources whose marker is still in the parts Discord will show (a cut tail takes its citations with it).</summary>
    public static IReadOnlyList<SorSource> Shown(IReadOnlyList<SorSource> sources, IReadOnlyList<string> parts) =>
        sources.Where(s => parts.Any(p => p.Contains((char)(MarkerBase + s.Number), StringComparison.Ordinal))).ToList();

    /// <summary>The web outcome of one answer (see <see cref="SorWebOutcome"/>) from the provider's evidence and the sources shown.</summary>
    public static SorWebOutcome Outcome(bool offered, AiWebEvidence evidence, int sourcesShown) =>
        !offered ? SorWebOutcome.NotOffered
        : sourcesShown > 0 ? SorWebOutcome.Sourced
        : evidence.CompletedSearches.Count > 0 ? SorWebOutcome.NoUsableSource
        : evidence.FailedSearches > 0 ? SorWebOutcome.SearchFailed
        : SorWebOutcome.OfferedUnused;

    /// <summary>The fixed log code of an outcome.</summary>
    public static string Code(SorWebOutcome outcome) => outcome switch
    {
        SorWebOutcome.NotOffered => "not_offered",
        SorWebOutcome.OfferedUnused => "offered_unused",
        SorWebOutcome.SearchFailed => "search_failed",
        SorWebOutcome.NoUsableSource => "no_source",
        SorWebOutcome.Sourced => "sourced",
        _ => "unknown",
    };

    /// <summary>Markers to superscripts (¹²³); adjacent duplicates collapse.</summary>
    public static string Render(string part)
    {
        var builder = new StringBuilder(part.Length);
        char? previous = null;
        foreach (var c in part)
        {
            if (c > MarkerBase && c <= MarkerBase + MaxSources)
            {
                if (previous != c)
                    builder.Append(Superscripts[c - MarkerBase - 1]);
                previous = c;
                continue;
            }

            previous = null;
            builder.Append(c);
        }

        return builder.ToString();
    }

    public static string RemoveMarkers(string text) => Marker().Replace(text, "");

    /// <summary>Model-written Markdown links keep their text; bare URLs are removed.</summary>
    public static string StripLinks(string text)
    {
        var noMarkdown = MarkdownLink().Replace(text, m => m.Groups["text"].Value);
        return BareUrl().Replace(noMarkdown, "");
    }

    /// <summary>A public HTTPS address that is safe to link.</summary>
    public static bool IsPublicHttps(string? url)
    {
        if (url is null || url.Length > MaxDisplayUrlLength || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;
        if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo) || uri.HostNameType != UriHostNameType.Dns)
            return false;
        var host = uri.IdnHost.ToLowerInvariant();
        if (!host.Contains('.', StringComparison.Ordinal) || host == "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal) ||
            host.EndsWith(".local", StringComparison.Ordinal) || host.EndsWith(".internal", StringComparison.Ordinal) || host.EndsWith(".lan", StringComparison.Ordinal) ||
            host.EndsWith(".home.arpa", StringComparison.Ordinal) || IPAddress.TryParse(host.Trim('[', ']'), out _))
            return false;
        if (url.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '<' or '>' or '"'))
            return false;
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var name = Uri.UnescapeDataString(pair.Split('=')[0]).ToLowerInvariant();
            if (SecretParameters.Contains(name) || name.StartsWith("x-amz-", StringComparison.Ordinal) || name.EndsWith("token", StringComparison.Ordinal))
                return false;
        }

        return true;
    }

    /// <summary>The display domain: host without "www.", in Unicode form.</summary>
    public static string Domain(string url)
    {
        var host = new Uri(url).Host;
        return host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
    }

    /// <summary>A code-point index into <paramref name="text"/> as a UTF-16 index (null when it is outside the text).</summary>
    public static int? Utf16Index(string text, int codePoints)
    {
        if (codePoints < 0)
            return null;
        var index = 0;
        for (var i = 0; i < codePoints; i++)
        {
            if (index >= text.Length)
                return null;
            index += char.IsSurrogatePair(text, index) ? 2 : 1;
        }

        return index <= text.Length ? index : null;
    }

    /// <summary>Where the visible answer ends: the protocol memory separator, or the end of the text.</summary>
    private static int VisibleEnd(string content)
    {
        var at = content.IndexOf(SorAnswerFormat.Separator, StringComparison.Ordinal);
        return at < 0 ? content.Length : at;
    }

    private static List<(int Start, int End)> FenceRanges(string text)
    {
        var ranges = new List<(int, int)>();
        var open = -1;
        for (var i = text.IndexOf("```", StringComparison.Ordinal); i >= 0; i = text.IndexOf("```", i + 3, StringComparison.Ordinal))
        {
            if (open < 0)
                open = i;
            else
            {
                ranges.Add((open, i + 3));
                open = -1;
            }
        }

        if (open >= 0)
            ranges.Add((open, text.Length));
        return ranges;
    }

    /// <summary>For the source list: "¹ [domain](&lt;url&gt;)" lines (angle brackets: no link preview).</summary>
    public static string SourceLines(IReadOnlyList<SorSource> sources) =>
        string.Join("\n", sources.Select(s => string.Create(CultureInfo.InvariantCulture, $"{Superscripts[s.Number - 1]} [{EscapeLinkText(s.Domain)}](<{s.Url}>)")));

    private static string EscapeLinkText(string text) => text.Replace("[", "", StringComparison.Ordinal).Replace("]", "", StringComparison.Ordinal);

    [GeneratedRegex("[\uE101-\uE103]")]
    private static partial Regex Marker();

    [GeneratedRegex(@"\[(?<text>[^\]\n]{0,300})\]\(<?(?:https?://|www\.)[^)\s]*>?\)", RegexOptions.IgnoreCase)]
    private static partial Regex MarkdownLink();

    [GeneratedRegex(@"<?(?:https?://|www\.)[^\s<>\uE100-\uE1FF]+>?", RegexOptions.IgnoreCase)]
    private static partial Regex BareUrl();
}
