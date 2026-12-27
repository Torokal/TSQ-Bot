using System.Text;
using System.Text.Json;
using ToroSquad.Modules.Updates.Domain;
using ToroSquad.Modules.Updates.Domain.Resets;
using ToroSquad.Modules.Updates.Providers;
using ToroSquad.Tests.Support;

namespace ToroSquad.Tests.Unit;

/// <summary>
/// Resets the third source measured: which of its rows count, and to which event they belong over many rounds in any order.
/// Pure domain, no network, no database.
/// </summary>
public sealed class AiResetSightingTests
{
    private static readonly DateTimeOffset T = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly ResetProduct Codex = ResetProducts.Codex;

    private static string Iso(double minutes) => T.AddMinutes(minutes).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    private static string Id(double minutes, int n = 1) => AiResetServer.PostId(T.AddMinutes(minutes), n);

    private static ResetClaim Tracked(string post, double? completed = null) =>
        ResetRows.FromTracker(new TrackerRow("reset", AiResetServer.PostUrl("OpenAI", post), [], completed is { } c ? Iso(c) : null, null, false), Codex, T.AddDays(30), out _)!;

    private static ResetClaim Listed(string post, string note, double? date = null) =>
        ResetRows.FromCatalog(new CatalogRow(post, Iso(date ?? (XPost.TimeOf(post) - T).TotalMinutes), "reset", null, note, AiResetServer.PostUrl("thsottiaux", post), "curated", null, null, null, [], []),
            Codex, false, T.AddDays(30), out _)!;

    private static ResetSighting Seen(double minutes, string post = "") => new() { At = T.AddMinutes(minutes), Post = post, Account = post.Length > 0 ? "thsottiaux" : "" };

    /// <summary>
    /// Rounds as the provider and the planner do them: what one decided is stored for the next, as JSON. What the baseline round
    /// saw gets no card; a card is only corrected by a reading that is not held.
    /// </summary>
    private sealed class World
    {
        private readonly HashSet<string> _history = [];
        private double _now;

        public Dictionary<string, StoredReset> Stored { get; } = [];

        /// <summary>What each card shows now.</summary>
        public Dictionary<string, UpdateNotice> Shown { get; } = [];

        public int Changes { get; private set; }

        public IReadOnlyList<ResetEvent> Round(double minutes, ResetClaim[] a, ResetClaim[] b, ResetSighting[] seen, bool baseline = false, ResetPlan? plan = null)
        {
            _now = minutes;
            var now = T.AddMinutes(minutes);
            var events = ResetSightings.Assemble(Codex, new ResetRound(a, b, plan, seen), Stored.Values.ToList(), now);
            events.Select(e => e.Id).Should().OnlyHaveUniqueItems();
            foreach (var e in events)
            {
                var reading = ResetNotices.Read(Codex, e, "a", "b", now, "m");
                Stored.TryGetValue(e.Id, out var before);
                if (before is null && baseline)
                    _history.Add(e.Id);
                var valid = reading.Hold is null && reading.Excluded is null;
                var carded = before?.HasCard == true;
                if (valid && (carded || (reading.Notice.State == NoticeState.Active && !_history.Contains(e.Id))))
                {
                    if (carded && Shown[e.Id].Fingerprint != reading.Notice.Fingerprint)
                        Changes++;
                    Shown[e.Id] = reading.Notice;
                    carded = true;
                }

                var memo = JsonSerializer.Deserialize<ResetMemo>(JsonSerializer.Serialize(e.Memo))!;
                Stored[e.Id] = new StoredReset(e.Id, before?.FirstSeenAt ?? now, carded || valid, carded, memo);
            }

            return events;
        }

        /// <summary>The same answers for some hours more: nothing may move.</summary>
        public void Stays(ResetClaim[] a, ResetClaim[] b, ResetSighting[] seen, ResetPlan? plan = null)
        {
            var (cards, changes) = (Cards.ToList(), Changes);
            for (var i = 0; i < 12; i++)
                Round(_now + (i < 6 ? 5 : 90), a, b, seen, plan: plan);
            Cards.Should().Equal(cards);
            Changes.Should().Be(changes, "the same answers change no card");
        }

        public IEnumerable<string> Cards => Stored.Values.Where(s => s.HasCard).Select(s => s.Id).Order(StringComparer.Ordinal);
    }

    private const double Day = 24 * 60;

    private static string SeenId(double minutes) => ResetSightings.IdOf(Seen(minutes));

    // ---- reading ------------------------------------------------------------------------------------------------------------------

    private static MonitorRow Row => new("reset", "reset", AiResetServer.PostUrl("thsottiaux", Id(0)), "announced", "reset_observed", Iso(10), "global", true, false, false);

    [Fact]
    public void A_measured_row_gives_its_time_and_its_post_and_nothing_else()
    {
        ResetRows.FromMonitor(Row, Codex, T.AddHours(1), out var issue).Should().Be(new ResetSighting { At = T.AddMinutes(10), Post = Id(0), Account = "thsottiaux" });
        issue.Should().Be(ResetRowIssue.None);
        ResetRows.FromMonitor(Row with { Url = null, Scope = null }, Codex, T.AddHours(1), out _).Should().Be(new ResetSighting { At = T.AddMinutes(10) });
    }

    [Fact]
    public void A_row_that_is_no_measured_reset_of_everybody_is_not_read_as_one()
    {
        foreach (var other in new[]
                 {
                     Row with { Type = "banked" }, Row with { Group = "banked" }, Row with { State = "scheduled" }, Row with { State = null }, Row with { Observation = null },
                     Row with { Observation = "observed" }, Row with { Confirmed = false }, Row with { Preview = true }, Row with { BankedGrant = true },
                 })
        {
            ResetRows.FromMonitor(other, Codex, T.AddHours(1), out var issue).Should().BeNull();
            issue.Should().Be(ResetRowIssue.NotAReset, "that is no fault of the row");
        }

        foreach (var (broken, why) in new[]
                 {
                     (Row with { Scope = "plus" }, ResetRowIssue.Malformed), (Row with { ObservedAt = null }, ResetRowIssue.Malformed), (Row with { ObservedAt = "yesterday" }, ResetRowIssue.Malformed),
                     (Row with { ObservedAt = Iso(600) }, ResetRowIssue.Malformed), (Row with { Url = "https://evil.example/" }, ResetRowIssue.Malformed),
                     (Row with { Url = AiResetServer.PostUrl("somebodyelse", Id(0)) }, ResetRowIssue.UnknownAccount),
                 })
        {
            ResetRows.FromMonitor(broken, Codex, T.AddHours(1), out var issue).Should().BeNull();
            issue.Should().Be(why);
        }
    }

    [Fact]
    public void A_document_is_read_row_by_row()
    {
        static AiResetParse<AiResetMonitorAnswer> Read(string json) => AiResetParser.Monitor(Encoding.UTF8.GetBytes(json));

        var answer = Read("""
            {"updated_at":"2026-11-02T12:00:00.123Z","events":[
              {"type":"reset","group":"reset","url":null,"announcement_state":"announced","observation_result":"reset_observed","observed_at":"2026-11-02T11:00:00Z","scope":"global","confirmed":true,"preview":false,"banked_grant":false},
              {"type":"reset","url":5}, 7, null, {"type":"reset","confirmed":"true","banked_grant":1}
            ]}
            """).Value!;
        answer.UpdatedAt.Should().Be(new DateTimeOffset(2026, 11, 2, 12, 0, 0, 123, TimeSpan.Zero));
        answer.Unreadable.Should().Be(3);
        answer.Rows.Should().HaveCount(2);
        answer.Rows[0].Should().Be(new MonitorRow("reset", "reset", null, "announced", "reset_observed", "2026-11-02T11:00:00Z", "global", true, false, false));
        answer.Rows[1].Confirmed.Should().BeFalse("only true is true");
        foreach (var broken in new[] { "[]", "{}", "{\"events\":{}}", "{\"events\":null}", "nonsense" })
            Read(broken).Value.Should().BeNull();
    }

    // ---- which event --------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_measurement_alone_is_an_event_named_after_its_time_that_stays_the_same_when_the_source_corrects_the_time()
    {
        var world = new World();
        world.Round(5, [], [], [Seen(0)]).Should().ContainSingle().Which.Id.Should().Be("seen:" + T.ToUnixTimeSeconds());
        world.Round(10, [], [], [Seen(3)]).Should().ContainSingle().Which.Memo.Sighting!.At.Should().Be(T, "what a card shows does not move with it");
        world.Round(15, [], [], []).Should().BeEmpty();
        world.Round(20, [], [], [Seen(0), Seen(1, Id(-60))]).Should().ContainSingle();
        world.Cards.Should().ContainSingle();
    }

    /// <summary>Every order in which the two sources and the measurement can arrive, with sources that go away and come back in between.</summary>
    [Fact]
    public void One_reset_is_one_card_in_every_order_and_through_every_gap()
    {
        var post = Id(20);
        var (a, b, m) = (Tracked(post, 20), Listed(post, "We have reset everyone's limits."), Seen(0, Id(-1400)));
        foreach (var order in new[] { "abm", "amb", "bam", "bma", "mab", "mba" })
        {
            for (var gaps = 0; gaps < 8; gaps++)
            {
                var world = new World();
                for (var round = 0; round < 9; round++)
                {
                    // One source more from round to round; from the fourth on each may be away in every other one.
                    bool Here(char source) => order.IndexOf(source) <= round && (round < 4 || round % 2 == 0 || (gaps >> "abm".IndexOf(source) & 1) == 0);
                    world.Round(25 + (round * 5), Here('a') ? [a] : [], Here('b') ? [b] : [], Here('m') ? [m] : []);
                    world.Cards.Should().HaveCount(1, "order {0}, gaps {1}, round {2}", order, gaps, round);
                }

                var card = world.Stored.Values.Single(s => s.HasCard);
                card.Id.Should().Be(order[0] == 'm' ? ResetSightings.IdOf(m) : post);
                var notice = world.Shown[card.Id];
                notice.Offers.Should().ContainSingle().Which.Stage.Should().Be(NoticeStage.Completed);
                notice.Via.Should().Equal("a", "b");
                notice.MeasuredAt.Should().BeNull();
                card.Memo.LinkPost.Should().Be(post);
            }
        }
    }

    [Theory]
    [InlineData(5, true)]
    [InlineData(119, true)]
    [InlineData(121, false)]
    public void An_announcement_that_does_not_say_whether_it_happened_belongs_to_a_measurement_shortly_before_it(int after, bool same)
    {
        var world = new World();
        world.Round(2, [], [], [Seen(0)]);
        world.Round(after + 1, [Tracked(Id(after))], [], [Seen(0)]);
        world.Round(after + 6, [Tracked(Id(after))], [], [Seen(0)]);
        world.Cards.Should().HaveCount(same ? 1 : 2);
    }

    [Fact]
    public void A_promise_of_the_next_reset_right_after_a_measured_one_is_neither_its_announcement_nor_a_card()
    {
        var world = new World();
        world.Round(2, [], [], [Seen(0)]);
        var promise = Listed(Id(10), "We will reset everyone's limits again tomorrow.");
        world.Round(12, [], [promise], [Seen(0)]);
        world.Round(17, [Tracked(Id(10))], [promise], [Seen(0)]);
        world.Cards.Should().Equal(ResetSightings.IdOf(Seen(0)));
        world.Stored[ResetSightings.IdOf(Seen(0))].Memo.HasRows.Should().BeFalse();

        // It happens: measured a day later, filed under that promise.
        world.Round(1452, [Tracked(Id(10))], [promise], [Seen(0), Seen(1450, Id(10))]);
        world.Cards.Should().HaveCount(2);
    }

    [Fact]
    public void A_banked_reset_is_not_the_reset_that_was_measured()
    {
        var world = new World();
        world.Round(2, [], [], [Seen(0)]);
        var grant = ResetRows.FromTracker(new TrackerRow("banked", AiResetServer.PostUrl("OpenAI", Id(5)), [], Iso(5), null, false), Codex, T.AddDays(30), out _)!;
        world.Round(7, [grant], [], [Seen(0)]);
        world.Cards.Should().HaveCount(2);
        world.Stored[Id(5)].Memo.Sighting.Should().BeNull();
    }

    [Fact]
    public void An_announcement_taken_back_after_it_was_measured_does_not_call_the_reset_off()
    {
        var world = new World();
        world.Round(2, [], [Listed(Id(0), "We are going to reset the limits.")], []);
        world.Round(12, [], [Listed(Id(0), "The reset is cancelled.")], [Seen(10, Id(0))]);
        world.Stays([], [Listed(Id(0), "The reset is cancelled.")], [Seen(10, Id(0))]);
        world.Shown.Should().ContainSingle().Which.Value.Should().Match<UpdateNotice>(n => n.State == NoticeState.Active && n.MeasuredAt == T.AddMinutes(10));
    }

    // ---- what the review found -----------------------------------------------------------------------------------------------------

    [Fact]
    public void An_unproven_announcement_takes_one_measurement_and_leaves_the_next_days_to_a_card_of_its_own()
    {
        var world = new World();
        ResetClaim[] a = [Tracked(Id(0))];
        world.Round(1, a, [], []);
        world.Round(8, a, [], [Seen(6, Id(0))]);
        world.Round(Day, a, [], [Seen(6, Id(0)), Seen(Day - 9, Id(0))]);
        world.Stays(a, [], [Seen(6, Id(0)), Seen(Day - 9, Id(0))]);
        world.Cards.Should().Equal(Id(0), SeenId(Day - 9));
        world.Shown[Id(0)].MeasuredAt.Should().Be(T.AddMinutes(6));
        world.Shown[SeenId(Day - 9)].MeasuredAt.Should().Be(T.AddMinutes(Day - 9));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_measurement_of_an_announced_reset_stays_known_when_the_first_source_moves_its_row(bool both)
    {
        var world = new World();
        var (post, followUp) = (Id(0), Id(14.6 * 60));
        ResetClaim[] b = both ? [Listed(post, "The reset has mostly propagated.")] : [];
        world.Round(5, [Tracked(post, 0)], b, []);
        world.Round(10, [Tracked(post, 0)], b, [Seen(-1, Id(-190))]);
        world.Changes.Should().Be(0, "the announcement says more than the measurement");
        var moved = ResetRows.FromTracker(new TrackerRow("reset", AiResetServer.PostUrl("OpenAI", followUp), [AiResetServer.PostUrl("OpenAI", post)], Iso(14.6 * 60), null, false), Codex, T.AddDays(30), out _)!;
        world.Round((14.6 * 60) + 5, [moved], b, [Seen(-1, Id(-190))]);
        world.Stays([moved], b, [Seen(-1, Id(-190))]);
        world.Cards.Should().Equal(post);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_next_reset_dated_on_the_post_of_a_measured_one_is_another_event(bool measured)
    {
        var world = new World();
        world.Round(2, [], [], [Seen(0)]);
        world.Round(25, [Tracked(Id(20), 20)], [], [Seen(0)]);
        world.Cards.Should().Equal(SeenId(0));

        ResetSighting[] seen = measured ? [Seen(0), Seen(Day)] : [Seen(0)];
        world.Round(Day + 5, [Tracked(Id(20), 20)], [], seen);
        world.Round(Day + 15, [Tracked(Id(20), Day + 10)], [], seen);
        world.Stays([Tracked(Id(20), Day + 10)], [], seen);
        world.Cards.Should().HaveCount(2);
        world.Shown[SeenId(0)].Offers.Single().At.Should().NotBe(T.AddMinutes(Day + 10));
        var second = world.Shown.Single(s => s.Key != SeenId(0));
        second.Value.Offers.Single().Should().Match<NoticeOffer>(o => o.Stage == NoticeStage.Completed && o.At == T.AddMinutes(Day + 10));
        second.Value.MeasuredAt.Should().BeNull();
    }

    [Fact]
    public void The_next_days_announcement_goes_to_the_next_days_measurement_and_not_to_an_unproven_one_that_was_measured()
    {
        var world = new World();
        var (first, second) = (Id(0), Id(Day + 6));
        world.Round(1, [Tracked(first)], [], []);
        world.Round(8, [Tracked(first)], [], [Seen(6)]);
        world.Round(Day - 10, [Tracked(first)], [], [Seen(6), Seen(Day - 15)]);
        var moved = ResetRows.FromTracker(new TrackerRow("reset", AiResetServer.PostUrl("OpenAI", second), [AiResetServer.PostUrl("OpenAI", first)], Iso(Day + 6), null, false), Codex, T.AddDays(30), out _)!;
        world.Round(Day + 10, [moved], [], [Seen(6), Seen(Day - 15)]);
        world.Stays([moved], [], [Seen(6), Seen(Day - 15)]);
        world.Cards.Should().Equal(first, SeenId(Day - 15));
        world.Shown[first].MeasuredAt.Should().Be(T.AddMinutes(6));
        world.Shown[SeenId(Day - 15)].Offers.Single().Stage.Should().Be(NoticeStage.Completed);
    }

    [Fact]
    public void The_confirmation_of_a_reset_measured_long_after_its_announcement_goes_to_its_card()
    {
        var world = new World();
        var (promise, done) = (Id(-30 * 60), Id(20));
        world.Round(-1790, [Tracked(promise)], [], []);
        world.Round(5, [Tracked(promise)], [], [Seen(0, promise)]);
        world.Cards.Should().Equal(promise);
        var moved = ResetRows.FromTracker(new TrackerRow("reset", AiResetServer.PostUrl("OpenAI", done), [AiResetServer.PostUrl("OpenAI", promise)], Iso(20), null, false), Codex, T.AddDays(30), out _)!;
        world.Round(25, [moved], [], [Seen(0, promise)]);
        world.Stays([moved], [], [Seen(0, promise)]);
        world.Shown.Should().ContainSingle().Which.Value.Offers.Single().Stage.Should().Be(NoticeStage.Completed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_reset_measured_after_it_was_called_off_is_shown(bool hadACard)
    {
        var world = new World();
        ResetClaim[] a = hadACard ? [Tracked(Id(0))] : [];
        if (hadACard)
            world.Round(1, a, [Listed(Id(0), "We are going to reset the limits.")], []);
        ResetClaim[] off = [Listed(Id(0), "The reset is cancelled.")];
        world.Round(60, a, off, []);
        world.Shown.Values.Should().OnlyContain(n => n.State == NoticeState.Withdrawn).And.HaveCount(hadACard ? 1 : 0);
        world.Round(365, a, off, [Seen(360, Id(0))]);
        world.Stays(a, off, [Seen(360, Id(0))]);
        world.Shown.Should().ContainSingle().Which.Value.Should().Match<UpdateNotice>(n => n.State == NoticeState.Active && n.MeasuredAt == T.AddMinutes(360));
    }

    [Theory]
    [InlineData(900)]
    [InlineData(1070)]
    public void A_reset_that_came_many_hours_after_its_announcement_is_measured_on_the_same_card(double measured)
    {
        var world = new World();
        ResetClaim[] soon = [Listed(Id(0), "We will reset the limits soon.")];
        world.Round(1, [Tracked(Id(0))], soon, []);
        world.Round(measured + 5, [Tracked(Id(0))], soon, [Seen(measured)]);
        world.Round(measured + 35, [Tracked(Id(0), measured + 30)], soon, [Seen(measured)]);
        world.Stays([Tracked(Id(0), measured + 30)], soon, [Seen(measured)]);
        world.Shown.Should().ContainSingle().Which.Value.Offers.Single().Stage.Should().Be(NoticeStage.Completed);
    }

    [Theory]
    [InlineData(60)]
    [InlineData(-10)]
    public void An_announcement_that_was_history_when_the_product_was_turned_on_stays_history_when_it_is_measured(int measured)
    {
        var world = new World();
        ResetClaim[] a = [Tracked(Id(-60))];
        world.Round(0, a, [], [], baseline: true);
        world.Round(65, a, [], [Seen(measured)]);
        world.Stays(a, [], [Seen(measured)]);
        world.Stays([Tracked(Id(-60), measured + 5)], [], [Seen(measured)]);
        world.Cards.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_other_sources_word_that_a_measured_reset_is_done_reaches_its_card_from_another_post(bool measuredFirst)
    {
        var world = new World();
        ResetClaim[] a = [Tracked(Id(measuredFirst ? 5 : -60))];
        ResetClaim[] b = [Listed(Id(20), "We have reset everyone's limits.")];
        if (measuredFirst)
            world.Round(2, [], [], [Seen(0)]);
        else
            world.Round(-55, a, [], []);
        world.Round(10, a, [], [Seen(0)]);
        world.Cards.Should().ContainSingle();
        world.Shown.Values.Single().MeasuredAt.Should().Be(T);
        world.Round(25, a, b, [Seen(0)]);
        world.Round(30, a, b, [Seen(0)]);
        world.Stays(a, b, [Seen(0)]);
        world.Shown.Should().ContainSingle().Which.Value.Should().Match<UpdateNotice>(n => n.MeasuredAt == null && n.Offers.Single().Stage == NoticeStage.Completed);
        world.Stays([], b, [Seen(0)]);
        world.Stays(a, [], [Seen(0)]);
    }

    [Fact]
    public void The_next_plan_of_a_measured_plans_post_does_not_take_its_card_over()
    {
        static ResetPlan Plan(double target) => new() { Post = Id(-600), Account = "thsottiaux", Posts = [Id(-600)], Target = T.AddMinutes(target) };

        var world = new World();
        world.Round(-590, [], [], [], plan: Plan(90));
        world.Round(5, [], [], [Seen(0, Id(-600))], plan: Plan(90));
        world.Shown.Should().ContainSingle().Which.Value.MeasuredAt.Should().Be(T);
        world.Round(10, [], [], [Seen(0, Id(-600))], plan: Plan(90 + Day));
        world.Stays([], [], [Seen(0, Id(-600))], Plan(90 + Day));
        world.Shown.Should().ContainSingle().Which.Value.MeasuredAt.Should().Be(T);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_banked_reset_the_second_source_lists_without_its_kind_is_not_the_reset_that_was_measured(bool grantFirst)
    {
        var world = new World();
        var post = Id(grantFirst ? -300 : 20);
        ResetClaim[] a = [ResetRows.FromTracker(new TrackerRow("banked", AiResetServer.PostUrl("OpenAI", post), [], (XPost.TimeOf(post)).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture), null, false), Codex, T.AddDays(30), out _)!];
        ResetClaim[] b =
        [
            ResetRows.FromCatalog(new CatalogRow(post, Iso((XPost.TimeOf(post) - T).TotalMinutes), "reset", null, "Something extra has been added for everyone.", AiResetServer.PostUrl("thsottiaux", post), "curated", null, null, null, [], []),
                Codex, false, T.AddDays(30), out _)!,
        ];
        if (grantFirst)
            world.Round(-295, a, b, []);
        world.Round(2, grantFirst ? a : [], grantFirst ? b : [], [Seen(0)]);
        world.Round(25, a, b, [Seen(0)]);
        world.Stays(a, b, [Seen(0)]);
        world.Cards.Should().HaveCount(2);
        world.Shown[SeenId(0)].Offers.Should().ContainSingle().Which.Kind.Should().Be(NoticeOfferKind.Reset);
    }

    // ---- made-up weeks -------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Weeks of resets with the distances of the real record (at least 23.8 hours apart, announced as done within 51 minutes),
    /// listed late, by one source or both, through one post or two, related to the one before or not, measured or not and
    /// filed under any post, with sources that are away every now and then: a reset is one card, and a card says what is known.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void In_any_week_a_reset_is_one_card(int part)
    {
        for (var seed = part * 1000; seed < (part * 1000) + 150; seed++)
            Week(seed);
    }

    private static void Week(int seed)
    {
        var random = new Random(seed);
        double Between(double from, double to) => from + (random.NextDouble() * (to - from));
        bool Chance(double of) => random.NextDouble() < of;

        var (a, b, m) = (new List<(double From, ResetClaim Row, double Until)>(), new List<(double From, ResetClaim Row)>(), new List<(double From, ResetSighting Row)>());
        var (at, before, moved) = (0.0, Id(-3000), false);
        var resets = new List<(double At, bool Measured, bool Done)>();
        for (var k = 0; k < 4; k++, at += Between(23.8 * 60, 31 * 60))
        {
            var done = at + Between(-40, 51);
            var (post, other) = (Id(done, 2 * k), Id(at + Between(-40, 51), (2 * k) + 1));
            var shape = random.Next(6);
            string[] related = !moved && Chance(0.4) ? [before] : [];
            ResetClaim Row(string of, bool completed, string[] posts) => ResetRows.FromTracker(
                new TrackerRow("reset", AiResetServer.PostUrl("OpenAI", of), posts.Select(p => AiResetServer.PostUrl("OpenAI", p)).ToList(), completed ? XPost.TimeOf(of).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture) : null, null, false),
                Codex, T.AddDays(30), out _)!;
            double Late(string of) => (XPost.TimeOf(of) - T).TotalMinutes + Between(1, Chance(0.7) ? 40 : 300);
            var measured = Chance(0.8);
            moved = measured && (shape is 0 or 2 or 3) && Chance(0.3);
            if (shape is 0 or 2 or 3)
            {
                // The first source replaces its row by one of a later post, which lists the first.
                var (from, until, later) = (Late(post), moved ? at + Between(400, 17 * 60) : double.MaxValue, moved ? Id(at + Between(360, 390), 50 + k) : post);
                if (moved && Chance(0.6))
                    later = Id(until - 5, 50 + k);
                a.Add((from, Row(post, true, related), until));
                if (moved)
                    a.Add((until, Row(later, true, [.. related, post]), double.MaxValue));
            }

            if (shape is 1 or 2 or 4)
                b.Add((Late(post), Listed(post, "We have reset everyone's limits.")));
            if (shape is 3)
                b.Add((Late(other), Listed(other, "We have reset everyone's limits.")));
            if (shape is 4 or 5)
                a.Add((Late(other), Row(other, false, related), double.MaxValue));
            if (measured)
                m.Add((at + Between(1, Chance(0.8) ? 10 : 200), Seen(at, random.Next(4) switch { 0 => before, 1 => post, 2 => Id(at - 200, 90 + k), _ => "" })));
            resets.Add((at, measured, shape != 5));
            before = post;
        }

        var world = new World();
        for (var now = 0.0; now < at + 600; now += 20)
        {
            bool Here() => !Chance(0.12);
            world.Round(now, Here() ? [.. a.Where(r => r.From <= now && now < r.Until).Select(r => r.Row)] : [], Here() ? [.. b.Where(r => r.From <= now).Select(r => r.Row)] : [],
                Here() ? [.. m.Where(r => r.From <= now).Select(r => r.Row)] : []);
        }

        world.Stays([.. a.Where(r => r.Until == double.MaxValue).Select(r => r.Row)], [.. b.Select(r => r.Row)], [.. m.Select(r => r.Row)]);
        world.Cards.Should().HaveCount(resets.Count, "seed {0}", seed);
        world.Changes.Should().BeLessThanOrEqualTo(resets.Count * 3, "seed {0}", seed);
        foreach (var reset in resets.Where(r => r.Measured))
        {
            var card = world.Stored.Values.Where(s => s.HasCard && s.Memo.Sighting?.At == T.AddMinutes(reset.At)).Should().ContainSingle("seed {0}", seed).Subject;
            world.Shown[card.Id].Offers.Single().Stage.Should().Be(reset.Done ? NoticeStage.Completed : NoticeStage.RollingOut, "seed {0}, {1}", seed, card.Id);
        }
    }
}
