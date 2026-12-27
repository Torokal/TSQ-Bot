namespace ToroSquad.Modules.Updates.Domain.Resets;

/// <summary>A stored event of the product, as the assembler needs it.</summary>
public sealed record StoredReset(string Id, DateTimeOffset FirstSeenAt, bool IsUpdate, bool HasCard, ResetMemo Memo);

/// <summary>What was read this round. A source that could not be read (or is stale) has no claims: nothing is concluded from that.</summary>
/// <param name="Sightings">What the third source measured lately; only <see cref="ResetSightings"/> reads it.</param>
public sealed record ResetRound(IReadOnlyList<ResetClaim> Tracker, IReadOnlyList<ResetClaim> Catalog, ResetPlan? Schedule = null, IReadOnlyList<ResetSighting>? Sightings = null);

/// <summary>One event with its stable id. <paramref name="Hold"/>: why it may not be announced now (null: nothing speaks against it).</summary>
public sealed record ResetEvent(string Id, ResetMemo Memo, string? Hold);

/// <summary>
/// Joins the rows of both sources, the schedule and what is already stored into events with stable ids.
/// <list type="bullet">
/// <item>Rows belong together only through a proven relation — the same post, or a post one row lists. The same day, author
/// or a similar text never joins anything. Two rows of the first source are two events.</item>
/// <item>An event keeps its stored id, whatever later rows call it. A new one is named after the post it rests on; a planned
/// one <c>plan:&lt;post&gt;</c>.</item>
/// <item>A plan is confirmed by a row that lists its post and rests on a newer one, or by one that dates the event later than
/// the plan's own post and near its target. The clock, or a plan that is no longer listed, confirms nothing.</item>
/// <item>The first source relates posts, so its rows choose their stored event first; a row of the second source whose post
/// belongs to an event of this round is part of it and never an event of its own.</item>
/// <item>What cannot be decided is held: see the <c>Hold</c> codes below.</item>
/// </list>
/// Pure: same rows, same stored events, same clock — same answer, in any order of rows.
/// </summary>
public static class ResetAssembler
{
    public const string PlanPrefix = "plan:";
    private const string LatePrefix = "late:";
    private const string BoostPrefix = "boost:";

    /// <summary>Both sources may describe one event through different posts: the later one waits for a proven relation.</summary>
    public const string HoldDuplicate = "possible_duplicate";

    /// <summary>A plan is open and only the second source, which lists no related posts, has a new event.</summary>
    public const string HoldConfirmation = "possible_confirmation";

    /// <summary>The post announces a later reset; the row does not prove that it happened.</summary>
    public const string HoldNotYet = "planned_not_applied";

    /// <summary>Events without a shared post are possibly the same within this time.</summary>
    public static readonly TimeSpan DuplicateWithin = TimeSpan.FromHours(12);

    /// <summary>How long an event waits for the relation to an open plan.</summary>
    public static readonly TimeSpan ConfirmationWait = TimeSpan.FromHours(3);

    /// <summary>A plan nothing confirmed this long after its target is shown as unconfirmed.</summary>
    public static readonly TimeSpan PlanLapsesAfter = TimeSpan.FromHours(24);

    /// <summary>A row that rests on a post this much later than a stored event is not a new version of it.</summary>
    internal static readonly TimeSpan SameEventWithin = TimeSpan.FromHours(18);

    /// <summary>The same for an event that was only announced and whose row the first source has replaced by one that lists its post.</summary>
    internal static readonly TimeSpan MovedWithin = TimeSpan.FromHours(48);

    private static readonly TimeSpan LateMatch = TimeSpan.FromHours(1);

    /// <summary>A plan that was never confirmed is given up this long after its target; the normal retention removes it then.</summary>
    private static readonly TimeSpan PlanForgottenAfter = TimeSpan.FromDays(7);

    private sealed class Draft
    {
        public ResetClaim? Tracker;
        public ResetClaim? Catalog;
        public string? Id;
        public StoredReset? Stored;
        public HashSet<string> Posts = new(StringComparer.Ordinal);

        public ResetClaim Lead => Tracker ?? Catalog!;
        public string Primary => Lead.Post;

        /// <summary>The id a new event of this row gets.</summary>
        public string OwnId => (IsBoost ? BoostPrefix : "") + Primary;

        /// <summary>Either source saw it happen without a newer post; the other may still have only the announcement.</summary>
        public bool Late => Tracker?.Late == true || Catalog?.Late == true;

        public DateTimeOffset LateAt => (Tracker is { Late: true } ? Tracker : Catalog!).At;
        public bool IsBoost => Lead.IsBoost;
    }

    public static IReadOnlyList<ResetEvent> Assemble(ResetRound round, IReadOnlyList<StoredReset> stored, DateTimeOffset now)
    {
        // A completion that was a target when it was first read does not come true by the clock.
        var targets = stored.Select(s => s.Memo.Tracker).Where(t => t?.Ahead is not null).Select(t => (t!.Post, t.Ahead!.Value)).ToHashSet();
        var drafts = Join(Distinct(round.Tracker.Select(c => c.Late && targets.Contains((c.Post, c.At)) ? ResetRows.StillAhead(c) : c).ToList()), Distinct(round.Catalog), stored);
        var known = stored.Where(s => !s.Memo.Merged).ToDictionary(s => s.Id, StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);
        var events = new List<ResetEvent>();

        void Take(Draft draft, StoredReset? from, string id)
        {
            draft.Id = id;
            draft.Stored = from;
            used.Add(id);
        }

        IEnumerable<StoredReset> Free() => known.Values.Where(s => !used.Contains(s.Id)).OrderBy(s => s.Id, StringComparer.Ordinal);

        // A stored event of which this is a newer version: it shares a post, close in time.
        StoredReset? Older(Draft draft) => draft.IsBoost ? null : Free().FirstOrDefault(s =>
            s.Memo is { HasHappened: true, IsBoost: false } && s.Memo.Posts.Any(draft.Posts.Contains) && (XPost.TimeOf(draft.Primary) - Newest(s.Memo)).Duration() < SameEventWithin);

        // An announced event whose row the first source no longer lists: it moved the row to this newer post.
        var trackerRows = drafts.Select(d => d.Tracker?.Row).OfType<string>().ToHashSet(StringComparer.Ordinal);
        StoredReset? Moved(Draft draft) => draft.Tracker is null || draft.IsBoost ? null : Free().FirstOrDefault(s =>
            s is { IsUpdate: true, Memo: { HasHappened: true, IsBoost: false, Tracker: { } row } } && !trackerRows.Contains(row.Row) &&
            s.Memo.Posts.Any(draft.Posts.Contains) &&
            (XPost.TimeOf(draft.Primary) - Newest(s.Memo)).Duration() < (HasOccurred(s.Memo) ? SameEventWithin : MovedWithin));

        // While the second source is away: the event it announced alone, of whose post this row of the first source is about. Its
        // row would be joined to this one (Join) if it were here.
        StoredReset? Told(Draft draft) => draft.Tracker is not { } t || draft.Catalog is not null ? null : Free().FirstOrDefault(s =>
            s is { IsUpdate: true, Memo: { Tracker: null, Catalog: { IsBoost: false } c } } && t.Posts.Contains(c.Post) && t.At - c.At < SameEventWithin &&
            drafts.All(d => d == draft || d.Tracker?.Post != c.Post));

        // The event named after the row's post. One that was measured first has its name from that and is known by its rows.
        StoredReset? Named(Draft draft) => known.GetValueOrDefault(draft.OwnId) ?? (draft.IsBoost ? null : known.Values
            .Where(s => s.Id.StartsWith(ResetSightings.Prefix, StringComparison.Ordinal) && !s.Memo.IsBoost && (s.Memo.Tracker?.Post == draft.Primary || s.Memo.Catalog?.Post == draft.Primary))
            .OrderByDescending(s => Newest(s.Memo)).ThenBy(s => s.Id, StringComparer.Ordinal).FirstOrDefault());

        // 1. Rows that were seen before, an open plan completed without a new post, and the event named after the row's post.
        foreach (var draft in drafts.OrderBy(d => d.Tracker is null).ThenBy(d => d.Late).ThenBy(d => d.Primary, StringComparer.Ordinal))
        {
            var post = draft.Primary;
            if (draft.Late && Free().FirstOrDefault(s => s.Memo.IsOpenPlan && s.Memo.Plan!.Posts.Contains(post) && draft.LateAt > s.Memo.Plan.Target - DuplicateWithin) is { } fulfilled && !ToldElsewhere(fulfilled))
                Take(draft, fulfilled, fulfilled.Id);
            else if (draft.Late && Free().FirstOrDefault(s => SawTheSame(s.Memo.Tracker) || SawTheSame(s.Memo.Catalog)) is { } completed)
                Continue(completed, SameRow(draft, Free()));
            else if (SameRow(draft, Free()) is { } same && !CompletedElsewhere(same.Memo))
                Continue(same);
            else if (Named(draft) is { } named && !used.Contains(named.Id) && named.Memo.HasHappened && !(draft.Late && IsAnother(named.Memo)) &&
                     !(draft.Tracker is null && drafts.Any(d => d != draft && d.Id is null && IsRowOf(d, named.Memo) && !(draft.Late && IsPromise(d)))) && !CompletedElsewhere(named.Memo))
                Continue(named);
            else if (Told(draft) is { } told)
                Take(draft, told, told.Id);
            else if (draft.Late && (known.ContainsKey(post) || Named(draft) is not null || used.Contains(post) || drafts.Count(d => d.Primary == post) > 1))
            {
                var id = new[] { PlanPrefix + post, LatePrefix + post }.FirstOrDefault(i => !used.Contains(i) && stored.All(s => s.Id != i));
                if (id is not null)
                    Take(draft, null, id);
            }
            else if (draft is { Tracker: not null, Late: false } && (Moved(draft) ?? Older(draft)) is { } earlier && (earlier.Memo.Tracker is null || !trackerRows.Contains(earlier.Memo.Tracker.Row)))
            {
                // The first source moved its row to a newer post. This comes before the second source's rows, which may still
                // list the older post by itself.
                Take(draft, earlier, earlier.Id);
            }

            // The row's own event may only have waited, next to the announced one that it now proves to be the same: that one
            // carries on for both.
            void Continue(StoredReset own, StoredReset? sameRow = null)
            {
                if (!own.IsUpdate && (Moved(draft) ?? Told(draft) ?? sameRow) is { IsUpdate: true } announced)
                {
                    used.Add(own.Id);
                    events.Add(new ResetEvent(own.Id, new ResetMemo { Merged = true }, null));
                    own = announced;
                }

                Take(draft, own, own.Id);
            }

            // The post has a row of its own for its first reset (more than the promise of this one), or that one was seen done so
            // long before that this is the next.
            bool IsAnother(ResetMemo first) => drafts.Any(d => d != draft && d.Primary == post && !d.Late && !d.IsBoost && !IsPromise(d)) ||
                                               (HasOccurred(first) && draft.LateAt - Newest(first) > SameEventWithin);

            // A plan whose confirmation was announced by itself: that event goes on, and step 3 says so on the plan's card.
            bool ToldElsewhere(StoredReset plan) => (SameRow(draft, Free()) ?? Told(draft)) is { IsUpdate: true, Memo: var told } && !told.Posts.Any(plan.Memo.Plan!.Posts.Contains);

            // The event has moved on to another row, which is also here: its name alone does not make it this row's.
            static bool IsRowOf(Draft other, ResetMemo memo) => (other.Tracker is { } t && memo.Tracker?.Row == t.Row) || (other.Catalog is { } c && memo.Catalog?.Row == c.Row);

            // The same completion as the other source dated it, while this one is away.
            bool SawTheSame(ResetClaim? claim) => IsCompletion(draft, claim);

            // While the first source is away: this row only promised what another one now shows to have happened, in a newer post
            // of the event or by dating the same completion.
            bool CompletedElsewhere(ResetMemo memo) => draft is { Tracker: null, Late: false } && drafts.Any(d => d != draft && d.Id is null &&
                ((d.Late && (IsCompletion(d, memo.Tracker) || (IsPromise(draft) && d.Primary == post && memo.Tracker is { Late: false, Wording: ResetWording.Unclear }))) ||
                 (!IsProof(draft.Catalog) && IsProof(d.Catalog) && !d.Late && string.CompareOrdinal(d.Primary, post) > 0 && memo.Posts.Contains(d.Primary))));
        }

        // 2. Rows whose post is already part of a stored event (as its confirmation or an earlier version of the row).
        foreach (var draft in drafts.Where(d => d.Id is null && !d.IsBoost).OrderBy(d => d.Tracker is null && !IsProof(d.Catalog)))
        {
            var post = draft.Primary;
            if (Free().FirstOrDefault(s => s.Memo is { HasHappened: true, IsBoost: false } && s.Memo.Posts.Contains(post) && s.Memo.Plan?.Posts.Contains(post) != true) is { } related)
                Take(draft, related, related.Id);
        }

        // 3. Confirmation of an open plan; new versions of a stored event; what is left is a new event.
        foreach (var draft in drafts.ToList())
        {
            // Before the plan is looked for: a newer version of what waited confirms the plan just as that one would.
            if (draft.Id is null && Older(draft) is { } older)
                Take(draft, older, older.Id);
            // What waited can know the relation to the plan from the first source, also while that one is away.
            var posts = draft is { Stored: { IsUpdate: false } waited, Tracker: null } && IsProof(draft.Catalog) ? draft.Posts.Concat(waited.Memo.Posts).ToHashSet(StringComparer.Ordinal) : draft.Posts;
            var plan = Free().FirstOrDefault(s => s.Memo.IsOpenPlan && !draft.IsBoost &&
                                                 s.Memo.Plan!.Posts.Any(p => posts.Contains(p) && (p != draft.Primary || ConfirmedLater(draft, s.Memo.Plan)) &&
                                                                             // An announced event of that post is the other reset of a post that has two.
                                                                             (draft.Stored is not { IsUpdate: true } || !draft.Stored.Memo.Posts.Contains(p))));
            if (draft.Id is null)
            {
                if (plan is not null)
                    Take(draft, plan, plan.Id);
                else if (draft.Tracker is null && !draft.IsBoost && drafts.FirstOrDefault(d => d != draft && d.Id is not null && d.Catalog is null && d.Stored?.Memo.Posts.Any(draft.Posts.Contains) == true) is { } owner)
                {
                    owner.Catalog = draft.Catalog;
                    owner.Posts.UnionWith(draft.Posts);
                    drafts.Remove(draft);
                }
                else if (draft is { Tracker: null, IsBoost: false, Late: false } && drafts.Any(d => d != draft && d.Tracker is not null && (d.Posts.Contains(draft.Primary) || d.Stored?.Memo.Posts.Contains(draft.Primary) == true) &&
                                                                                                  (XPost.TimeOf(d.Primary) - XPost.TimeOf(draft.Primary)).Duration() < SameEventWithin))
                    drafts.Remove(draft); // an earlier or later post of an event that has a newer row of this source already
                else if (!used.Contains(draft.OwnId))
                    Take(draft, stored.FirstOrDefault(s => s.Id == draft.OwnId), draft.OwnId);
                else
                    drafts.Remove(draft);
            }
            else if (plan is not null)
            {
                if (draft.Stored is null or { IsUpdate: false })
                {
                    // It was held and never announced: the plan's event carries on for it.
                    if (draft.Stored is { } waiting)
                        events.Add(new ResetEvent(waiting.Id, new ResetMemo { Merged = true }, null));
                    Take(draft, plan, plan.Id);
                }
                else
                {
                    used.Add(plan.Id);
                    events.Add(new ResetEvent(plan.Id, plan.Memo with { Plan = plan.Memo.Plan! with { ConfirmedElsewhere = true } }, null));
                }
            }
        }

        // 4. The schedule: a new plan, a moved or a called-off one. A plan that is no longer listed stays as it is.
        var openPlans = Free().Where(s => s.Memo.IsOpenPlan).ToList();
        if (round.Schedule is { } schedule)
        {
            var listed = known.Values.FirstOrDefault(s => s.Memo.Plan?.Posts.Contains(schedule.Post) == true);
            // A plan nothing confirmed in time is over: a later post does not move or cancel it.
            var current = openPlans.Where(p => now <= p.Memo.Plan!.Target + PlanLapsesAfter).ToList();
            var target = listed ?? (current.Count == 1 && (schedule.Moves || schedule.CallsOff) ? current[0] : null);
            if (target is not null)
            {
                if (openPlans.Contains(target))
                {
                    var before = target.Memo.Plan!;
                    var after = schedule.CallsOff
                        ? before with { Cancelled = true, Posts = Union(before.Posts, schedule.Posts) }
                        : before with { Target = schedule.Target, Grant = schedule.Grant, Post = schedule.Post, Account = schedule.Account, Posts = Union(before.Posts, schedule.Posts) };
                    openPlans.Remove(target);
                    openPlans.Add(target with { Memo = target.Memo with { Plan = after, Posts = after.Posts, LinkPost = schedule.Post, LinkAccount = schedule.Account } });
                }
            }
            else if (!schedule.CallsOff && schedule.Target > now && !AlreadyConfirmed(schedule, known.Values, drafts) &&
                     stored.All(s => s.Id != PlanPrefix + schedule.Post) && !used.Contains(PlanPrefix + schedule.Post))
            {
                openPlans.Add(new StoredReset(PlanPrefix + schedule.Post, now, false, false,
                    new ResetMemo { Plan = schedule, Posts = schedule.Posts, LinkPost = schedule.Post, LinkAccount = schedule.Account }));
            }
        }

        events.AddRange(openPlans.Where(p => !p.Memo.IsOpenPlan || now <= p.Memo.Plan!.Target + PlanForgottenAfter).Select(p => new ResetEvent(p.Id, p.Memo, null)));
        var away = known.Values.Where(s => !used.Contains(s.Id) && s is { IsUpdate: true, Memo: { HasHappened: true, IsBoost: false } }).Select(s => s.Memo).ToList();
        var calledOff = known.Values.Concat(openPlans).Select(s => s.Memo.Plan).OfType<ResetPlan>().Where(p => p.Cancelled).ToList();
        events.AddRange(Finish(drafts.Where(d => d.Id is not null).ToList(), openPlans, calledOff, away, now));
        return events.OrderBy(e => e.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// What the second source's row of the event says about it now. Its row can rest on another post than the first source's:
    /// what an older post still promised, called off or was only thinking about says nothing about a newer one, and what a
    /// newer post promises is not the reset the first source has seen done.
    /// </summary>
    public static ResetClaim? AboutNow(ResetMemo memo)
    {
        if (memo is not { Tracker: { } tracker, Catalog: { } catalog } || catalog.Late || tracker.Post == catalog.Post)
            return memo.Catalog;
        var seenDone = tracker.Wording is ResetWording.Mostly or ResetWording.Completed;
        var moot = string.CompareOrdinal(catalog.Post, tracker.Post) < 0
            ? seenDone || catalog.Considered || catalog.Wording is ResetWording.Pending or ResetWording.Withdrawn
            : seenDone && catalog.Wording == ResetWording.Pending;
        return moot ? catalog with { Wording = ResetWording.Unclear, LaterDay = false, Considered = false } : catalog;
    }

    /// <summary>The row still names the plan's post as its source, but the second source confirms it with a newer one near the target.</summary>
    private static bool ConfirmedLater(Draft draft, ResetPlan plan) =>
        (draft.Catalog ?? draft.Stored?.Memo.Catalog) is { } c && IsProof(c) && string.CompareOrdinal(c.Post, draft.Primary) > 0 && c.At > plan.Target - DuplicateWithin;

    /// <summary>
    /// The schedule still lists a plan whose confirmation was read first: an event that lists the plan's post, rests on a newer
    /// one and is not much earlier than the target (the same post can report one reset and announce the next).
    /// </summary>
    private static bool AlreadyConfirmed(ResetPlan schedule, IEnumerable<StoredReset> known, List<Draft> drafts) =>
        known.Where(s => s.Memo is { HasHappened: true, IsBoost: false }).Select(s => (s.Memo.Posts, Lead: s.Memo.Tracker ?? s.Memo.Catalog!))
            .Concat(drafts.Where(d => !d.IsBoost).Select(d => ((IReadOnlyList<string>)[.. d.Posts], d.Lead)))
            .Any(e => e.Lead.Post != schedule.Post && e.Item1.Contains(schedule.Post) && e.Lead.At > schedule.Target - DuplicateWithin);

    /// <summary>One draft per row of the first source; each row of the second joins at most one of them, and each at most one row.</summary>
    private static List<Draft> Join(List<ResetClaim> tracker, List<ResetClaim> catalog, IReadOnlyList<StoredReset> stored)
    {
        var drafts = tracker.Select(t => new Draft { Tracker = t, Posts = [.. t.Posts] }).ToList();
        var left = catalog.ToList();
        // Both date the same completion: the second source may still list the row that promised it next to it.
        JoinWhere((t, c) => t.Late && c.Late && t.Post == c.Post && Fits(t, c));
        // The first source kept the announcement as its post; the second lists that promise and, by itself, the newer post in
        // which it happened. The proof belongs to the event, not the promise.
        JoinWhere((t, c) => c is { Late: false, Wording: ResetWording.Rolling or ResetWording.Mostly or ResetWording.Completed } && string.CompareOrdinal(c.Post, t.Post) > 0 && t.Posts.Contains(c.Post) &&
                            tracker.All(o => o.Post != c.Post) && Promised(t.Post) && Fits(t, c));
        JoinWhere((t, c) => SeenFirst(t, c) && Promised(t.Post));
        JoinWhere((t, c) => t.Post == c.Post && Fits(t, c));
        JoinWhere((t, c) => t.Posts.Any(c.Posts.Contains) && Fits(t, c));
        JoinWhere(SeenFirst);
        // A cancellation with a post of its own that the first source relates to the event: it is the newest thing said about it.
        // What is said to have happened is not taken back by it.
        foreach (var off in left.Where(c => c is { Wording: ResetWording.Withdrawn, IsBoost: false }).ToList())
        {
            if (drafts.FirstOrDefault(d => d.Posts.Contains(off.Post) && d.Tracker!.Wording is not (ResetWording.Mostly or ResetWording.Completed) &&
                                           d.Catalog is { Late: false, Wording: not (ResetWording.Mostly or ResetWording.Completed) } c && string.CompareOrdinal(c.Post, off.Post) < 0) is not { } draft)
                continue;
            draft.Catalog = off;
            draft.Posts.UnionWith(off.Posts);
            left.Remove(off);
        }

        drafts.AddRange(left.Select(c => new Draft { Catalog = c, Posts = [.. c.Posts] }));
        return drafts;

        void JoinWhere(Func<ResetClaim, ResetClaim, bool> belongs)
        {
            foreach (var row in left.ToList())
            {
                var draft = drafts.Where(d => d.Catalog is null && !row.IsBoost && belongs(d.Tracker!, row))
                    .OrderBy(d => (d.Tracker!.At - row.At).Duration()).ThenBy(d => d.Primary, StringComparer.Ordinal).FirstOrDefault();
                if (draft is null)
                    continue;
                draft.Catalog = row;
                draft.Posts.UnionWith(row.Posts);
                left.Remove(row);
            }
        }

        // A completion seen without a newer post belongs to the row that dates the same completion, not to another event of that
        // post; nor does a first reset that was done long before belong to it, unless the first source had a row of its own for
        // that one and moved it here.
        bool Fits(ResetClaim t, ResetClaim c) => c.Late ? (t.At - c.At).Duration() < LateMatch
            : !((t.Late || !WasMoved(c)) && c.Wording is ResetWording.Mostly or ResetWording.Completed && t.At - c.At > SameEventWithin);

        // The second source already saw it happen; the first still has only the announcement, unproven.
        static bool SeenFirst(ResetClaim t, ResetClaim c) => t.Post == c.Post && c.Late && !t.Late && t.Wording == ResetWording.Unclear;

        bool Promised(string post) => catalog.Any(c => c is { Late: false, Wording: ResetWording.Pending } && c.Post == post);

        bool WasMoved(ResetClaim c) => stored.Any(s => s.Memo.Catalog?.Row == c.Row && s.Memo.Tracker is { } had && tracker.All(o => o.Row != had.Row));
    }

    /// <summary>
    /// Rows of one source that rest on the same post: a reset and a banked reset announced together are one event; the same
    /// kind twice is one row twice (a completion the source dates later stays apart).
    /// </summary>
    private static List<ResetClaim> Distinct(IReadOnlyList<ResetClaim> claims)
    {
        var result = new List<ResetClaim>();
        foreach (var claim in claims.OrderBy(c => c.Row, StringComparer.Ordinal))
        {
            var at = result.FindIndex(r => r.Post == claim.Post && r.Late == claim.Late && r.IsBoost == claim.IsBoost);
            if (at < 0)
            {
                result.Add(claim);
                continue;
            }

            var first = result[at];
            if (first.IsBoost || (first.Reset == claim.Reset && first.Grant == claim.Grant))
                continue;
            result[at] = first with
            {
                Reset = first.Reset || claim.Reset,
                Grant = first.Grant || claim.Grant,
                Wording = Weaker(first.Wording, claim.Wording),
                GrantWording = !first.Grant ? claim.SaysOfGrant : !claim.Grant ? first.SaysOfGrant : Weaker(first.SaysOfGrant, claim.SaysOfGrant),
                Posts = Union(first.Posts, claim.Posts),
                Grants = first.Grants.Count > 0 ? first.Grants : claim.Grants,
                Models = first.Models.Count > 0 ? first.Models : claim.Models,
                OtherModels = first.OtherModels || claim.OtherModels,
                Audience = first.Audience.Count > 0 ? first.Audience : claim.Audience,
                WeeklyUnchanged = first.WeeklyUnchanged || claim.WeeklyUnchanged,
                Problem = first.Problem ?? claim.Problem,
            };
        }

        return result;
    }

    private static ResetWording Weaker(ResetWording a, ResetWording b) => a == ResetWording.Unclear ? b : b == ResetWording.Unclear ? a : a < b ? a : b;

    private static bool IsPromise(Draft draft) => draft is { Tracker: null, Catalog: { Late: false, Wording: ResetWording.Pending } };

    internal static bool IsProof(ResetClaim? claim) => claim?.Wording is ResetWording.Rolling or ResetWording.Mostly or ResetWording.Completed;

    private static bool IsCompletion(Draft draft, ResetClaim? claim) => claim is { Late: true } && claim.Post == draft.Primary && (claim.At - draft.LateAt).Duration() < LateMatch;

    private static StoredReset? SameRow(Draft draft, IEnumerable<StoredReset> free) =>
        free.Where(s => s.Memo.HasHappened)
            .Select(s => (Event: s,
                Tracker: draft.Tracker is { } t && s.Memo.Tracker is { } st && st.Row == t.Row,
                Catalog: draft.Catalog is { } c && s.Memo.Catalog is { } sc && sc.Row == c.Row))
            .Where(m => m.Tracker || m.Catalog)
            .OrderByDescending(m => m.Event.HasCard).ThenByDescending(m => m.Event.IsUpdate).ThenByDescending(m => m.Tracker).ThenBy(m => m.Event.Id, StringComparer.Ordinal)
            .Select(m => m.Event).FirstOrDefault();

    /// <param name="calledOff">Plans that were cancelled: the row of such a post is not a reset either, unless something proves it.</param>
    /// <param name="away">Announced events none of this round's rows belong to: their source may just not have been read.</param>
    private static List<ResetEvent> Finish(List<Draft> drafts, List<StoredReset> openPlans, List<ResetPlan> calledOff, List<ResetMemo> away, DateTimeOffset now)
    {
        // A row belongs to one event: what another event claims this round is no longer part of what is stored here.
        var trackerRows = drafts.Select(d => d.Tracker?.Row).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var catalogRows = drafts.Select(d => d.Catalog?.Row).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var plans = openPlans.Where(p => p.Memo.IsOpenPlan).Select(p => p.Memo.Plan!).ToList();
        var results = new List<(Draft Draft, ResetMemo Memo, string? Hold)>();
        foreach (var draft in drafts)
        {
            var before = draft.Stored?.Memo;
            var tracker = draft.Tracker ?? (before?.Tracker is { } t && !trackerRows.Contains(t.Row) ? t : null);
            var catalog = draft.Catalog ?? (before?.Catalog is { } c && !catalogRows.Contains(c.Row) ? c : null);
            var lead = tracker ?? catalog!;
            var keepLink = draft.Stored is { HasCard: true } && before is { HasHappened: true, LinkPost.Length: > 0 };
            var memo = new ResetMemo
            {
                Tracker = tracker,
                Catalog = catalog,
                Plan = before?.Plan,
                Sighting = before?.Sighting,
                Posts = Union(before?.Posts ?? [], draft.Posts),
                LinkPost = keepLink ? before!.LinkPost : lead.Post,
                LinkAccount = keepLink ? before!.LinkAccount : lead.Account,
            };
            var announced = draft.Stored is { IsUpdate: true };
            string? hold = null;
            if (tracker?.Late != true && catalog?.Late != true && !ProvenNow(memo) && (announced ? plans : plans.Concat(calledOff)).Any(p => p.Posts.Contains(lead.Post)))
                hold = HoldNotYet;
            else if (!announced && tracker is null && !draft.IsBoost && plans.Any(p => now <= p.Target + PlanLapsesAfter && !p.Posts.Contains(lead.Post)) &&
                     now - (draft.Stored?.FirstSeenAt ?? now) < ConfirmationWait)
                hold = HoldConfirmation;
            results.Add((draft, memo, hold));
        }

        for (var i = 0; i < results.Count; i++)
        {
            var (draft, memo, hold) = results[i];
            if (hold is not null || draft.IsBoost || draft.Stored is { IsUpdate: true } || !Announceable(memo) || (memo.Tracker is null) == (memo.Catalog is null))
                continue;
            // An event only one source has, next to one only the other has: the one with a card stays, also while its source
            // is away; of two new ones the second source's row (it carries the deadlines) goes first.
            if (away.Any(o => MayBeTheSame(o, memo)) ||
                results.Any(o => o.Draft != draft && o.Hold is null && !o.Draft.IsBoost && MayBeTheSame(o.Memo, memo) && (o.Draft.Stored is { IsUpdate: true } || memo.Catalog is null)))
                results[i] = (draft, memo, HoldDuplicate);
        }

        return results.Select(r => new ResetEvent(r.Draft.Id!, r.Memo, r.Hold)).ToList();
    }

    private static bool MayBeTheSame(ResetMemo other, ResetMemo memo) =>
        Announceable(other) && (other.Tracker is null) != (memo.Tracker is null) && (other.Tracker is null) != (other.Catalog is null) &&
        SharesKind(other, memo) && Times(other).Any(o => Times(memo).Any(t => (o - t).Duration() <= DuplicateWithin));

    /// <summary>Nothing about the row itself keeps it from being announced (<see cref="ResetNotices"/> holds or excludes the others).</summary>
    private static bool Announceable(ResetMemo memo) => (memo.Tracker?.Problem ?? memo.Catalog?.Problem) is null &&
        (memo.Tracker is not null ? memo.Catalog is not { Considered: true }
            : memo.Catalog is { NamesProduct: true, Considered: false, Wording: not (ResetWording.Pending or ResetWording.Withdrawn) } and not { Wording: ResetWording.Unclear, Unreviewed: true });

    /// <summary>Said to be done, or measured.</summary>
    private static bool HasOccurred(ResetMemo memo) => memo.Sighting is not null ||
        memo.Tracker?.Wording is ResetWording.Mostly or ResetWording.Completed || memo.Catalog?.Wording is ResetWording.Mostly or ResetWording.Completed;

    /// <summary>Something says that it is under way or done, not only announced.</summary>
    private static bool ProvenNow(ResetMemo memo) => memo.Sighting is not null || AnnouncedAsHappening(memo);

    /// <summary>The same, said by a source of announcements (a measurement does not count).</summary>
    internal static bool AnnouncedAsHappening(ResetMemo memo) => AboutNow(memo)?.Wording switch
    {
        ResetWording.Rolling or ResetWording.Mostly or ResetWording.Completed => true,
        ResetWording.Pending => false,
        _ => memo.Tracker?.Wording is ResetWording.Mostly or ResetWording.Completed,
    };

    private static bool SharesKind(ResetMemo a, ResetMemo b)
    {
        var (x, y) = (a.Tracker ?? a.Catalog!, b.Tracker ?? b.Catalog!);
        return (x.Reset && y.Reset) || (x.Grant && y.Grant);
    }

    /// <summary>When it was announced and, if it was measured, when it happened: a later post about it does not move that.</summary>
    private static DateTimeOffset[] Times(ResetMemo memo)
    {
        var told = (memo.Tracker ?? memo.Catalog!).At;
        return memo.Sighting is { At: var measured } ? [told < measured ? told : measured, measured] : [told];
    }

    private static DateTimeOffset Newest(ResetMemo memo) => new[] { memo.Tracker?.At, memo.Catalog?.At, memo.Sighting?.At, memo.LinkPost.Length > 0 ? XPost.TimeOf(memo.LinkPost) : null }.Max() ?? default;

    /// <summary>Every related post, oldest first; of more than <see cref="ResetMemo.MaxPosts"/> the newest are kept.</summary>
    internal static List<string> Union(IEnumerable<string> a, IEnumerable<string> b) =>
        a.Concat(b).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).TakeLast(ResetMemo.MaxPosts).ToList();
}
