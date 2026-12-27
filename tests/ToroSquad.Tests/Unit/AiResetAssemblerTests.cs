using System.Globalization;
using ToroSquad.Modules.Updates.Domain;
using ToroSquad.Modules.Updates.Domain.Resets;
using ToroSquad.Tests.Support;

namespace ToroSquad.Tests.Unit;

/// <summary>
/// Which rows of the two sources are one event, and which id it keeps: only proven relations join, stored ids stay, and the
/// result does not depend on the order in which rows or sources arrive. Pure domain, no network, no database.
/// </summary>
public sealed class AiResetAssemblerTests
{
    private static readonly DateTimeOffset T = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly ResetProduct Codex = ResetProducts.Codex;

    private static string Id(double minutes, int n = 1) => AiResetServer.PostId(T.AddMinutes(minutes), n);

    private static ResetClaim A(string post, double? completed = null, bool banked = false, params string[] related) =>
        ResetRows.FromTracker(new TrackerRow(banked ? "banked" : "reset", AiResetServer.PostUrl("OpenAI", post), related.Select(r => AiResetServer.PostUrl("thsottiaux", r)).ToList(),
            completed is { } c ? T.AddMinutes(c).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) : null, null, false), Codex, T.AddDays(30), out _)!;

    private static ResetClaim B(string post, string note = "We have reset everyone's limits.", string? id = null, double? date = null, string? type = null) =>
        ResetRows.FromCatalog(new CatalogRow(id ?? post, (date is { } d ? T.AddMinutes(d) : XPost.TimeOf(post)).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture), "reset", type, note,
            AiResetServer.PostUrl("thsottiaux", post), "curated", null, null, null, [], []), Codex, false, T.AddDays(30), out _)!;

    /// <summary>Runs rounds as the provider does: what one round decided is stored for the next.</summary>
    private sealed class World(bool announcements = false)
    {
        public Dictionary<string, StoredReset> Stored { get; } = [];
        public Dictionary<string, string?> Holds { get; } = [];

        public IReadOnlyList<ResetEvent> Round(double minutes, ResetClaim[] a, ResetClaim[] b, ResetPlan? plan = null, ResetSighting[]? seen = null)
        {
            var now = T.AddMinutes(minutes);
            // Through the step that adds measurements, as the provider does: without any it changes nothing.
            var events = ResetSightings.Assemble(Codex, new ResetRound(a, b, plan, seen ?? []), Stored.Values.ToList(), now);
            events.Select(e => e.Id).Should().OnlyHaveUniqueItems();
            foreach (var e in events)
            {
                var reading = ResetNotices.Read(Codex, e, "a", "b", now);
                Holds[e.Id] = reading.Hold ?? reading.Excluded;
                Stored.TryGetValue(e.Id, out var before);
                var posted = reading.Hold is null && reading.Excluded is null && reading.Notice.State == NoticeState.Active && (announcements || !reading.Notice.IsPlan);
                Stored[e.Id] = new StoredReset(e.Id, before?.FirstSeenAt ?? now, before?.IsUpdate == true || posted, before?.HasCard == true || posted, e.Memo);
            }

            return events;
        }

        public IEnumerable<string> Cards => Stored.Values.Where(s => s.HasCard).Select(s => s.Id);
    }

    private static ResetPlan Plan(string post, double target, bool moves = false, bool callsOff = false) =>
        new() { Post = post, Account = "thsottiaux", Posts = [post], Target = T.AddMinutes(target), Moves = moves, CallsOff = callsOff };

    [Fact]
    public void The_same_post_in_both_sources_is_one_event_named_after_the_post_in_any_order()
    {
        var post = Id(0);
        foreach (var order in new[] { "ab", "ba", "both" })
        {
            var world = new World();
            if (order != "both")
                world.Round(1, order == "ab" ? [A(post, 0)] : [], order == "ba" ? [B(post)] : []);
            world.Round(6, [A(post, 0)], [B(post)]).Should().ContainSingle().Which.Id.Should().Be(post);
            world.Round(11, [], [B(post)]).Should().ContainSingle().Which.Memo.Tracker.Should().NotBeNull("what a source said stays while it is silent");
            world.Cards.Should().Equal(post);
        }
    }

    [Fact]
    public void Rows_of_one_source_are_separate_events_even_minutes_apart()
    {
        var world = new World();
        world.Round(10, [A(Id(0), 0), A(Id(3), 3), A(Id(3, 2), 3)], []);
        world.Cards.Should().HaveCount(3);
    }

    [Fact]
    public void Similar_time_text_or_author_joins_nothing_and_the_later_of_two_unrelated_rows_waits()
    {
        var world = new World();
        world.Round(10, [A(Id(0), 0)], [B(Id(4))]);
        world.Cards.Should().Equal(Id(4));
        world.Holds[Id(0)].Should().Be(ResetAssembler.HoldDuplicate);
        // A relation that is proven later joins them under the id that was announced.
        world.Round(15, [A(Id(0), 0, false, Id(4))], [B(Id(4))]);
        world.Cards.Should().Equal(Id(4));
    }

    [Fact]
    public void A_row_that_changes_its_post_keeps_its_event()
    {
        var world = new World();
        world.Round(1, [], [B(Id(0), id: "observed-" + Id(0))]);
        world.Round(200, [], [B(Id(180), id: "observed-" + Id(0), date: 0)]);
        world.Cards.Should().Equal(Id(0));
        world.Stored.Values.Should().ContainSingle();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_plan_is_confirmed_by_a_newer_post_that_names_it_and_keeps_its_id(bool rows)
    {
        var (plan, done) = (Id(0), Id(600));
        var world = new World(announcements: true);
        world.Round(5, [], rows ? [B(plan, "We will reset limits tomorrow.")] : [], Plan(plan, 700));
        world.Cards.Should().Equal("plan:" + plan);
        world.Round(605, [A(done, 600, false, plan)], rows ? [B(plan, "We will reset limits tomorrow."), B(done)] : [B(done)], Plan(plan, 700));
        world.Cards.Should().Equal("plan:" + plan);
        world.Stored["plan:" + plan].Memo.HasHappened.Should().BeTrue();
        world.Stored["plan:" + plan].Memo.LinkPost.Should().Be(done);
    }

    [Fact]
    public void While_a_plan_is_open_an_event_of_the_second_source_alone_waits_for_the_relation_but_not_for_ever()
    {
        var (plan, done) = (Id(0), Id(600));
        var world = new World(announcements: true);
        world.Round(5, [], [], Plan(plan, 700));
        world.Round(605, [], [B(done)], Plan(plan, 700));
        world.Holds[done].Should().Be(ResetAssembler.HoldConfirmation);
        world.Round(610, [A(done, 600, false, plan)], [B(done)], Plan(plan, 700));
        world.Cards.Should().Equal("plan:" + plan);
        world.Stored[done].Memo.Merged.Should().BeTrue("the waiting row carries on as the plan's event");

        var alone = new World(announcements: true);
        alone.Round(5, [], [], Plan(plan, 700));
        alone.Round(605, [], [B(done)], Plan(plan, 700));
        alone.Round(605 + 181, [], [B(done)], Plan(plan, 700));
        alone.Cards.Should().BeEquivalentTo("plan:" + plan, done);
    }

    [Fact]
    public void A_plan_seen_after_its_confirmation_is_not_announced_again()
    {
        var (plan, done) = (Id(0), Id(600));
        var world = new World(announcements: true);
        world.Round(605, [A(done, 600, false, plan)], [B(done)], Plan(plan, 700));
        world.Round(610, [A(done, 600, false, plan)], [B(done)], Plan(plan, 700));
        world.Cards.Should().Equal(done);
    }

    [Fact]
    public void A_post_that_reports_one_reset_and_plans_the_next_is_two_events()
    {
        var post = Id(0);
        var world = new World(announcements: true);
        for (var i = 1; i < 4; i++)
            world.Round(5 * i, [A(post, 0)], [B(post, "The reset has mostly propagated. Another one will be done tomorrow.")], Plan(post, 1500));
        world.Cards.Should().BeEquivalentTo(post, "plan:" + post);
        world.Round(1600, [A(post, 0)], [], null);
        world.Stored["plan:" + post].Memo.IsOpenPlan.Should().BeTrue("the clock confirms nothing");
    }

    [Fact]
    public void A_completion_dated_later_than_its_post_fulfils_the_plan_of_that_post()
    {
        var post = Id(0);
        var world = new World(announcements: true);
        world.Round(5, [], [], Plan(post, 600));
        world.Round(620, [A(post, 610)], [B(post, "Reset observed.", "observed-" + post, 610)]);
        world.Cards.Should().Equal("plan:" + post);
        world.Stored["plan:" + post].Memo.Tracker!.Late.Should().BeTrue();
    }

    [Fact]
    public void Moving_and_calling_off_need_an_explicit_post()
    {
        var world = new World(announcements: true);
        world.Round(5, [], [], Plan(Id(0), 600));
        world.Round(10, [], [], null);
        world.Stored["plan:" + Id(0)].Memo.IsOpenPlan.Should().BeTrue();
        world.Round(15, [], [], Plan(Id(12), 900, moves: true));
        world.Stored.Should().ContainSingle();
        world.Stored["plan:" + Id(0)].Memo.Plan!.Target.Should().Be(T.AddMinutes(900));
        world.Round(20, [], [], Plan(Id(18), 0, callsOff: true));
        world.Stored["plan:" + Id(0)].Memo.Plan!.Cancelled.Should().BeTrue();
        world.Round(25, [], [], Plan(Id(22), 2000));
        world.Stored.Keys.Should().BeEquivalentTo("plan:" + Id(0), "plan:" + Id(22));
    }

    [Fact]
    public void Unrelated_plans_stay_apart_when_nothing_says_that_one_was_moved()
    {
        var world = new World(announcements: true);
        world.Round(5, [], [], Plan(Id(0), 600));
        world.Round(10, [], [], Plan(Id(8), 700));
        world.Stored.Should().HaveCount(2);
    }

    [Fact]
    public void A_reset_and_a_banked_reset_of_one_post_are_one_event_and_contradicting_kinds_are_held()
    {
        var post = Id(0);
        var world = new World();
        var e = world.Round(5, [A(post, 0), A(post, 0, banked: true)], [B(post)]).Should().ContainSingle().Subject;
        (e.Memo.Tracker!.Reset, e.Memo.Tracker.Grant).Should().Be((true, true));
        world.Holds[post].Should().BeNull();

        var other = new World();
        other.Round(5, [A(post, 0, banked: true)], [B(post, type: "regular")]);
        other.Holds[post].Should().Be("sources_disagree_kind");
        other.Cards.Should().BeEmpty();
    }

    [Fact]
    public void What_the_wording_calls_off_or_only_considers_overrules_a_bare_list_entry()
    {
        var post = Id(0);
        foreach (var (note, hold) in new[] { ("We might reset limits.", "only_considered"), ("We will reset limits tomorrow.", "planned_not_applied") })
        {
            var world = new World();
            world.Round(5, [A(post)], [B(post, note)]);
            world.Holds[post].Should().Be(hold);
        }

        var off = new World();
        off.Round(5, [A(post)], [B(post, "The reset is cancelled.")]);
        off.Cards.Should().BeEmpty();
    }

    [Fact]
    public void A_completion_in_the_future_is_not_a_completion()
    {
        var claim = ResetRows.FromTracker(new TrackerRow("reset", AiResetServer.PostUrl("OpenAI", Id(0)), [], "2026-11-03T12:00:00Z", null, false), Codex, T.AddMinutes(5), out _)!;
        claim.Problem.Should().Be("completion_in_future");
        claim.Wording.Should().Be(ResetWording.Unclear);
    }

    /// <summary>Every order in which six rows can arrive leads to the same events: identity does not depend on arrival.</summary>
    [Fact]
    public void Any_order_of_arrival_leads_to_the_same_cards()
    {
        var (first, second, third) = (Id(0), Id(900), Id(1800));
        (bool Tracker, ResetClaim Claim)[] rows = [(true, A(first, 0)), (false, B(first)), (true, A(second, 900)), (false, B(second)), (true, A(third, 1800)), (false, B(third))];
        foreach (var order in Permutations(rows.Length))
        {
            var world = new World();
            for (var n = 1; n <= order.Length; n++)
            {
                var seen = order.Take(n).Select(i => rows[i]).ToList();
                world.Round(1900 + n * 5, seen.Where(r => r.Tracker).Select(r => r.Claim).ToArray(), seen.Where(r => !r.Tracker).Select(r => r.Claim).ToArray());
            }

            world.Cards.Should().BeEquivalentTo([first, second, third], string.Join(",", order));
            world.Stored.Should().HaveCount(3);
        }
    }

    private static IEnumerable<int[]> Permutations(int n)
    {
        if (n == 1)
            return [[0]];
        return Permutations(n - 1).SelectMany(p => Enumerable.Range(0, n).Select(at => p.Take(at).Append(n - 1).Concat(p.Skip(at)).ToArray()));
    }

    // ---- one reset stays one card, whatever is missing or late ------------------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_possible_duplicate_stays_held_while_the_source_of_the_card_is_away(bool catalogHasTheCard)
    {
        var (first, second) = (Id(0), Id(17));
        var world = new World();
        world.Round(5, catalogHasTheCard ? [] : [A(first)], catalogHasTheCard ? [B(first)] : []);
        world.Round(20, [A(catalogHasTheCard ? second : first)], [B(catalogHasTheCard ? first : second)]);
        world.Holds[second].Should().Be(ResetAssembler.HoldDuplicate);
        for (var i = 1; i <= 3; i++)
            world.Round(20 + (i * 5), catalogHasTheCard ? [A(second)] : [], catalogHasTheCard ? [] : [B(second)]);
        world.Cards.Should().Equal(first);

        // Also when the source of the card is away from the first moment the other one lists its post.
        var late = new World();
        late.Round(5, catalogHasTheCard ? [] : [A(first)], catalogHasTheCard ? [B(first)] : []);
        late.Round(20, catalogHasTheCard ? [A(second)] : [], catalogHasTheCard ? [] : [B(second)]);
        late.Cards.Should().Equal(first);
        // A reset half a day later is another one.
        late.Round(900, catalogHasTheCard ? [A(Id(880))] : [], catalogHasTheCard ? [] : [B(Id(880))]);
        late.Cards.Should().BeEquivalentTo(first, Id(880));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_confirmation_the_first_source_relates_to_a_listed_plan_is_one_event_in_every_order(bool announcements)
    {
        var (plan, done) = (Id(0), Id(600));
        foreach (var order in new[] { "ab", "ba", "both" })
        {
            var world = new World(announcements);
            var planned = B(plan, "We will reset everyone's limits tomorrow.");
            var schedule = announcements ? Plan(plan, 700) : null;
            world.Round(5, [], [planned], schedule);
            var a = A(done, 600, false, plan);
            var b = B(done, "The reset is done. We have reset everyone's limits.");
            if (order != "both")
                world.Round(605, order == "ab" ? [a] : [], order == "ab" ? [planned] : [planned, b], schedule);
            world.Round(610, [a], [planned, b], schedule);
            world.Round(615, [a], [planned, b], null);
            world.Round(620, [a], [planned], null);
            world.Cards.Should().ContainSingle(order);
            var memo = world.Stored[world.Cards.Single()].Memo;
            memo.HasHappened.Should().BeTrue();
            memo.LinkPost.Should().Be(done);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_completion_without_a_new_post_is_one_event_whichever_source_sees_it_while_the_other_is_away(bool trackerFirst)
    {
        var post = Id(0);
        const double target = 1510;
        const string text = "The reset has mostly propagated. A second one will be done tomorrow.";
        var world = new World();
        world.Round(5, [A(post, 0)], [B(post, text)]);
        var a = A(post, target);
        var b = B(post, "The second reset is done.", id: "observed-" + post, date: target);
        world.Round(target + 2, trackerFirst ? [a] : [A(post, 0)], trackerFirst ? [B(post, text)] : [B(post, text), b]);
        world.Cards.Should().HaveCount(2);
        world.Round(target + 7, trackerFirst ? [] : [a], trackerFirst ? [B(post, text), b] : []);
        world.Round(target + 12, [a], [B(post, text), b]);
        world.Cards.Should().HaveCount(2);
    }

    [Fact]
    public void A_plan_is_confirmed_by_the_row_that_keeps_its_post_as_source_and_lists_the_newer_one()
    {
        var (plan, done) = (Id(0), Id(690));
        foreach (var order in new[] { "ab", "ba", "both" })
        {
            var world = new World(announcements: true);
            world.Round(5, [], [], Plan(plan, 700));
            if (order != "both")
                world.Round(695, order == "ab" ? [A(plan, null, false, done)] : [], order == "ba" ? [B(done)] : [], Plan(plan, 700));
            world.Round(700, [A(plan, null, false, done)], [B(done)], Plan(plan, 700));
            world.Round(705, [A(plan, null, false, done)], [B(done)]);
            world.Cards.Should().Equal("plan:" + plan);
            world.Stored["plan:" + plan].Memo.HasHappened.Should().BeTrue(order);
        }
    }

    [Fact]
    public void A_plan_is_confirmed_when_only_the_second_source_dates_the_completion()
    {
        var plan = Id(0);
        var observed = B(plan, "The reset is done.", id: "observed-" + plan, date: 700);
        foreach (var order in new[] { "ab", "ba", "both" })
        {
            var world = new World(announcements: true);
            world.Round(5, [], [], Plan(plan, 700));
            if (order != "both")
                world.Round(705, order == "ab" ? [A(plan)] : [], order == "ba" ? [observed] : [], Plan(plan, 700));
            world.Round(710, [A(plan)], [observed], Plan(plan, 700));
            world.Round(2300, [A(plan)], [observed]);
            world.Stored["plan:" + plan].Memo.HasHappened.Should().BeTrue(order);
            world.Holds["plan:" + plan].Should().BeNull();
            world.Cards.Should().Contain("plan:" + plan);
            if (order != "ab")
                world.Cards.Should().ContainSingle(order);
        }
    }

    [Fact]
    public void A_completion_dated_ahead_does_not_come_true_by_the_clock()
    {
        var post = Id(0);
        ResetClaim Row(double now, double completed) =>
            ResetRows.FromTracker(new TrackerRow("reset", AiResetServer.PostUrl("OpenAI", post), [], T.AddMinutes(completed).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture), null, false), Codex, T.AddMinutes(now), out _)!;
        var world = new World();
        foreach (var now in new double[] { 5, 590, 598, 600, 605, 900 })
        {
            world.Round(now, [Row(now, 600)], []);
            world.Holds.Values.Should().OnlyContain(h => h == ResetRows.CompletionInFuture, "nothing but the clock has changed at " + now);
        }

        world.Cards.Should().BeEmpty();
        // Another value is a new statement of the source.
        world.Round(910, [Row(910, 640)], []);
        world.Cards.Should().ContainSingle();
    }

    [Fact]
    public void A_plan_nothing_confirmed_does_not_keep_the_next_one_from_being_moved_or_cancelled()
    {
        var (old, next, word) = (Id(0), Id(20_000), Id(20_100));
        var world = new World(announcements: true);
        world.Round(5, [], [], Plan(old, 700));
        world.Round(20_005, [], [], Plan(next, 21_000));
        world.Round(20_105, [], [], Plan(word, 22_000, moves: true));
        world.Cards.Should().BeEquivalentTo("plan:" + old, "plan:" + next);
        world.Stored["plan:" + next].Memo.Plan!.Target.Should().Be(T.AddMinutes(22_000));
        world.Round(20_200, [], [], Plan(Id(20_195), 0, callsOff: true));
        world.Stored["plan:" + next].Memo.Plan!.Cancelled.Should().BeTrue();
        world.Cards.Should().HaveCount(2);
        // A plan long past its target is not carried along for ever.
        world.Round(20_205, [], []).Select(e => e.Id).Should().NotContain("plan:" + old);
    }

    [Fact]
    public void What_can_never_be_announced_does_not_hold_back_a_real_event()
    {
        var world = new World();
        var considered = B(Id(3), "We might reset limits this week.");
        world.Round(10, [A(Id(0))], [considered]);
        world.Round(15, [A(Id(0))], [considered]);
        world.Cards.Should().Equal(Id(0));
    }

    [Fact]
    public void A_corrected_completion_of_the_first_stage_does_not_fulfil_the_plan_of_the_next_day()
    {
        var post = Id(0);
        const string text = "The reset has mostly propagated. A second one will be done tomorrow.";
        var world = new World(announcements: true);
        world.Round(5, [A(post, 0)], [B(post, text)], Plan(post, 1500));
        world.Cards.Should().BeEquivalentTo(post, "plan:" + post);
        world.Round(120, [A(post, 100)], [B(post, text)], Plan(post, 1500));
        world.Stored["plan:" + post].Memo.IsOpenPlan.Should().BeTrue();
        world.Cards.Should().HaveCount(2);
        world.Round(1505, [A(post, 1500)], [B(post, text)]);
        world.Stored["plan:" + post].Memo.HasHappened.Should().BeTrue();
    }

    [Fact]
    public void A_cancellation_in_a_newer_related_post_takes_the_claim_back_but_not_what_was_seen_done()
    {
        var (first, word) = (Id(0), Id(60));
        var off = B(word, "The reset is cancelled, sorry.");
        var world = new World();
        world.Round(5, [A(first)], [B(first, "We're resetting everyone's limits.")]);
        world.Cards.Should().Equal(first);
        world.Round(65, [A(first, null, false, word)], [B(first, "We're resetting everyone's limits."), off]);
        ResetNotices.Read(Codex, new ResetEvent(first, world.Stored[first].Memo, null), "a", "b", T.AddMinutes(65)).Notice.State.Should().Be(NoticeState.Withdrawn);
        world.Cards.Should().Equal(first);

        var done = new World();
        done.Round(5, [A(first)], [B(first)]);
        done.Round(65, [A(first, null, false, word)], [B(first), off]);
        ResetNotices.Read(Codex, new ResetEvent(first, done.Stored[first].Memo, null), "a", "b", T.AddMinutes(65)).Notice.State.Should().Be(NoticeState.Active);
    }

    // ---- what a card may say ------------------------------------------------------------------------------------------------

    private static UpdateNotice Notice(ResetClaim? a, ResetClaim? b, out string? hold)
    {
        var reading = ResetNotices.Read(Codex, ResetAssembler.Assemble(new ResetRound(a is null ? [] : [a], b is null ? [] : [b], null), [], T.AddHours(1)).Single(), "a", "b", T.AddHours(1));
        hold = reading.Hold;
        return reading.Notice;
    }

    [Theory]
    [InlineData("We will reset limits tomorrow.", 0.0)]      // the sources contradict each other on whether it happened
    [InlineData("We will reset limits later today.", null)]  // announced, and announcements are a choice of their own
    [InlineData("We will reset limits on December 28.", null)]
    public void What_is_announced_for_later_is_held_also_when_both_sources_list_it(string note, double? completed)
    {
        Notice(A(Id(0), completed), B(Id(0), note), out var hold);
        hold.Should().Be(ResetAssembler.HoldNotYet);
    }

    [Fact]
    public void Most_accounts_stays_most_accounts_next_to_a_later_completion_time()
    {
        var a = ResetRows.FromTracker(new TrackerRow("reset", AiResetServer.PostUrl("OpenAI", Id(0)), [], T.AddMinutes(26).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture), "Most accounts", false), Codex, T.AddHours(1), out _);
        Notice(a, B(Id(0), "Mostly propagated."), out _).Offers.Single().Stage.Should().Be(NoticeStage.MostlyDone);
    }

    [Theory]
    [InlineData("date", false)]
    [InlineData("timestamp", true)]
    [InlineData(null, true)]
    public void A_completion_known_only_as_a_day_shows_no_hour(string? precision, bool hour)
    {
        var a = ResetRows.FromTracker(new TrackerRow("reset", AiResetServer.PostUrl("OpenAI", Id(0)), [], T.AddMinutes(1500).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture), null, false, precision), Codex, T.AddDays(2), out _);
        var offer = Notice(a, null, out _).Offers.Single();
        offer.Stage.Should().Be(NoticeStage.Completed);
        offer.At.HasValue.Should().Be(hour);
    }

    [Fact]
    public void The_banked_right_of_a_mixed_announcement_is_not_as_far_as_the_reset()
    {
        var a = ResetRows.FromTracker(new TrackerRow("reset", AiResetServer.PostUrl("OpenAI", Id(0)), [], null, "Most accounts", true), Codex, T.AddHours(1), out _);
        var offers = Notice(a, B(Id(0), "We have reset everyone's limits. We will also credit one additional reset into your bank tomorrow."), out _).Offers;
        offers.Single(o => o.Kind == NoticeOfferKind.Grant).Stage.Should().Be(NoticeStage.Announced);
        offers.Single(o => o.Kind == NoticeOfferKind.Reset).Stage.Should().Be(NoticeStage.MostlyDone);
    }

    [Fact]
    public void A_row_without_its_kind_that_hands_out_a_banked_reset_is_a_right_and_not_an_automatic_reset() =>
        Notice(null, B(Id(0), "We have added a banked reset to everyone's account."), out _).Offers.Should().ContainSingle().Which.Kind.Should().Be(NoticeOfferKind.Grant);

    [Fact]
    public void A_group_the_text_names_is_shown_instead_of_the_other_sources_default()
    {
        var a = ResetRows.FromTracker(new TrackerRow("banked", AiResetServer.PostUrl("OpenAI", Id(0)), [], null, "Paid users", false), Codex, T.AddHours(1), out _);
        Notice(a, B(Id(0), "Everyone who used one in the affected window is getting another one.", type: "banked"), out _).Offers.Single().Audience.Should().Equal(NoticeAudience.Affected);
    }

    [Fact]
    public void A_deadline_stored_as_the_last_second_of_a_utc_day_is_the_announced_day_and_ends_in_california()
    {
        var row = new CatalogRow(Id(0), T.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture), "reset", "banked", "Gave Pro users a banked reset to apply any time until January 5.",
            AiResetServer.PostUrl("thsottiaux", Id(0)), "curated", "Pro", null, "2027-01-05T23:59:59Z", [], []);
        var offer = Notice(null, ResetRows.FromCatalog(row, Codex, false, T.AddHours(1), out _), out _).Offers.Single();
        offer.UntilDay.Should().BeTrue();
        offer.Until.Should().Be(new DateTimeOffset(2027, 1, 6, 7, 59, 59, TimeSpan.Zero));
    }

    [Fact]
    public void Eligibility_of_the_whole_offer_holds_for_every_deadline()
    {
        var row = new CatalogRow(Id(0), T.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture), "reset", "banked", "Eligible accounts get a banked reset.",
            AiResetServer.PostUrl("thsottiaux", Id(0)), "curated", "Eligible plans", null, null, [], [new CatalogDeadline("Pro", "2026-12-05T08:00:00Z", []), new CatalogDeadline("Max", "2026-12-09T08:00:00Z", [])]);
        Notice(null, ResetRows.FromCatalog(row, Codex, false, T.AddHours(1), out _), out _).Offers.Should().HaveCount(2).And.OnlyContain(o => o.Audience.Contains(NoticeAudience.Eligible));
    }

    [Theory]
    [InlineData("opus", true)]
    [InlineData("fable", false)]
    [InlineData("all", false)]
    [InlineData(null, false)]
    public void An_unknown_coverage_is_marked_and_not_ignored(string? coverage, bool others)
    {
        var row = new CatalogRow(Id(0), T.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture), "reset", null, "We have reset everyone's limits.",
            AiResetServer.PostUrl("thsottiaux", Id(0)), "curated", null, coverage, null, [], []);
        Notice(null, ResetRows.FromCatalog(row, Codex, false, T.AddHours(1), out _), out _).Offers.Single().OtherModels.Should().Be(others);
    }

    [Theory]
    [InlineData(299)]
    [InlineData(298)]
    [InlineData(5000)]
    public void A_long_scope_is_cut_between_characters(int length) =>
        FluentActions.Invoking(() => ResetRows.Audience(new string('a', length) + "\ud83d\ude80 Pro")).Should().NotThrow();

    // ---- the two sources list different posts of one reset ----------------------------------------------------------------------------------

    /// <summary>
    /// The first source lists the announcement, the second only its follow-up, which waits as a possible duplicate. Then the first
    /// moves its row to the follow-up and names the announcement as related: that proves one reset, not two.
    /// </summary>
    [Fact]
    public void A_row_moved_to_the_post_that_waited_joins_the_announced_event()
    {
        var (first, next) = (Id(0), Id(95));
        var follow = B(next, "Reset all propagated. Enjoy.");
        var world = new World();
        world.Round(5, [A(first)], []);
        world.Round(100, [A(first)], [follow]);
        world.Holds[next].Should().Be(ResetAssembler.HoldDuplicate);
        world.Round(105, [A(next, null, false, first)], [follow]);
        world.Round(110, [], [follow]);
        world.Round(700, [A(next, null, false, first)], [follow]);
        world.Cards.Should().Equal(first);
        world.Stored[first].Memo.Catalog!.Wording.Should().Be(ResetWording.Completed);
        world.Stored[next].Memo.Merged.Should().BeTrue();
    }

    [Theory]
    [InlineData(1320, 1)] // an announcement confirmed the next day
    [InlineData(4000, 2)] // too long ago to be the same one
    public void A_row_moved_the_next_day_confirms_what_was_only_announced(double minutes, int cards)
    {
        var (first, next) = (Id(0), Id(minutes));
        var world = new World();
        world.Round(5, [A(first)], []);
        world.Round(minutes + 5, [A(next, null, false, first)], []);
        world.Round(minutes + 10, [A(next, null, false, first)], [B(next)]);
        world.Cards.Should().HaveCount(cards);
    }

    [Fact]
    public void Two_rows_of_the_first_source_stay_two_resets_even_when_they_name_each_other()
    {
        var (first, next) = (Id(0), Id(95));
        var world = new World();
        world.Round(5, [A(first)], []);
        world.Round(100, [A(first)], [B(next)]);
        world.Round(105, [A(first), A(next, 95, false, first)], [B(next)]);
        world.Cards.Should().BeEquivalentTo([first, next]);
    }

    /// <summary>The second source lists the promise and the confirmation as two rows, and the first fails once: nothing changes.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_outage_after_the_confirmation_neither_splits_nor_takes_back_the_event(bool completion)
    {
        var (promise, done) = (Id(0), Id(300));
        ResetClaim[] rows = [B(promise, "We will reset everyone's limits later today."), B(done, "Back to 100%.")];
        ResetClaim[] tracker = [A(done, completion ? 300 : null, false, promise)];
        var world = new World();
        world.Round(5, [], [rows[0]]);
        world.Cards.Should().BeEmpty();
        world.Round(310, tracker, [rows[0]]);
        world.Round(340, tracker, rows);
        world.Cards.Should().Equal(promise);
        foreach (var minute in new[] { 345, 400, 900 })
        {
            world.Round(minute, [], rows);
            world.Cards.Should().Equal(promise);
            world.Stored[promise].Memo.Catalog!.Wording.Should().Be(ResetWording.Completed, "what is proven stays proven");
        }

        world.Round(905, tracker, rows);
        world.Cards.Should().Equal(promise);
    }

    /// <summary>The first source keeps the promise as its post and only relates the confirmation; the second lists both.</summary>
    [Theory]
    [InlineData("tracker", false)]
    [InlineData("tracker", true)]
    [InlineData("catalog", false)]
    [InlineData("catalog", true)]
    [InlineData("both", false)]
    [InlineData("both", true)]
    public void A_confirmation_listed_next_to_its_promise_belongs_to_the_row_that_relates_it(string first, bool announcements)
    {
        var (promise, done) = (Id(0), Id(300));
        ResetClaim[] before = [B(promise, "We will reset everyone's limits later today.")];
        ResetClaim[] after = [.. before, B(done)];
        var plan = announcements ? Plan(promise, 330) : null;
        var world = new World(announcements);
        world.Round(5, [A(promise)], before, plan);
        if (first == "tracker")
            world.Round(305, [A(promise, null, false, done)], before, plan);
        if (first == "catalog")
            world.Round(305, [A(promise)], after, plan);
        foreach (var minute in new[] { 310, 315, 340, 1900 })
            world.Round(minute, [A(promise, null, false, done)], after);
        var card = world.Cards.Should().ContainSingle().Subject;
        world.Stored[card].Memo.HasHappened.Should().BeTrue();
        world.Stored[card].Memo.Catalog!.Wording.Should().Be(ResetWording.Completed);
    }

    /// <summary>The first source never listed the first reset and is the first to list the second, naming the first post as related.</summary>
    [Fact]
    public void A_first_reset_that_was_done_a_day_before_does_not_swallow_the_second_one()
    {
        var (one, two) = (Id(0), Id(1440));
        var done = B(one, "We have reset usage limits. And another one will come later.");
        var world = new World();
        world.Round(5, [], [done]);
        world.Round(1445, [A(two, null, false, one)], [done]);
        world.Round(1465, [A(two, null, false, one)], [done, B(two)]);
        world.Cards.Should().BeEquivalentTo([one, two]);
    }

    [Fact]
    public void A_follow_up_of_a_done_reset_the_first_source_had_itself_is_no_second_reset()
    {
        var (one, note) = (Id(0), Id(1320));
        var world = new World();
        world.Round(5, [A(one)], [B(one)]);
        world.Round(1325, [A(note, null, false, one)], [B(one)]);
        world.Cards.Should().Equal(one);
    }

    // ---- plans that were called off, or confirmed by the second source alone --------------------------------------------------------------

    [Fact]
    public void A_row_of_a_plan_that_was_called_off_is_not_announced_but_the_reset_is_when_it_happens_after_all()
    {
        var plan = Id(0);
        var world = new World(announcements: true);
        world.Round(5, [A(plan)], [], Plan(plan, 1020));
        world.Round(310, [A(plan)], [], Plan(Id(305), 1020, callsOff: true));
        world.Round(1500, [A(plan)], []);
        world.Cards.Should().Equal("plan:" + plan);
        world.Holds[plan].Should().Be(ResetAssembler.HoldNotYet);
        world.Stored["plan:" + plan].Memo.Plan!.Cancelled.Should().BeTrue();

        var done = Id(1600);
        world.Round(1605, [A(done, 1600)], [B(done)]);
        world.Cards.Should().BeEquivalentTo(["plan:" + plan, done]);
    }

    [Fact]
    public void A_plan_whose_reset_was_announced_by_itself_says_so_when_the_first_source_catches_up()
    {
        var (plan, done) = (Id(0), Id(305));
        var world = new World(announcements: true);
        world.Round(5, [], [], Plan(plan, 300));
        world.Round(310, [], [B(done)]);
        world.Round(500, [], [B(done)]);
        world.Cards.Should().BeEquivalentTo(["plan:" + plan, done]);
        world.Round(565, [A(plan, 305, false, done)], [B(done)]);
        world.Round(570, [A(plan, 305, false, done)], [B(done)]);
        world.Cards.Should().BeEquivalentTo(["plan:" + plan, done]);
        (world.Stored["plan:" + plan].Memo.HasHappened, world.Stored["plan:" + plan].Memo.Plan!.ConfirmedElsewhere).Should().Be((false, true));
        world.Stored[done].Memo.Catalog!.Wording.Should().Be(ResetWording.Completed);
    }

    /// <summary>The age of an event counts from its newest proof, also when the first source files it under the old announcement.</summary>
    [Fact]
    public void A_fresh_confirmation_of_an_old_announcement_is_fresh()
    {
        var (promise, done) = (Id(0), Id(1500));
        var world = new World();
        var e = world.Round(1505, [A(promise, null, false, done)], [B(done)]).Should().ContainSingle().Subject;
        ResetNotices.Read(Codex, e, "a", "b", T.AddMinutes(1505)).Notice.EvidenceAt.Should().Be(XPost.TimeOf(done));
    }

    /// <summary>
    /// The second source keeps the row that promised the reset and adds one that dates it as done, on the same post; the first
    /// source does the same on its row, sooner or later, or fails in between. It stays one event.
    /// </summary>
    [Theory]
    [InlineData("tracker", false)]
    [InlineData("tracker", true)]
    [InlineData("catalog", false)]
    [InlineData("catalog", true)]
    [InlineData("both", false)]
    [InlineData("both", true)]
    public void A_promise_and_its_dated_completion_on_one_post_are_one_event(string first, bool listedBefore)
    {
        var post = Id(0);
        var promise = B(post, "We will reset everyone's limits tomorrow.");
        ResetClaim[] done = [promise, B(post, "Codex usage limits have been reset. Check your limits.", "observed-" + post, 600)];
        ResetClaim[] before = listedBefore ? [A(post)] : [];
        var world = new World();
        world.Round(5, before, []);
        world.Round(120, before, [promise]);
        if (first == "tracker")
            world.Round(605, [A(post, 600)], [promise]);
        if (first == "catalog")
            world.Round(605, before, done);
        foreach (var minute in new[] { 610, 640 })
            world.Round(minute, [A(post, 600)], done);
        world.Round(700, [], done);
        world.Round(1300, [A(post, 600)], done);
        var card = world.Cards.Should().ContainSingle().Subject;
        world.Stored[card].Memo.Catalog!.Wording.Should().Be(ResetWording.Completed);
    }

    /// <summary>The first source confirmed the plan and went away; then the second adds the post it had named, next to the promise.</summary>
    [Fact]
    public void The_named_confirmation_joins_the_confirmed_plan_while_the_first_source_is_away()
    {
        var (plan, done) = (Id(0), Id(1000));
        var promise = B(plan, "Reset incoming tonight.");
        var world = new World(announcements: true);
        world.Round(5, [], [], Plan(plan, 1000));
        world.Round(600, [], [promise], Plan(plan, 1000));
        world.Round(1015, [A(plan, 1000, false, done)], [promise]);
        world.Cards.Should().Equal("plan:" + plan);
        world.Round(1600, [], [promise, B(done)]);
        world.Round(2300, [A(plan, 1000, false, done)], [promise, B(done)]);
        world.Cards.Should().Equal("plan:" + plan);
        world.Stored["plan:" + plan].Memo.Catalog!.Wording.Should().Be(ResetWording.Completed);
    }

    /// <summary>The first source only related a post to the plan, which waited; its proof arrives while that source is away.</summary>
    [Fact]
    public void A_relation_that_waited_still_confirms_the_plan_when_its_proof_arrives()
    {
        var (plan, done) = (Id(0), Id(1445));
        var world = new World(announcements: true);
        world.Round(600, [], [], Plan(plan, 1440));
        world.Round(1447, [A(plan, null, false, done)], []);
        world.Holds[plan].Should().Be(ResetAssembler.HoldNotYet);
        world.Round(2045, [], [B(done)]);
        world.Round(2900, [A(plan, null, false, done)], [B(done)]);
        world.Cards.Should().Equal("plan:" + plan);
        (world.Stored["plan:" + plan].Memo.HasHappened, world.Stored[plan].Memo.Merged).Should().Be((true, true));
    }
}
