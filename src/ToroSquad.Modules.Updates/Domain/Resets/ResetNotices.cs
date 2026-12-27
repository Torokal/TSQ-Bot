using System.Globalization;

namespace ToroSquad.Modules.Updates.Domain.Resets;

/// <summary>What a card would say of one event, and how the event is named where only an administrator sees it.</summary>
/// <param name="Hold">Why it may not be announced (<see cref="ResetLabels.Hold"/>), or null.</param>
/// <param name="Excluded">Why it is not an event of this product (<see cref="ResetLabels.Excluded"/>), or null.</param>
public sealed record ResetReading(UpdateNotice Notice, string Title, string? Hold, string? Excluded);

/// <summary>Labels of a candidate that carry a decision of the assembly to the classifier.</summary>
public static class ResetLabels
{
    public const string Hold = "hold:";
    public const string Excluded = "excluded:";
}

/// <summary>
/// Reads one event as a <see cref="UpdateNotice"/>. The weaker statement always wins: most accounts is not all, announced is not
/// done, a named plan is not everyone, and a deadline nobody gave is unknown. Sources that contradict each other on whether
/// or what happened are held, not averaged — but what the second source says about an older post does not contradict a newer one.
/// A measurement of the third source proves that a reset reached accounts; it is shown as what it is until an announcement says so.
/// </summary>
public static class ResetNotices
{
    public static ResetReading Read(ResetProduct product, ResetEvent reset, string trackerName, string catalogName, DateTimeOffset now, string monitorName = "")
    {
        var memo = reset.Memo;
        if (memo.Merged)
            return new ResetReading(new UpdateNotice([]), "merged into another event", null, "merged");
        if (!memo.HasHappened)
            return Plan(memo.Plan!, trackerName, now);
        if (!memo.HasRows)
            return Measured(memo.Sighting!, monitorName);

        var (tracker, catalog) = (memo.Tracker, ResetAssembler.AboutNow(memo));
        var via = new[] { tracker is null ? null : trackerName, catalog is null ? null : catalogName }.OfType<string>().ToList();
        var lead = tracker ?? catalog!;
        var late = new[] { tracker, catalog }.Where(c => c is { Late: true }).MaxBy(c => c!.At);
        var completed = late?.At;
        // The second source may prove it with a newer post than the one the first source keeps.
        var seen = catalog is { Wording: ResetWording.Rolling or ResetWording.Mostly or ResetWording.Completed } ? XPost.TimeOf(catalog.Post) : default;
        var evidence = new[] { XPost.TimeOf(memo.LinkPost), XPost.TimeOf(lead.Post), completed ?? default, seen }.Max();

        if (catalog is { IsBoost: true })
        {
            var boost = new NoticeOffer(NoticeOfferKind.Boost, NoticeStage.Completed)
            {
                Factor = catalog.Factor,
                FactorUpTo = catalog.FactorUpTo,
                Until = catalog.FactorUntil,
                Audience = catalog.Audience,
                Conditions = catalog.FactorConditions,
            };
            return new ResetReading(new UpdateNotice([boost]) { Via = via, EvidenceAt = evidence }, Title("temporary boost", memo.LinkPost), reset.Hold ?? catalog.Problem, null);
        }

        var contradiction = tracker is not null && catalog is { KindStated: true } &&
                            ((!tracker.Reset && !catalog.Grant) || (!tracker.Grant && !catalog.Reset));
        var isReset = IsReset(tracker, catalog);
        var isGrant = tracker?.Grant == true || catalog?.Grant == true;
        var stage = Stage(tracker, catalog, completed is not null);
        // Announced only, but measured since: under way at least. A stronger word of an announcement says more than the measurement.
        var measured = isReset && stage == NoticeStage.Announced ? memo.Sighting?.At : null;
        if (measured is { } seenAt)
        {
            stage = NoticeStage.RollingOut;
            via.Add(monitorName);
            evidence = evidence > seenAt ? evidence : seenAt;
        }

        var audience = Narrowest(catalog?.Audience, tracker?.Audience);
        var models = catalog?.Models ?? [];
        var otherModels = catalog?.OtherModels == true;

        var offers = new List<NoticeOffer>();
        if (isReset)
            offers.Add(new NoticeOffer(NoticeOfferKind.Reset, stage) { Audience = audience, Models = models, OtherModels = otherModels, At = late is { DayOnly: false } ? completed : null });
        if (isGrant)
        {
            var grants = catalog is { Grants.Count: > 0 } ? catalog.Grants : [new ResetGrant { Audience = audience }];
            // A restriction of the whole offer also holds for the plans that have a deadline of their own.
            var only = audience.Where(a => a is NoticeAudience.Affected or NoticeAudience.Eligible).ToList();
            offers.AddRange(grants.Select(g => new NoticeOffer(NoticeOfferKind.Grant, isReset ? StageOf(catalog?.SaysOfGrant) : stage)
            {
                Audience = g.Audience.Count > 0 ? g.Audience.Union(only).Order().ToList() : audience,
                Models = models,
                OtherModels = otherModels,
                Until = g.Until,
                UntilDay = g.UntilDay,
                Conditions = g.Conditions,
            }));
        }

        // Called off, and measured all the same: it happened. Next to a completion of the first source it is a contradiction.
        var withdrawn = catalog?.Wording == ResetWording.Withdrawn;
        var trackerDone = tracker is { Late: true } or { Wording: ResetWording.Completed or ResetWording.Mostly };
        var notice = new UpdateNotice(offers)
        {
            State = withdrawn && memo.Sighting is null && !trackerDone ? NoticeState.Withdrawn : NoticeState.Active,
            WeeklyUnchanged = catalog?.WeeklyUnchanged == true,
            Via = via,
            EvidenceAt = evidence,
            MeasuredAt = measured,
        };
        var proven = memo.Sighting is not null || catalog is { Late: true } or { Wording: ResetWording.Rolling or ResetWording.Mostly or ResetWording.Completed };
        var hold = reset.Hold
                   ?? (tracker?.Problem == ResetRows.CompletionInFuture && proven ? null : tracker?.Problem)
                   ?? catalog?.Problem
                   ?? (contradiction ? "sources_disagree_kind" : null)
                   ?? (withdrawn && trackerDone ? "sources_disagree_stage" : null)
                   ?? (completed is null && memo.Sighting is null && catalog is { Wording: ResetWording.Pending } && (tracker is null || catalog.LaterDay) ? ResetAssembler.HoldNotYet : null) // also next to a "completed" of the very same post
                   ?? (catalog is { Considered: true } && completed is null && memo.Sighting is null && tracker?.Wording is not (ResetWording.Completed or ResetWording.Mostly) ? "only_considered" : null)
                   ?? (tracker is null && catalog is { Wording: ResetWording.Unclear, Unreviewed: true } ? "unclear_wording" : null);
        var excluded = product.NeedsContext && tracker is null && catalog is { NamesProduct: false } ? "other_product" : null;
        var what = isReset && isGrant ? "reset and banked reset" : isGrant ? "banked reset" : "reset";
        return new ResetReading(notice, Title(what, memo.LinkPost), hold, excluded);
    }

    /// <summary>The event is (also) an automatic reset. A kind the second source does not state is only its default.</summary>
    internal static bool IsReset(ResetClaim? tracker, ResetClaim? catalog) => tracker?.Reset == true || (catalog?.Reset == true && (catalog.KindStated || tracker is null));

    /// <summary>Nobody has announced it as done: the card says that it was measured, and when.</summary>
    private static ResetReading Measured(ResetSighting sighting, string monitorName)
    {
        var notice = new UpdateNotice([new NoticeOffer(NoticeOfferKind.Reset, NoticeStage.RollingOut)]) { Via = [monitorName], EvidenceAt = sighting.At, MeasuredAt = sighting.At };
        return new ResetReading(notice, Title("measured reset", sighting.At), null, null);
    }

    private static ResetReading Plan(ResetPlan plan, string trackerName, DateTimeOffset now)
    {
        var offer = new NoticeOffer(plan.Grant ? NoticeOfferKind.Grant : NoticeOfferKind.Reset, NoticeStage.Planned) { At = plan.Target };
        var notice = new UpdateNotice([offer])
        {
            State = plan.Cancelled ? NoticeState.Withdrawn
                : plan.ConfirmedElsewhere ? NoticeState.ConfirmedElsewhere
                : now > plan.Target + ResetAssembler.PlanLapsesAfter ? NoticeState.Lapsed
                : NoticeState.Active,
            Via = [trackerName],
            EvidenceAt = XPost.TimeOf(plan.Post),
        };
        return new ResetReading(notice, Title("planned reset", plan.Post), null, null);
    }

    private static NoticeStage Stage(ResetClaim? tracker, ResetClaim? catalog, bool completedLater)
    {
        var said = catalog is null or { Wording: ResetWording.Unclear } ? tracker?.Wording : catalog.Wording;
        // "Most accounts" is the weaker statement also next to a completion time.
        if (said == ResetWording.Mostly || (tracker?.Wording == ResetWording.Mostly && (completedLater || said == ResetWording.Completed)))
            return NoticeStage.MostlyDone;
        if (completedLater)
            return NoticeStage.Completed;
        // The wording of the post itself decides when it is known; it is the weaker statement whenever the two differ.
        return StageOf(said);
    }

    private static NoticeStage StageOf(ResetWording? wording) => wording switch
    {
        ResetWording.Completed => NoticeStage.Completed,
        ResetWording.Mostly => NoticeStage.MostlyDone,
        ResetWording.Rolling => NoticeStage.RollingOut,
        _ => NoticeStage.Announced,
    };

    /// <summary>The scope that claims less: named plans before "everyone", anything before nothing.</summary>
    private static IReadOnlyList<NoticeAudience> Narrowest(IReadOnlyList<NoticeAudience>? first, IReadOnlyList<NoticeAudience>? second)
    {
        var named = new[] { first ?? [], second ?? [] }.Where(a => a.Count > 0).ToList();
        return named.FirstOrDefault(a => !a.Contains(NoticeAudience.Everyone)) ?? named.FirstOrDefault() ?? [];
    }

    private static string Title(string what, string post) => Title(what, XPost.TimeOf(post));

    private static string Title(string what, DateTimeOffset at) => string.Create(CultureInfo.InvariantCulture, $"{what} of {at:yyyy-MM-dd HH:mm} UTC");
}

/// <summary>
/// Which assembled events are announced. The assembly has decided what belongs together and what must wait; this reads the
/// decision: excluded → not an update, held → ambiguous (visible to administrators, never posted), called off or unconfirmed →
/// <see cref="UpdateClassification.Withdrawn"/>, otherwise an update whose reason names kind and stage.
/// </summary>
public sealed class ResetClassifier : IGameUpdateClassifier
{
    public UpdateClassificationResult Classify(GameUpdateCandidate candidate)
    {
        if (candidate.Labels.FirstOrDefault(l => l.StartsWith(ResetLabels.Excluded, StringComparison.Ordinal)) is { } excluded)
            return new(UpdateClassification.NotUpdate, excluded[ResetLabels.Excluded.Length..]);
        if (candidate.Notice is not { Offers.Count: > 0 } notice)
            return new(UpdateClassification.NotUpdate, "no_notice");
        if (candidate.Labels.FirstOrDefault(l => l.StartsWith(ResetLabels.Hold, StringComparison.Ordinal)) is { } hold)
            return new(UpdateClassification.Ambiguous, hold[ResetLabels.Hold.Length..]);
        if (notice.State != NoticeState.Active)
            return new(UpdateClassification.Withdrawn, notice.State switch
            {
                NoticeState.Withdrawn => "called_off",
                NoticeState.Lapsed => "plan_not_confirmed",
                _ => "confirmed_elsewhere",
            });
        if (notice.Offers.All(o => o.Kind == NoticeOfferKind.Boost))
            return new(UpdateClassification.Update, "temporary_boost");
        var kind = notice.Offers.Select(o => o.Kind).Distinct().Count() > 1 ? "reset_and_banked" : notice.Offers[0].Kind == NoticeOfferKind.Grant ? "banked" : "reset";
        return new(UpdateClassification.Update, kind + (notice.MeasuredAt is not null ? "_measured" : notice.Offers[0].Stage switch
        {
            NoticeStage.Planned => "_planned",
            NoticeStage.Announced => "_announced",
            NoticeStage.RollingOut => "_rolling_out",
            NoticeStage.MostlyDone => "_mostly_done",
            _ => "_completed",
        }));
    }
}
