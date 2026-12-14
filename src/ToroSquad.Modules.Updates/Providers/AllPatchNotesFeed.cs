using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using ToroSquad.Modules.Updates.Domain;

namespace ToroSquad.Modules.Updates.Providers;

/// <summary>
/// All Patch Notes (allpatchnotes.com, an independent index of official patch notes — not a publisher's own site): the only
/// address the provider requests is a game's published RSS feed, <c>https://allpatchnotes.com/g/&lt;game&gt;/feed.xml</c>
/// (allowed by the site's robots.txt, checked 2026-12-14); the only link it renders is the All Patch Notes page of one post,
/// <c>https://allpatchnotes.com/g/&lt;game&gt;/&lt;post&gt;</c>. Every address is built here from a checked slug; nothing a
/// feed supplies is ever requested.
/// </summary>
public static partial class AllPatchNotesUrl
{
    public const string Host = "allpatchnotes.com";
    public const string Root = "https://" + Host + "/g/";

    /// <summary>A longer link is not a post link (an id is still never cut: it is the link's hash).</summary>
    public const int MaxLinkLength = 2000;

    public static bool IsSlug(string? slug) => slug is { Length: > 0 and <= 64 } && SlugPattern().IsMatch(slug);

    /// <summary>The game's feed — the one request.</summary>
    public static Uri Feed(string slug) => IsSlug(slug) ? new Uri(Root + slug + "/feed.xml") : throw new ArgumentException("not a game slug", nameof(slug));

    /// <summary>The game's page at All Patch Notes (what the feed's channel links to).</summary>
    public static string GamePage(string slug) => Root + slug;

    /// <summary>
    /// The canonical form of a post link of exactly this game: HTTPS, the site's host, no port, credentials, query or
    /// fragment, the path <c>/g/&lt;game&gt;/&lt;post&gt;</c>. Only forms that are plainly the same link are folded into it
    /// (the host's case, one trailing slash). Anything else — another host, another game, another path — is refused.
    /// </summary>
    public static bool TryPost(string? value, string slug, out string canonical)
    {
        canonical = "";
        if (!IsSlug(slug) || string.IsNullOrWhiteSpace(value) || value.Length > MaxLinkLength || !Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri))
            return false;
        if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo) || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            return false;
        if (!string.Equals(uri.IdnHost, Host, StringComparison.OrdinalIgnoreCase))
            return false;
        var path = uri.AbsolutePath.EndsWith('/') ? uri.AbsolutePath[..^1] : uri.AbsolutePath;
        var match = PostPath().Match(path);
        if (!match.Success || !string.Equals(match.Groups["game"].Value, slug, StringComparison.Ordinal))
            return false;
        canonical = Root + slug + "/" + match.Groups["post"].Value;
        return true;
    }

    /// <summary>True for exactly the form <see cref="TryPost"/> produces, for any game (the renderer's last check).</summary>
    public static bool IsPostLink(string? value)
    {
        if (string.IsNullOrEmpty(value) || !value.StartsWith(Root, StringComparison.Ordinal))
            return false;
        var slash = value.IndexOf('/', Root.Length);
        return slash > Root.Length && TryPost(value, value[Root.Length..slash], out var canonical) && string.Equals(canonical, value, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugPattern();

    [GeneratedRegex(@"^/g/(?<game>[a-z0-9]+(?:-[a-z0-9]+)*)/(?<post>[a-z0-9]+(?:-[a-z0-9]+)*)$", RegexOptions.CultureInvariant)]
    private static partial Regex PostPath();
}

/// <param name="Oldest">The oldest publication time among the usable posts (how far back the feed reaches).</param>
public sealed record AllPatchNotesParse(UpdateFetchOutcome Outcome, IReadOnlyList<GameUpdateCandidate> Items, int Skipped, string? Detail, DateTimeOffset? Oldest = null);

/// <summary>
/// Reads an All Patch Notes RSS 2.0 feed, as observed on 2026-12-14: <c>rss/channel</c> with <c>link</c> (the game's page) and
/// <c>item</c>s of <c>title</c>, <c>link</c>, <c>guid isPermaLink="true"</c> (the post's page, the same as the link),
/// <c>pubDate</c> (RFC 1123) and an optional <c>description</c>. The description is an AI-written summary and is not read at
/// all — not for the classifier, the card, the excerpt or the content hash. Hardened XML: no DTD (so no entity expansion and
/// no external entity), no resolver, bounded characters, depth and items.
/// <para>A post's identity is its GUID — the canonical post link — hashed (SHA-256, lowercase hex: 64 characters, the
/// module's id bound) so a long GUID is never cut. Title, link and time are not identity: changing them edits the post. A
/// post without a valid GUID or link of this game, or without a title, is skipped and counted, never identified by its
/// title or version. A missing or unreadable publication time is unknown (such a post is never posted), never "now".</para>
/// </summary>
public static class AllPatchNotesParser
{
    public const int MaxDepth = 16;
    public const int MaxItems = 200;

    /// <summary>A publication time later than this is treated as unknown.</summary>
    public static readonly TimeSpan FutureTolerance = TimeSpan.FromHours(1);

    private static XmlReaderSettings Settings(long maxCharacters) => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = maxCharacters,
        MaxCharactersFromEntities = 1024,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        CloseInput = true,
    };

    public static AllPatchNotesParse Parse(ReadOnlyMemory<byte> body, GameUpdateDefinition game, DateTimeOffset now, long maxCharacters = 2_000_000)
    {
        XDocument document;
        try
        {
            using var stream = new MemoryStream(body.ToArray(), writable: false);
            using var reader = XmlReader.Create(stream, Settings(maxCharacters));
            document = XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            return new(UpdateFetchOutcome.Malformed, [], 0, "not well-formed XML: " + Short(ex.Message));
        }

        if (Depth(document.Root) > MaxDepth)
            return new(UpdateFetchOutcome.Malformed, [], 0, $"XML nesting deeper than {MaxDepth}");
        if (document.Root is not { Name.LocalName: "rss", Name.NamespaceName: "" } rss || rss.Element("channel") is not { } channel)
            return new(UpdateFetchOutcome.UnexpectedSchema, [], 0, "not an RSS document with a channel");
        // The feed must say it is this game's: a feed of another game is never read as this one.
        var page = channel.Element("link")?.Value.Trim().TrimEnd('/');
        if (!string.Equals(page, AllPatchNotesUrl.GamePage(game.ProviderGameId), StringComparison.OrdinalIgnoreCase))
            return new(UpdateFetchOutcome.UnexpectedSchema, [], 0, "the feed's channel is not the game's page");

        var entries = channel.Elements("item").ToList();
        if (entries.Count == 0)
            return new(UpdateFetchOutcome.Empty, [], 0, "the feed lists no post");
        var items = new List<GameUpdateCandidate>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var skipped = Math.Max(0, entries.Count - MaxItems);
        DateTimeOffset? oldest = null;
        foreach (var entry in entries.Take(MaxItems))
        {
            var title = UpdateText.OneLine(entry.Element("title")?.Value);
            if (title.Length == 0 ||
                !AllPatchNotesUrl.TryPost(entry.Element("guid")?.Value, game.ProviderGameId, out var guid) ||
                !AllPatchNotesUrl.TryPost(entry.Element("link")?.Value, game.ProviderGameId, out var link))
            {
                skipped++;
                continue;
            }

            var id = ExternalId(guid);
            if (!seen.Add(id))
            {
                skipped++;
                continue;
            }

            var published = ParseDate(entry.Element("pubDate")?.Value, now);
            if (published is { } at && (oldest is not { } known || at < known))
                oldest = at;
            items.Add(new GameUpdateCandidate(AllPatchNotesUpdateProvider.ProviderId, game.Key, id,
                title.Length > GameUpdateCandidate.TitleMax ? title[..GameUpdateCandidate.TitleMax] : title, link, published, [], ""));
        }

        if (items.Count == 0)
            return new(UpdateFetchOutcome.UnexpectedSchema, [], skipped, $"none of the {entries.Count} posts is usable");
        return new(UpdateFetchOutcome.Ok, items, skipped, null, oldest);
    }

    /// <summary>The post's identity: SHA-256 of its canonical GUID, lowercase hex (64 characters).</summary>
    public static string ExternalId(string canonicalGuid) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalGuid)));

    /// <summary>RFC 1123 / RFC 822 dates, culture independent; unknown when missing, unreadable, before 2000 or in the future.</summary>
    public static DateTimeOffset? ParseDate(string? value, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        string[] formats = ["r", "ddd, dd MMM yyyy HH:mm:ss 'GMT'", "ddd, d MMM yyyy HH:mm:ss 'GMT'", "ddd, dd MMM yyyy HH:mm:ss zzz", "ddd, d MMM yyyy HH:mm:ss zzz"];
        var text = value.Trim();
        if (text.Length > 6 && text[^5] is '+' or '-' && text[^4..].All(char.IsAsciiDigit))
            text = text[..^2] + ":" + text[^2..]; // "+0000" → "+00:00"
        if (!DateTimeOffset.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AllowWhiteSpaces, out var at))
            return null;
        at = at.ToUniversalTime();
        return at > now + FutureTolerance || at.Year < 2000 ? null : at;
    }

    private static int Depth(XElement? element) => element is null ? 0 : 1 + element.Elements().Select(Depth).DefaultIfEmpty(0).Max();

    private static string Short(string message) => message.Length > 120 ? message[..120] : message;
}
