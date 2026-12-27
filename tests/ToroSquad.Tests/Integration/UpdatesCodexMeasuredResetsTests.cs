using System.Net;
using Microsoft.Extensions.DependencyInjection;
using ToroSquad.Modules.Updates.Domain;
using ToroSquad.Modules.Updates.Providers;
using ToroSquad.Tests.Support;
using static ToroSquad.Tests.Support.AiResetRig;

namespace ToroSquad.Tests.Integration;

/// <summary>
/// Codex resets that a third source measured, end to end: a measured reset is one honest card at once, and stays one card when
/// the announcement follows, whichever source lists it and however. Times, post ids and relations are those of the resets of
/// 2026-12-25 and 2026-12-26; every text is made up. Nothing here touches the network.
/// </summary>
public sealed class UpdatesCodexMeasuredResetsTests
{
    /// <summary>The announcement of the first reset, which also promised the second.</summary>
    private const string StagesPost = "2136595292728484104"; // 2026-12-25 22:49:48Z

    /// <summary>The post under which the source filed its measurement of the first reset; the other sources do not know it.</summary>
    private const string EarlierPost = "2136547424890200433"; // 2026-12-25 19:39:36Z

    private static readonly DateTimeOffset First = Utc("2026-12-25T22:49:12");
    private static readonly DateTimeOffset Second = Utc("2026-12-26T22:33:59");
    private const string SecondId = "seen:1798324439";

    private static DateTimeOffset Utc(string value) => DateTimeOffset.Parse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal);

    private static TrackerEvent Tracked(string post, string product = "codex", string account = "thsottiaux") => new(product, post, account);

    private static CatalogEvent Listed(string post, string note) => new("codex", post, "thsottiaux", note);

    /// <summary>The state of the evening: the first reset was announced and its card sent; the third source is not listed yet.</summary>
    private static async Task<AiResetRig> AfterTheFirstAsync(bool plans = false, bool measured = false)
    {
        var rig = await AiResetRig.CreateAsync(Utc("2026-12-25T20:00:00"), plans: plans);
        if (measured)
        {
            rig.Server.Monitor.Add(new MonitorEvent(First, EarlierPost));
            await rig.AtAsync(Utc("2026-12-25T22:51:00"));
        }

        rig.Server.Tracker.Add(Tracked(StagesPost) with { CompletedAt = Utc("2026-12-25T22:49:48"), Scope = "Most accounts" });
        rig.Server.Catalog.Add(Listed(StagesPost, "The reset has mostly propagated. A second one will be done tomorrow.") with { Verification = "upstream" });
        await rig.AtAsync(Utc("2026-12-25T22:55:00"));
        await rig.NextAsync();
        return rig;
    }

    private static void SecondIsMeasured(AiResetRig rig) => rig.Server.Monitor.Add(new MonitorEvent(Second, StagesPost));

    /// <summary>A post of some hours ago the other sources do not know.</summary>
    private static string PostBefore(AiResetRig rig) => AiResetServer.PostId(rig.Now.AddHours(-3), 5);

    /// <summary>The rows of the third source that were read as measurements in the last round.</summary>
    private static async Task<int> MeasuredRowsAsync(AiResetRig rig) =>
        rig.Updates.Host.Services.GetServices<IGameUpdateProvider>().OfType<AiResetUpdateProvider>().Single()
            .Describe((await rig.Updates.StateAsync(Codex))!.ProviderState).Single(r => r.Name == AiResetSources.MonitorName).Rows;

    private static async Task RoundsAsync(AiResetRig rig, int count)
    {
        for (var i = 0; i < count; i++)
            await rig.NextAsync();
    }

    // ---- the card ---------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_measured_second_reset_filed_under_the_first_ones_post_is_one_new_card_that_says_what_it_is()
    {
        await using var before = await AfterTheFirstAsync();
        before.Cards.Should().ContainSingle();

        // The version that knows the third source starts more than an hour after the reset.
        await using var rig = await AiResetRig.CreateAsync(shareWith: before);
        rig.Server.Monitor.Add(new MonitorEvent(First, EarlierPost));
        SecondIsMeasured(rig);
        await rig.AtAsync(Utc("2026-12-27T00:30:00"));
        await RoundsAsync(rig, 3);

        rig.Cards.Should().HaveCount(2);
        rig.Cards[0].Edits.Should().Be(0, "the first reset is another event");
        var card = rig.Cards[1];
        card.Channel.Should().Be(Target);
        card.Edits.Should().Be(0);
        card.Pinged.Should().BeFalse();
        card.Title.Should().Be("🟢 Codex · Reset tespit edildi");
        card.Text.Should().Contain("**Otomatik reset**").And.Contain("Bağımsız bir ölçüm").And.Contain("resmi duyuru henüz görülmedi").And.Contain("Ölçüm zamanı: 27 Aralık 2026 01:33 TSİ")
            .And.Contain("Veri: [codex-reset.com](https://codex-reset.com/)").And.NotContain("tüm hesap").And.NotContain("Dağıtım").And.NotContain("Synthetic");
        card.Embed.Url.Should().Be("https://x.com/thsottiaux/status/" + StagesPost);
        card.Embed.Timestamp.Should().Be(Second, "the post is a day older than the reset");
        card.Embed.Footer.Should().Be("Veri: codex-reset.com (bağımsız derleyici)");
        (await rig.ItemAsync(Codex, SecondId)).Classification.Should().Be((int)UpdateClassification.Update);
    }

    [Fact]
    public async Task A_measurement_without_a_post_links_to_the_site_and_only_once()
    {
        await using var rig = await AiResetRig.CreateAsync();
        rig.Server.Monitor.Add(new MonitorEvent(rig.Now.AddMinutes(1)));
        await rig.NextAsync();
        var card = rig.Cards.Should().ContainSingle().Subject;
        card.Embed.Url.Should().Be("https://codex-reset.com/");
        card.Text.Split("https://codex-reset.com/").Should().HaveCount(2, "one link is enough");
        card.Text.Should().NotContain("Özgün duyuruyu aç");
    }

    // ---- the announcement follows -------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("tracker", false)]
    [InlineData("tracker", true)]
    [InlineData("tracker-related", false)]
    [InlineData("tracker-same-post", false)]
    [InlineData("tracker-same-post", true)]
    [InlineData("tracker-unproven", false)]
    [InlineData("catalog", false)]
    [InlineData("catalog", true)]
    [InlineData("catalog-same-post", false)]
    [InlineData("both", false)]
    [InlineData("both", true)]
    [InlineData("both-other-posts", false)]
    [InlineData("tracker-then-catalog", true)]
    [InlineData("catalog-then-tracker", true)]
    public async Task The_announcement_of_a_measured_reset_edits_its_card_whichever_way_it_comes(string way, bool restart)
    {
        await using var before = await AfterTheFirstAsync();
        SecondIsMeasured(before);
        await before.AtAsync(Utc("2026-12-26T22:36:00"));
        before.Cards.Should().HaveCount(2);
        await before.AtAsync(Utc("2026-12-26T23:00:00"));
        await using var restarted = restart ? await AiResetRig.CreateAsync(shareWith: before) : null;
        var rig = restarted ?? before;

        var post = AiResetServer.PostId(Utc("2026-12-26T23:01:00"));
        var done = Utc("2026-12-26T22:40:00");
        var tracked = Tracked(post) with { CompletedAt = XPostTime(post) };
        var listed = Listed(post, "The second reset is done. We have reset everyone's usage limits.");
        switch (way)
        {
            case "tracker":
                rig.Server.Tracker.Add(tracked);
                break;
            case "tracker-related":
                rig.Server.Tracker.Add(tracked with { Related = [("thsottiaux", StagesPost)] });
                break;
            case "tracker-same-post":
                rig.Server.Tracker.Add(Tracked(StagesPost) with { CompletedAt = done });
                break;
            case "tracker-unproven":
                rig.Server.Tracker.Add(Tracked(post));
                break;
            case "catalog" or "catalog-then-tracker":
                rig.Server.Catalog.Add(listed);
                break;
            case "catalog-same-post":
                rig.Server.Catalog.Add(Listed(StagesPost, "The second reset is done. We have reset everyone's usage limits.") with { Id = "second", Date = done });
                break;
            case "both":
                rig.Server.Tracker.Add(tracked);
                rig.Server.Catalog.Add(listed);
                break;
            case "both-other-posts":
                rig.Server.Tracker.Add(tracked);
                rig.Server.Catalog.Add(Listed(AiResetServer.PostId(Utc("2026-12-26T22:50:00")), "We have reset everyone's usage limits."));
                break;
            default:
                rig.Server.Tracker.Add(tracked);
                break;
        }

        await rig.NextAsync();
        await RoundsAsync(rig, 2);
        if (way == "tracker-then-catalog")
            rig.Server.Catalog.Add(listed);
        else if (way == "catalog-then-tracker")
            rig.Server.Tracker.Add(tracked);
        await RoundsAsync(rig, 3);

        rig.Cards.Should().HaveCount(2, "a reset has one card, whoever saw it first");
        rig.Cards[0].Edits.Should().Be(0);
        var card = rig.Cards[1];
        card.Edits.Should().BeGreaterThan(0);
        if (way == "tracker-unproven")
        {
            card.Title.Should().Be("🟢 Codex · Reset tespit edildi", "the announcement does not say that it is done, the measurement does");
            card.Text.Should().Contain("Veri: [codex-reset.com]");
            card.Embed.Url.Should().EndWith(post);
        }
        else
        {
            card.Title.Should().Be("🟢 Codex · Limitler yenilendi");
            card.Text.Should().NotContain("ölçüm").And.NotContain("codex-reset.com");
            card.Embed.Footer.Should().NotContain("codex-reset.com");
        }

        // Days later, with everything still listed, nothing more happens.
        var edits = card.Edits;
        await rig.NextAsync(TimeSpan.FromHours(20));
        await rig.NextAsync(TimeSpan.FromHours(20));
        rig.Cards.Should().HaveCount(2);
        rig.Cards[1].Edits.Should().Be(edits);
    }

    private static DateTimeOffset XPostTime(string post) => ToroSquad.Modules.Updates.Domain.Resets.XPost.TimeOf(post);

    [Fact]
    public async Task Measured_half_a_minute_before_an_announcement_of_which_it_names_another_post_is_one_card()
    {
        await using var rig = await AfterTheFirstAsync(measured: true);
        var card = rig.Cards.Should().ContainSingle().Subject;
        card.Edits.Should().Be(1);
        card.Title.Should().Be("🟢 Codex · Limitler yenileniyor");
        card.Text.Should().Contain("çoğu hesaba ulaştı").And.NotContain("codex-reset.com");
        card.Embed.Url.Should().EndWith(StagesPost);
    }

    [Theory]
    [InlineData(-40)]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(50)]
    public async Task A_reset_that_was_announced_first_gets_no_second_card_from_its_measurement(int minutes)
    {
        await using var rig = await AiResetRig.CreateAsync();
        var post = AiResetServer.PostId(rig.Now.AddMinutes(1));
        rig.Server.Tracker.Add(Tracked(post) with { CompletedAt = XPostTime(post) });
        await rig.NextAsync();
        rig.Server.Monitor.Add(new MonitorEvent(XPostTime(post).AddMinutes(minutes), PostBefore(rig)));
        await rig.NextAsync(TimeSpan.FromHours(1));
        await RoundsAsync(rig, 3);
        (await MeasuredRowsAsync(rig)).Should().Be(2);
        rig.Cards.Should().ContainSingle().Which.Should().Match<ShownCard>(c => c.Edits == 0 && c.Title == "🟢 Codex · Limitler yenilendi");
    }

    [Fact]
    public async Task Both_in_the_same_round_are_one_card_of_the_announcement()
    {
        await using var rig = await AiResetRig.CreateAsync();
        var post = AiResetServer.PostId(rig.Now.AddMinutes(2));
        rig.Server.Catalog.Add(Listed(post, "We have reset everyone's usage limits."));
        rig.Server.Monitor.Add(new MonitorEvent(rig.Now.AddMinutes(1), post));
        await RoundsAsync(rig, 3);
        (await MeasuredRowsAsync(rig)).Should().Be(2);
        rig.Cards.Should().ContainSingle().Which.Title.Should().Be("🟢 Codex · Limitler yenilendi");
    }

    [Fact]
    public async Task An_announced_reset_that_is_measured_later_is_shown_as_measured_on_the_same_card()
    {
        await using var rig = await AiResetRig.CreateAsync();
        var post = AiResetServer.PostId(rig.Now.AddMinutes(1));
        rig.Server.Tracker.Add(Tracked(post));
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle().Which.Title.Should().Be("🟢 Codex · Reset duyuruldu");
        rig.Server.Monitor.Add(new MonitorEvent(rig.Now.AddMinutes(30), post));
        await rig.NextAsync(TimeSpan.FromMinutes(35));
        await RoundsAsync(rig, 2);
        var card = rig.Cards.Should().ContainSingle().Subject;
        (card.Title, card.Edits).Should().Be(("🟢 Codex · Reset tespit edildi", 1));
        card.Embed.Footer.Should().Be("Veri: reset-tracker.com, codex-reset.com (bağımsız derleyici)");

        // The third source is gone: what it measured stays true.
        rig.Server.MonitorAnswer = () => AiResetServer.Status(HttpStatusCode.NotFound);
        await RoundsAsync(rig, 2);
        rig.Cards.Should().ContainSingle().Which.Edits.Should().Be(1);
    }

    [Fact]
    public async Task A_reset_that_was_called_off_and_then_measured_after_all_is_shown_on_the_same_card()
    {
        await using var rig = await AiResetRig.CreateAsync();
        var post = AiResetServer.PostId(rig.Now.AddMinutes(1));
        rig.Server.Tracker.Add(Tracked(post));
        await rig.NextAsync();
        rig.Server.Catalog.Add(Listed(post, "The reset is cancelled."));
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle().Which.Title.Should().Contain("iptal edildi");
        rig.Server.Monitor.Add(new MonitorEvent(rig.Now.AddHours(5), PostBefore(rig)));
        await rig.NextAsync(TimeSpan.FromHours(5.1));
        await RoundsAsync(rig, 3);
        rig.Cards.Should().ContainSingle().Which.Should().Match<ShownCard>(c => c.Title == "🟢 Codex · Reset tespit edildi" && c.Edits == 2);
    }

    [Fact]
    public async Task Two_measurements_under_one_unproven_announcement_are_two_cards_that_stay_as_they_are()
    {
        await using var rig = await AiResetRig.CreateAsync();
        var post = AiResetServer.PostId(rig.Now.AddMinutes(1));
        rig.Server.Tracker.Add(Tracked(post));
        await rig.NextAsync();
        rig.Server.Monitor.Add(new MonitorEvent(rig.Now.AddMinutes(1), post));
        await rig.NextAsync();
        rig.Server.Monitor.Add(new MonitorEvent(rig.Now.AddHours(23.9), post));
        await rig.NextAsync(TimeSpan.FromHours(24));
        await RoundsAsync(rig, 6);
        rig.Cards.Select(c => (c.Title, c.Edits)).Should().Equal(("🟢 Codex · Reset tespit edildi", 1), ("🟢 Codex · Reset tespit edildi", 0));
    }

    [Fact]
    public async Task A_done_reset_whose_row_moves_to_a_follow_up_half_a_day_later_is_not_measured_as_a_second_one()
    {
        await using var rig = await AfterTheFirstAsync();
        rig.Server.Monitor.Add(new MonitorEvent(First, EarlierPost));
        await RoundsAsync(rig, 2);
        rig.Cards.Should().ContainSingle().Which.Edits.Should().Be(0, "the announcement says more than the measurement");

        var followUp = AiResetServer.PostId(Utc("2026-12-26T13:20:00"));
        rig.Server.Tracker.RemoveAll(e => e.Post == StagesPost);
        rig.Server.Tracker.Add(Tracked(followUp) with { CompletedAt = XPostTime(followUp), Related = [("thsottiaux", StagesPost)] });
        await rig.AtAsync(Utc("2026-12-26T13:25:00"));
        await RoundsAsync(rig, 3);
        (await MeasuredRowsAsync(rig)).Should().Be(2);
        rig.Cards.Should().ContainSingle();
    }

    [Fact]
    public async Task Daily_resets_under_one_post_are_a_card_each_and_each_announcement_finds_its_own()
    {
        await using var rig = await AfterTheFirstAsync();
        var measured = new[] { Second, Second.AddHours(24.2), Second.AddHours(48.1) };
        foreach (var at in measured)
        {
            rig.Server.Monitor.Add(new MonitorEvent(at, StagesPost));
            await rig.AtAsync(at.AddMinutes(3));
            await rig.NextAsync();
        }

        rig.Cards.Should().HaveCount(4);
        // The announcements arrive late and all at once.
        foreach (var at in measured)
        {
            var post = AiResetServer.PostId(at.AddMinutes(20));
            rig.Server.Tracker.Add(Tracked(post) with { CompletedAt = XPostTime(post), Related = [("thsottiaux", StagesPost)] });
        }

        await rig.NextAsync(TimeSpan.FromMinutes(30));
        await RoundsAsync(rig, 3);
        rig.Cards.Should().HaveCount(4).And.OnlyContain(c => c.Edits <= 1);
        for (var i = 0; i < measured.Length; i++)
        {
            rig.Cards[i + 1].Title.Should().Be("🟢 Codex · Limitler yenilendi");
            rig.Cards[i + 1].Embed.Url.Should().EndWith(AiResetServer.PostId(measured[i].AddMinutes(20)));
        }
    }

    [Fact]
    public async Task With_announcements_on_the_measurement_fulfils_the_plan_on_the_plans_card()
    {
        await using var rig = await AfterTheFirstAsync(plans: true);
        rig.Server.Schedule["codex"] = new ScheduledEvent(StagesPost, "thsottiaux", Utc("2026-12-27T00:00:00"));
        await rig.NextAsync();
        rig.Cards.Select(c => c.Title).Should().Equal("🟢 Codex · Limitler yenileniyor", "🕐 Codex · Reset planlandı");

        SecondIsMeasured(rig);
        await rig.AtAsync(Utc("2026-12-26T22:36:00"));
        await RoundsAsync(rig, 3); // the calendar still lists the plan
        rig.Cards.Should().HaveCount(2);
        rig.Cards[1].Title.Should().Be("🟢 Codex · Reset tespit edildi");

        var post = AiResetServer.PostId(Utc("2026-12-26T23:10:00"));
        rig.Server.Tracker.Add(Tracked(post) with { CompletedAt = XPostTime(post), Related = [("thsottiaux", StagesPost)] });
        await rig.AtAsync(Utc("2026-12-26T23:15:00"));
        await RoundsAsync(rig, 2);
        await rig.NextAsync(TimeSpan.FromHours(30));
        rig.Cards.Should().HaveCount(2);
        rig.Cards[1].Title.Should().Be("🟢 Codex · Limitler yenilendi");
    }

    [Fact]
    public async Task A_measured_card_that_still_waits_when_the_announcement_comes_goes_out_once_and_as_announced()
    {
        await using var rig = await AfterTheFirstAsync();
        SecondIsMeasured(rig);
        await rig.AtAsync(Utc("2026-12-26T22:36:00"), deliver: false);
        rig.Server.Catalog.Add(Listed(AiResetServer.PostId(Utc("2026-12-26T22:37:00")), "We have reset everyone's usage limits."));
        await rig.NextAsync();
        await RoundsAsync(rig, 2);
        rig.Cards.Should().HaveCount(2);
        (rig.Cards[1].Title, rig.Cards[1].Edits).Should().Be(("🟢 Codex · Limitler yenilendi", 0));
    }

    [Fact]
    public async Task A_measurement_nobody_was_told_of_leaves_the_announcement_an_event_of_its_own()
    {
        // Known, but older than the time the product is followed: history. The announcement that follows it is news.
        await using var rig = await AiResetRig.CreateAsync(products: [Claude]);
        rig.Server.Monitor.Add(new MonitorEvent(rig.Now.AddMinutes(-20), PostBefore(rig)));
        await rig.FollowAsync(Guild, Target, Codex);
        await rig.TickAsync();
        rig.Cards.Should().BeEmpty();
        var post = AiResetServer.PostId(rig.Now.AddMinutes(4));
        rig.Server.Catalog.Add(Listed(post, "We have reset everyone's usage limits."));
        await RoundsAsync(rig, 4);
        var card = rig.Cards.Should().ContainSingle().Subject;
        (card.Title, card.Edits).Should().Be(("🟢 Codex · Limitler yenilendi", 0));
        card.Embed.Url.Should().EndWith(post);
        (await rig.Updates.ItemsAsync()).Should().Contain(i => i.ExternalId == post).And.Contain(i => i.ExternalId.StartsWith("seen:", StringComparison.Ordinal));
    }

    // ---- what is not a measured reset -----------------------------------------------------------------------------------------

    [Fact]
    public async Task Everything_else_the_source_lists_is_not_posted()
    {
        await using var rig = await AiResetRig.CreateAsync();
        var at = rig.Now.AddMinutes(1);
        var post = AiResetServer.PostId(at);
        var fine = new MonitorEvent(at, post);
        rig.Server.Monitor.AddRange(
        [
            fine with { Observation = null, Confirmed = false }, // a post it read: "how about I reset every single day"
            fine with { Observation = null },
            fine with { Observation = "no_reset_observed" },
            fine with { Confirmed = false },
            fine with { State = "pending" },
            fine with { Type = "banked" },
            fine with { BankedGrant = true },
            fine with { Preview = true },
            fine with { Scope = "some_plans" },
            fine with { ObservedAt = null },
            fine with { ObservedAt = rig.Now.AddHours(3) },
            fine with { Account = "somebodyelse" },
            fine with { Url = "https://x.com.evil.example/thsottiaux/status/" + post },
            fine with { Url = "javascript:alert(1)" },
            fine with { Url = "" },
        ]);
        await RoundsAsync(rig, 3);
        (await MeasuredRowsAsync(rig)).Should().Be(1, "only the old one from the start");
        rig.Cards.Should().BeEmpty();
        (await rig.Updates.ItemsAsync()).Should().NotContain(i => i.ExternalId.StartsWith("seen:", StringComparison.Ordinal));
        rig.Server.Monitor.Add(fine);
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle("the same row without any of these marks is a measured reset");
    }

    [Fact]
    public async Task Old_measurements_are_history_and_the_first_read_is_silent()
    {
        await using var rig = await AiResetRig.CreateAsync(baseline: false);
        rig.Server.Monitor.Add(new MonitorEvent(rig.Now.AddHours(-2), PostBefore(rig)));
        await rig.TickAsync();
        rig.Server.Monitor.Add(new MonitorEvent(rig.Now.AddHours(-30), PostBefore(rig)));
        rig.Server.Monitor.Add(new MonitorEvent(rig.Now.AddHours(-60), PostBefore(rig)));
        await RoundsAsync(rig, 3);
        (await MeasuredRowsAsync(rig)).Should().Be(4);
        rig.Cards.Should().BeEmpty();
        (await rig.Updates.ItemsAsync()).Where(i => i.ExternalId.StartsWith("seen:", StringComparison.Ordinal)).Should().HaveCount(2, "one of 60 hours ago is not looked at");
    }

    [Fact]
    public async Task The_other_products_neither_ask_nor_name_the_third_source()
    {
        await using var rig = await AiResetRig.CreateAsync(products: [Claude, Antigravity]);
        rig.Server.Monitor.Add(new MonitorEvent(rig.Now.AddMinutes(1), StagesPost));
        await RoundsAsync(rig, 3);
        rig.Server.RequestsTo(AiResetSources.MonitorTimeline).Should().Be(0);
        rig.Cards.Should().BeEmpty();
        (await rig.CheckTextsAsync("Claude")).Should().NotContain(t => t.Contains("codex-reset.com", StringComparison.Ordinal));
    }

    // ---- failures ---------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("500")]
    [InlineData("404")]
    [InlineData("html")]
    [InlineData("badjson")]
    [InlineData("schema")]
    [InlineData("stale")]
    [InlineData("undated")]
    [InlineData("other-marks")]
    [InlineData("throws")]
    public async Task A_third_source_that_cannot_be_used_is_reported_and_changes_nothing_else(string kind)
    {
        await using var rig = await AiResetRig.CreateAsync();
        rig.Server.MonitorAnswer = kind switch
        {
            "500" => () => AiResetServer.Status(HttpStatusCode.InternalServerError),
            "404" => () => AiResetServer.Status(HttpStatusCode.NotFound),
            "html" => () => AiResetServer.Json("<html>checking your browser</html>", "text/html"),
            "badjson" => () => AiResetServer.Json("{\"events\": [ {"),
            "schema" => () => AiResetServer.Json("{\"updated_at\":\"2026-12-27T00:00:00Z\",\"items\":[]}"),
            "undated" => () => AiResetServer.Json(rig.Server.MonitorJson().Replace("updated_at", "refreshed", StringComparison.Ordinal)),
            "other-marks" => () => AiResetServer.Json(rig.Server.MonitorJson().Replace("reset_observed", "seen", StringComparison.Ordinal)),
            "throws" => () => throw new HttpRequestException("synthetic"),
            _ => null,
        };
        if (kind == "stale")
            rig.Server.MonitorUpdatedAt = rig.Now.AddMinutes(-90);
        rig.Server.Monitor.Add(new MonitorEvent(rig.Now.AddHours(-13), PostBefore(rig)));
        var post = AiResetServer.PostId(rig.Now.AddMinutes(1));
        rig.Server.Tracker.Add(Tracked(post) with { CompletedAt = XPostTime(post) });
        await rig.NextAsync();

        rig.Cards.Should().ContainSingle().Which.Embed.Url.Should().EndWith(post);
        var state = (await rig.Updates.StateAsync(Codex))!;
        (state.LastOutcome, state.ConsecutiveFailures).Should().Be(((int)UpdateFetchOutcome.Ok, 0));
        (await rig.CheckTextsAsync("Codex")).Should().Contain(t => t.Contains("codex-reset.com: şu an kullanılamıyor", StringComparison.Ordinal));
    }

    [Fact]
    public async Task While_both_sources_of_announcements_are_away_a_measured_reset_still_arrives_and_is_confirmed_when_they_are_back()
    {
        await using var rig = await AfterTheFirstAsync();
        await rig.AtAsync(Utc("2026-12-26T22:30:00"));
        rig.Server.TrackerAnswer = rig.Server.CatalogAnswer = () => AiResetServer.Status(HttpStatusCode.ServiceUnavailable);
        SecondIsMeasured(rig);
        await rig.AtAsync(Utc("2026-12-26T22:36:00"));
        rig.Cards.Should().HaveCount(2);
        (await rig.Updates.StateAsync(Codex))!.ConsecutiveFailures.Should().Be(0);
        (await rig.Updates.StateAsync(Claude))!.ConsecutiveFailures.Should().BeGreaterThan(0);

        rig.Server.TrackerAnswer = rig.Server.CatalogAnswer = null;
        var post = AiResetServer.PostId(Utc("2026-12-26T22:45:00"));
        rig.Server.Catalog.Add(Listed(post, "We have reset everyone's usage limits."));
        await rig.NextAsync(TimeSpan.FromMinutes(65));
        await RoundsAsync(rig, 3);
        rig.Cards.Should().HaveCount(2);
        rig.Cards[1].Title.Should().Be("🟢 Codex · Limitler yenilendi");
    }

    [Fact]
    public async Task Four_sources_with_a_problem_each_still_fit_into_what_is_stored()
    {
        await using var rig = await AiResetRig.CreateAsync(plans: true);
        var asked = TimeSpan.FromHours(2);
        rig.Server.TrackerAnswer = rig.Server.StatusAnswer = rig.Server.CatalogAnswer = rig.Server.MonitorAnswer = () => AiResetServer.Status(HttpStatusCode.TooManyRequests, asked);
        await rig.NextAsync();
        var provider = rig.Updates.Host.Services.GetServices<IGameUpdateProvider>().OfType<AiResetUpdateProvider>().Single();
        var state = (await rig.Updates.StateAsync(Codex))!.ProviderState!;
        state.Length.Should().BeLessThan(UpdateFetchResult.ProviderStateMax * 9 / 10);
        provider.Describe(state).Should().HaveCount(4).And.OnlyContain(r => !r.Usable);
        rig.Server.Requests.Clear();
        await RoundsAsync(rig, 3);
        rig.Server.Requests.Should().BeEmpty("every address asked to be left alone");
    }
}
