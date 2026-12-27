using System.Net;
using Microsoft.Extensions.DependencyInjection;
using ToroSquad.Core;
using ToroSquad.Core.Messaging;
using ToroSquad.Core.Notifications;
using ToroSquad.Core.Roles;
using ToroSquad.Core.Security;
using ToroSquad.Infrastructure.Delivery;
using ToroSquad.Modules.Updates.Domain;
using ToroSquad.Modules.Updates.Domain.Resets;
using ToroSquad.Modules.Updates.Providers;
using ToroSquad.Tests.Support;
using static ToroSquad.Tests.Support.AiResetRig;

namespace ToroSquad.Tests.Integration;

/// <summary>
/// The limit resets of Codex, Claude and Antigravity end to end: production wiring, real SQLite and outbox, a fake clock, both
/// sources scripted in their observed layout, and the fake Discord. Post ids, times and relations are those of real
/// announcements; every text is made up. Nothing here touches the network.
/// </summary>
public sealed class UpdatesAiResetsTests
{
    private const string PlanPost = "2134162240869916889";      // 2026-12-19 05:41:43Z
    private const string ConfirmPost = "2134413765903069224";   // 2026-12-19 22:21:11Z
    private const string StagesPost = "2136595292728484104";    // 2026-12-25 22:49:48Z
    private const string HolidayPost = "2135099285721289000";   // 2026-12-21 19:45:12Z
    private const string DoublePost = "2135101202266481127";    // 2026-12-21 19:52:49Z
    private const string AntigravityPost = "2136233307503525904"; // 2026-12-24 22:51:24Z

    private static readonly CancellationToken Ct = CancellationToken.None;

    private static DateTimeOffset Utc(string value) => DateTimeOffset.Parse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal);

    private static TrackerEvent Tracked(string post, string product = "codex", string account = "thsottiaux") => new(product, post, account);

    private static CatalogEvent Listed(string post, string note, string branch = "codex", string account = "thsottiaux") => new(branch, post, account, note);

    // ---- 1. announcement and confirmation -------------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_codex_announcement_and_its_confirmation_are_one_event_and_by_default_only_the_confirmation_is_a_card(bool reversed)
    {
        await using var first = await AiResetRig.CreateAsync(Utc("2026-12-19T05:00:00"));
        var rig = first;
        rig.Server.Reversed = reversed;
        rig.Server.Schedule["codex"] = new ScheduledEvent(PlanPost, "thsottiaux", Utc("2026-12-19T23:00:00"));
        rig.Server.Catalog.Add(Listed(PlanPost, "We will reset everyone's usage limits tomorrow."));
        await rig.AtAsync(Utc("2026-12-19T05:46:00"));
        await rig.NextAsync();
        rig.Cards.Should().BeEmpty("a scheduled reset is not a reset, and announcements are off by default");
        rig.Server.RequestsTo(AiResetSources.TrackerStatus).Should().Be(0, "the schedule is only read when announcements are wanted");

        await using var restarted = await AiResetRig.CreateAsync(shareWith: rig);
        rig = restarted;
        rig.Server.Tracker.Add(Tracked(ConfirmPost) with { CompletedAt = Utc("2026-12-19T22:21:11"), Related = [("thsottiaux", PlanPost)] });
        rig.Server.Catalog.Add(Listed(ConfirmPost, "The reset is done. We have reset everyone's usage limits."));
        await rig.AtAsync(Utc("2026-12-19T22:26:00"));
        for (var i = 0; i < 3; i++)
            await rig.NextAsync();

        var card = rig.Cards.Should().ContainSingle().Subject;
        card.Channel.Should().Be(Target);
        card.Title.Should().Be("🟢 Codex · Limitler yenilendi");
        card.Embed.Url.Should().Be("https://x.com/thsottiaux/status/" + ConfirmPost);
        card.Text.Should().Contain("**Otomatik reset**").And.Contain("Yenilemenin yapıldığı duyuruldu.").And.NotContain("kullan");
        card.Embed.Footer.Should().Be("Veri: reset-tracker.com, claude-resets.com (bağımsız derleyici)");
        card.Pinged.Should().BeFalse();
        (await rig.Updates.OutboxAsync()).Where(o => o.Kind == "update:codex-limits").Should().ContainSingle();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task With_announcements_on_the_confirmation_edits_the_plans_card(bool restart)
    {
        await using var first = await AiResetRig.CreateAsync(Utc("2026-12-19T05:00:00"), plans: true);
        var rig = first;
        rig.Server.Schedule["codex"] = new ScheduledEvent(PlanPost, "thsottiaux", Utc("2026-12-19T23:00:00"));
        rig.Server.Catalog.Add(Listed(PlanPost, "We will reset everyone's usage limits tomorrow."));
        await rig.AtAsync(Utc("2026-12-19T05:46:00"));
        var plan = rig.Cards.Should().ContainSingle().Subject;
        plan.Title.Should().Be("🕐 Codex · Reset planlandı");
        plan.Text.Should().Contain("Hedef: 20 Aralık 2026 02:00 TSİ").And.Contain("Henüz teyit edilmedi").And.NotContain("yenilendi");

        await using var restarted = restart ? await AiResetRig.CreateAsync(shareWith: first, plans: true) : null;
        rig = restarted ?? first;
        rig.Server.Tracker.Add(Tracked(ConfirmPost) with { CompletedAt = Utc("2026-12-19T22:21:11"), Related = [("thsottiaux", PlanPost)] });
        rig.Server.Catalog.Add(Listed(ConfirmPost, "We have reset everyone's usage limits."));
        rig.Server.Schedule["codex"] = null;
        await rig.AtAsync(Utc("2026-12-19T22:26:00"));
        await rig.NextAsync();
        await rig.NextAsync();

        (await rig.Updates.OutboxAsync()).Should().ContainSingle("the plan and its confirmation are one event");
        var card = rig.Cards.Should().ContainSingle().Subject;
        card.Title.Should().Be("🟢 Codex · Limitler yenilendi");
        card.Edits.Should().Be(1);
        card.Embed.Url.Should().Be("https://x.com/thsottiaux/status/" + ConfirmPost, "the card now rests on the confirmation");
    }

    // ---- 2. two stages --------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_two_stage_codex_reset_says_most_accounts_and_the_passing_of_the_second_target_is_no_second_reset()
    {
        await using var rig = await AiResetRig.CreateAsync(Utc("2026-12-25T22:00:00"), plans: true);
        var target = Utc("2026-12-27T00:00:00");
        rig.Server.Tracker.Add(Tracked(StagesPost) with { CompletedAt = Utc("2026-12-25T22:49:48"), Scope = "Most accounts" });
        rig.Server.Catalog.Add(Listed(StagesPost, "The reset has mostly propagated. A second one will be done tomorrow.") with { Verification = "upstream" });
        rig.Server.Schedule["codex"] = new ScheduledEvent(StagesPost, "thsottiaux", target);
        await rig.AtAsync(Utc("2026-12-25T22:55:00"));

        rig.Cards.Select(c => c.Title).Should().BeEquivalentTo("🟢 Codex · Limitler yenileniyor", "🕐 Codex · Reset planlandı");
        rig.Cards.Single(c => c.Title.StartsWith("🟢", StringComparison.Ordinal)).Text.Should().Contain("çoğu hesaba ulaştı").And.NotContain("tüm kullanıcılar");
        rig.Cards.Single(c => c.Title.StartsWith("🕐", StringComparison.Ordinal)).Text.Should().Contain("Hedef: 27 Aralık 2026 03:00 TSİ");

        await rig.AtAsync(target - TimeSpan.FromSeconds(1));
        await rig.AtAsync(target);
        await rig.NextAsync();
        rig.Server.Schedule["codex"] = null; // no longer listed: neither cancelled nor done
        await rig.NextAsync();
        await rig.NextAsync(TimeSpan.FromHours(2));
        rig.Cards.Should().HaveCount(2, "a passed target proves nothing");
        rig.Cards.Should().OnlyContain(c => c.Edits == 0);

        // The real confirmation is an event of its own, and it is the plan's card that becomes it.
        var done = AiResetServer.PostId(rig.Now.AddMinutes(1));
        rig.Server.Tracker.Add(Tracked(done) with { CompletedAt = rig.Now.AddMinutes(1), Related = [("thsottiaux", StagesPost)] });
        rig.Server.Catalog.Add(Listed(done, "We have reset everyone's limits again."));
        await rig.NextAsync();
        await rig.NextAsync();
        rig.Cards.Select(c => c.Title).Should().BeEquivalentTo("🟢 Codex · Limitler yenileniyor", "🟢 Codex · Limitler yenilendi");
        rig.Cards.Select(c => c.Embed.Url).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task A_plan_nothing_confirms_is_shown_as_unconfirmed_a_day_later_and_never_as_done()
    {
        await using var rig = await AiResetRig.CreateAsync(Utc("2026-12-25T22:00:00"), plans: true);
        rig.Server.Schedule["codex"] = new ScheduledEvent(StagesPost, "thsottiaux", Utc("2026-12-27T00:00:00"));
        await rig.AtAsync(Utc("2026-12-25T22:55:00"));
        rig.Cards.Should().ContainSingle();
        rig.Server.Schedule["codex"] = null;
        for (var at = Utc("2026-12-26T12:00:00"); at <= Utc("2026-12-28T12:00:00"); at = at.AddHours(6))
            await rig.AtAsync(at);
        var card = rig.Cards.Should().ContainSingle().Subject;
        (card.Title, card.Edits).Should().Be(("🕐 Codex · Planlanan reset doğrulanmadı", 1));
        card.Text.Should().Contain("27 Aralık 2026 03:00 TSİ").And.Contain("duyuru bulunamadı");
    }

    // ---- 3. Claude: banked reset with a deadline, 2x policy -----------------------------------------------------------------

    private static CatalogEvent Holiday => Listed(HolidayPost, "Everyone on a paid plan gets a banked reset, usable until December 24.", "claude", "ClaudeDevs") with
    {
        ResetType = "banked",
        Scope = "Pro, Max, Team",
        UsableUntil = "2026-12-25T07:59:00Z",
        Conditions = ["One reset, for plans that started, and seats added, before December 21 at 10am PT.", "Apply it in Settings > Usage.", "HIPAA-enabled organizations don't get the reset."],
    };

    /// <summary>The same right, announced within the catch-up window of its deadline.</summary>
    private static CatalogEvent LateHoliday => Holiday with { Post = AiResetServer.PostId(Utc("2026-12-24T20:00:00")) };

    private static CatalogEvent Doubled => Listed(DoublePost, "We doubled usage: limits are raised to 2x through January 3 at 4pm PT.", "claude", "claudeai") with { Kind = "policy" };

    [Fact]
    public async Task A_claude_banked_reset_names_its_deadline_and_conditions_and_the_2x_policy_is_not_a_reset()
    {
        await using var rig = await AiResetRig.CreateAsync(Utc("2026-12-21T19:30:00"));
        rig.Server.Tracker.Add(Tracked(HolidayPost, "claude", "ClaudeDevs") with { Type = "banked", CompletedAt = Utc("2026-12-21T19:45:12"), BankedGrant = true });
        rig.Server.Catalog.AddRange([Holiday, Doubled]);
        await rig.AtAsync(Utc("2026-12-21T19:55:00"));
        await rig.NextAsync();

        var card = rig.Cards.Should().ContainSingle("the 2x policy is off by default and never a reset").Subject;
        card.Title.Should().Be("🎁 Claude · Ücretsiz reset hakkı");
        card.Text.Should().Contain("**Ücretsiz reset hakkı (elle kullanılır)**")
            .And.Contain("Kimler için: Pro, Max, Team")
            .And.Contain("Son kullanım: 25 Aralık 2026 10:59 TSİ (<t:1798185540:R>)")
            .And.Contain("Bir kez kullanılabilir.")
            .And.Contain("21 Aralık 2026 21:00 TSİ öncesinde olmalı")
            .And.Contain("HIPAA etkin kuruluşlar kapsam dışında.")
            .And.Contain("Settings > Usage")
            .And.NotContain("Otomatik").And.NotContain("yenilendi").And.NotContain("Everyone on a paid plan");
    }

    [Theory]
    [InlineData("2026-12-25T07:58:59", true)]
    [InlineData("2026-12-25T07:59:00", false)]
    [InlineData("2026-12-25T07:59:01", false)]
    public async Task A_banked_reset_is_never_announced_from_the_second_of_its_deadline_on(string seenAt, bool announced)
    {
        // Followed since before the announcement; the source only lists it now.
        await using var rig = await AiResetRig.CreateAsync(Utc("2026-12-24T19:30:00"));
        rig.Server.Catalog.Add(LateHoliday);
        await rig.AtAsync(Utc(seenAt));
        await rig.NextAsync();
        rig.Cards.Should().HaveCount(announced ? 1 : 0);
    }

    [Fact]
    public async Task A_queued_card_whose_right_ended_while_it_waited_is_not_sent()
    {
        await using var rig = await AiResetRig.CreateAsync(Utc("2026-12-24T19:30:00"));
        rig.Server.Catalog.Add(LateHoliday);
        await rig.AtAsync(Utc("2026-12-25T07:50:00"), deliver: false);
        (await rig.Updates.OutboxAsync()).Should().ContainSingle(o => o.Status == OutboxStatus.Pending);
        rig.Updates.Host.Clock.SetUtcNow(Utc("2026-12-25T07:59:00"));
        await rig.Updates.DeliverAsync();
        rig.Cards.Should().BeEmpty();
        (await rig.Updates.OutboxAsync()).Single().Status.Should().BeOneOf(OutboxStatus.Cancelled, OutboxStatus.Expired);
    }

    [Fact]
    public async Task With_boosts_on_the_2x_policy_is_its_own_card_that_says_it_is_not_a_reset()
    {
        await using var rig = await AiResetRig.CreateAsync(Utc("2026-12-21T19:30:00"), boosts: true);
        rig.Server.Catalog.AddRange([Holiday, Doubled]);
        await rig.AtAsync(Utc("2026-12-21T19:55:00"));
        rig.Cards.Select(c => c.Title).Should().BeEquivalentTo("🎁 Claude · Ücretsiz reset hakkı", "⚡ Claude · Geçici 2× kullanım");
        rig.Cards.Single(c => c.Title.StartsWith('⚡')).Text.Should().Contain("Bu bir reset değildir").And.Contain("Bitiş: 4 Ocak 2027 03:00 TSİ");
    }

    // ---- 4. Antigravity -----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task An_antigravity_quota_reset_under_two_provider_names_is_one_card_that_claims_neither_completion_nor_all_models()
    {
        await using var rig = await AiResetRig.CreateAsync(Utc("2026-12-24T22:40:00"));
        rig.Server.Tracker.Add(Tracked(AntigravityPost, "antigravity", "_mohansolo"));
        rig.Server.Catalog.Add(Listed(AntigravityPost, "We are resetting Gemini quotas in Antigravity. Weekly reset schedule stays the same, and we ar", "gemini", "_mohansolo") with { Verification = "upstream" });
        await rig.AtAsync(Utc("2026-12-24T22:55:00"));
        await rig.NextAsync();
        var card = rig.Cards.Should().ContainSingle().Subject;
        card.Title.Should().Be("🔵 Antigravity · Gemini kotası yenileniyor");
        card.Text.Should().Contain("Modeller: Gemini").And.Contain("kademeli").And.Contain("Haftalık yenilenme günü değişmiyor.").And.NotContain("yapıldığı").And.NotContain("tüm");
        card.Embed.Url.Should().Be("https://x.com/_mohansolo/status/" + AntigravityPost);
    }

    [Fact]
    public async Task A_gemini_row_that_does_not_name_antigravity_is_not_posted()
    {
        await using var rig = await AiResetRig.CreateAsync(Utc("2026-12-24T22:40:00"));
        rig.Server.Catalog.Add(Listed(AntigravityPost, "We have reset limits in the Gemini app.", "gemini", "_mohansolo"));
        await rig.AtAsync(Utc("2026-12-24T22:55:00"));
        rig.Cards.Should().BeEmpty();
        var item = await rig.ItemAsync(Antigravity, AntigravityPost);
        (item.Classification, item.ClassificationReason).Should().Be(((int)UpdateClassification.NotUpdate, "other_product"));
    }

    // ---- 5. reset together with a right ------------------------------------------------------------------------------------

    [Fact]
    public async Task A_codex_reset_with_a_banked_grant_shows_both_and_keeps_them_apart()
    {
        const string post = "2071740419030053227";
        await using var rig = await AiResetRig.CreateAsync(XPost.TimeOf(post).AddMinutes(-10));
        rig.Server.Tracker.Add(Tracked(post) with { CompletedAt = XPost.TimeOf(post), BankedGrant = true });
        await rig.NextAsync(TimeSpan.FromMinutes(15));
        var card = rig.Cards.Should().ContainSingle().Subject;
        card.Title.Should().Be("🟢 Codex · Limitler yenilendi");
        card.Text.Should().Contain("**Otomatik reset**").And.Contain("**Ücretsiz reset hakkı (elle kullanılır)**").And.Contain("Redeem reset");
        card.Text.Should().NotContain("Son kullanım", "nobody named a deadline");
    }

    [Fact]
    public async Task Plan_specific_deadlines_end_one_by_one_and_an_ended_one_is_left_out_of_a_later_card()
    {
        const string post = "2119873095129550880";
        var row = Listed(post, "We are rolling out a banked reset.", "claude", "bcherny") with
        {
            ResetType = "banked",
            Deadlines =
            [
                new("Pro + standard Team seats", "2026-11-17T07:59:00Z", "One reset."),
                new("Max, Ultra + premium seats on Team and legacy seat-based Enterprise", "2027-03-09T07:59:00Z", "By paid tenure: one reset under 6 months, two at 6–12, three over 12."),
            ],
        };
        var posted = XPost.TimeOf(post);
        await using (var rig = await AiResetRig.CreateAsync(posted.AddMinutes(-10)))
        {
            rig.Server.Catalog.Add(row);
            await rig.NextAsync(TimeSpan.FromMinutes(15));
            rig.Cards.Should().ContainSingle().Which.Text.Should()
                .Contain("• **Pro, Team (standart üyelikler)**").And.Contain("Son kullanım: 17 Kasım 2026 10:59 TSİ")
                .And.Contain("• **Max, Ultra, Team (premium üyelikler), Enterprise (üyelik bazlı)**").And.Contain("Son kullanım: 9 Mart 2027 10:59 TSİ")
                .And.Contain("6 aydan az 1");
        }

        // Announced again the evening before the first deadline: two rights are current when the card is queued, one when it is sent.
        await using var late = await AiResetRig.CreateAsync(Utc("2026-11-16T20:00:00"));
        late.Server.Catalog.Add(row with { Post = AiResetServer.PostId(Utc("2026-11-16T20:03:00")) });
        await late.NextAsync(deliver: false);
        (await late.Updates.OutboxAsync()).Single().PayloadJson.Should().Contain("2026 10:59");
        late.Updates.Host.Clock.SetUtcNow(Utc("2026-11-17T07:59:00"));
        await late.Updates.DeliverAsync();
        late.Cards.Should().ContainSingle().Which.Text.Should().NotContain("17 Kasım").And.NotContain("standart").And.Contain("9 Mart 2027");
    }

    [Theory]
    [InlineData("retry")]
    [InlineData("lost")]
    public async Task A_repeated_delivery_shows_what_is_current_then_and_never_twice(string failure)
    {
        await using var rig = await AiResetRig.CreateAsync(Utc("2026-11-16T20:00:00"));
        rig.Server.Catalog.Add(Listed(AiResetServer.PostId(Utc("2026-11-16T20:03:00")), "We are rolling out a banked reset.", "claude", "bcherny") with
        {
            ResetType = "banked",
            Deadlines = [new("Pro", "2026-11-17T07:59:00Z"), new("Max", "2027-03-09T07:59:00Z")],
        });
        if (failure == "retry")
            rig.Updates.Host.Transport.ScriptSend(() => new SendOutcome.Transient("synthetic"));
        else
            rig.Updates.Host.Transport.ScriptAcceptedButTimedOut();
        await rig.NextAsync();
        rig.Updates.Host.Clock.SetUtcNow(Utc("2026-11-17T09:10:00"));
        await rig.Updates.DeliverAsync();
        await rig.Updates.DeliverAsync();
        var card = rig.Cards.Should().ContainSingle().Subject;
        var row = (await rig.Updates.OutboxAsync()).Should().ContainSingle().Subject;
        row.Status.Should().Be(OutboxStatus.Sent);
        if (failure == "retry")
        {
            card.Text.Should().NotContain("17 Kasım").And.Contain("9 Mart 2027");
            row.PayloadJson.Should().NotContain("17 Kas", "the outbox keeps what was sent, so later corrections compare with it");
        }
        else
        {
            card.Text.Should().Contain("17 Kasım", "it had arrived before the deadline and is found, not sent again");
        }

        await rig.NextAsync();
        rig.Cards.Should().ContainSingle();
    }

    // ---- 6. a row id that is not the post id --------------------------------------------------------------------------------

    [Fact]
    public async Task The_second_sources_row_id_is_not_the_post_the_card_links_to()
    {
        const string row = "observed-2097043464538264003", post = "2097174560412246215";
        await using var rig = await AiResetRig.CreateAsync(XPost.TimeOf("2097043464538264003").AddMinutes(-10));
        rig.Server.Tracker.Add(Tracked("2097043464538264003"));
        rig.Server.Catalog.Add(Listed(post, "We have reset everyone's limits.") with { Id = row });
        await rig.AtAsync(XPost.TimeOf(post).AddMinutes(2));
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle("one post is named by the row's id, the other by its link");
        rig.Cards[0].Embed.Url.Should().MatchRegex("^https://x\\.com/thsottiaux/status/(2097043464538264003|2097174560412246215)$");
        rig.Cards[0].Text.Should().NotContain("observed-");
    }

    // ---- 7. first read, late source, restart, modes, pause -------------------------------------------------------------------

    private static string Post(AiResetRig rig, int minutesFromNow = 1, int n = 1) => AiResetServer.PostId(rig.Now.AddMinutes(minutesFromNow), n);

    /// <summary>A completed reset both sources list, made a minute from now.</summary>
    private static string Publish(AiResetRig rig, string product = "codex", string note = "We have reset everyone's limits.", int n = 1)
    {
        var known = ResetProducts.All.Single(p => p.Id == product);
        var post = Post(rig, 1, n);
        rig.Server.Tracker.Add(new TrackerEvent(product, post, known.Accounts[0]) { CompletedAt = rig.Now.AddMinutes(1) });
        rig.Server.Catalog.Add(new CatalogEvent(known.CatalogId, post, known.Accounts[0], note + (known.NeedsContext ? " This is about Antigravity." : "")));
        return post;
    }

    [Fact]
    public async Task The_first_valid_read_is_silent_and_a_source_that_comes_later_brings_history_not_news()
    {
        await using var rig = await AiResetRig.CreateAsync(baseline: false);
        for (var day = 1; day <= 6; day++)
            rig.Server.Tracker.Add(Tracked(AiResetServer.PostId(rig.Now.AddDays(-day))) with { CompletedAt = rig.Now.AddDays(-day) });
        var hourOld = AiResetServer.PostId(rig.Now.AddHours(-1));
        rig.Server.Catalog.Add(Listed(hourOld, "We have reset everyone's limits."));
        rig.Server.CatalogAnswer = () => AiResetServer.Status(HttpStatusCode.ServiceUnavailable);
        await rig.TickAsync();
        rig.Cards.Should().BeEmpty("the first valid read of a product is never posted");

        rig.Server.CatalogAnswer = null;
        await rig.NextAsync(TimeSpan.FromMinutes(20));
        await rig.NextAsync();
        rig.Cards.Should().BeEmpty("what the second source adds was announced before the product was followed");
        (await rig.ItemAsync(Codex, hourOld)).Classification.Should().Be((int)UpdateClassification.Update);

        Publish(rig);
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle();
    }

    [Fact]
    public async Task A_restart_repeats_nothing_and_keeps_what_was_seen()
    {
        await using var rig = await AiResetRig.CreateAsync();
        Publish(rig);
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle();
        await using var again = await AiResetRig.CreateAsync(shareWith: rig);
        again.Server.Reversed = true;
        await again.NextAsync();
        await again.NextAsync();
        again.Cards.Should().ContainSingle().Which.Edits.Should().Be(0);
        Publish(again, n: 5);
        await again.NextAsync();
        again.Cards.Should().HaveCount(2);
    }

    [Fact]
    public async Task Off_requests_nothing_dry_run_sends_nothing_and_live_does_not_send_what_dry_run_saw()
    {
        await using var off = await AiResetRig.CreateAsync(mode: "Off");
        await off.NextAsync();
        off.Server.Requests.Should().BeEmpty();

        await using var dry = await AiResetRig.CreateAsync(shareWith: off, mode: "DryRun");
        await dry.NextAsync();
        Publish(dry);
        await dry.NextAsync();
        dry.Cards.Should().BeEmpty();
        (await dry.Updates.OutboxAsync()).Should().ContainSingle().Which.Status.Should().Be(OutboxStatus.Simulated);

        await using var live = await AiResetRig.CreateAsync(shareWith: dry);
        await live.NextAsync();
        await live.NextAsync();
        live.Cards.Should().BeEmpty("a mode change is no reason to post what was simulated");
        Publish(live, n: 3);
        await live.NextAsync();
        live.Cards.Should().ContainSingle();
    }

    [Fact]
    public async Task While_paused_nothing_is_sent_and_nothing_is_sent_afterwards_for_that_time()
    {
        await using var rig = await AiResetRig.CreateAsync();
        (await rig.Updates.ConfigAsync(c => c.SetPausedAsync(TestHost.Admin(Guild), true, Ct))).Succeeded.Should().BeTrue();
        Publish(rig);
        await rig.NextAsync();
        await rig.NextAsync();
        (await rig.Updates.ConfigAsync(c => c.SetPausedAsync(TestHost.Admin(Guild), false, Ct))).Succeeded.Should().BeTrue();
        await rig.NextAsync();
        await rig.NextAsync();
        rig.Cards.Should().BeEmpty();
        Publish(rig, n: 4);
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle();
    }

    // ---- 8. order, twins, corrections, cancellation ---------------------------------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task One_reset_that_reaches_the_two_sources_at_different_times_is_one_card(bool trackerFirst)
    {
        await using var rig = await AiResetRig.CreateAsync();
        var post = Post(rig);
        var tracked = Tracked(post) with { CompletedAt = rig.Now.AddMinutes(1) };
        var listed = Listed(post, "We have reset everyone's limits.") with { Scope = "All users" };
        if (trackerFirst)
            rig.Server.Tracker.Add(tracked);
        else
            rig.Server.Catalog.Add(listed);
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle();
        await rig.NextAsync(TimeSpan.FromMinutes(40));
        if (trackerFirst)
            rig.Server.Catalog.Add(listed);
        else
            rig.Server.Tracker.Add(tracked);
        await rig.NextAsync();
        await rig.NextAsync();
        var card = rig.Cards.Should().ContainSingle().Subject;
        card.Embed.Footer.Should().Contain("reset-tracker.com, claude-resets.com");
        card.Edits.Should().Be(1, "the second source is named, silently");
        card.Text.Should().Contain("tüm kullanıcılar");
    }

    [Fact]
    public async Task Two_resets_on_one_day_are_two_cards_and_one_moment_for_two_products_is_two_cards()
    {
        await using var rig = await AiResetRig.CreateAsync();
        Publish(rig);
        Publish(rig, "claude");
        await rig.NextAsync();
        await rig.NextAsync(TimeSpan.FromHours(3));
        Publish(rig);
        await rig.NextAsync();
        await rig.NextAsync();
        rig.Cards.Select(c => c.Title).Should().BeEquivalentTo("🟢 Codex · Limitler yenilendi", "🟠 Claude · Limitler yenilendi", "🟢 Codex · Limitler yenilendi");
        rig.Cards.Should().OnlyContain(c => c.Channel == Target);
    }

    [Fact]
    public async Task Different_posts_of_the_two_sources_without_a_proven_relation_are_not_both_announced()
    {
        await using var rig = await AiResetRig.CreateAsync();
        var a = Post(rig, 1);
        var b = Post(rig, 3);
        rig.Server.Tracker.Add(Tracked(a, "claude", "ClaudeDevs") with { CompletedAt = rig.Now.AddMinutes(1) });
        rig.Server.Catalog.Add(Listed(b, "We have reset everyone's limits.", "claude", "bcherny"));
        await rig.NextAsync();
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle();
        (await rig.Updates.ItemsAsync()).Where(i => i.GameKey == Claude && i.Classification == (int)UpdateClassification.Ambiguous).Should().ContainSingle()
            .Which.ClassificationReason.Should().Be("possible_duplicate");
        (await rig.CheckTextsAsync("Claude")).Should().Contain(t => t.Contains("possible_duplicate ×1", StringComparison.Ordinal), "an administrator can see what is held");
    }

    [Fact]
    public async Task A_cancelled_plan_is_corrected_and_a_missing_row_is_not_a_cancellation()
    {
        await using var rig = await AiResetRig.CreateAsync(plans: true);
        var plan = Post(rig);
        var target = rig.Now.AddHours(12);
        rig.Server.Schedule["claude"] = new ScheduledEvent(plan, "ClaudeDevs", target);
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle();
        rig.Server.Schedule["claude"] = null;
        await rig.NextAsync();
        rig.Cards.Single().Edits.Should().Be(0, "a row that is gone says nothing");

        rig.Server.Schedule["claude"] = new ScheduledEvent(Post(rig), "ClaudeDevs", target) { Text = "The reset is cancelled, sorry." };
        await rig.NextAsync();
        await rig.NextAsync();
        var card = rig.Cards.Should().ContainSingle().Subject;
        (card.Title, card.Edits).Should().Be(("🚫 Claude · Duyurulan reset iptal edildi veya ertelendi", 1));
        card.Text.Should().NotContain("yenilendi");
    }

    [Fact]
    public async Task A_moved_plan_keeps_its_card()
    {
        await using var rig = await AiResetRig.CreateAsync(plans: true);
        rig.Server.Schedule["claude"] = new ScheduledEvent(Post(rig), "ClaudeDevs", rig.Now.AddHours(12));
        await rig.NextAsync();
        rig.Server.Schedule["claude"] = new ScheduledEvent(Post(rig), "ClaudeDevs", rig.Now.AddHours(20)) { Text = "We are moving the reset to later." };
        await rig.NextAsync();
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle().Which.Edits.Should().Be(1);
    }

    // ---- 9. what is not a change ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Only_a_visible_change_edits_a_card_and_the_edit_is_silent()
    {
        await using var rig = await AiResetRig.CreateAsync();
        var post = Post(rig);
        rig.Server.Tracker.Add(Tracked(post));
        rig.Server.Catalog.Add(Listed(post, "We are resetting everyone's limits."));
        await rig.NextAsync();
        rig.Cards.Single().Title.Should().Be("🟢 Codex · Limitler yenileniyor");

        rig.Server.Reversed = true;
        rig.Server.WithoutETag = true;
        rig.Server.Tracker[^1] = rig.Server.Tracker[^1] with { Summary = "Another synthetic summary." };
        rig.Server.Catalog[^1] = rig.Server.Catalog[^1] with { Note = "We are resetting everyone's limits right now." };
        for (var i = 0; i < 3; i++)
            await rig.NextAsync();
        rig.Updates.Host.Transport.EditCalls.Should().Be(0, "time of check, order, wording and caching are not content");

        rig.Server.Catalog[^1] = rig.Server.Catalog[^1] with { Note = "We have reset everyone's limits." };
        await rig.NextAsync();
        await rig.NextAsync();
        var card = rig.Cards.Should().ContainSingle().Subject;
        (card.Title, card.Edits, card.Pinged).Should().Be(("🟢 Codex · Limitler yenilendi", 1, false));
    }

    // ---- 10. failures -----------------------------------------------------------------------------------------------------------

    public static TheoryData<string> Failures => ["429", "500", "timeout", "transport", "badjson", "html", "schema", "toolarge", "redirect", "404"];

    private static Func<HttpResponseMessage> Failing(string kind) => kind switch
    {
        "429" => () => AiResetServer.Status(HttpStatusCode.TooManyRequests, TimeSpan.FromMinutes(20)),
        "500" => () => AiResetServer.Status(HttpStatusCode.InternalServerError),
        "timeout" => () => throw new TaskCanceledException("synthetic timeout"),
        "transport" => () => throw new HttpRequestException("synthetic"),
        "badjson" => () => AiResetServer.Json("{\"events\": [ {"),
        "html" => () => AiResetServer.Json("<html>checking your browser</html>", "text/html"),
        "schema" => () => AiResetServer.Json("{\"schemaVersion\":\"9.0\",\"list\":[]}"),
        "toolarge" => () => AiResetServer.Json("{\"pad\":\"" + new string('x', 5_000_000) + "\"}"),
        "redirect" => () => AiResetServer.Status(HttpStatusCode.Found),
        _ => () => AiResetServer.Status(HttpStatusCode.NotFound),
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task While_one_source_fails_the_other_carries_every_product_and_counter_strike_2_goes_on(string kind)
    {
        foreach (var tracker in new[] { true, false })
        {
            await using var rig = await AiResetRig.CreateAsync();
            if (tracker)
                rig.Server.TrackerAnswer = Failing(kind);
            else
                rig.Server.CatalogAnswer = Failing(kind);
            Publish(rig);
            Publish(rig, "claude");
            Publish(rig, "antigravity");
            await rig.NextAsync();
            rig.Cards.Should().HaveCount(3, "{0} of one source is not a failure of the other", kind);
            var state = (await rig.Updates.StateAsync(Codex))!;
            (state.LastOutcome, state.ConsecutiveFailures).Should().Be(((int)UpdateFetchOutcome.Ok, 0));
            state.ProviderState.Should().NotContain("<html").And.NotContain("synthetic");
            (await rig.CheckTextsAsync("Codex")).Should().Contain(t => t.Contains((tracker ? "reset-tracker.com" : "claude-resets.com") + ": şu an kullanılamıyor", StringComparison.Ordinal));

            // It recovers: nothing is posted twice, and the card names both sources.
            rig.Server.TrackerAnswer = rig.Server.CatalogAnswer = null;
            await rig.NextAsync(TimeSpan.FromMinutes(65));
            await rig.NextAsync();
            rig.Cards.Should().HaveCount(3).And.OnlyContain(c => c.Embed.Footer!.Contains("reset-tracker.com, claude-resets.com", StringComparison.Ordinal));

            var steam = rig.Updates.SteamRequests;
            await rig.NextAsync(TimeSpan.FromMinutes(20));
            rig.Updates.SteamRequests.Should().BeGreaterThan(steam);
        }
    }

    [Fact]
    public async Task When_no_source_answers_the_round_failed_and_nothing_is_concluded_from_it()
    {
        await using var rig = await AiResetRig.CreateAsync();
        rig.Server.TrackerAnswer = Failing("500");
        rig.Server.CatalogAnswer = Failing("timeout");
        rig.Server.MonitorAnswer = Failing("500");
        await rig.NextAsync();
        var state = (await rig.Updates.StateAsync(Codex))!;
        state.ConsecutiveFailures.Should().Be(1);
        state.LastOutcome.Should().NotBe((int)UpdateFetchOutcome.Ok).And.NotBe((int)UpdateFetchOutcome.Empty);
        var post = Publish(rig);
        rig.Server.TrackerAnswer = rig.Server.CatalogAnswer = rig.Server.MonitorAnswer = null;
        await rig.NextAsync(TimeSpan.FromMinutes(65));
        rig.Cards.Should().ContainSingle().Which.Embed.Url.Should().EndWith(post);
    }

    [Fact]
    public async Task A_missing_or_stale_branch_is_the_problem_of_that_product_alone()
    {
        await using var rig = await AiResetRig.CreateAsync();
        rig.Server.Missing.Add("gemini");
        rig.Server.Stale.Add("claude");
        rig.Server.Tracker.RemoveAll(t => t.Product == "antigravity");
        await rig.NextAsync();
        (await rig.Updates.StateAsync(Antigravity))!.ConsecutiveFailures.Should().Be(1, "no source speaks for it");
        (await rig.Updates.StateAsync(Claude))!.ConsecutiveFailures.Should().Be(0, "the first source still does");
        (await rig.Updates.StateAsync(Codex))!.ConsecutiveFailures.Should().Be(0);
        var post = Publish(rig, "claude");
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle().Which.Embed.Footer.Should().Be("Veri: reset-tracker.com (bağımsız derleyici)", "a branch that calls itself old is not used");
        (await rig.ItemAsync(Claude, post)).Baseline.Should().BeFalse();
    }

    [Fact]
    public async Task An_answer_of_the_first_source_that_was_synced_long_ago_is_not_current()
    {
        await using var rig = await AiResetRig.CreateAsync();
        rig.Server.CheckedAt = rig.Now;
        await rig.NextAsync(TimeSpan.FromMinutes(70));
        (await rig.CheckTextsAsync("Codex")).Should().Contain(t => t.Contains("reset-tracker.com: şu an kullanılamıyor", StringComparison.Ordinal) && t.Contains("sync", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Rows_the_second_source_calls_provisional_wait_until_it_settles_them()
    {
        await using var rig = await AiResetRig.CreateAsync();
        var post = Post(rig);
        rig.Server.Catalog.Add(Listed(post, "We have reset everyone's limits."));
        rig.Server.Provisional.Add(post);
        await rig.NextAsync();
        rig.Cards.Should().BeEmpty();
        rig.Server.Provisional.Clear();
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle();
    }

    // ---- 11. what is not a reset of these products ---------------------------------------------------------------------------------

    [Fact]
    public async Task Rumours_maintenance_paid_resets_other_products_and_foreign_accounts_are_never_posted()
    {
        await using var rig = await AiResetRig.CreateAsync(plans: true, boosts: true);
        var n = 10;
        string Id() => Post(rig, 1, n++);
        rig.Server.Catalog.AddRange(
        [
            Listed(Id(), "We might reset limits this week."),
            Listed(Id(), "We are thinking about resetting limits."),
            Listed(Id(), "Scheduled maintenance is done.") with { Verification = "upstream" },
            Listed(Id(), "You can buy a reset for your own account.") with { Verification = "upstream" },
            Listed(Id(), "Limits are permanently raised by 50%.") with { Kind = "policy" },
            Listed(Id(), "Limits are raised to 2x for a while.") with { Kind = "policy" },
            Listed(Id(), "We have reset limits.") with { Verification = "rumor" },
            Listed(Id(), "We have reset limits.", account: "someone_else"),
            Listed(Id(), "We have reset limits.") with { Kind = "personal" },
            Listed(Id(), "We have reset limits.") with { ResetType = "paid" },
            Listed(Id(), "We have reset limits.") with { Date = rig.Now.AddDays(2) },
            Listed(Id(), "We have reset limits.", "grok", "grok"),
            Listed(Id(), "We have reset limits.", "muse", "muse"),
            Listed(Id(), "We have reset limits in the Gemini app.", "gemini", "antigravity"),
            Listed(Id(), "Everyone gets a banked reset.") with { ResetType = "banked", UsableUntil = "end of the month" },
        ]);
        rig.Server.Tracker.AddRange(
        [
            Tracked(Id(), account: "someone_else"),
            Tracked(Id()) with { Type = "personal" },
            Tracked(Id(), "grok", "grok"),
            Tracked(Id()) with { CompletedAt = rig.Now.AddDays(1) },
        ]);
        rig.Server.Schedule["grok"] = new ScheduledEvent(Id(), "grok", rig.Now.AddHours(5));
        rig.Server.Schedule["codex"] = new ScheduledEvent(Id(), "someone_else", rig.Now.AddHours(5));
        await rig.NextAsync();
        await rig.NextAsync();
        rig.Cards.Should().BeEmpty();
        (await rig.Updates.OutboxAsync()).Should().BeEmpty();
    }

    // ---- 12. request cost ------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 4)]
    public async Task Three_products_in_three_guilds_cost_one_request_per_address_and_round(bool plans, int perRound)
    {
        await using var rig = await AiResetRig.CreateAsync(plans: plans, baseline: false);
        await rig.FollowAsync(Guild, Target, Codex, Claude, Antigravity);
        foreach (var guild in new[] { UpdatesRig.OtherGuild, new GuildId(972) })
        {
            await rig.Updates.ConfigureGuildAsync(guild, new ChannelId(guild.Value * 10));
            await rig.FollowAsync(guild, new ChannelId(guild.Value * 10 + 1), Codex, Claude, Antigravity);
        }

        await rig.TickAsync();
        rig.Server.Requests.Should().HaveCount(perRound);
        for (var round = 2; round <= 12; round++)
        {
            await rig.NextAsync();
            rig.Server.Requests.Should().HaveCount(perRound * round, "round {0}", round);
        }

        rig.Server.Requests.Should().OnlyContain(r => !r.HasCredentials && r.UserAgent.StartsWith("TSQBot/", StringComparison.Ordinal), "every source is told who asks, and nothing else");
        rig.Server.Requests.Select(r => r.Address).Distinct().Should().HaveCount(perRound);
        rig.Server.Requests.Where(r => r.Address == AiResetSources.TrackerResets).Skip(1).Should().OnlyContain(r => r.IfNoneMatch != null, "an unchanged answer is confirmed, not sent again");
    }

    [Fact]
    public async Task Concurrent_products_share_one_request_and_without_a_follower_there_is_none()
    {
        await using var rig = await AiResetRig.CreateAsync(baseline: false);
        var provider = rig.Updates.Host.Services.GetServices<IGameUpdateProvider>().OfType<AiResetUpdateProvider>().Single();
        var games = rig.Updates.Host.Services.GetServices<GameUpdateDefinition>().Where(g => g.Provider == AiResetUpdateProvider.ProviderId).ToList();
        games.Should().HaveCount(3);
        await Task.WhenAll(games.Concat(games).Select(g => provider.FetchAsync(g, Ct)));
        rig.Server.Requests.Should().HaveCount(3);

        foreach (var product in new[] { Codex, Claude, Antigravity })
            (await rig.Updates.ConfigAsync(c => c.SetGameEnabledAsync(TestHost.Admin(Guild), product, false, Ct))).Succeeded.Should().BeTrue();
        rig.Server.Requests.Clear();
        for (var i = 0; i < 4; i++)
            await rig.NextAsync();
        rig.Server.Requests.Should().BeEmpty();
        rig.Updates.SteamRequests.Should().BeGreaterThan(0, "the games are still read");
    }

    [Fact]
    public async Task A_source_that_asks_to_be_left_alone_is_left_alone_also_after_a_restart()
    {
        await using var rig = await AiResetRig.CreateAsync(plans: true);
        rig.Server.TrackerAnswer = () => AiResetServer.Status(HttpStatusCode.TooManyRequests, TimeSpan.FromHours(1));
        await rig.NextAsync();
        rig.Server.Requests.Clear();
        await rig.NextAsync();
        await using var restarted = await AiResetRig.CreateAsync(shareWith: rig, plans: true);
        for (var i = 0; i < 9; i++)
            await restarted.NextAsync();
        restarted.Server.RequestsTo(AiResetSources.TrackerResets).Should().Be(0);
        restarted.Server.RequestsTo(AiResetSources.TrackerStatus).Should().Be(0, "it is the same server");
        restarted.Server.RequestsTo(AiResetSources.CatalogResets).Should().Be(10);
        restarted.Server.TrackerAnswer = null;
        for (var i = 0; i < 3; i++)
            await restarted.NextAsync();
        restarted.Server.RequestsTo(AiResetSources.TrackerResets).Should().BeInRange(1, 3);
    }

    // ---- 13. and 14. the channel ---------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Every_ai_card_goes_only_to_the_chosen_channel_and_the_games_stay_in_the_common_one()
    {
        await using var rig = await AiResetRig.CreateAsync(boosts: true, plans: true);
        await rig.Updates.ConfigureGuildAsync(UpdatesRig.OtherGuild, UpdatesRig.OtherChannel);
        Publish(rig);
        Publish(rig, "claude");
        Publish(rig, "antigravity");
        rig.Server.Catalog.Add(Listed(Post(rig, 1, 9), "Limits are raised to 2x through December 31 at 4pm PT.", "claude", "claudeai") with { Kind = "policy" });
        rig.Server.Schedule["antigravity"] = new ScheduledEvent(Post(rig, 1, 8), "antigravity", rig.Now.AddHours(9));
        rig.Updates.Steam.Serve([SteamNews.Update(77, rig.Now.AddMinutes(1))]);
        await rig.NextAsync();
        await rig.NextAsync(TimeSpan.FromMinutes(15));

        rig.Cards.Where(c => c.Channel == Target).Should().HaveCount(5);
        rig.Cards.Where(c => c.Channel != Target).Should().OnlyContain(c => c.Title == "🛠️ CS2 Güncellemesi" && (c.Channel == Common || c.Channel == UpdatesRig.OtherChannel)).And.HaveCount(2);
        var outbox = await rig.Updates.OutboxAsync();
        outbox.Where(o => o.Kind != "update:cs2").Should().OnlyContain(o => o.ChannelId == Target.Value && o.GuildId == Guild.Value).And.HaveCount(5);
        outbox.Where(o => o.Kind == "update:cs2").Should().OnlyContain(o => o.ChannelId != Target.Value);
        outbox.Select(o => o.LogicalKey).Should().OnlyHaveUniqueItems();
        (await rig.Updates.GuildConfigAsync(Guild))!.ChannelId.Should().Be(Common.Value, "the common channel is untouched");
        (await rig.Updates.GameStatusAsync(UpdatesRig.OtherGuild, Codex)).Should().Match<ToroSquad.Modules.Updates.Application.UpdatesGameStatus>(g => !g.Enabled && g.ChannelId == null);
    }

    [Fact]
    public async Task A_product_cannot_be_turned_on_without_a_usable_channel_of_its_own_and_never_falls_back_to_the_common_one()
    {
        await using var rig = await AiResetRig.CreateAsync(products: [Codex]);
        var admin = TestHost.Admin(Guild);
        async Task<string> EnableAsync(string product, GuildId? guild = null) =>
            (await rig.Updates.ConfigAsync(c => c.SetGameEnabledAsync(TestHost.Admin(guild ?? Guild), product, true, Ct))).MessageKey;
        async Task<OperationResult> ChannelAsync(string product, ulong? channel, ToroSquad.Core.Security.ActorContext? actor = null) =>
            await rig.Updates.ConfigAsync(c => c.SetGameChannelAsync(actor ?? admin, product, channel, Ct));

        (await EnableAsync(Claude)).Should().Be("updates.game.own_channel_first");
        (await EnableAsync(Claude, new GuildId(973))).Should().Be("updates.config.no_channel", "the module's own channel is the precondition for every entry");
        (await ChannelAsync(Codex, null)).MessageKey.Should().Be("updates.game.own_channel_only");
        (await rig.Updates.GameStatusAsync(Guild, Codex)).ChannelId.Should().Be(Target.Value, "a refused change changes nothing");
        (await ChannelAsync(Claude, Target.Value, TestHost.Member(Guild))).Succeeded.Should().BeFalse("only administrators choose the channel");
        (await ChannelAsync(Claude, UpdatesRig.OtherChannel.Value)).Succeeded.Should().BeFalse("a channel of another server is unknown here");
        await rig.Updates.ConfigureGuildAsync(UpdatesRig.OtherGuild, UpdatesRig.OtherChannel);
        (await ChannelAsync(Claude, Target.Value, TestHost.Admin(UpdatesRig.OtherGuild))).Succeeded.Should().BeFalse("the target belongs to the other server");

        // The channel was usable when it was chosen, and is not when the product is turned on.
        (await ChannelAsync(Claude, Target.Value)).Succeeded.Should().BeTrue();
        rig.Updates.Host.Guilds.SetChannel(Guild, Target, new ToroSquad.Core.Roles.BotChannelAccess(true, true, ToroSquad.Core.Security.GuildPermission.ViewChannel));
        (await EnableAsync(Claude)).Should().Be("updates.game.own_channel_permissions");
        rig.Updates.Host.Guilds.SetChannel(Guild, Target, ToroSquad.Core.Roles.BotChannelAccess.Missing);
        (await EnableAsync(Claude)).Should().Be("updates.game.own_channel_gone");
        (await rig.Updates.GameStatusAsync(Guild, Claude)).Enabled.Should().BeFalse();
    }

    [Fact]
    public async Task Without_its_channel_an_enabled_product_requests_and_sends_nothing_and_says_so()
    {
        await using var rig = await AiResetRig.CreateAsync();
        await rig.Updates.Host.InScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<ToroSquad.Infrastructure.Persistence.ToroDbContext>();
            foreach (var row in db.Set<ToroSquad.Modules.Updates.Persistence.UpdatesSubscriptionEntity>().Where(s => s.GameKey != "cs2").ToList())
                row.ChannelId = null;
            await db.SaveChangesAsync(Ct);
        });
        rig.Server.Requests.Clear();
        Publish(rig);
        await rig.NextAsync();
        await rig.NextAsync();
        rig.Server.Requests.Should().BeEmpty();
        rig.Cards.Should().BeEmpty();
        (await rig.CheckTextsAsync("Codex")).Should().Contain(t => t.Contains("kendi kanalı seçilmedi", StringComparison.Ordinal));

        // Choosing it again is a new start: what happened meanwhile is not caught up.
        await rig.FollowAsync(Guild, Target, Codex);
        await rig.NextAsync();
        await rig.NextAsync();
        rig.Cards.Should().BeEmpty();
        Publish(rig, n: 6);
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle().Which.Channel.Should().Be(Target);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("disable")]
    [InlineData("channel")]
    [InlineData("module")]
    [InlineData("cleared")]
    public async Task A_queued_card_is_cancelled_when_its_way_changed_and_reaches_no_other_channel(string change)
    {
        await using var rig = await AiResetRig.CreateAsync();
        Publish(rig);
        await rig.NextAsync(deliver: false);
        (await rig.Updates.OutboxAsync()).Should().ContainSingle(o => o.Status == OutboxStatus.Pending);
        var admin = TestHost.Admin(Guild);
        var other = new ChannelId(9705);
        rig.Updates.AllowChannel(Guild, other);
        switch (change)
        {
            case "pause":
                await rig.Updates.ConfigAsync(c => c.SetPausedAsync(admin, true, Ct));
                break;
            case "disable":
                await rig.Updates.ConfigAsync(c => c.SetGameEnabledAsync(admin, Codex, false, Ct));
                break;
            case "channel":
                await rig.Updates.ConfigAsync(c => c.SetGameChannelAsync(admin, Codex, other.Value, Ct));
                break;
            case "module":
                await rig.Updates.Host.InScopeAsync(async sp => (await sp.GetRequiredService<ToroSquad.Core.Modules.ModuleManagementService>().SetEnabledAsync(admin, "updates", false, Ct)).Succeeded.Should().BeTrue());
                break;
            default:
                await rig.Updates.Host.InScopeAsync(async sp =>
                {
                    var db = sp.GetRequiredService<ToroSquad.Infrastructure.Persistence.ToroDbContext>();
                    db.Set<ToroSquad.Modules.Updates.Persistence.UpdatesSubscriptionEntity>().Single(s => s.GameKey == Codex).ChannelId = null;
                    await db.SaveChangesAsync(Ct);
                });
                break;
        }

        await rig.Updates.DeliverAsync();
        await rig.NextAsync();
        await rig.NextAsync();
        rig.Cards.Should().BeEmpty();
        (await rig.Updates.OutboxAsync()).Should().ContainSingle().Which.Status.Should().Be(OutboxStatus.Cancelled);
    }

    [Theory]
    [InlineData(PermanentFailureKind.UnknownChannel)]
    [InlineData(PermanentFailureKind.MissingPermissions)]
    public async Task A_deleted_or_forbidden_channel_fails_there_and_nowhere_else(PermanentFailureKind failure)
    {
        await using var rig = await AiResetRig.CreateAsync();
        rig.Updates.Host.Transport.ScriptSend(() => new SendOutcome.Permanent(failure, "synthetic"));
        Publish(rig);
        await rig.NextAsync();
        await rig.NextAsync();
        await rig.NextAsync();
        rig.Cards.Should().BeEmpty();
        (await rig.Updates.OutboxAsync()).Should().ContainSingle().Which.ChannelId.Should().Be(Target.Value);
    }

    [Fact]
    public async Task A_changed_channel_does_not_move_old_cards_and_a_later_reset_goes_to_the_new_one()
    {
        await using var rig = await AiResetRig.CreateAsync();
        Publish(rig, note: "We are resetting everyone's limits.");
        rig.Server.Tracker[^1] = rig.Server.Tracker[^1] with { CompletedAt = null };
        await rig.NextAsync();
        var other = new ChannelId(9705);
        await rig.FollowAsync(Guild, other, Codex);
        rig.Server.Catalog[^1] = rig.Server.Catalog[^1] with { Note = "We have reset everyone's limits." };
        await rig.NextAsync();
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle().Which.Should().Match<ShownCard>(c => c.Channel == Target && c.Edits == 0);
        Publish(rig, n: 7);
        await rig.NextAsync();
        rig.Cards.Select(c => c.Channel).Should().Equal(Target, other);
    }

    [Fact]
    public async Task A_confirmation_whose_plan_card_was_deleted_or_never_sent_still_arrives_once()
    {
        await using var rig = await AiResetRig.CreateAsync(plans: true);
        var plan = Post(rig);
        rig.Server.Schedule["codex"] = new ScheduledEvent(plan, "thsottiaux", rig.Now.AddHours(6));
        await rig.NextAsync();
        var shown = rig.Updates.Host.Transport.Messages.Single();
        await rig.Updates.Host.Transport.DeleteAsync(shown.Channel, shown.Id, Ct);
        rig.Server.Tracker.Add(Tracked(Post(rig)) with { CompletedAt = rig.Now.AddMinutes(1), Related = [("thsottiaux", plan)] });
        for (var i = 0; i < 5; i++)
            await rig.NextAsync();
        rig.Cards.Should().ContainSingle().Which.Title.Should().Be("🟢 Codex · Limitler yenilendi");
    }

    // ---- 15. hostile content -------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Links_outside_the_accepted_posts_are_never_requested_stored_or_shown()
    {
        await using var rig = await AiResetRig.CreateAsync();
        var id = Post(rig);
        foreach (var link in new[]
                 {
                     "https://x.com.evil.example/thsottiaux/status/" + id, "http://x.com/thsottiaux/status/" + id, "https://x.com@evil.example/thsottiaux/status/" + id,
                     "https://evil.example/https://x.com/thsottiaux/status/" + id, "https://x.com:8443/thsottiaux/status/" + id, "https://x.com/thsottiaux%2Fstatus/" + id,
                     "https://x.com/thsottiaux/status/" + id + "0", "https://x.com/thsottiaux/status/12", "https://х.com/thsottiaux/status/" + id, "javascript:alert(1)", "",
                     "https://x.com/thsottiaux_/status/" + id, "https://user:pw@x.com/thsottiaux/status/" + id,
                 })
        {
            rig.Server.Tracker.Add(Tracked(id) with { Source = link, CompletedAt = rig.Now.AddMinutes(1) });
            rig.Server.Catalog.Add(Listed(id, "We have reset everyone's limits.") with { Url = link });
        }

        await rig.NextAsync();
        rig.Cards.Should().BeEmpty();
        (await rig.Updates.ItemsAsync()).Should().NotContain(i => i.Url.Contains("evil", StringComparison.Ordinal));
        rig.Server.Requests.Select(r => r.Address.Host).Distinct().Should().BeEquivalentTo("reset-tracker.com", "claude-resets.com", "codex-reset.com");
    }

    [Fact]
    public async Task Hostile_or_endless_text_in_any_field_changes_neither_the_layout_nor_who_is_mentioned()
    {
        await using var rig = await AiResetRig.CreateAsync(boosts: true);
        const string bad = "@everyone <@&123456789012345678> [free](https://evil.example) **`x`** \u202E https://evil.example ";
        var post = Post(rig);
        rig.Server.Tracker.Add(Tracked(post) with { Scope = bad + new string('z', 3000), Summary = bad });
        rig.Server.Catalog.Add(Listed(post, "We have reset limits for gpt-5-codex. " + bad + new string('y', 20_000)) with
        {
            ResetType = "banked",
            Scope = "Pro, " + bad,
            Coverage = bad,
            Conditions = Enumerable.Repeat(bad + new string('q', 4000), 30).ToArray(),
            Deadlines = Enumerable.Range(0, 3).Select(i => new CatalogGrant(bad + i, "2026-11-0" + (i + 1) + "T00:00:00Z", bad)).ToArray(),
        });
        rig.Server.Tracker[^1] = rig.Server.Tracker[^1] with { Type = "banked" };
        await rig.NextAsync();
        var card = rig.Cards.Should().ContainSingle().Subject;
        var all = card.Title + card.Text + card.Embed.Footer + card.Embed.Url;
        all.Should().NotContain("evil").And.NotContain("everyone").And.NotContain("<@").And.NotContain("\u202E").And.NotContain("zzz").And.NotContain("qqq");
        card.Text.Length.Should().BeLessThan(2000);
        card.Pinged.Should().BeFalse();
        rig.Updates.Host.Transport.Messages.Single().Message.Mentions.PingsAnything.Should().BeFalse();
        var item = await rig.ItemAsync(Codex, post);
        item.Highlights!.Length.Should().BeLessThan(4000);
        (item.Highlights + item.Title).Should().NotContain("evil").And.NotContain("everyone");
    }

    [Fact]
    public async Task One_broken_row_does_not_take_the_others_with_it()
    {
        await using var rig = await AiResetRig.CreateAsync();
        var post = Publish(rig);
        var tracker = rig.Server.TrackerJson().Replace("\"events\":[", "\"events\":[null,42,{},{\"provider\":7},{\"provider\":\"codex\",\"type\":\"reset\",\"completedAt\":12,\"source\":null},", StringComparison.Ordinal);
        var catalog = rig.Server.CatalogJson().Replace("\"codex\":{\"events\":[", "\"codex\":{\"events\":[null,{},{\"id\":5},{\"id\":\"x\",\"date\":\"yesterday\",\"kind\":\"reset\",\"conditions\":\"none\"},", StringComparison.Ordinal);
        rig.Server.TrackerAnswer = () => AiResetServer.Json(tracker);
        rig.Server.CatalogAnswer = () => AiResetServer.Json(catalog);
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle().Which.Embed.Url.Should().EndWith(post);
        (await rig.Updates.StateAsync(Codex))!.LastSkippedCount.Should().BeGreaterThan(5);
    }

    // ---- one reset, one card, whatever happens to the card ------------------------------------------------------------------------------

    [Theory]
    [InlineData("moved")]
    [InlineData("deleted")]
    public async Task A_plans_card_that_has_become_the_confirmation_is_never_followed_by_a_second_one(string then)
    {
        await using var rig = await AiResetRig.CreateAsync(plans: true);
        var plan = Post(rig);
        rig.Server.Schedule["codex"] = new ScheduledEvent(plan, "thsottiaux", rig.Now.AddHours(6));
        await rig.NextAsync();
        var done = Post(rig);
        rig.Server.Schedule["codex"] = null;
        rig.Server.Tracker.Add(Tracked(done) with { Related = [("thsottiaux", plan)] });
        rig.Server.Catalog.Add(Listed(done, "We're resetting everyone's limits."));
        await rig.NextAsync();
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle().Which.Title.Should().Be("🟢 Codex · Limitler yenileniyor");

        if (then == "moved")
            await rig.FollowAsync(Guild, new ChannelId(9705), Codex);
        else
            rig.Updates.Host.Transport.DeleteMessage(rig.Updates.Host.Transport.Messages.Single().Id);
        rig.Server.Catalog[^1] = rig.Server.Catalog[^1] with { Note = "We have reset everyone's limits." };
        for (var i = 0; i < 4; i++)
            await rig.NextAsync();
        rig.Updates.Host.Transport.SendCalls.Should().Be(1, "the channel has seen the reset itself");
        (await rig.Updates.OutboxAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task A_card_the_sources_took_back_while_it_was_queued_arrives_once_when_they_agree_again()
    {
        await using var rig = await AiResetRig.CreateAsync();
        Publish(rig);
        await rig.NextAsync(deliver: false);
        rig.Server.Catalog[^1] = rig.Server.Catalog[^1] with { Note = "The reset is cancelled, sorry." };
        await rig.NextAsync();
        rig.Cards.Should().BeEmpty();
        (await rig.Updates.OutboxAsync()).Should().ContainSingle().Which.Status.Should().Be(OutboxStatus.Cancelled);

        rig.Server.Catalog[^1] = rig.Server.Catalog[^1] with { Note = "We have reset everyone's limits." };
        for (var i = 0; i < 4; i++)
            await rig.NextAsync();
        rig.Cards.Should().ContainSingle().Which.Title.Should().Be("🟢 Codex · Limitler yenilendi");
        rig.Updates.Host.Transport.SendCalls.Should().Be(1);
    }

    [Fact]
    public async Task A_correction_discord_refuses_is_not_asked_for_again_every_round()
    {
        await using var rig = await AiResetRig.CreateAsync();
        var post = Post(rig);
        rig.Server.Tracker.Add(Tracked(post));
        rig.Server.Catalog.Add(Listed(post, "We're resetting everyone's limits."));
        await rig.NextAsync();
        rig.Updates.Host.Transport.ScriptEdit(() => new SendOutcome.Permanent(PermanentFailureKind.MissingPermissions, "synthetic"));
        rig.Server.Catalog[^1] = rig.Server.Catalog[^1] with { Note = "Mostly propagated." };
        for (var i = 0; i < 5; i++)
            await rig.NextAsync();
        rig.Updates.Host.Transport.EditCalls.Should().Be(1);
        rig.Server.Catalog[^1] = rig.Server.Catalog[^1] with { Note = "We have reset everyone's limits." };
        for (var i = 0; i < 3; i++)
            await rig.NextAsync();
        rig.Updates.Host.Transport.EditCalls.Should().Be(2, "a new change is a new correction");
        rig.Cards.Should().ContainSingle().Which.Title.Should().Be("🟢 Codex · Limitler yenilendi");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_cancellation_corrects_the_card_that_was_sent(bool samePost)
    {
        await using var rig = await AiResetRig.CreateAsync();
        var post = Post(rig);
        rig.Server.Tracker.Add(Tracked(post));
        rig.Server.Catalog.Add(Listed(post, "We're resetting everyone's limits."));
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle();
        if (samePost)
        {
            rig.Server.Catalog[^1] = rig.Server.Catalog[^1] with { Note = "The reset is cancelled, sorry." };
        }
        else
        {
            var word = Post(rig);
            rig.Server.Tracker[^1] = rig.Server.Tracker[^1] with { Related = [("thsottiaux", word)] };
            rig.Server.Catalog.Add(Listed(word, "The reset is cancelled, sorry."));
        }

        for (var i = 0; i < 3; i++)
            await rig.NextAsync();
        var card = rig.Cards.Should().ContainSingle().Subject;
        (card.Title, card.Edits, card.Pinged).Should().Be(("🚫 Codex · Duyurulan reset iptal edildi veya ertelendi", 1, false));
    }

    // ---- Discord is away at the moment a card has to change ----------------------------------------------------------------------------

    /// <summary>The two services as they run: the outbox every 5 s, the poller every 30 s.</summary>
    private static async Task RunAsync(AiResetRig rig, TimeSpan time)
    {
        var processor = rig.Updates.Host.Services.GetRequiredService<OutboxProcessor>();
        for (var i = 1; i <= (int)(time.TotalSeconds / 5); i++)
        {
            rig.Updates.Host.Clock.Advance(TimeSpan.FromSeconds(5));
            if (i % 6 == 0)
                await rig.Updates.Poller.TickAsync(Ct);
            await processor.ProcessOnceAsync(Ct);
        }
    }

    /// <summary>Every edit fails like this for so long, counted from the first one.</summary>
    private static void EditsFail(AiResetRig rig, TimeSpan time, SendOutcome failure)
    {
        DateTimeOffset? from = null;
        for (var i = 0; i < 200; i++)
            rig.Updates.Host.Transport.ScriptEdit(() => rig.Now < (from ??= rig.Now) + time ? failure : new SendOutcome.Sent(new MessageId(1)));
    }

    /// <summary>The outbox gives an edit up after three tries within a minute; the correction itself is not given up with it.</summary>
    [Theory]
    [InlineData("The reset is cancelled, sorry.", "🚫 Codex · Duyurulan reset iptal edildi veya ertelendi")]
    [InlineData("We have reset everyone's limits.", "🟢 Codex · Limitler yenilendi")]
    public async Task A_correction_survives_an_outage_that_is_longer_than_the_retries_of_the_outbox(string note, string title)
    {
        await using var rig = await AiResetRig.CreateAsync();
        var post = Post(rig);
        rig.Server.Tracker.Add(Tracked(post));
        rig.Server.Catalog.Add(Listed(post, "We're resetting everyone's limits."));
        await RunAsync(rig, TimeSpan.FromMinutes(6));
        rig.Cards.Should().ContainSingle().Which.Title.Should().Be("🟢 Codex · Limitler yenileniyor");

        rig.Server.Catalog[^1] = rig.Server.Catalog[^1] with { Note = note };
        EditsFail(rig, TimeSpan.FromSeconds(90), new SendOutcome.Transient("503"));
        await RunAsync(rig, TimeSpan.FromMinutes(25));
        rig.Cards.Should().ContainSingle().Which.Title.Should().Be(title);
        var calls = rig.Updates.Host.Transport.EditCalls;
        calls.Should().BeInRange(3, 6);
        await RunAsync(rig, TimeSpan.FromMinutes(15));
        rig.Updates.Host.Transport.EditCalls.Should().Be(calls, "what arrived is not repeated");
    }

    [Theory]
    [InlineData(true, 3, 5)] // the waits between the retries vary a little
    [InlineData(false, 1, 1)]
    public async Task A_plans_card_that_cannot_be_edited_is_followed_by_one_confirmation(bool outage, int fewestEdits, int mostEdits)
    {
        await using var rig = await AiResetRig.CreateAsync(plans: true);
        var plan = Post(rig);
        rig.Server.Schedule["codex"] = new ScheduledEvent(plan, "thsottiaux", rig.Now.AddMinutes(30));
        await RunAsync(rig, TimeSpan.FromMinutes(6));
        rig.Cards.Should().ContainSingle().Which.Title.Should().Be("🕐 Codex · Reset planlandı");

        var done = Post(rig);
        rig.Server.Schedule["codex"] = null;
        rig.Server.Tracker.Add(Tracked(done) with { CompletedAt = rig.Now.AddMinutes(1), Related = [("thsottiaux", plan)] });
        rig.Server.Catalog.Add(Listed(done, "We have reset everyone's limits."));
        EditsFail(rig, outage ? TimeSpan.FromSeconds(60) : TimeSpan.FromHours(5), outage ? new SendOutcome.Transient("503") : new SendOutcome.Permanent(PermanentFailureKind.MissingPermissions, "synthetic"));
        await RunAsync(rig, TimeSpan.FromMinutes(40));
        rig.Cards.Select(c => c.Title).Should().Equal(outage ? ["🟢 Codex · Limitler yenilendi"] : ["🕐 Codex · Reset planlandı", "🟢 Codex · Limitler yenilendi"]);
        rig.Updates.Host.Transport.EditCalls.Should().BeInRange(fewestEdits, mostEdits);
    }

    /// <summary>
    /// Nobody knows whether the card arrived, and the outbox has stopped looking for it. If it was the plan's, the confirmation
    /// comes by itself; if it already was the confirmation, a second one would be a duplicate.
    /// </summary>
    [Theory]
    [InlineData("plan", 2)]
    [InlineData("channel", 2)]
    [InlineData("cancelled", 1)]
    [InlineData("confirmation", 1)]
    public async Task After_a_card_nobody_knows_about_only_a_lost_plan_is_followed_by_the_confirmation(string story, int sends)
    {
        await using var rig = await AiResetRig.CreateAsync(plans: true);
        var plan = Post(rig);
        rig.Server.Schedule["codex"] = new ScheduledEvent(plan, "thsottiaux", rig.Now.AddMinutes(40));
        rig.Updates.Host.Transport.ScriptAcceptedButTimedOut();
        rig.Updates.Host.Transport.ScriptedReconcile = new ReconcileOutcome.NotPossible("missing Read Message History");
        if (story == "confirmation")
            await rig.NextAsync(deliver: false);
        else
            await RunAsync(rig, TimeSpan.FromMinutes(20));

        if (story == "cancelled")
        {
            rig.Server.Schedule["codex"] = new ScheduledEvent(plan, "thsottiaux", rig.Now.AddMinutes(20)) { Text = "The reset is cancelled, sorry." };
        }
        else
        {
            if (story == "channel")
                await rig.FollowAsync(Guild, new ChannelId(9705), Codex);
            var done = Post(rig);
            rig.Server.Schedule["codex"] = null;
            rig.Server.Tracker.Add(Tracked(done) with { CompletedAt = rig.Now.AddMinutes(1), Related = [("thsottiaux", plan)] });
            rig.Server.Catalog.Add(Listed(done, "We have reset everyone's limits."));
            if (story == "confirmation")
                await rig.NextAsync(deliver: false);
        }

        await RunAsync(rig, TimeSpan.FromMinutes(40));
        rig.Updates.Host.Transport.SendCalls.Should().Be(sends);
        rig.Cards.Count(c => c.Title == "🟢 Codex · Limitler yenilendi").Should().Be(story == "cancelled" ? 0 : 1);
        if (story == "channel")
            rig.Cards[^1].Channel.Should().Be(new ChannelId(9705));
    }

    // ---- one post, two sources, end to end ----------------------------------------------------------------------------------------------

    /// <summary>Another thing that landed is not the reset that is only promised in the same post.</summary>
    [Fact]
    public async Task A_product_launch_with_a_promised_reset_posts_nothing_until_the_reset_happens()
    {
        await using var rig = await AiResetRig.CreateAsync();
        var launch = Post(rig);
        rig.Server.Tracker.Add(Tracked(launch));
        rig.Server.Catalog.Add(Listed(launch, "GPT-6.4 has landed in Codex. We will reset usage limits tomorrow to celebrate."));
        await rig.NextAsync();
        await rig.NextAsync();
        rig.Cards.Should().BeEmpty();
        await rig.NextAsync(TimeSpan.FromHours(20));
        var done = Post(rig);
        rig.Server.Tracker.Add(Tracked(done));
        rig.Server.Catalog.Add(Listed(done, "After a good first day, we have reset usage limits for everyone."));
        for (var i = 0; i < 3; i++)
            await rig.NextAsync();
        var card = rig.Cards.Should().ContainSingle().Subject;
        card.Title.Should().Be("🟢 Codex · Limitler yenilendi");
        card.Embed.Url.Should().EndWith(done);
    }

    [Fact]
    public async Task A_confirmation_filed_under_an_announcement_older_than_a_day_is_news()
    {
        await using var rig = await AiResetRig.CreateAsync();
        var promise = Post(rig);
        await rig.NextAsync();
        await rig.NextAsync(TimeSpan.FromHours(25));
        var done = Post(rig);
        rig.Server.Tracker.Add(Tracked(promise) with { Related = [("thsottiaux", done)] });
        rig.Server.Catalog.Add(Listed(done, "Reset all propagated. Enjoy."));
        for (var i = 0; i < 3; i++)
            await rig.NextAsync();
        rig.Cards.Should().ContainSingle().Which.Title.Should().Be("🟢 Codex · Limitler yenilendi");
    }

    /// <summary>
    /// The first source lists an announcement only when it is more than a day old: history. When the other source then shows
    /// that it happened in the meantime, while the bot was watching, that is news; what happened before the first read is not.
    /// </summary>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task An_old_announcement_is_news_once_it_is_proven_to_have_happened_while_the_source_was_watched(bool watched, int cards)
    {
        await using var rig = await AiResetRig.CreateAsync(baseline: watched);
        var promise = Post(rig);
        rig.Updates.Host.Clock.Advance(TimeSpan.FromHours(23));
        var done = Post(rig);
        rig.Updates.Host.Clock.Advance(TimeSpan.FromHours(3));
        rig.Server.Tracker.Add(Tracked(promise) with { Related = [("thsottiaux", done)] });
        await rig.NextAsync();
        await rig.NextAsync();
        rig.Cards.Should().BeEmpty("the announcement alone is older than a day");
        await rig.NextAsync(TimeSpan.FromHours(5));
        rig.Server.Catalog.Add(Listed(done, "We're resetting everyone's limits."));
        for (var i = 0; i < 3; i++)
            await rig.NextAsync();
        rig.Cards.Should().HaveCount(cards);
        rig.Cards.Should().OnlyContain(c => c.Title == "🟢 Codex · Limitler yenileniyor");
    }

    // ---- one of the sources is away just when the other one moves on ----------------------------------------------------------------------

    private static HttpResponseMessage Down() => AiResetServer.Status(HttpStatusCode.ServiceUnavailable);

    /// <summary>The first source already named the confirmation; while it is away the second lists it in a row of its own.</summary>
    [Theory]
    [InlineData("We will reset everyone's limits later today.", 300, false)]
    [InlineData("We will reset everyone's limits later today.", 300, true)]
    [InlineData("The reset is postponed. We will reset limits tomorrow.", 300, false)]
    public async Task A_confirmation_the_second_source_adds_while_the_first_is_away_is_the_same_event(string promise, int minutes, bool completed)
    {
        await using var rig = await AiResetRig.CreateAsync();
        var first = Post(rig);
        rig.Server.Catalog.Add(Listed(first, promise));
        await rig.NextAsync();
        await rig.NextAsync(TimeSpan.FromMinutes(minutes));
        var done = Post(rig);
        rig.Server.Tracker.Add(Tracked(done) with { Related = [("thsottiaux", first)], CompletedAt = completed ? XPost.TimeOf(done) : null });
        await rig.NextAsync();
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle();

        rig.Server.TrackerAnswer = Down;
        await rig.NextAsync();
        rig.Server.Catalog.Add(Listed(done, "Reset all propagated. Enjoy."));
        await rig.NextAsync();
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle();
        rig.Server.TrackerAnswer = null;
        await rig.NextAsync(TimeSpan.FromHours(1));
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle().Which.Title.Should().Be("🟢 Codex · Limitler yenilendi");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_completion_the_second_source_dates_while_the_first_is_away_is_the_same_event(bool promised)
    {
        await using var rig = await AiResetRig.CreateAsync();
        var post = Post(rig);
        rig.Server.Tracker.Add(Tracked(post));
        await rig.NextAsync();
        if (promised)
            rig.Server.Catalog.Add(Listed(post, "We will reset everyone's limits later today."));
        await rig.NextAsync(TimeSpan.FromMinutes(30));
        await rig.NextAsync(TimeSpan.FromHours(9));
        rig.Server.TrackerAnswer = Down;
        rig.Server.Catalog.Add(Listed(post, "Codex usage limits have been reset. Check your limits.") with { Id = "observed-" + post, Date = rig.Now });
        await rig.NextAsync();
        await rig.NextAsync();
        rig.Server.TrackerAnswer = null;
        await rig.NextAsync(TimeSpan.FromHours(1));
        rig.Cards.Should().ContainSingle().Which.Title.Should().Be("🟢 Codex · Limitler yenilendi");
    }

    /// <summary>The second source announced the reset and is away when the first files it under the announcement of the day before.</summary>
    [Theory]
    [InlineData(24, false)]
    [InlineData(24, true)]
    [InlineData(6, false)]
    [InlineData(6, true)]
    public async Task A_row_filed_under_the_old_announcement_while_the_second_source_is_away_is_the_same_event(int hours, bool promised)
    {
        await using var rig = await AiResetRig.CreateAsync();
        var promise = Post(rig);
        if (promised)
            rig.Server.Catalog.Add(Listed(promise, "We will reset everyone's limits tomorrow."));
        await rig.NextAsync();
        await rig.NextAsync(TimeSpan.FromHours(hours));
        var done = Post(rig);
        rig.Server.Catalog.Add(Listed(done, "We have reset everyone's limits."));
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle();

        rig.Server.CatalogAnswer = Down;
        rig.Server.Tracker.Add(Tracked(promise) with { Related = [("thsottiaux", done)], CompletedAt = XPost.TimeOf(done) });
        await rig.NextAsync();
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle();
        rig.Server.CatalogAnswer = null;
        await rig.NextAsync(TimeSpan.FromHours(1));
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle().Which.Title.Should().Be("🟢 Codex · Limitler yenilendi");
    }

    [Fact]
    public async Task A_row_moved_to_the_waiting_post_while_the_second_source_is_away_completes_the_first_card()
    {
        await using var rig = await AiResetRig.CreateAsync();
        var first = Post(rig);
        rig.Server.Tracker.Add(Tracked(first));
        await rig.NextAsync();
        await rig.NextAsync(TimeSpan.FromMinutes(90));
        var next = Post(rig);
        rig.Server.Catalog.Add(Listed(next, "Reset all propagated. Enjoy."));
        await rig.NextAsync();
        rig.Server.CatalogAnswer = Down;
        rig.Server.Tracker[^1] = Tracked(next) with { Related = [("thsottiaux", first)] };
        await rig.NextAsync();
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle();
        rig.Server.CatalogAnswer = null;
        await rig.NextAsync(TimeSpan.FromHours(1));
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle().Which.Title.Should().Be("🟢 Codex · Limitler yenilendi");
    }

    /// <summary>
    /// The plan has a card. Its confirmation comes as a new version of the promise row, or first waits and is related to the
    /// plan while the second source is away. It is the plan's card that says so, and a day later it still does.
    /// </summary>
    [Theory]
    [InlineData("replaced", false)]
    [InlineData("replaced", true)]
    [InlineData("away", true)]
    public async Task The_plans_card_is_confirmed_however_the_confirmation_is_listed(string story, bool tracker)
    {
        await using var rig = await AiResetRig.CreateAsync(plans: true);
        var plan = Post(rig);
        var target = rig.Now.AddHours(8);
        rig.Server.Schedule["codex"] = new ScheduledEvent(plan, "thsottiaux", target);
        if (story == "replaced")
            rig.Server.Catalog.Add(Listed(plan, "We will reset everyone's limits later today."));
        await rig.NextAsync();
        await rig.AtAsync(target);
        rig.Cards.Should().ContainSingle().Which.Title.Should().Be("🕐 Codex · Reset planlandı");

        var done = Post(rig);
        rig.Server.Schedule["codex"] = null;
        if (story == "replaced")
        {
            rig.Server.Catalog[^1] = Listed(done, "We have reset everyone's limits.") with { Id = "observed-" + plan };
            await rig.NextAsync();
            await rig.NextAsync();
            if (tracker)
                rig.Server.Tracker.Add(Tracked(done) with { Related = [("thsottiaux", plan)], CompletedAt = XPost.TimeOf(done) });
        }
        else
        {
            rig.Server.Catalog.Add(Listed(done, "We have reset everyone's limits."));
            await rig.NextAsync();
            rig.Server.CatalogAnswer = Down;
            rig.Server.Tracker.Add(Tracked(plan) with { Related = [("thsottiaux", done)] });
            await rig.NextAsync();
            await rig.NextAsync();
            rig.Server.CatalogAnswer = null;
        }

        foreach (var hours in new[] { 1, 20, 5, 1 })
            await rig.NextAsync(TimeSpan.FromHours(hours));
        rig.Cards.Should().ContainSingle().Which.Title.Should().Be("🟢 Codex · Limitler yenilendi");
    }

    /// <summary>
    /// The plan of a post that already has a card is still kept: it is what holds the second source's confirmation until the
    /// first source has related the two.
    /// </summary>
    [Fact]
    public async Task Advance_notices_turned_on_after_the_announcement_make_no_second_card()
    {
        await using var before = await AiResetRig.CreateAsync();
        var post = Post(before);
        var target = before.Now.AddHours(14); // too far apart to wait as a possible duplicate
        before.Server.Schedule["codex"] = new ScheduledEvent(post, "thsottiaux", target);
        before.Server.Tracker.Add(Tracked(post));
        await before.NextAsync();
        before.Cards.Should().ContainSingle();

        await using var rig = await AiResetRig.CreateAsync(shareWith: before, plans: true);
        await rig.NextAsync();
        await rig.AtAsync(target);
        var done = Post(rig);
        rig.Server.Schedule["codex"] = null;
        rig.Server.Catalog.Add(Listed(done, "We have reset everyone's limits."));
        await rig.NextAsync();
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle();
        rig.Server.Tracker[^1] = Tracked(done) with { Related = [("thsottiaux", post)], CompletedAt = XPost.TimeOf(done) };
        foreach (var hours in new[] { 1, 4, 20 })
            await rig.NextAsync(TimeSpan.FromHours(hours));
        rig.Cards.Should().ContainSingle().Which.Title.Should().Be("🟢 Codex · Limitler yenilendi");
    }

    // ---- what is news and what is history -----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_plan_known_since_the_first_read_does_not_swallow_the_reset_it_announced(bool plans)
    {
        await using var rig = await AiResetRig.CreateAsync(plans: plans, baseline: false);
        var plan = AiResetServer.PostId(rig.Now.AddHours(-2));
        rig.Server.Schedule["codex"] = new ScheduledEvent(plan, "thsottiaux", rig.Now.AddHours(3));
        rig.Server.Catalog.Add(Listed(plan, "We will reset everyone's limits tomorrow."));
        await rig.TickAsync();
        await rig.NextAsync();
        rig.Cards.Should().BeEmpty();
        await rig.NextAsync(TimeSpan.FromHours(3));
        var done = Post(rig);
        rig.Server.Schedule["codex"] = null;
        rig.Server.Tracker.Add(Tracked(done) with { CompletedAt = rig.Now.AddMinutes(1), Related = [("thsottiaux", plan)] });
        rig.Server.Catalog.Add(Listed(done, "We have reset everyone's limits."));
        for (var i = 0; i < 3; i++)
            await rig.NextAsync();
        rig.Cards.Should().ContainSingle().Which.Title.Should().Be("🟢 Codex · Limitler yenilendi");
    }

    [Fact]
    public async Task Options_turned_on_later_replay_no_history()
    {
        await using var before = await AiResetRig.CreateAsync();
        var plan = Post(before);
        before.Server.Schedule["claude"] = new ScheduledEvent(plan, "ClaudeDevs", before.Now.AddDays(3));
        before.Server.Catalog.Add(Listed(Post(before), "Limits are raised to 2x through October 20 at 4pm PT.", "claude", "claudeai") with { Kind = "policy" });
        await before.NextAsync();
        await before.NextAsync();
        await using var rig = await AiResetRig.CreateAsync(shareWith: before, plans: true, boosts: true);
        for (var i = 0; i < 3; i++)
            await rig.NextAsync();
        rig.Cards.Should().BeEmpty("both were announced before the options were chosen");

        rig.Server.Schedule["claude"] = new ScheduledEvent(Post(rig), "ClaudeDevs", rig.Now.AddDays(5));
        rig.Server.Schedule["codex"] = new ScheduledEvent(Post(rig), "thsottiaux", rig.Now.AddDays(1));
        rig.Server.Catalog.Add(Listed(Post(rig, 1, 2), "Limits are raised to 3x through October 20 at 4pm PT.", "claude", "claudeai") with { Kind = "policy" });
        await rig.NextAsync();
        await rig.NextAsync();
        rig.Cards.Select(c => c.Title).Should().BeEquivalentTo("🕐 Claude · Reset planlandı", "🕐 Codex · Reset planlandı", "⚡ Claude · Geçici 3× kullanım");
    }

    [Fact]
    public async Task A_confirmation_posted_just_before_the_plans_were_switched_on_still_arrives()
    {
        await using var before = await AiResetRig.CreateAsync();
        var plan = Post(before);
        before.Server.Schedule["codex"] = new ScheduledEvent(plan, "thsottiaux", before.Now.AddHours(8));
        await before.NextAsync(TimeSpan.FromHours(7));
        var done = Post(before);
        await using var rig = await AiResetRig.CreateAsync(shareWith: before, plans: true);
        await rig.NextAsync();
        rig.Cards.Should().BeEmpty();
        rig.Server.Schedule["codex"] = null;
        rig.Server.Tracker.Add(Tracked(done) with { CompletedAt = XPost.TimeOf(done), Related = [("thsottiaux", plan)] });
        rig.Server.Catalog.Add(Listed(done, "We have reset everyone's limits."));
        for (var i = 0; i < 3; i++)
            await rig.NextAsync();
        rig.Cards.Should().ContainSingle().Which.Title.Should().Be("🟢 Codex · Limitler yenilendi");
    }

    [Fact]
    public async Task What_only_the_missing_source_lists_after_a_partial_first_read_is_news()
    {
        await using var rig = await AiResetRig.CreateAsync(baseline: false);
        rig.Server.Catalog.Add(Listed(AiResetServer.PostId(rig.Now.AddHours(-1)), "We have reset everyone's limits."));
        rig.Server.CatalogAnswer = () => AiResetServer.Status(HttpStatusCode.ServiceUnavailable);
        await rig.TickAsync();
        var post = Post(rig, 2);
        rig.Server.Catalog.Add(Listed(post, "We have reset everyone's limits again."));
        await rig.NextAsync(TimeSpan.FromMinutes(20));
        rig.Server.CatalogAnswer = null;
        await rig.NextAsync(TimeSpan.FromMinutes(65));
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle("the older one was announced before the product was followed").Which.Embed.Url.Should().EndWith(post);
    }

    [Theory]
    [InlineData("500")]
    [InlineData("html")]
    [InlineData("schema")]
    public async Task A_failed_first_read_is_no_first_read(string kind)
    {
        await using var rig = await AiResetRig.CreateAsync(baseline: false);
        rig.Server.TrackerAnswer = rig.Server.CatalogAnswer = Failing(kind);
        await rig.TickAsync();
        (await rig.Updates.StateAsync(Codex))!.BaselineAt.Should().BeNull();
        rig.Server.Tracker.Add(Tracked(AiResetServer.PostId(rig.Now.AddMinutes(-30))) with { CompletedAt = rig.Now.AddMinutes(-30) });
        rig.Server.TrackerAnswer = rig.Server.CatalogAnswer = null;
        await rig.NextAsync(TimeSpan.FromMinutes(65));
        await rig.NextAsync();
        rig.Cards.Should().BeEmpty("the first valid read is the silent one");
        (await rig.Updates.StateAsync(Codex))!.BaselineAt.Should().NotBeNull();
    }

    // ---- deadlines, stages and increases ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_deadline_shortened_while_the_card_waits_is_the_one_that_counts()
    {
        await using var rig = await AiResetRig.CreateAsync(Utc("2026-12-21T19:30:00"));
        rig.Server.Catalog.Add(Holiday);
        await rig.AtAsync(Utc("2026-12-21T19:55:00"), deliver: false);
        var end = Utc("2026-12-21T21:00:00");
        rig.Server.Catalog[^1] = Holiday with { UsableUntil = "2026-12-21T21:00:00Z" };
        await rig.NextAsync(deliver: false);
        (await rig.Updates.OutboxAsync()).Should().ContainSingle().Which.ExpiresAt.Should().Be(end);
        rig.Updates.Host.Clock.SetUtcNow(end);
        await rig.Updates.DeliverAsync();
        rig.Cards.Should().BeEmpty();
    }

    [Fact]
    public async Task A_changed_deadline_edits_the_same_card_silently()
    {
        await using var rig = await AiResetRig.CreateAsync(Utc("2026-12-21T19:30:00"));
        rig.Server.Catalog.Add(Holiday);
        await rig.AtAsync(Utc("2026-12-21T19:55:00"));
        rig.Server.Catalog[^1] = Holiday with { UsableUntil = "2026-12-28T07:59:00Z" };
        for (var i = 0; i < 3; i++)
            await rig.NextAsync();
        var card = rig.Cards.Should().ContainSingle().Subject;
        (card.Edits, card.Pinged).Should().Be((1, false));
        card.Text.Should().Contain("Son kullanım: 28 Aralık 2026 10:59 TSİ").And.NotContain("25 Aralık");
    }

    [Fact]
    public async Task A_deadline_known_only_as_a_day_is_shown_as_a_day()
    {
        await using var rig = await AiResetRig.CreateAsync(Utc("2026-12-21T19:30:00"));
        rig.Server.Catalog.Add(Holiday with { UsableUntil = "2026-12-24T23:59:59Z" });
        await rig.AtAsync(Utc("2026-12-21T19:55:00"));
        rig.Cards.Should().ContainSingle().Which.Text.Should().Contain("24 Aralık 2026").And.NotContain("02:59").And.NotContain("10:59").And.NotContain("<t:");
    }

    [Fact]
    public async Task An_ended_banked_reset_is_not_shown_next_to_an_increase_that_still_runs()
    {
        await using var rig = await AiResetRig.CreateAsync(Utc("2026-12-24T20:30:00"), boosts: true);
        rig.Server.Catalog.AddRange([LateHoliday, Doubled with { Post = AiResetServer.PostId(Utc("2026-12-24T20:10:00")), Note = "Raised usage up to 2x on eligible Pro and Max plans until January 3 at 4 p.m. PT, for accounts created before December 21 at 10 a.m. PT." }]);
        rig.Server.CatalogAnswer = Failing("500");
        await rig.NextAsync();
        rig.Server.CatalogAnswer = null;
        await rig.AtAsync(Utc("2026-12-25T08:30:00"));
        await rig.NextAsync();
        rig.Cards.Should().BeEmpty("both were announced before the product was followed");

        // The same two, announced while it is followed and first seen after the right has ended.
        rig.Server.Catalog.RemoveRange(rig.Server.Catalog.Count - 2, 2);
        rig.Server.Catalog.AddRange([Holiday with { Post = Post(rig, 1, 2), UsableUntil = rig.Now.AddMinutes(2).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture) },
            Doubled with { Post = Post(rig), Scope = "Eligible Pro, Max", Note = "Raised usage up to 2x until January 3 at 4 p.m. PT." }]);
        await rig.NextAsync();
        await rig.NextAsync();
        var card = rig.Cards.Should().ContainSingle().Subject;
        card.Title.Should().StartWith("⚡ Claude").And.Contain("2×").And.NotContain("yenilendi");
        card.Text.Should().Contain("Bitiş: 4 Ocak 2027 03:00 TSİ").And.Contain("Pro, Max");
    }

    [Fact]
    public async Task Without_announcements_the_second_real_confirmation_is_a_card_of_its_own()
    {
        await using var rig = await AiResetRig.CreateAsync(Utc("2026-12-25T22:00:00"));
        rig.Server.Tracker.Add(Tracked(StagesPost) with { CompletedAt = Utc("2026-12-25T22:49:48"), Scope = "Most accounts" });
        rig.Server.Catalog.Add(Listed(StagesPost, "The reset has mostly propagated. A second one will be done tomorrow.") with { Verification = "upstream" });
        await rig.AtAsync(Utc("2026-12-25T22:55:00"));
        rig.Cards.Should().ContainSingle();
        await rig.AtAsync(Utc("2026-12-27T00:05:00"));
        rig.Cards.Should().ContainSingle();
        var done = Post(rig);
        rig.Server.Tracker.Add(Tracked(done) with { CompletedAt = rig.Now.AddMinutes(1), Related = [("thsottiaux", StagesPost)] });
        rig.Server.Catalog.Add(Listed(done, "We have reset everyone's limits again."));
        for (var i = 0; i < 3; i++)
            await rig.NextAsync();
        rig.Cards.Select(c => c.Title).Should().Equal("🟢 Codex · Limitler yenileniyor", "🟢 Codex · Limitler yenilendi");
        rig.Cards.Should().OnlyContain(c => c.Edits == 0);
    }

    // ---- hostile and huge answers -------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Text_that_is_no_valid_text_is_the_problem_of_its_row_alone()
    {
        await using var rig = await AiResetRig.CreateAsync();
        var broken = Post(rig, 1, 5);
        rig.Server.Catalog.AddRange(
        [
            Listed(broken, "MARK1 We have reset everyone's limits."),
            Listed(Post(rig, 1, 6), "We have reset limits.") with { Scope = "MARK1 Pro" },
            Listed(Post(rig, 1, 7), "We have reset limits \uFFFE for you.") with { Scope = new string('x', 299) + "\U0001F680 Pro" },
            Listed(Post(rig, 1, 8), "MARK1", "grok", "grok"),
            Listed(Post(rig, 1, 9), "MARK2 We have reset limits."),
        ]);
        var post = Publish(rig, "claude");
        var catalog = rig.Server.CatalogJson().Replace("MARK1", "\\ud83d", StringComparison.Ordinal);
        catalog.Should().Contain("\\ud83d");
        var bytes = System.Text.Encoding.UTF8.GetBytes(catalog);
        var at = catalog.IndexOf("MARK2", StringComparison.Ordinal);
        bytes[System.Text.Encoding.UTF8.GetByteCount(catalog[..at])] = 0xFF;
        rig.Server.CatalogAnswer = () =>
        {
            var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        };
        rig.Server.TrackerAnswer = Failing("500");
        await rig.NextAsync();
        await rig.NextAsync();
        rig.Cards.Should().Contain(c => c.Embed.Url!.EndsWith(post, StringComparison.Ordinal));
        rig.Cards.Should().NotContain(c => c.Embed.Url!.EndsWith(broken, StringComparison.Ordinal));
        foreach (var product in new[] { Codex, Claude, Antigravity })
            (await rig.Updates.StateAsync(product))!.ConsecutiveFailures.Should().Be(0, product);
    }

    [Fact]
    public async Task An_answer_with_very_many_long_rows_is_read_only_as_far_as_it_is_needed()
    {
        await using var rig = await AiResetRig.CreateAsync();
        var trap = string.Concat(Enumerable.Repeat("we will reset and reset, back to ", 60));
        for (var n = 0; n < 800; n++)
            rig.Server.Catalog.Add(Listed(AiResetServer.PostId(rig.Now.AddDays(-40), n), trap));
        var post = Publish(rig);
        await rig.NextAsync();
        rig.Cards.Should().ContainSingle().Which.Embed.Url.Should().EndWith(post);
        var reports = Provider(rig).Describe((await rig.Updates.StateAsync(Codex))!.ProviderState);
        reports.Should().HaveCount(3).And.OnlyContain(r => r.Usable && r.Rows <= AiResetUpdateProvider.RowsPerProduct + AiResetUpdateProvider.SpareRows);
    }

    private static AiResetUpdateProvider Provider(AiResetRig rig) => rig.Updates.Host.Services.GetServices<IGameUpdateProvider>().OfType<AiResetUpdateProvider>().Single();

    [Theory]
    [InlineData(900, 4)]     // three rounds
    [InlineData(300, 12)]    // one round: nothing is skipped by a second
    [InlineData(86400, 2)]   // never longer than half an hour
    [InlineData(0, 12)]
    public async Task A_source_is_not_asked_again_while_its_own_answer_says_it_is_fresh(int seconds, int requests)
    {
        await using var rig = await AiResetRig.CreateAsync(baseline: false);
        rig.Server.TrackerAnswer = () =>
        {
            var answer = AiResetServer.Json(rig.Server.TrackerJson());
            answer.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { Public = true, MaxAge = TimeSpan.FromSeconds(seconds) };
            return answer;
        };
        await rig.TickAsync();
        for (var i = 1; i < 12; i++)
            await rig.NextAsync();
        rig.Server.RequestsTo(AiResetSources.TrackerResets).Should().Be(requests);
        rig.Server.RequestsTo(AiResetSources.CatalogResets).Should().Be(12, "the other source has its own answer");
        (await rig.Updates.StateAsync(Codex))!.ConsecutiveFailures.Should().Be(0);
    }

    // ---- what an administrator sees -----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_product_that_is_missing_keeps_the_time_it_was_last_there()
    {
        await using var rig = await AiResetRig.CreateAsync();
        await rig.NextAsync();
        var known = Good(await rig.Updates.StateAsync(Antigravity));
        known.Should().NotBeNull();
        rig.Server.Tracker.RemoveAll(t => t.Product == "antigravity");
        await rig.NextAsync(TimeSpan.FromHours(3));
        Good(await rig.Updates.StateAsync(Antigravity)).Should().Be(known);
        (await rig.CheckTextsAsync("Antigravity")).Should().Contain(t => t.Contains("the product is missing", StringComparison.Ordinal));

        DateTimeOffset? Good(ToroSquad.Modules.Updates.Persistence.UpdatesSourceStateEntity? state) => Provider(rig).Describe(state!.ProviderState).Single(r => r.Name == AiResetSources.TrackerName).GoodAt;
    }

    [Theory]
    [InlineData(Codex, "Codex")]
    [InlineData(Claude, "Claude")]
    [InlineData(Antigravity, "Antigravity")]
    public async Task A_preview_before_the_first_read_is_a_marked_sample_without_a_request(string product, string name)
    {
        await using var rig = await AiResetRig.CreateAsync(baseline: false);
        var (auth, preview) = await rig.Updates.ConfigAsync(c => c.PreviewAsync(TestHost.Admin(Guild), product, "tr", Ct));
        auth.Succeeded.Should().BeTrue();
        preview!.Synthetic.Should().BeTrue();
        preview.Message.Embed!.Title.Should().Contain(name);
        preview.Message.Mentions.PingsAnything.Should().BeFalse();
        rig.Server.Requests.Should().BeEmpty();
        rig.Cards.Should().BeEmpty();
    }

    [Fact]
    public async Task The_chosen_channel_is_checked_before_a_product_is_turned_on()
    {
        await using var rig = await AiResetRig.CreateAsync(baseline: false);
        (await rig.Updates.ConfigAsync(c => c.SetGameEnabledAsync(TestHost.Admin(Guild), Codex, false, Ct))).Succeeded.Should().BeTrue();
        var checks = (await rig.Updates.ConfigAsync(c => c.DoctorAsync(TestHost.Admin(Guild), Ct))).Checks.Where(c => c.LabelKey == "updates.doctor.game_channel").ToList();
        checks.Select(c => c.DetailKey).Should().BeEquivalentTo("updates.doctor.game_channel_ok", "updates.doctor.game_channel_ok", "updates.doctor.game_channel_ok_off");
        checks.Should().OnlyContain(c => c.Args.Contains("<#" + Target.Value + ">"));
        rig.Updates.Host.Guilds.SetChannel(Guild, Target, new BotChannelAccess(true, true, GuildPermission.ViewChannel));
        (await rig.Updates.ConfigAsync(c => c.DoctorAsync(TestHost.Admin(Guild), Ct))).Checks.Where(c => c.LabelKey == "updates.doctor.game_channel").Should().HaveCount(3)
            .And.OnlyContain(c => c.DetailKey == "updates.doctor.game_channel_permissions");
    }
}
