namespace ToroSquad.Modules.Updates.Domain.Resets;

/// <summary>
/// Adds the resets the third source measured to the events of the two sources of announcements, so a reset that nobody has
/// announced as done yet still becomes one card — and stays one card when the announcement follows.
/// <list type="bullet">
/// <item>A measurement has no post of its own (the source files it under the post that promised the reset, which can promise
/// several), so unlike announcements it is matched by time: two resets were never announced less than 23.8 hours apart, and
/// every measured one was announced as done within 51 minutes (record of 2026-10 to 2026-12). <see cref="SameWithin"/> lies
/// between the two.</item>
/// <item>A reset that was already announced as done only remembers it. One that was only announced is proven by it. An open
/// plan near its target is fulfilled by it. Otherwise it is an event of its own, named after its time. An event has one
/// measurement at most: the next one is the next reset, whatever post it is filed under.</item>
/// <item>The announcement that follows continues the measured event if that has a card; if it has none, the announcement
/// is the event.</item>
/// </list>
/// Pure, like <see cref="ResetAssembler"/>, which never sees an event that rests on a measurement alone.
/// </summary>
public static class ResetSightings
{
    public const string Prefix = "seen:";

    /// <summary>A measurement and an announcement this close to each other are the same reset.</summary>
    public static readonly TimeSpan SameWithin = ResetAssembler.DuplicateWithin;

    /// <summary>An announcement that does not say whether the reset happened is about the one measured this shortly before it.</summary>
    public static readonly TimeSpan ToldWithin = TimeSpan.FromHours(2);

    /// <summary>Older measurements are not looked at: they are neither news nor needed to recognize anything.</summary>
    public static readonly TimeSpan LooksBack = TimeSpan.FromHours(48);

    public static IReadOnlyList<ResetEvent> Assemble(ResetProduct product, ResetRound round, IReadOnlyList<StoredReset> stored, DateTimeOffset now)
    {
        var seen = stored.Where(s => s.Memo is { Merged: false, Sighting: not null }).ToList();
        // An event that rests on a measurement alone is only a name that is taken.
        var announced = stored.Select(s => s.Memo is { Merged: false, HasRows: false, Sighting: not null } ? s with { Memo = new ResetMemo { Merged = true } } : s).ToList();
        // The calendar still lists a plan that was measured as done.
        var schedule = round.Schedule is { } listed && seen.Any(s => Fulfils(s.Memo.Sighting!, listed)) ? null : round.Schedule;
        var events = ResetAssembler.Assemble(round with { Schedule = schedule }, announced, now).ToDictionary(e => e.Id, StringComparer.Ordinal);
        var before = stored.ToDictionary(s => s.Id, StringComparer.Ordinal);

        // 1. Announcements of what was measured before. The closest goes first: of a daily series each finds its own day.
        var open = seen.Where(s => !s.Memo.HasRows).ToList();
        var pairs = events.Values.Where(e => e.Memo.Sighting is null && before.GetValueOrDefault(e.Id) is not { HasCard: true } && IsNews(product, e, now))
            .SelectMany(e => open.Select(s => (Event: e, Seen: s, Apart: Apart(e.Memo, s.Memo.Sighting!)))).Where(p => p.Apart is not null)
            .OrderBy(p => p.Apart).ThenBy(p => p.Event.Id, StringComparer.Ordinal).ThenBy(p => p.Seen.Id, StringComparer.Ordinal).ToList();
        foreach (var (announcement, measured, _) in pairs)
        {
            if (!open.Contains(measured) || events.GetValueOrDefault(announcement.Id) != announcement)
                continue;
            open.Remove(measured);
            var memo = announcement.Memo with { Sighting = measured.Memo.Sighting, Plan = announcement.Memo.Plan ?? measured.Memo.Plan };
            if (measured.HasCard)
            {
                // The card goes on under its own id; the announcement's row is known by it from now on.
                GiveUp(announcement);
                events[measured.Id] = new ResetEvent(measured.Id, memo, null);
            }
            else
            {
                events[measured.Id] = new ResetEvent(measured.Id, new ResetMemo { Merged = true }, null);
                events[announcement.Id] = announcement with { Memo = memo };
            }
        }

        // What the other source says of a measured reset, held only because it names another post than the announcement that
        // is known: both are about the reset that was measured.
        foreach (var said in events.Values.Where(e => e is { Hold: ResetAssembler.HoldDuplicate, Memo.Sighting: null } && before.GetValueOrDefault(e.Id) is not { IsUpdate: true } &&
                                                      IsNews(product, e with { Hold = null }, now)).OrderBy(e => e.Id, StringComparer.Ordinal).ToList())
        {
            var known = events.Values.Where(e => e is { Hold: null, Memo: { HasRows: true, Merged: false, Sighting: not null } } &&
                                                 (e.Memo.Tracker is null || said.Memo.Tracker is null) && (e.Memo.Catalog is null || said.Memo.Catalog is null))
                .Select(e => (Event: e, Apart: Apart(said.Memo, e.Memo.Sighting!))).Where(e => e.Apart is not null)
                .OrderBy(e => e.Apart).ThenBy(e => e.Event.Id, StringComparer.Ordinal).Select(e => e.Event).FirstOrDefault();
            if (known is null)
                continue;
            var both = known with
            {
                Memo = known.Memo with { Tracker = known.Memo.Tracker ?? said.Memo.Tracker, Catalog = known.Memo.Catalog ?? said.Memo.Catalog, Posts = ResetAssembler.Union(known.Memo.Posts, said.Memo.Posts) },
            };
            if (!IsNews(product, both, now))
                continue;
            GiveUp(said);
            events[known.Id] = both;
        }

        // 2. What was measured since: known already, announced already, the proof of an announcement or a plan, or new.
        foreach (var sighting in (round.Sightings ?? []).Where(s => s.At >= now - LooksBack).OrderBy(s => s.At).ThenBy(s => s.Post, StringComparer.Ordinal))
        {
            if (seen.Any(s => Near(s.Memo.Sighting!.At, sighting.At)) || events.Values.Any(e => e.Memo.Sighting is { } known && Near(known.At, sighting.At)))
                continue;
            var away = stored.Where(s => !events.ContainsKey(s.Id) && s is { IsUpdate: true, Memo: { Merged: false, HasRows: true } }).Select(s => new ResetEvent(s.Id, s.Memo, null));
            var told = events.Values.Where(e => e.Memo.HasRows && (before.GetValueOrDefault(e.Id)?.IsUpdate == true || IsNews(product, e, now))).Concat(away)
                .Where(e => e.Memo.Sighting is null).Select(e => (Event: e, Apart: Apart(e.Memo, sighting))).Where(e => e.Apart is not null)
                .OrderBy(e => e.Apart).ThenBy(e => e.Event.Id, StringComparer.Ordinal).Select(e => e.Event).FirstOrDefault();
            if (told is not null)
            {
                // Also when it was announced as done, which says more: its rows may move on to posts that tell less of the time.
                events[told.Id] = told with { Memo = told.Memo with { Sighting = sighting } };
            }
            else if (events.Values.Where(e => e.Memo.IsOpenPlan && Fulfils(sighting, e.Memo.Plan!)).OrderBy(e => (e.Memo.Plan!.Target - sighting.At).Duration()).ThenBy(e => e.Id, StringComparer.Ordinal).FirstOrDefault() is { } plan)
            {
                events[plan.Id] = plan with { Memo = plan.Memo with { Sighting = sighting } };
            }
            else
            {
                var id = IdOf(sighting);
                events[id] = new ResetEvent(id, new ResetMemo { Sighting = sighting, LinkPost = sighting.Post, LinkAccount = sighting.Account }, null);
            }
        }

        // 3. What was measured and is still listed stays as it was first read.
        foreach (var s in open.Where(s => !events.ContainsKey(s.Id) && (round.Sightings ?? []).Any(r => Near(r.At, s.Memo.Sighting!.At))))
            events[s.Id] = new ResetEvent(s.Id, s.Memo, null);
        return events.Values.OrderBy(e => e.Id, StringComparer.Ordinal).ToList();

        // Another event carries on for it.
        void GiveUp(ResetEvent e)
        {
            if (before.ContainsKey(e.Id))
                events[e.Id] = new ResetEvent(e.Id, new ResetMemo { Merged = true }, null);
            else
                events.Remove(e.Id);
        }
    }

    public static string IdOf(ResetSighting sighting) => Prefix + sighting.At.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static bool Near(DateTimeOffset a, DateTimeOffset b) => (a - b).Duration() <= SameWithin;

    /// <summary>It would be announced as it stands: not held back, not of another product, still going to happen or happened.</summary>
    private static bool IsNews(ResetProduct product, ResetEvent e, DateTimeOffset now) =>
        e is { Hold: null, Memo: { Merged: false, HasRows: true, IsBoost: false } } &&
        ResetNotices.Read(product, e, "", "", now) is { Hold: null, Excluded: null, Notice.State: NoticeState.Active };

    /// <summary>
    /// How far the announcement of a reset is from the measurement, or null when it is not about that one. One that says the
    /// reset happened is near it in time (or a little further away and about the same post). One that does not say so came
    /// before the measurement (less than the time between two resets, or longer if it is the post the measurement is filed
    /// under), or right after it: what is announced later, or for later, is the next reset.
    /// </summary>
    private static TimeSpan? Apart(ResetMemo memo, ResetSighting sighting)
    {
        var rows = new[] { memo.Tracker, ResetAssembler.AboutNow(memo) }.OfType<ResetClaim>().ToList();
        if (memo.Merged || memo.IsBoost || !ResetNotices.IsReset(memo.Tracker, ResetAssembler.AboutNow(memo)))
            return null;
        var related = sighting.Post.Length > 0 && memo.Posts.Contains(sighting.Post);
        if (ResetAssembler.AnnouncedAsHappening(memo))
        {
            var apart = rows.Where(r => r.Late || ResetAssembler.IsProof(r)).Select(r => (r.At - sighting.At).Duration()).Min();
            return apart <= (related ? ResetAssembler.SameEventWithin : SameWithin) ? apart : null;
        }

        var ahead = sighting.At - rows.Max(r => r.At);
        if (ahead < TimeSpan.Zero)
            return ahead >= -ToldWithin && ResetAssembler.AboutNow(memo)?.Wording != ResetWording.Pending ? -ahead : null;
        return ahead <= (related ? ResetAssembler.MovedWithin : ResetAssembler.SameEventWithin) ? ahead : null;
    }

    /// <summary>The measurement is the reset that was planned: near its target, or filed under its post and not long before it.</summary>
    private static bool Fulfils(ResetSighting sighting, ResetPlan plan) =>
        plan is { Grant: false, CallsOff: false, Cancelled: false } && sighting.At > plan.Target - SameWithin &&
        sighting.At <= plan.Target + (plan.Posts.Contains(sighting.Post) ? ResetAssembler.PlanLapsesAfter : SameWithin);
}
