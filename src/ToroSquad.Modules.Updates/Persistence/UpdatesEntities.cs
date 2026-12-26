using Microsoft.EntityFrameworkCore;
using ToroSquad.Infrastructure.Persistence;

namespace ToroSquad.Modules.Updates.Persistence;

/// <summary>
/// Poll state of one provider + game (never per guild): baseline, backoff and the next poll time survive restarts.
/// </summary>
public sealed class UpdatesSourceStateEntity
{
    public string Provider { get; set; } = "";
    public string GameKey { get; set; } = "";
    public string ProviderGameId { get; set; } = "";

    /// <summary>When the first valid, non-empty answer was stored. Everything in that answer is baseline (never posted).</summary>
    public DateTimeOffset? BaselineAt { get; set; }

    public DateTimeOffset? LastAttemptAt { get; set; }

    /// <summary>
    /// The last round that answered completely — also the catch-up point the next round looks back to. A failed round never
    /// moves it; neither does a valid answer that could not read something new yet (<c>UpdateFetchResult.Incomplete</c>).
    /// </summary>
    public DateTimeOffset? LastSuccessAt { get; set; }
    public int LastOutcome { get; set; }
    public int? LastHttpStatus { get; set; }
    public string? LastDetail { get; set; }
    public int ConsecutiveFailures { get; set; }
    public DateTimeOffset? NextPollAt { get; set; }

    /// <summary>The cache lifetime the source declared with its last answer (seconds), when it declared one.</summary>
    public int? SourceCacheSeconds { get; set; }

    public int LastItemCount { get; set; }
    public int LastSkippedCount { get; set; }
    public int LastNewCount { get; set; }
    public int LastUpdateCount { get; set; }
    public int LastAmbiguousCount { get; set; }

    /// <summary>When a post classified as an update was last seen for the first time (after the baseline).</summary>
    public DateTimeOffset? LastDiscoveredAt { get; set; }

    public DateTimeOffset? LastDeliveryStagedAt { get; set; }

    /// <summary>
    /// The history watermark: a post published at or before this time is baseline whenever it is first seen. Two things move
    /// it forward — pruning (ids that old were dropped and must never count as new again) and a move of the game to another
    /// place at its provider (everything that existed there at the move is history; what is published afterwards is new).
    /// </summary>
    public DateTimeOffset? PrunedThroughPublishedAt { get; set; }

    /// <summary>
    /// What a provider that reads several sources must find again after a restart: how long each must be left alone, since
    /// when its options are on, when each last had current data. Small, opaque to the module, never source text.
    /// </summary>
    public string? ProviderState { get; set; }
}

/// <summary>
/// One provider post TSQ has seen (identity: provider + game + the provider's post id — never the title). Only what a card
/// needs is kept: title and, where the provider supplies one, a bounded excerpt of the change list (both pruned after
/// Updates:TextRetentionDays), canonical link, publication time, and the classification with its reason. The post text
/// itself is never stored; <see cref="ContentHash"/> only tells whether it changed.
/// </summary>
public sealed class UpdatesItemEntity
{
    public string Provider { get; set; } = "";
    public string GameKey { get; set; } = "";
    public string ExternalId { get; set; } = "";
    public string Url { get; set; } = "";
    public string? Title { get; set; }

    /// <summary>
    /// The bounded card excerpt of the post (version, build, first change lines) as JSON, for providers that supply one;
    /// kept and pruned with <see cref="Title"/>. Null for posts whose card is only title and link.
    /// </summary>
    public string? Highlights { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }
    public DateTimeOffset FirstSeenAt { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }
    public string ContentHash { get; set; } = "";
    public DateTimeOffset? ContentChangedAt { get; set; }

    /// <summary>Present in the first valid answer (or older than the pruning watermark): never posted.</summary>
    public bool Baseline { get; set; }

    public int Classification { get; set; }
    public string ClassificationReason { get; set; } = "";
    public DateTimeOffset? ClassificationChangedAt { get; set; }
}

/// <summary>
/// The Updates channel of a guild — where every followed game posts unless the game has a channel of its own
/// (<see cref="UpdatesSubscriptionEntity.ChannelId"/>) — and the guild's delivery window. No user id is stored.
/// </summary>
public sealed class UpdatesGuildConfigEntity
{
    public ulong GuildId { get; set; }
    public ulong? ChannelId { get; set; }
    public bool Paused { get; set; }

    /// <summary>Only updates first seen and published at or after this time can be posted live.</summary>
    public DateTimeOffset? LiveSince { get; set; }

    public DateTimeOffset? DryRunSince { get; set; }

    /// <summary>
    /// The mode this guild was last planned (or started) in. When the running mode differs, the window of the running mode
    /// starts now — so nothing seen under DryRun or while Off is ever posted live after a mode change.
    /// </summary>
    public int? PlannedMode { get; set; }

    public string? ChannelProblem { get; set; }
    public DateTimeOffset? ChannelProblemAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>"This guild follows this game." Off until an admin enables it; enabling starts its own window (no backlog).</summary>
public sealed class UpdatesSubscriptionEntity
{
    public ulong GuildId { get; set; }
    public string GameKey { get; set; } = "";
    public bool Enabled { get; set; }

    /// <summary>Only updates first seen and published at or after the last enabling are posted for this game.</summary>
    public DateTimeOffset? EnabledAt { get; set; }

    /// <summary>
    /// This game's own channel in the guild. Null: the game posts to the guild's Updates channel
    /// (<see cref="UpdatesGuildConfigEntity.ChannelId"/>). Changing it never posts an update again.
    /// </summary>
    public ulong? ChannelId { get; set; }

    /// <summary>The last permanent delivery problem in this game's own channel (cleared when the channel is set again).</summary>
    public string? ChannelProblem { get; set; }

    public DateTimeOffset? ChannelProblemAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// "This guild got this post" — per kind (live and dry-run never count for each other). The channel is recorded (a correction
/// edits the same message) but is NOT part of the identity: changing the channel never posts an update again.
/// </summary>
public sealed class UpdatesDeliveryEntity
{
    public ulong GuildId { get; set; }
    public string Provider { get; set; } = "";
    public string GameKey { get; set; } = "";
    public string ExternalId { get; set; } = "";
    public string Kind { get; set; } = "";
    public ulong ChannelId { get; set; }
    public DateTimeOffset StagedAt { get; set; }

    /// <summary>Whether the card still only announces a plan. Always <see cref="PlanCardState.None"/> for games without notices.</summary>
    public PlanCardState PlanCard { get; set; }
}

/// <summary>What a card that announced a plan shows by now. Times cannot tell: a card is corrected without a new delivery record.</summary>
public enum PlanCardState
{
    /// <summary>Not a plan's card, or one that has shown what really happened: it is never followed by a second card.</summary>
    None = 0,

    /// <summary>The card announces the plan.</summary>
    Planned = 1,

    /// <summary>What really happened was handed to the outbox for this card; whether Discord shows it is not known yet.</summary>
    Confirming = 2,
}

/// <summary>TSQ Bot Updates tables (additive; no other module's table is touched).</summary>
public sealed class UpdatesModelContributor : IModelContributor
{
    public string Name => "updates";

    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UpdatesSourceStateEntity>(e =>
        {
            e.ToTable("updates_source_state");
            e.HasKey(x => new { x.Provider, x.GameKey });
            e.Property(x => x.Provider).HasMaxLength(16);
            e.Property(x => x.GameKey).HasMaxLength(16);
            e.Property(x => x.ProviderGameId).HasMaxLength(32);
            e.Property(x => x.LastDetail).HasMaxLength(300);
            e.Property(x => x.ProviderState).HasMaxLength(1000);
        });
        modelBuilder.Entity<UpdatesItemEntity>(e =>
        {
            e.ToTable("updates_item");
            e.HasKey(x => new { x.Provider, x.GameKey, x.ExternalId });
            e.Property(x => x.Provider).HasMaxLength(16);
            e.Property(x => x.GameKey).HasMaxLength(16);
            e.Property(x => x.ExternalId).HasMaxLength(64);
            e.Property(x => x.Url).HasMaxLength(300);
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.Highlights).HasMaxLength(4000);
            e.Property(x => x.ContentHash).HasMaxLength(64);
            e.Property(x => x.ClassificationReason).HasMaxLength(48);
            e.HasIndex(x => x.FirstSeenAt);
        });
        modelBuilder.Entity<UpdatesGuildConfigEntity>(e =>
        {
            e.ToTable("updates_guild_config");
            e.HasKey(x => x.GuildId);
            e.Property(x => x.ChannelProblem).HasMaxLength(64);
        });
        modelBuilder.Entity<UpdatesSubscriptionEntity>(e =>
        {
            e.ToTable("updates_subscription");
            e.HasKey(x => new { x.GuildId, x.GameKey });
            e.Property(x => x.GameKey).HasMaxLength(16);
            e.Property(x => x.ChannelProblem).HasMaxLength(64);
        });
        modelBuilder.Entity<UpdatesDeliveryEntity>(e =>
        {
            e.ToTable("updates_delivery");
            e.HasKey(x => new { x.GuildId, x.Provider, x.GameKey, x.ExternalId, x.Kind });
            e.Property(x => x.Provider).HasMaxLength(16);
            e.Property(x => x.GameKey).HasMaxLength(16);
            e.Property(x => x.ExternalId).HasMaxLength(64);
            e.Property(x => x.Kind).HasMaxLength(32);
        });
    }
}
