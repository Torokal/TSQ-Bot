using System.Text.Json.Serialization;

namespace ToroSquad.Modules.Updates.Domain.Resets;

/// <summary>One right to a reset as a source describes it: who may use it, until when, under which conditions.</summary>
public sealed record ResetGrant
{
    [JsonPropertyName("a")] public IReadOnlyList<NoticeAudience> Audience { get; init; } = [];
    [JsonPropertyName("u")] public DateTimeOffset? Until { get; init; }

    /// <summary>Only the day of the deadline was announced; <see cref="Until"/> is the end of that day in California.</summary>
    [JsonPropertyName("d")] public bool UntilDay { get; init; }
    [JsonPropertyName("c")] public IReadOnlyList<NoticeCondition> Conditions { get; init; } = [];
}

/// <summary>
/// What one row of one source claims about one event, reduced to ids, times and fixed words. This — never the source's text —
/// is what is stored (in <see cref="ResetMemo"/>), so an event keeps what a source said while that source cannot be read.
/// </summary>
public sealed record ResetClaim
{
    /// <summary>The source's own id of the row. Not a post id: it can differ from the post the row links to.</summary>
    [JsonPropertyName("r")] public string Row { get; init; } = "";

    /// <summary>The post the row rests on.</summary>
    [JsonPropertyName("p")] public string Post { get; init; } = "";

    /// <summary>The account of <see cref="Post"/>, one of the product's accepted ones.</summary>
    [JsonPropertyName("h")] public string Account { get; init; } = "";

    /// <summary>Every post the row relates to this event, <see cref="Post"/> included.</summary>
    [JsonPropertyName("ps")] public IReadOnlyList<string> Posts { get; init; } = [];

    /// <summary>When the source says it happened: its completion or its own date. Never the time of a download or sync.</summary>
    [JsonPropertyName("t")] public DateTimeOffset At { get; init; }

    /// <summary>
    /// The row dates the event clearly later than the post it links to: the post announced it, and the source saw it happen
    /// without a newer post.
    /// </summary>
    [JsonPropertyName("l")] public bool Late { get; init; }

    /// <summary>
    /// A completion the source dated in the future when it was first read: a target. The same value does not turn into a
    /// completion when the clock passes it.
    /// </summary>
    [JsonPropertyName("ah")] public DateTimeOffset? Ahead { get; init; }

    /// <summary>The source knows the day of its completion, not the time.</summary>
    [JsonPropertyName("dy")] public bool DayOnly { get; init; }

    /// <summary>What the wording proves; for a source without the wording, what its fields prove.</summary>
    [JsonPropertyName("w")] public ResetWording Wording { get; init; }

    /// <summary>What the wording proves of the banked reset, when the row announces an automatic one as well.</summary>
    [JsonPropertyName("gw")] public ResetWording GrantWording { get; init; }

    /// <summary>The wording moves the reset to another day, or a later hour, than the post's.</summary>
    [JsonPropertyName("d")] public bool LaterDay { get; init; }

    /// <summary>The wording only considers or denies it (<see cref="ResetText.OnlyConsiders"/>): no announcement, whatever list the row is in.</summary>
    [JsonPropertyName("q")] public bool Considered { get; init; }

    [JsonPropertyName("k")] public bool Reset { get; init; }
    [JsonPropertyName("g")] public bool Grant { get; init; }

    /// <summary>The source states the kind itself (it is not only the default).</summary>
    [JsonPropertyName("kt")] public bool KindStated { get; init; }

    /// <summary>The row is about the product and not only listed in its branch (true for every branch that has one product).</summary>
    [JsonPropertyName("n")] public bool NamesProduct { get; init; }

    /// <summary>Copied by the source's sync, not checked by hand there.</summary>
    [JsonPropertyName("s")] public bool Unreviewed { get; init; }

    [JsonPropertyName("wk")] public bool WeeklyUnchanged { get; init; }
    [JsonPropertyName("a")] public IReadOnlyList<NoticeAudience> Audience { get; init; } = [];
    [JsonPropertyName("m")] public IReadOnlyList<string> Models { get; init; } = [];

    /// <summary>The reset is limited to models that are not among <see cref="Models"/>.</summary>
    [JsonPropertyName("mo")] public bool OtherModels { get; init; }

    [JsonPropertyName("gs")] public IReadOnlyList<ResetGrant> Grants { get; init; } = [];

    /// <summary>A temporary increase instead of a reset; its size.</summary>
    [JsonPropertyName("f")] public string? Factor { get; init; }

    /// <summary><see cref="Factor"/> is a ceiling ("up to 2x").</summary>
    [JsonPropertyName("ft")] public bool FactorUpTo { get; init; }

    [JsonPropertyName("fu")] public DateTimeOffset? FactorUntil { get; init; }
    [JsonPropertyName("fc")] public IReadOnlyList<NoticeCondition> FactorConditions { get; init; } = [];

    /// <summary>Why this row may not be announced as it stands (a short stable code), or null.</summary>
    [JsonPropertyName("x")] public string? Problem { get; init; }

    [JsonIgnore] public bool IsBoost => Factor is not null;

    /// <summary>What the wording proves of the banked reset: the row's own wording, unless that is about an automatic one.</summary>
    [JsonIgnore] public ResetWording SaysOfGrant => Reset ? GrantWording : Wording;
}

/// <summary>A reset a source lists as scheduled. <see cref="Target"/> is only a target: passing it confirms nothing.</summary>
public sealed record ResetPlan
{
    [JsonPropertyName("p")] public string Post { get; init; } = "";
    [JsonPropertyName("h")] public string Account { get; init; } = "";

    /// <summary>Every post that announced or moved this plan.</summary>
    [JsonPropertyName("ps")] public IReadOnlyList<string> Posts { get; init; } = [];

    [JsonPropertyName("t")] public DateTimeOffset Target { get; init; }
    [JsonPropertyName("g")] public bool Grant { get; init; }

    [JsonPropertyName("c")] public bool Cancelled { get; init; }

    /// <summary>The confirmation has an event (and a card) of its own.</summary>
    [JsonPropertyName("e")] public bool ConfirmedElsewhere { get; init; }

    /// <summary>The post explicitly moves an earlier plan to <see cref="Target"/> (known only in the round it is read).</summary>
    [JsonIgnore] public bool Moves { get; init; }

    /// <summary>The post explicitly calls an earlier plan off (known only in the round it is read).</summary>
    [JsonIgnore] public bool CallsOff { get; init; }
}

/// <summary>
/// One reset the third source measured: the limits of accounts it watches itself were renewed at <see cref="At"/>. A
/// measurement, not an announcement — it proves that the reset reached accounts, not that it reached all of them.
/// </summary>
public sealed record ResetSighting
{
    [JsonPropertyName("t")] public DateTimeOffset At { get; init; }

    /// <summary>
    /// The announcement the source files the measurement under; empty when it names none. Not an identity: one post can
    /// announce several resets, and the source lists each of them under it.
    /// </summary>
    [JsonPropertyName("p")] public string Post { get; init; } = "";

    [JsonPropertyName("h")] public string Account { get; init; } = "";
}

/// <summary>
/// Everything that identifies one event again: what each source last claimed about it, its plan and every related post. Kept
/// with the stored post, so identity survives a restart, a source that is down and rows that arrive in another order.
/// </summary>
public sealed record ResetMemo
{
    /// <summary>Related posts kept per event.</summary>
    public const int MaxPosts = 16;

    [JsonPropertyName("a")] public ResetClaim? Tracker { get; init; }
    [JsonPropertyName("b")] public ResetClaim? Catalog { get; init; }
    [JsonPropertyName("s")] public ResetPlan? Plan { get; init; }

    /// <summary>The third source measured this reset (<see cref="ResetSightings"/>).</summary>
    [JsonPropertyName("m")] public ResetSighting? Sighting { get; init; }

    [JsonPropertyName("ps")] public IReadOnlyList<string> Posts { get; init; } = [];

    /// <summary>The post the card links to; it stays the same once there is a card.</summary>
    [JsonPropertyName("lp")] public string LinkPost { get; init; } = "";

    [JsonPropertyName("lh")] public string LinkAccount { get; init; } = "";

    /// <summary>This row turned out to belong to another stored event, which carries on for it.</summary>
    [JsonPropertyName("z")] public bool Merged { get; init; }

    /// <summary>At least one of the two sources of announcements has a row for it.</summary>
    [JsonIgnore] public bool HasRows => Tracker is not null || Catalog is not null;

    [JsonIgnore] public bool HasHappened => HasRows || Sighting is not null;

    [JsonIgnore] public bool IsBoost => Catalog is { IsBoost: true };

    /// <summary>A plan nothing has confirmed or called off yet.</summary>
    [JsonIgnore] public bool IsOpenPlan => !Merged && !HasHappened && Plan is { Cancelled: false, ConfirmedElsewhere: false };
}
