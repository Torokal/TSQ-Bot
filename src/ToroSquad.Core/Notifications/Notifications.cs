using System.Globalization;
using ToroSquad.Core.Messaging;
using ToroSquad.Core.Modules;

namespace ToroSquad.Core.Notifications;

/// <summary>
/// A notification a module wants delivered to a configured guild channel. The logical key
/// (guild + module + source item + channel + kind) is unique in the outbox, so re-polling, restarts and
/// "two followed teams in the same match" can never produce a second message for the same thing.
/// <para><see cref="EarliestDeliveryAt"/> (optional) holds the first send back until that instant; the row is staged at
/// once and waits durably in the outbox, so a restart neither loses nor shortens the wait. Null (the default, every
/// existing caller) means "deliver as soon as possible". It only applies when the row is created: staging the same
/// logical key again never moves the delivery time.</para>
/// </summary>
public sealed record NotificationRequest(
    GuildId Guild,
    ModuleId Module,
    string SourceKey,
    ChannelId Channel,
    string Kind,
    OutgoingMessage Message,
    DateTimeOffset ExpiresAt,
    bool IsDryRun,
    DateTimeOffset? EarliestDeliveryAt = null)
{
    public string LogicalKey => BuildLogicalKey(Guild, Module, SourceKey, Channel, Kind, IsDryRun);

    public static string BuildLogicalKey(GuildId guild, ModuleId module, string sourceKey, ChannelId channel, string kind, bool dryRun) =>
        string.Create(CultureInfo.InvariantCulture, $"{(dryRun ? "dry" : "live")}|{guild.Value}|{module.Value}|{sourceKey}|{channel.Value}|{kind}");
}

public enum StageOutcome
{
    Created = 0,
    UpdatedPending = 1,
    EditScheduled = 2,
    Unchanged = 3,
    IgnoredTerminal = 4,
}

public enum OutboxStatus
{
    Pending = 0,
    InFlight = 1,
    Sent = 2,
    Failed = 3,
    DeliveryUnknown = 4,
    Cancelled = 5,
    Expired = 6,
    Simulated = 7,
}

/// <summary>
/// Stages notifications into the persistent outbox within the caller's unit of work (same DB transaction as
/// the module's own state changes). The caller commits via <see cref="IUnitOfWork"/>.
/// </summary>
public interface INotificationOutbox
{
    Task<StageOutcome> StageAsync(NotificationRequest request, CancellationToken cancellationToken);
}

public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public abstract record DeliveryDecision
{
    public sealed record Allow : DeliveryDecision;

    /// <summary>Do not deliver now or later (module disabled, paused, channel changed). Stored with a reason.</summary>
    public sealed record Cancel(string Reason) : DeliveryDecision;

    /// <summary>
    /// Deliver, but with this content: the policy rendered it again for this very moment (part of an offer ended while the
    /// message waited). It replaces the stored content of the same logical message and never creates another one; for an edit,
    /// content Discord already shows needs no edit.
    /// </summary>
    public sealed record Replace(OutgoingMessage Message) : DeliveryDecision;

    public static DeliveryDecision Allowed { get; } = new Allow();
}

/// <summary>What is about to be delivered: the message's outbox identity (<see cref="NotificationRequest.SourceKey"/>) and whether it edits a message Discord already has.</summary>
public sealed record DeliveryRequest(GuildId Guild, ChannelId Channel, string Kind, string SourceKey, bool IsEdit);

/// <summary>
/// Module-specific last-moment check executed immediately before each send/edit (pause, channel still
/// configured, etc.). The module gate (enabled/disabled) is checked by the dispatcher itself.
/// </summary>
public interface IDeliveryPolicy
{
    ModuleId Module { get; }
    Task<DeliveryDecision> CanDeliverAsync(GuildId guild, ChannelId channel, string kind, CancellationToken cancellationToken);

    /// <summary>
    /// The check the dispatcher makes. A module whose answer also depends on which message it is (its content can expire while
    /// it waits) implements this one; for every other module it is the check above.
    /// </summary>
    Task<DeliveryDecision> CanDeliverAsync(DeliveryRequest request, CancellationToken cancellationToken) =>
        CanDeliverAsync(request.Guild, request.Channel, request.Kind, cancellationToken);

    /// <summary>Called when Discord reports the channel unusable (403/404) so the module can surface it in doctor.</summary>
    Task ReportChannelProblemAsync(GuildId guild, ChannelId channel, PermanentFailureKind kind, CancellationToken cancellationToken);

    /// <summary>
    /// Kinds that complete something members were already promised and are therefore delivered even while the module is
    /// disabled in the guild (disabling stops new activity, not a lifecycle that already started). Default: none — every
    /// other notification is cancelled by the module gate as before.
    /// </summary>
    bool DeliversWhileModuleDisabled(string kind) => false;
}
