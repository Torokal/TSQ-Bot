using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using ToroSquad.Modules.Updates.Application;
using ToroSquad.Modules.Updates.Domain;
using ToroSquad.Modules.Updates.Domain.Games;
using ToroSquad.Modules.Updates.Providers;
using ToroSquad.Tests.Support;

namespace ToroSquad.Tests.Unit;

/// <summary>
/// Path of Exile 2 through All Patch Notes' RSS feed: the feed reader (shape as observed 2026-12-14, hostile and broken
/// documents, links, dates, identity from the GUID), the title classifier and the provider. Synthetic post slugs and
/// descriptions; nothing here touches the network.
/// </summary>
public sealed class UpdatesPathOfExile2Tests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
    private static readonly GameUpdateDefinition Game = PathOfExile2Game.Definition;
    private static readonly PathOfExile2UpdateClassifier Classifier = new();

    private static readonly ApnPostSpec[] Feed =
    [
        new("1-0-0-hotfix-9", "1.0.0 Hotfix 9", Now.AddHours(-3), "A synthetic AI summary of hotfix 9."),
        new("1-0-0-hotfix", "1.0.0 Hotfix", Now.AddDays(-3)), // a hotfix without a description, as the real feed has them
        new("content-update-1-0-0-path-of-exile-2-full-release-2", "Content Update 1.0.0 — Path of Exile 2: Full Release", Now.AddDays(-6), "A synthetic summary."),
        new("0-5-5h-restart", "0.5.5h Restart", Now.AddDays(-7), "A synthetic summary."),
    ];

    private static AllPatchNotesParse Parse(string xml) => AllPatchNotesParser.Parse(Encoding.UTF8.GetBytes(xml), Game, Now);

    private static string Sha(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static (AllPatchNotesUpdateProvider Provider, ApnFeed Feed) Create(UpdatesOptions? module = null)
    {
        var feed = new ApnFeed();
        var clock = new FakeTimeProvider(Now);
        var http = new ProviderHttp(new SingleHandlerFactory(feed), Options.Create(module ?? new UpdatesOptions()), clock, NullLogger<ProviderHttp>.Instance);
        return (new AllPatchNotesUpdateProvider(http, Options.Create(new AllPatchNotesOptions()), clock), feed);
    }

    // ---------- the feed ----------

    [Fact]
    public void The_real_feed_shape_is_read_and_a_hotfix_without_a_description_is_a_full_post()
    {
        var result = Parse(ApnFeed.Xml(Feed));

        result.Outcome.Should().Be(UpdateFetchOutcome.Ok);
        result.Skipped.Should().Be(0);
        result.Items.Select(i => i.Title).Should().Equal("1.0.0 Hotfix 9", "1.0.0 Hotfix", "Content Update 1.0.0 — Path of Exile 2: Full Release", "0.5.5h Restart");
        var hotfix = result.Items[1];
        (hotfix.Provider, hotfix.GameKey, hotfix.CanonicalUrl, hotfix.PublishedAt).Should()
            .Be(("allpatchnotes", "poe2", "https://allpatchnotes.com/g/path-of-exile-2/1-0-0-hotfix", Now.AddDays(-3)));
        hotfix.ExternalId.Should().Be(Sha("https://allpatchnotes.com/g/path-of-exile-2/1-0-0-hotfix")).And.HaveLength(GameUpdateCandidate.ExternalIdMax);
        result.Items.Should().OnlyContain(i => i.Body.Length == 0 && i.Highlights == null && i.Labels.Count == 0,
            "the description (an AI summary) is read nowhere: not as text, excerpt or label");
        result.Oldest.Should().Be(Now.AddDays(-7));
        Classifier.Classify(hotfix).Should().Be(new UpdateClassificationResult(UpdateClassification.Update, "hotfix"));
    }

    [Fact]
    public void The_identity_is_the_guid_hashed_never_the_title_or_version_and_a_long_guid_is_not_cut()
    {
        var ids = Parse(ApnFeed.Xml(Feed)).Items.Select(i => i.ExternalId).ToList();
        ids.Should().OnlyHaveUniqueItems("the full release and every hotfix are separate posts");

        // Same GUID, everything else changed: the same post (an edit), not a new one.
        var renamed = Parse(ApnFeed.Xml([Feed[0] with { Title = "1.0.0 Hotfix 9 (updated)", Published = Now.AddHours(-2), Description = "Another summary." }])).Items.Single();
        renamed.ExternalId.Should().Be(ids[0]);
        // Same title, another GUID: another post.
        Parse(ApnFeed.Xml([Feed[0] with { Slug = "1-0-0-hotfix-9-2" }])).Items.Single().ExternalId.Should().NotBe(ids[0]);

        var longSlug = string.Join('-', Enumerable.Repeat("hotfix", 60));
        var item = Parse(ApnFeed.Xml([new ApnPostSpec(longSlug, "1.0.0 Hotfix 10", Now)])).Items.Single();
        item.ExternalId.Should().Be(Sha(ApnFeed.PostUrl(longSlug))).And.HaveLength(64);
        Parse(ApnFeed.Xml([new ApnPostSpec(longSlug, "1.0.0 Hotfix 10", Now)])).Items.Single().ExternalId.Should().Be(item.ExternalId, "deterministic");

        // Only plainly equal forms of a link are one: the host's case and one trailing slash.
        var url = ApnFeed.PostUrl("1-0-0-hotfix-9");
        Parse(ApnFeed.Xml([Feed[0] with { GuidText = "https://AllPatchNotes.com/g/path-of-exile-2/1-0-0-hotfix-9/" }])).Items.Single().ExternalId.Should().Be(Sha(url));
    }

    [Fact]
    public void A_change_of_the_description_alone_changes_neither_the_post_nor_its_hash()
    {
        var before = Parse(ApnFeed.Xml(Feed)).Items[0];
        var after = Parse(ApnFeed.Xml([Feed[0] with { Description = "A completely different synthetic summary." }, .. Feed.Skip(1)])).Items[0];
        after.ContentHash.Should().Be(before.ContentHash);
        Parse(ApnFeed.Xml([Feed[0] with { Description = null }, .. Feed.Skip(1)])).Items[0].ContentHash.Should().Be(before.ContentHash);
        Parse(ApnFeed.Xml([Feed[0] with { Title = "1.0.0 Hotfix 9b" }, .. Feed.Skip(1)])).Items[0].ContentHash.Should().NotBe(before.ContentHash, "a visible change is an edit");
    }

    [Theory]
    [InlineData("http://allpatchnotes.com/g/path-of-exile-2/1-0-0-hotfix-9")]
    [InlineData("https://allpatchnotes.com.evil.example/g/path-of-exile-2/1-0-0-hotfix-9")]
    [InlineData("https://example.com/g/path-of-exile-2/1-0-0-hotfix-9")]
    [InlineData("https://allpatchnotes.com/g/path-of-exile/3-27-0-hotfix")]
    [InlineData("https://allpatchnotes.com/g/path-of-exile-2/1-0-0-hotfix-9?utm=1")]
    [InlineData("https://allpatchnotes.com/g/path-of-exile-2/1-0-0-hotfix-9#notes")]
    [InlineData("https://allpatchnotes.com:8443/g/path-of-exile-2/1-0-0-hotfix-9")]
    [InlineData("https://allpatchnotes.com/api/path-of-exile-2/1-0-0-hotfix-9")]
    [InlineData("https://allpatchnotes.com/g/path-of-exile-2/../path-of-exile/x")]
    [InlineData("")]
    public void A_post_whose_guid_or_link_is_not_a_page_of_this_game_at_all_patch_notes_is_skipped(string bad)
    {
        Parse(ApnFeed.Xml([Feed[0] with { GuidText = bad }, Feed[1]])).Should().Match<AllPatchNotesParse>(r => r.Skipped == 1 && r.Items.Count == 1);
        Parse(ApnFeed.Xml([Feed[0] with { Link = bad }, Feed[1]])).Should().Match<AllPatchNotesParse>(r => r.Skipped == 1 && r.Items.Count == 1);
        AllPatchNotesUrl.TryPost(bad, "path-of-exile-2", out _).Should().BeFalse();
    }

    [Fact]
    public void A_broken_or_hostile_document_is_a_failure_never_an_empty_feed()
    {
        Parse("<rss><channel><item><title>1.0.0 Hotfix").Outcome.Should().Be(UpdateFetchOutcome.Malformed);
        Parse("<!DOCTYPE html><html><body>Error</body></html>").Outcome.Should().Be(UpdateFetchOutcome.Malformed, "a DTD is refused: no entity is ever expanded");
        var xxe = "<?xml version=\"1.0\"?><!DOCTYPE rss [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><rss><channel><link>https://allpatchnotes.com/g/path-of-exile-2</link>" +
                  "<item><title>&x;</title></item></channel></rss>";
        Parse(xxe).Outcome.Should().Be(UpdateFetchOutcome.Malformed);
        Parse("<html><body><p>Service unavailable</p></body></html>").Outcome.Should().Be(UpdateFetchOutcome.UnexpectedSchema);
        Parse(ApnFeed.Xml(Feed, channelLink: "https://allpatchnotes.com/g/path-of-exile")).Outcome.Should().Be(UpdateFetchOutcome.UnexpectedSchema, "another game's feed");
        Parse(ApnFeed.Xml([])).Outcome.Should().Be(UpdateFetchOutcome.Empty);
        Parse(ApnFeed.Xml([Feed[0] with { GuidText = "https://example.com/x" }])).Outcome.Should().Be(UpdateFetchOutcome.UnexpectedSchema, "no usable post at all");
        var deep = "<rss><channel><link>https://allpatchnotes.com/g/path-of-exile-2</link>" + string.Concat(Enumerable.Repeat("<x>", 20)) +
                   string.Concat(Enumerable.Repeat("</x>", 20)) + "</channel></rss>";
        Parse(deep).Outcome.Should().Be(UpdateFetchOutcome.Malformed);
        AllPatchNotesParser.Parse(Encoding.UTF8.GetBytes(ApnFeed.Xml(Feed)), Game, Now, maxCharacters: 200).Outcome.Should().Be(UpdateFetchOutcome.Malformed);
    }

    [Fact]
    public void Posts_beyond_the_item_bound_and_duplicate_guids_are_counted_not_read()
    {
        var many = Enumerable.Range(1, AllPatchNotesParser.MaxItems + 5).Select(n => new ApnPostSpec("hotfix-" + n, "1.0.0 Hotfix " + n, Now.AddMinutes(-n))).ToList();
        var result = Parse(ApnFeed.Xml(many));
        (result.Items.Count, result.Skipped).Should().Be((AllPatchNotesParser.MaxItems, 5));
        var twice = Parse(ApnFeed.Xml([Feed[0], Feed[0] with { Title = "1.0.0 Hotfix 9 again" }]));
        (twice.Items.Count, twice.Skipped).Should().Be((1, 1));
    }

    [Theory]
    [InlineData("Mon, 14 Dec 2026 09:07:37 GMT", "2026-12-14T09:07:37Z")]
    [InlineData("Mon, 14 Dec 2026 09:07:37 +0000", "2026-12-14T09:07:37Z")]
    [InlineData("Mon, 14 Dec 2026 12:07:37 +0300", "2026-12-14T09:07:37Z")]
    [InlineData("Mon, 4 Dec 2026 09:07:37 GMT", null)] // 4 December 2026 is a Friday: a wrong weekday is not a date
    [InlineData("14.12.2026 09:07", null)]
    [InlineData("Wed, 16 Dec 2026 09:07:37 GMT", null)] // the future
    [InlineData("", null)]
    public void Publication_times_are_read_culture_independently_and_an_unreadable_one_stays_unknown(string text, string? expected)
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
        try
        {
            AllPatchNotesParser.ParseDate(text, Now).Should().Be(expected is null ? null : DateTimeOffset.Parse(expected, CultureInfo.InvariantCulture));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }

        Parse(ApnFeed.Xml([Feed[0] with { Published = null }])).Items.Single().PublishedAt.Should().BeNull("a missing time is unknown, never now");
    }

    // ---------- the classifier ----------

    [Theory]
    [InlineData("1.0.0 Hotfix", "hotfix")]
    [InlineData("1.0.0 Hotfix 9", "hotfix")]
    [InlineData("0.5.5 Hotfix 10", "hotfix")]
    [InlineData("0.5.5h Patch Notes", "patch_notes")]
    [InlineData("0.5.4e Patch Notes (restartless)", "patch_notes")]
    [InlineData("Content Update 1.0.0 — Path of Exile 2: Full Release", "content_update")]
    [InlineData("2.3.1 Hotfixes", "hotfix")]
    public void A_title_that_names_a_patch_kind_is_an_update_whatever_its_numbers(string title, string kind) =>
        Classifier.Classify(Candidate(title)).Should().Be(new UpdateClassificationResult(UpdateClassification.Update, kind));

    [Theory]
    [InlineData("Path of Exile 2 Supporter Packs Now Available", "excluded_topic")]
    [InlineData("Twitch Drops for the Full Release", "excluded_topic")]
    [InlineData("Path of Exile 2 Reaches a New Player Count Record", "excluded_topic")]
    [InlineData("Build Contest Winners", "excluded_topic")]
    [InlineData("Full Release Trailer", "excluded_topic")]
    [InlineData("Beginner's Guide to the Atlas", "excluded_topic")]
    [InlineData("Store Sale This Weekend", "excluded_topic")]
    [InlineData("0.5.5h Restart", "maintenance_or_restart")]
    [InlineData("Server Maintenance", "maintenance_or_restart")]
    [InlineData("0.5.4e Maintenance", "maintenance_or_restart")]
    [InlineData("1.0.0 Hotfix and Restart", "maintenance_or_restart")]
    public void Marketing_and_maintenance_or_restart_alone_are_never_patch_notes(string title, string reason) =>
        Classifier.Classify(Candidate(title)).Should().Be(new UpdateClassificationResult(UpdateClassification.NotUpdate, reason));

    [Theory]
    [InlineData("1.0.0", "untyped_title")]
    [InlineData("Path of Exile 2 Update", "untyped_title")]
    [InlineData("The Full Release Is Live", "untyped_title")]
    [InlineData("Path of Exile 1 3.27.0 Hotfix", "other_game_title")]
    [InlineData("", "no_title")]
    public void A_version_alone_the_word_update_alone_or_another_game_is_ambiguous(string title, string reason) =>
        Classifier.Classify(Candidate(title)).Should().Be(new UpdateClassificationResult(UpdateClassification.Ambiguous, reason));

    private static GameUpdateCandidate Candidate(string title) =>
        new("allpatchnotes", "poe2", Sha(title), title, ApnFeed.PostUrl("x"), Now, [], "");

    // ---------- the provider ----------

    [Fact]
    public async Task One_round_is_one_get_of_the_feed_with_an_rss_accept_header_and_the_interval_is_fifteen_minutes()
    {
        var (provider, feed) = Create();
        feed.Posts.AddRange(Feed);
        var result = await provider.FetchAsync(Game, CancellationToken.None);

        result.Outcome.Should().Be(UpdateFetchOutcome.Ok);
        (result.Items.Count, result.Detail).Should().Be((4, "4 posts in the feed"));
        var request = feed.Requests.Should().ContainSingle().Subject;
        request.RequestUri!.AbsoluteUri.Should().Be("https://allpatchnotes.com/g/path-of-exile-2/feed.xml");
        request.Headers.Accept.ToString().Should().Contain("application/rss+xml").And.NotContain("json");
        request.Headers.Authorization.Should().BeNull();
        provider.MinimumPollInterval.Should().Be(TimeSpan.FromMinutes(15));
        (provider.DisplayName, provider.ReadLinkKey, provider.CardLineKey).Should().Be(("All Patch Notes", "updates.card.read_patch_notes", "updates.card.line_patch_notes"));
        provider.IsCanonicalUrl(ApnFeed.PostUrl("1-0-0-hotfix-9")).Should().BeTrue();
        provider.IsCanonicalUrl(ApnFeed.PostUrl("1-0-0-hotfix-9") + "/").Should().BeFalse("only the exact form is rendered");
    }

    [Fact]
    public async Task A_rate_limit_a_server_error_an_html_page_and_an_oversized_answer_are_failures_of_their_own_kind()
    {
        var (provider, feed) = Create(new UpdatesOptions { MaxResponseBytes = 64 * 1024 });
        feed.Override = _ => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new(TimeSpan.FromMinutes(20)) } };
        var limited = await provider.FetchAsync(Game, CancellationToken.None);
        (limited.Outcome, limited.RetryAfter).Should().Be((UpdateFetchOutcome.RateLimited, TimeSpan.FromMinutes(20)));

        feed.Override = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        (await provider.FetchAsync(Game, CancellationToken.None)).Outcome.Should().Be(UpdateFetchOutcome.ServerError);

        feed.Override = _ => ApnFeed.Rss("<html><body>Something went wrong</body></html>", mediaType: "text/html");
        var html = await provider.FetchAsync(Game, CancellationToken.None);
        (html.Outcome, html.Detail).Should().Be((UpdateFetchOutcome.Malformed, "content type 'text/html' is not XML"));

        feed.Override = _ => ApnFeed.Rss(ApnFeed.Xml(Enumerable.Range(1, 600).Select(n => new ApnPostSpec("hotfix-" + n, "1.0.0 Hotfix " + n, Now))));
        (await provider.FetchAsync(Game, CancellationToken.None)).Outcome.Should().Be(UpdateFetchOutcome.TooLarge);

        feed.Override = _ => ApnFeed.Rss("<rss><channel>");
        (await provider.FetchAsync(Game, CancellationToken.None)).Outcome.Should().Be(UpdateFetchOutcome.Malformed);
    }

    [Fact]
    public async Task A_feed_that_no_longer_reaches_back_to_the_catch_up_point_says_so_without_guessing_what_is_missing()
    {
        var (provider, feed) = Create();
        feed.Posts.AddRange(Feed);
        var normal = await provider.FetchAsync(Game, new UpdateFetchContext([], Now.AddMinutes(-15)), CancellationToken.None);
        normal.Detail.Should().Be("4 posts in the feed", "the feed reaches back far beyond the last round");

        var gap = await provider.FetchAsync(Game, new UpdateFetchContext([], Now.AddDays(-10)), CancellationToken.None);
        gap.Detail.Should().Be("partial: the feed no longer reaches back to the catch-up point; 4 posts in the feed");
        gap.Outcome.Should().Be(UpdateFetchOutcome.Ok);
    }
}
