using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ToroSquad.Core;
using ToroSquad.Core.Notifications;
using ToroSquad.Infrastructure.Delivery;
using ToroSquad.Infrastructure.Persistence;
using ToroSquad.Modules.Updates.Domain;
using ToroSquad.Modules.Updates.Persistence;

namespace ToroSquad.Modules.Updates.Application;

/// <summary>
/// The part for games whose posts are notices (<see cref="GameUpdateDefinition.NoticeCard"/>). Windows, catch-up limit, cards
/// per round, delivery records and outbox are those of every other game; what differs is that a notice changes over time:
/// <list type="bullet">
/// <item>A new card is staged only while at least one of its rows is current, and expires with the last of them.</item>
/// <item>A post known before as a plan (or held back) that is now proven to have happened is news from that moment on, even
/// if the plan was history.</item>
/// <item>A card is corrected on every change of what it shows, including "called off" — still the same message, still
/// silent. If the card that announced a plan can no longer be edited, the confirmation gets one card of its own; a card that
/// has shown the event itself is never followed by a second one.</item>
/// </list>
/// </summary>
public sealed partial class UpdatesPlanner
{
    /// <summary>Stored posts given back to a provider whose posts are notices.</summary>
    public const int MaxKnownPosts = 200;

    private async Task<UpdateFetchContext> WithKnownPostsAsync(GameUpdateDefinition game, UpdateFetchContext context, CancellationToken ct)
    {
        var kind = Kind(game.Key, EffectiveMode != UpdatesMode.Live);
        var withCard = (await db.Set<UpdatesDeliveryEntity>().AsNoTracking()
                .Where(d => d.Provider == game.Provider && d.GameKey == game.Key && d.Kind == kind)
                .Select(d => d.ExternalId).Distinct().ToListAsync(ct))
            .Select(UpdateNotices.BaseId).ToHashSet(StringComparer.Ordinal);
        var posts = await db.Set<UpdatesItemEntity>().AsNoTracking()
            .Where(a => a.Provider == game.Provider && a.GameKey == game.Key)
            .OrderByDescending(a => a.LastSeenAt).ThenByDescending(a => a.FirstSeenAt).ThenBy(a => a.ExternalId)
            .Take(MaxKnownPosts).ToListAsync(ct);
        var states = await db.Set<UpdatesSourceStateEntity>().AsNoTracking().Where(s => s.Provider == game.Provider).ToListAsync(ct);
        return context with
        {
            Known = posts.Select(a => new KnownUpdate(a.ExternalId, a.FirstSeenAt,
                withCard.Contains(a.ExternalId) || a.Classification is (int)UpdateClassification.Update or (int)UpdateClassification.Withdrawn,
                withCard.Contains(a.ExternalId), UpdateNotices.Of(a)?.Memo)).ToList(),
            // Always this game's own first, also when it has none yet.
            ProviderStates = [states.FirstOrDefault(s => s.GameKey == game.Key)?.ProviderState, .. states.Where(s => s.GameKey != game.Key).OrderBy(s => s.GameKey, StringComparer.Ordinal).Select(s => s.ProviderState)],
        };
    }

    /// <summary>Old when it is first seen: a source that comes back, or lists more than before, brings history and no news.</summary>
    private bool IsOldNotice(GameUpdateCandidate item, DateTimeOffset now) =>
        item.Notice is { } notice && (notice.EvidenceAt is not { } evidence || evidence < now - TimeSpan.FromHours(options.Value.CatchUpHours));

    /// <summary>
    /// True when something is current now that was only planned, or held back, before — proven by evidence newer than the plan
    /// itself, or than the first sight of what was held back. An announcement that was history when it was first seen is no
    /// longer when it is proven to have happened while the source was being watched. The windows of every card are checked
    /// separately.
    /// </summary>
    private bool BecameReal(UpdatesItemEntity before, UpdateNotice? notice, UpdateClassification classification, DateTimeOffset? watchedSince)
    {
        if (classification != UpdateClassification.Update || notice is not { IsPlan: false, EvidenceAt: { } evidence })
            return false;
        var earlier = UpdateNotices.Of(before);
        if (before.Baseline && earlier is { IsPlan: false, EvidenceAt: { } announced } && announced < before.FirstSeenAt - TimeSpan.FromHours(options.Value.CatchUpHours) &&
            earlier.Offers.All(o => o.Stage == NoticeStage.Announced) && notice.Offers.Any(o => o.Stage is NoticeStage.RollingOut or NoticeStage.MostlyDone or NoticeStage.Completed))
            return evidence > announced && evidence > watchedSince;
        if (before.Classification == (int)UpdateClassification.Update && earlier is { IsPlan: false })
            return false;
        // The confirmation can be older than the first sight of its plan: posted just before the plans were switched on.
        return evidence > (earlier is { IsPlan: true, EvidenceAt: { } planned } ? planned : before.FirstSeenAt);
    }

    private async Task<(int Staged, int Edits)> PlanNoticesAsync(GameUpdateDefinition game, UpdatesSourceStateEntity state, DateTimeOffset now, CancellationToken ct)
    {
        var mode = EffectiveMode;
        if (mode == UpdatesMode.Off)
            return (0, 0);
        var dryRun = mode == UpdatesMode.DryRun;
        var kind = Kind(game.Key, dryRun);
        var provider = catalog.ProviderOf(game);
        var window = TimeSpan.FromHours(options.Value.CatchUpHours);
        var catchUpFrom = now - window;
        var (staged, edits) = (0, 0);
        var deliveries = db.Set<UpdatesDeliveryEntity>();

        // Everything that can still be announced or corrected; this round's rows win over their stored versions.
        var tracked = db.Set<UpdatesItemEntity>().Local.Where(a => a.Provider == game.Provider && a.GameKey == game.Key).ToList();
        var trackedIds = tracked.Select(a => a.ExternalId).ToHashSet(StringComparer.Ordinal);
        var posts = tracked.Concat((await db.Set<UpdatesItemEntity>().AsNoTracking()
                    .Where(a => a.Provider == game.Provider && a.GameKey == game.Key && a.Title != null && (a.FirstSeenAt >= catchUpFrom || a.ContentChangedAt >= catchUpFrom))
                    .ToListAsync(ct)).Where(a => !trackedIds.Contains(a.ExternalId)))
            .Where(a => a.Title is not null && provider.IsCanonicalUrl(a.Url) && a.Classification is (int)UpdateClassification.Update or (int)UpdateClassification.Withdrawn)
            .Select(a => (Post: a, Notice: UpdateNotices.Of(a)))
            .Where(a => a.Notice is not null)
            .OrderBy(a => a.Notice!.EvidenceAt).ThenBy(a => a.Post.ExternalId, StringComparer.Ordinal)
            .ToList();

        foreach (var target in await TargetsAsync(game, mode, now, ct))
        {
            var records = await deliveries
                .Where(d => d.GuildId == target.Guild.Value && d.Provider == game.Provider && d.GameKey == game.Key && d.Kind == kind)
                .ToDictionaryAsync(d => d.ExternalId, ct);
            var notBefore = target.Since > catchUpFrom ? target.Since : catchUpFrom;
            var cards = new List<(string Id, UpdatesItemEntity Post, UpdateNotice Live)>();
            foreach (var (post, notice) in posts)
            {
                var confirmationId = post.ExternalId + UpdateNotices.ConfirmationSuffix;
                var id = post.ExternalId;
                if ((records.GetValueOrDefault(confirmationId) ?? records.GetValueOrDefault(id)) is { } record)
                {
                    var key = NotificationRequest.BuildLogicalKey(target.Guild, UpdatesModule.ModuleIdTyped, SourceKey(game, record.ExternalId), new ChannelId(record.ChannelId), kind, dryRun);
                    var card = await db.Outbox.AsNoTracking().FirstOrDefaultAsync(o => o.LogicalKey == key, ct);
                    if (record.PlanCard == PlanCardState.Confirming && card is { Status: OutboxStatus.Sent, EditPending: false } && card.DeliveredPayloadHash == card.PayloadHash)
                        record.PlanCard = PlanCardState.None;
                    if (record.ChannelId == target.Channel.Value && card is not null && CanStillChange(card) && (notice!.IsPlan || !StuckAtPlan(record, card, post.ContentChangedAt)))
                    {
                        if (post.ContentChangedAt is { } changedAt && changedAt >= catchUpFrom && changedAt > record.StagedAt && !GaveUpOn(card, changedAt) &&
                            await CorrectAsync(game, provider, target, record, card, post, notice!, kind, dryRun, now, ct))
                            edits++;
                        continue;
                    }

                    // The card announced a plan and cannot be edited any more, or never went out because the sources disagreed
                    // for a moment: what really happened still has to arrive, once.
                    if (record.ExternalId == confirmationId || notice!.IsPlan || !(LeftAtPlan(record, card) || HeldBeforeItWasSent(card)))
                        continue;
                    id = confirmationId;
                }

                if (post.Classification == (int)UpdateClassification.Update && !post.Baseline && post.FirstSeenAt >= target.Since &&
                    notice!.EvidenceAt >= notBefore && UpdateNotices.Live(notice, provider, now) is { } live)
                    cards.Add((id, post, live));
            }

            foreach (var (id, post, live) in cards.Take(options.Value.MaxCardsPerRound))
            {
                var message = renderer.RenderNotice(game, provider, post.Url, post.PublishedAt, target.Language, live);
                var result = await outbox.StageAsync(new NotificationRequest(target.Guild, UpdatesModule.ModuleIdTyped, SourceKey(game, id), target.Channel, kind,
                    message, UpdateNotices.ExpiresAt(live, now + window), dryRun), ct);
                deliveries.Add(new UpdatesDeliveryEntity
                {
                    GuildId = target.Guild.Value,
                    Provider = game.Provider,
                    GameKey = game.Key,
                    ExternalId = id,
                    Kind = kind,
                    ChannelId = target.Channel.Value,
                    StagedAt = now,
                    PlanCard = live.IsPlan ? PlanCardState.Planned : PlanCardState.None,
                });
                staged++;
                state.LastDeliveryStagedAt = now;
                logger.LogInformation("{Game} notice card staged guild={Guild} post={Post} dryRun={DryRun} outcome={Outcome}", game.Key, target.Guild.Value, id, dryRun, result);
            }
        }

        return (staged, edits);
    }

    /// <summary>Whether staging the card's key again can still change what the channel shows (or will show).</summary>
    private static bool CanStillChange(OutboxMessageEntity card) => card.Status switch
    {
        OutboxStatus.Failed or OutboxStatus.Cancelled or OutboxStatus.Expired => false,
        OutboxStatus.Sent => card.LastError != OutboxProcessor.EditTargetDeleted,
        _ => true,
    };

    /// <summary>
    /// Discord refused this very correction; asking again every round would only repeat the refused call. One that only ran
    /// out of retries (an outage) is asked for again: an edit can be repeated safely.
    /// </summary>
    private static bool GaveUpOn(OutboxMessageEntity card, DateTimeOffset changedAt) =>
        card is { Status: OutboxStatus.Sent, EditPending: false, LastError: { } error } && card.UpdatedAt >= changedAt &&
        error.StartsWith(OutboxProcessor.EditFailed, StringComparison.Ordinal);

    /// <summary>The card shows no more than the plan, and staging it again cannot change that.</summary>
    private static bool StuckAtPlan(UpdatesDeliveryEntity record, OutboxMessageEntity card, DateTimeOffset? changedAt) =>
        IsLostPlan(record, card) || (record.PlanCard != PlanCardState.None && changedAt is { } at && GaveUpOn(card, at));

    /// <summary>
    /// A plan was sent, nobody knows whether it arrived, and the outbox no longer looks for it. Not for a card that was
    /// corrected while it waited: that one may have shown the event itself.
    /// </summary>
    private static bool IsLostPlan(UpdatesDeliveryEntity record, OutboxMessageEntity? card) =>
        record.PlanCard == PlanCardState.Planned && card is { Status: OutboxStatus.DeliveryUnknown, NextAttemptAt: null };

    /// <summary>
    /// The channel has never seen more than the plan: the card is a plan's, and a correction to what happened was not made. One
    /// that is still under way is waited for.
    /// </summary>
    private static bool LeftAtPlan(UpdatesDeliveryEntity record, OutboxMessageEntity? card) => record.PlanCard switch
    {
        PlanCardState.None => false,
        _ => card is null or { Status: OutboxStatus.Failed or OutboxStatus.Cancelled or OutboxStatus.Expired } or { Status: OutboxStatus.Sent, EditPending: false } || IsLostPlan(record, card),
    };

    private static bool HeldBeforeItWasSent(OutboxMessageEntity? card) => card is { Status: OutboxStatus.Cancelled, SentAt: null, LastError: UpdatesDeliveryPolicy.NoLongerAnUpdate };

    private async Task<bool> CorrectAsync(GameUpdateDefinition game, IGameUpdateProvider provider, Target target, UpdatesDeliveryEntity record, OutboxMessageEntity card,
        UpdatesItemEntity post, UpdateNotice notice, string kind, bool dryRun, DateTimeOffset now, CancellationToken ct)
    {
        UpdateNotice shown;
        if (card.Status == OutboxStatus.Sent)
            shown = UpdateNotices.AsSent(notice, card.SentAt ?? record.StagedAt);
        else if (UpdateNotices.Live(notice, provider, now) is { } live)
            shown = live;
        else if (card.Status == OutboxStatus.Pending)
            return false; // nothing current is left: the delivery check cancels it instead of sending it
        else
            shown = UpdateNotices.AsSent(notice, now); // it may have arrived: then it is corrected once that is known
        var message = renderer.RenderNotice(game, provider, post.Url, post.PublishedAt, target.Language, shown);
        var result = await outbox.StageAsync(new NotificationRequest(target.Guild, UpdatesModule.ModuleIdTyped, SourceKey(game, record.ExternalId), target.Channel, kind,
            message, UpdateNotices.ExpiresAt(shown, record.StagedAt + TimeSpan.FromHours(options.Value.CatchUpHours)), dryRun), ct);
        if (record.PlanCard == PlanCardState.Planned && !shown.IsPlan && result is StageOutcome.EditScheduled or StageOutcome.UpdatedPending)
            record.PlanCard = PlanCardState.Confirming;
        if (result is not (StageOutcome.EditScheduled or StageOutcome.UpdatedPending))
            return false;
        logger.LogInformation("{Game} notice card corrected guild={Guild} post={Post} outcome={Outcome} (edit, no mention)", game.Key, target.Guild.Value, record.ExternalId, result);
        return true;
    }
}
