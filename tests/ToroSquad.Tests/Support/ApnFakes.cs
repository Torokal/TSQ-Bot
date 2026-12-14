using System.Globalization;
using System.Net;
using System.Security;
using System.Text;

namespace ToroSquad.Tests.Support;

/// <summary>One post of the scripted All Patch Notes feed (made-up slugs and descriptions; titles of the kinds the real feed carries).</summary>
public sealed record ApnPostSpec(string Slug, string Title, DateTimeOffset? Published, string? Description = null, string? GuidText = null, string? Link = null);

/// <summary>
/// The scripted All Patch Notes feed of a test, in the shape the real one had on 2026-12-14: RSS 2.0, a channel that links to
/// the game's page, items with title, link, guid isPermaLink="true" (the same URL), pubDate (RFC 1123) and an optional
/// description. Every request is recorded; <see cref="Override"/> replaces an answer (failures, hostile documents).
/// </summary>
public sealed class ApnFeed : HttpMessageHandler
{
    public const string Slug = "path-of-exile-2";
    public const string FeedPath = "/g/" + Slug + "/feed.xml";

    public List<ApnPostSpec> Posts { get; } = [];

    public List<HttpRequestMessage> Requests { get; } = [];

    public Func<HttpRequestMessage, HttpResponseMessage?>? Override { get; set; }

    public static string PostUrl(string slug) => "https://allpatchnotes.com/g/" + Slug + "/" + slug;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (Requests)
            Requests.Add(request);
        if (Override?.Invoke(request) is { } answer)
            return Task.FromResult(answer);
        if (request.RequestUri!.Host != "allpatchnotes.com" || request.RequestUri.AbsolutePath != FeedPath)
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("<html>not found</html>", Encoding.UTF8, "text/html") });
        return Task.FromResult(Rss(Xml(Posts)));
    }

    public static HttpResponseMessage Rss(string xml, HttpStatusCode status = HttpStatusCode.OK, string mediaType = "application/rss+xml") =>
        new(status) { Content = new StringContent(xml, Encoding.UTF8, mediaType) };

    public static string Xml(IEnumerable<ApnPostSpec> posts, string channelLink = "https://allpatchnotes.com/g/" + Slug)
    {
        var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<rss version=\"2.0\" xmlns:atom=\"http://www.w3.org/2005/Atom\">\n<channel>\n")
            .Append("<title>Path of Exile 2 updates</title>\n<link>").Append(channelLink).Append("</link>\n")
            .Append("<description>Official Path of Exile 2 updates indexed by All Patch Notes.</description>\n");
        foreach (var post in posts)
        {
            var url = PostUrl(post.Slug);
            sb.Append("<item>\n<title>").Append(SecurityElement.Escape(post.Title)).Append("</title>\n")
                .Append("<link>").Append(SecurityElement.Escape(post.Link ?? url)).Append("</link>\n")
                .Append("<guid isPermaLink=\"true\">").Append(SecurityElement.Escape(post.GuidText ?? url)).Append("</guid>\n");
            if (post.Description is not null)
                sb.Append("<description>").Append(SecurityElement.Escape(post.Description)).Append("</description>\n");
            if (post.Published is { } at)
                sb.Append("<pubDate>").Append(at.UtcDateTime.ToString("r", CultureInfo.InvariantCulture)).Append("</pubDate>\n");
            sb.Append("</item>\n");
        }

        return sb.Append("</channel>\n</rss>\n").ToString();
    }
}
