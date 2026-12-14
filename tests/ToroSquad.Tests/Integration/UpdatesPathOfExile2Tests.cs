using System.Net;
using ToroSquad.Core;
using ToroSquad.Modules.Updates.Application;
using ToroSquad.Modules.Updates.Domain;
using ToroSquad.Tests.Support;

namespace ToroSquad.Tests.Integration;

/// <summary>
/// Path of Exile 2 end to end through the unchanged Updates pipeline (real SQLite, real outbox, production wiring) against a
/// scripted All Patch Notes feed: its own channel set while the game is off, first run without spam, a new hotfix as one
/// card in that channel, no repeat on a second round or a restart, an edit for a visible change and none for a changed
/// description, failures, the 15-minute interval, one request per round, and the other games untouched. Nothing here
/// touches the network.
/// </summary>
public sealed class UpdatesPathOfExile2Tests
{
    private const string Poe2 = "poe2";
    private static readonly GuildId Guild = UpdatesRig.Guild;
    private static readonly ChannelId Channel = UpdatesRig.Channel;
    private static readonly ChannelId PoeChannel = UpdatesRig.Channel2;
    private static readonly DateTimeOffset Start = UpdatesRig.Start;
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static readonly ApnPostSpec[] History =
    [
        new("1-0-0-hotfix", "1.0.0 Hotfix", Start.AddDays(-2)),
        new("content-update-1-0-0-path-of-exile-2-full-release-2", "Content Update 1.0.0 — Path of Exile 2: Full Release", Start.AddDays(-5), "A synthetic summary."),
        new("0-5-5h-restart", "0.5.5h Restart", Start.AddDays(-6), "A synthetic summary."),
    ];

    /// <summary>A guild with CS2 in its common channel; Path of Exile 2 gets its own channel first, then it is turned on.</summary>
    private static async Task<UpdatesRig> RigAsync(UpdatesRig? shareWith = null)
    {
        if (shareWith is not null)
        {
            var restarted = await UpdatesRig.CreateAsync(shareWith: shareWith);
            restarted.AllowChannel(Guild, PoeChannel);
            return restarted;
        }

        var rig = await UpdatesRig.CreateAsync(configure: false);
        await rig.ConfigureGuildAsync(Guild, Channel, true, "cs2");
        rig.AllowChannel(Guild, PoeChannel);
        var admin = TestHost.Admin(Guild);
        (await rig.ConfigAsync(c => c.SetGameChannelAsync(admin, Poe2, PoeChannel.Value, Ct))).MessageKey.Should().Be("updates.game.channel_saved_game_off",
            "the channel is set while the game is still off");
        (await rig.ConfigAsync(c => c.SetGameEnabledAsync(admin, Poe2, true, Ct))).Succeeded.Should().BeTrue();
        return rig;
    }

    private static async Task<UpdatesRig> BaselinedAsync()
    {
        var rig = await RigAsync();
        rig.Apn.Posts.AddRange(History);
        rig.Steam.Serve([SteamNews.Update(1, Start.AddDays(-1))]);
        await rig.PollAsync();
        (await rig.StateAsync(Poe2))!.BaselineAt.Should().NotBeNull();
        return rig;
    }

    [Fact]
    public async Task The_first_run_posts_nothing_and_a_new_hotfix_is_one_card_in_the_games_own_channel()
    {
        await using var rig = await BaselinedAsync();
        await rig.DeliverAsync();
        rig.Host.Transport.SendCalls.Should().Be(0, "the existing patch notes are never dumped into the channel");
        (await rig.ItemsAsync()).Where(i => i.GameKey == Poe2).Should().HaveCount(3).And.OnlyContain(i => i.Baseline);
        var state = await rig.StateAsync(Poe2);
        (state!.Provider, state.ProviderGameId, state.NextPollAt).Should().Be(("allpatchnotes", "path-of-exile-2", Start.AddMinutes(15)), "the feed is read every 15 minutes");

        var published = rig.Now.AddMinutes(3);
        rig.Apn.Posts.Insert(0, new ApnPostSpec("1-0-0-hotfix-9", "1.0.0 Hotfix 9", published, "A synthetic AI summary that must not reach the card."));
        await rig.PollAsync();
        await rig.DeliverAsync();

        var message = rig.Host.Transport.Messages.Should().ContainSingle().Subject;
        message.Channel.Should().Be(PoeChannel);
        message.Pinged.Should().BeFalse();
        message.Message.Content.Should().BeNull();
        var embed = message.Message.Embed!;
        embed.Title.Should().Be("🛠️ Path of Exile 2 Güncellemesi");
        embed.Description.Should().Be(
            "**1.0.0 Hotfix 9**\n\nPath of Exile 2 için yeni yama notları yayımlandı.\n\n" +
            "[Yama notlarını oku](https://allpatchnotes.com/g/path-of-exile-2/1-0-0-hotfix-9)");
        embed.Url.Should().Be("https://allpatchnotes.com/g/path-of-exile-2/1-0-0-hotfix-9");
        embed.Footer.Should().Be("Kaynak: All Patch Notes");
        embed.Timestamp.Should().Be(published);
        embed.ThumbnailUrl.Should().BeNull();
        var row = (await rig.OutboxAsync()).Single(o => o.Kind == "update:poe2");
        row.SourceKey.Should().Be("allpatchnotes:path-of-exile-2:" + ApnFeedId("1-0-0-hotfix-9"));

        // Again, and after a restart: nothing more.
        await rig.PollAsync();
        rig.Host.Clock.Advance(TimeSpan.FromMinutes(20));
        await using var restarted = await RigAsync(shareWith: rig);
        restarted.Apn.Posts.AddRange(rig.Apn.Posts);
        await restarted.PollAsync();
        await restarted.DeliverAsync();
        restarted.Host.Transport.SendCalls.Should().Be(0, "a second round and a restart never post the same patch notes again");
        (await restarted.StateAsync(Poe2))!.BaselineAt.Should().Be(state.BaselineAt, "a restart takes no new baseline");
    }

    [Fact]
    public async Task A_visible_change_under_the_same_guid_edits_the_card_and_a_changed_description_changes_nothing()
    {
        await using var rig = await BaselinedAsync();
        var published = rig.Now.AddMinutes(3);
        rig.Apn.Posts.Insert(0, new ApnPostSpec("1-0-0-hotfix-9", "1.0.0 Hotfix 9", published, "Summary one."));
        await rig.PollAsync();
        await rig.DeliverAsync();
        rig.Host.Transport.SendCalls.Should().Be(1);

        rig.Apn.Posts[0] = rig.Apn.Posts[0] with { Description = "Summary two, rewritten by the site." };
        await rig.PollAsync();
        await rig.DeliverAsync();
        (rig.Host.Transport.SendCalls, rig.Host.Transport.EditCalls).Should().Be((1, 0), "the AI description is not part of the post");

        rig.Apn.Posts[0] = rig.Apn.Posts[0] with { Title = "1.0.0 Hotfix 9 Corrected" };
        await rig.PollAsync();
        await rig.DeliverAsync();
        (rig.Host.Transport.SendCalls, rig.Host.Transport.EditCalls).Should().Be((1, 1), "the same GUID is the same post: its card is edited, silently");
        rig.Host.Transport.Messages.Single().Edits.Single().Embed!.Description.Should().StartWith("**1.0.0 Hotfix 9 Corrected**");
        (await rig.ItemsAsync()).Count(i => i.GameKey == Poe2).Should().Be(4);
    }

    [Fact]
    public async Task Marketing_and_a_restart_are_never_cards_and_an_untyped_title_stays_visible_as_ambiguous()
    {
        await using var rig = await BaselinedAsync();
        var t = rig.Now.AddMinutes(2);
        rig.Apn.Posts.InsertRange(0,
        [
            new ApnPostSpec("supporter-packs", "Path of Exile 2 Supporter Packs Now Available", t),
            new ApnPostSpec("0-5-5i-restart", "1.0.1 Restart", t),
            new ApnPostSpec("full-release-is-live", "The Full Release Is Live", t),
        ]);
        await rig.PollAsync();
        await rig.DeliverAsync();
        rig.Host.Transport.SendCalls.Should().Be(0);
        var status = await rig.GameStatusAsync(Guild, Poe2);
        status.Source!.LastAmbiguousCount.Should().Be(1, "the untyped title is counted where an admin sees it");
        (await rig.ItemsAsync()).Where(i => i.GameKey == Poe2 && !i.Baseline).Select(i => ((UpdateClassification)i.Classification, i.ClassificationReason))
            .Should().BeEquivalentTo([(UpdateClassification.NotUpdate, "excluded_topic"), (UpdateClassification.NotUpdate, "maintenance_or_restart"), (UpdateClassification.Ambiguous, "untyped_title")]);
    }

    [Fact]
    public async Task A_failing_feed_is_a_failure_of_its_own_kind_and_never_holds_up_the_other_games()
    {
        await using var rig = await BaselinedAsync();
        rig.Apn.Override = _ => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new(TimeSpan.FromMinutes(40)) } };
        var t = rig.Now.AddMinutes(1);
        rig.Steam.Serve([SteamNews.Update(1, Start.AddDays(-1)), SteamNews.Update(2, t)]);
        await rig.PollAsync(TimeSpan.FromMinutes(15));
        await rig.DeliverAsync();

        var state = (await rig.StateAsync(Poe2))!;
        (UpdatesConfigService.OutcomeName(state), state.ConsecutiveFailures).Should().Be(("RateLimited", 1));
        state.NextPollAt.Should().Be(rig.Now.AddMinutes(40), "the feed's Retry-After is honoured");
        rig.Host.Transport.Messages.Should().ContainSingle().Which.Channel.Should().Be(Channel, "Counter-Strike 2 still posts, to its own channel");

        // Recovered: a hotfix published meanwhile is posted.
        rig.Apn.Override = null;
        rig.Apn.Posts.Insert(0, new ApnPostSpec("1-0-0-hotfix-2", "1.0.0 Hotfix 2", rig.Now.AddMinutes(5)));
        await rig.PollAsync(TimeSpan.FromMinutes(41));
        await rig.DeliverAsync();
        rig.Host.Transport.Messages.Select(m => m.Channel).Should().Equal(Channel, PoeChannel);
    }

    [Fact]
    public async Task One_request_per_round_whatever_the_number_of_guilds_and_each_guild_keeps_its_own_channel()
    {
        await using var rig = await RigAsync();
        await rig.ConfigureGuildAsync(UpdatesRig.OtherGuild, UpdatesRig.OtherChannel, true, Poe2);
        rig.Apn.Posts.AddRange(History);
        await rig.PollAsync();
        rig.Apn.Requests.Should().ContainSingle("one feed request serves every guild");

        rig.Apn.Posts.Insert(0, new ApnPostSpec("1-0-0-hotfix-3", "1.0.0 Hotfix 3", rig.Now.AddMinutes(2)));
        rig.Apn.Requests.Clear();
        rig.Host.Clock.Advance(TimeSpan.FromMinutes(14));
        await rig.Poller.TickAsync(Ct);
        rig.Apn.Requests.Should().BeEmpty("not before 15 minutes");
        rig.Host.Clock.Advance(TimeSpan.FromMinutes(1));
        await rig.Poller.TickAsync(Ct);
        await rig.DeliverAsync();
        rig.Apn.Requests.Should().ContainSingle();
        rig.Host.Transport.Messages.Select(m => m.Channel).Should().BeEquivalentTo([PoeChannel, UpdatesRig.OtherChannel],
            "this guild's game channel, the other guild's common channel — never mixed");
    }

    [Fact]
    public async Task The_latest_patch_published_before_the_game_was_turned_on_is_posted_only_when_explicitly_allowed_and_only_once()
    {
        await using var rig = await BaselinedAsync();
        var hotfix = ApnFeedId("1-0-0-hotfix");
        var window = (await rig.GameStatusAsync(Guild, Poe2)).Source!.BaselineAt;
        window.Should().NotBeNull();
        rig.Host.Clock.Advance(TimeSpan.FromMinutes(20));

        Dictionary<string, string?> Recovery(bool allow) => new()
        {
            ["Updates:Recovery:Game"] = Poe2,
            ["Updates:Recovery:Items:0"] = hotfix,
            ["Updates:Recovery:Apply"] = "true",
            ["Updates:Recovery:AllowBeforeWindow"] = allow ? "true" : "false",
        };

        // Without the option the window holds: the hotfix was published before the guild turned the game on.
        await using var held = await UpdatesRig.CreateAsync(shareWith: rig, extra: Recovery(allow: false));
        held.AllowChannel(Guild, PoeChannel);
        held.Apn.Posts.AddRange(History);
        (await held.ConfigAsync(c => c.StatusAsync(TestHost.Admin(Guild), Ct))).Status!.Recovery!.Guilds.Single().Items.Single().State
            .Should().Be(RecoveryItemState.BeforeWindow);
        await held.PollAsync();
        await held.DeliverAsync();
        held.Host.Transport.SendCalls.Should().Be(0);

        // With it, exactly the named post is posted once, to the game's own channel.
        held.Host.Clock.Advance(TimeSpan.FromMinutes(20));
        await using var allowed = await UpdatesRig.CreateAsync(shareWith: held, extra: Recovery(allow: true));
        allowed.AllowChannel(Guild, PoeChannel);
        allowed.Apn.Posts.AddRange(History);
        await allowed.PollAsync();
        await allowed.DeliverAsync();
        var card = allowed.Host.Transport.Messages.Should().ContainSingle().Subject;
        (card.Channel, card.Message.Embed!.Url).Should().Be((PoeChannel, "https://allpatchnotes.com/g/path-of-exile-2/1-0-0-hotfix"));
        card.Message.Embed.Timestamp.Should().Be(Start.AddDays(-2), "the feed's own publication time");

        await allowed.PollAsync(TimeSpan.FromMinutes(20));
        await allowed.DeliverAsync();
        allowed.Host.Transport.SendCalls.Should().Be(1, "applied again, the delivered post is never posted twice");
    }

    private static string ApnFeedId(string slug) => ToroSquad.Modules.Updates.Providers.AllPatchNotesParser.ExternalId(ApnFeed.PostUrl(slug));
}
