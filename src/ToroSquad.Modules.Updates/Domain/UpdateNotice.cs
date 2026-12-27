using System.Globalization;
using System.Text.Json.Serialization;

namespace ToroSquad.Modules.Updates.Domain;

/// <summary>What a notice offers its readers.</summary>
public enum NoticeOfferKind
{
    /// <summary>The service renews the limits itself: nobody has to do anything.</summary>
    Reset = 1,

    /// <summary>A right to one renewal that the reader applies by hand, usually within a deadline.</summary>
    Grant = 2,

    /// <summary>Temporarily higher limits. Never a renewal, and never described as one.</summary>
    Boost = 3,
}

/// <summary>How far an offer is proven to have come. A card never claims more than this.</summary>
public enum NoticeStage
{
    /// <summary>Named for a later time; it has not happened.</summary>
    Planned = 1,

    /// <summary>Announced as happening now, without proof of how far it has come.</summary>
    Announced = 2,

    RollingOut = 3,

    /// <summary>Has reached most accounts, not all of them.</summary>
    MostlyDone = 4,

    Completed = 5,
}

public enum NoticeState
{
    Active = 0,

    /// <summary>The planned time passed long ago and nothing confirmed it: neither happened nor called off.</summary>
    Lapsed = 1,

    /// <summary>Explicitly called off or postponed by the original author.</summary>
    Withdrawn = 2,

    /// <summary>A plan whose confirmation has a card of its own.</summary>
    ConfirmedElsewhere = 3,
}

/// <summary>Who an offer is for, as far as a source names it. Only these fixed words ever reach a card.</summary>
public enum NoticeAudience
{
    Everyone = 1,
    Paid = 2,
    Free = 3,
    Plus = 4,
    Pro = 5,
    Max = 6,
    Ultra = 7,
    Team = 8,
    TeamStandard = 9,
    TeamPremium = 10,
    Business = 11,
    Enterprise = 12,
    EnterpriseSeats = 13,
    Edu = 14,

    /// <summary>Only accounts that were affected by the problem the offer makes up for.</summary>
    Affected = 15,

    /// <summary>Only some of the named plans qualify; the source names the rule.</summary>
    Eligible = 16,

    /// <summary>The source names more than these words can say: the card points to the announcement.</summary>
    Other = 17,
}

public enum NoticeTerm
{
    OneUse = 1,

    /// <summary>Covers every model and limit of the plan.</summary>
    AllLimits = 2,

    /// <summary>Only plans that started (seats added) before <see cref="NoticeCondition.At"/>.</summary>
    SubscribedBefore = 3,

    HipaaExcluded = 4,

    /// <summary>One, two or three uses by paid tenure (under 6, 6 to 12, over 12 months).</summary>
    ByTenure = 5,

    /// <summary>A condition these words cannot say: the card points to the announcement.</summary>
    Other = 6,
}

public sealed record NoticeCondition([property: JsonPropertyName("c")] NoticeTerm Term, [property: JsonPropertyName("t")] DateTimeOffset? At = null);

/// <summary>One row of a notice card. Everything in it is a fixed word, a time or a name from a fixed list — never source text.</summary>
public sealed record NoticeOffer([property: JsonPropertyName("k")] NoticeOfferKind Kind, [property: JsonPropertyName("s")] NoticeStage Stage)
{
    /// <summary>A planned offer: its target. A completed one: when it completed, if that is known apart from the announcement.</summary>
    [JsonPropertyName("t")] public DateTimeOffset? At { get; init; }

    /// <summary>The deadline or end; null when the source names none (then the card says so, it never guesses one).</summary>
    [JsonPropertyName("u")] public DateTimeOffset? Until { get; init; }

    /// <summary>Only the day of <see cref="Until"/> was announced: a card names the day and no hour.</summary>
    [JsonPropertyName("ud")] public bool UntilDay { get; init; }

    [JsonPropertyName("a")] public IReadOnlyList<NoticeAudience> Audience { get; init; } = [];
    [JsonPropertyName("m")] public IReadOnlyList<string> Models { get; init; } = [];

    /// <summary>It is limited to models TSQ has no name for: the card points to the announcement instead of sounding complete.</summary>
    [JsonPropertyName("mo")] public bool OtherModels { get; init; }

    [JsonPropertyName("c")] public IReadOnlyList<NoticeCondition> Conditions { get; init; } = [];

    /// <summary>A boost's size: a factor ("2×") or a percentage more ("50%").</summary>
    [JsonPropertyName("f")] public string? Factor { get; init; }

    /// <summary><see cref="Factor"/> is a ceiling, not what everybody gets.</summary>
    [JsonPropertyName("ft")] public bool FactorUpTo { get; init; }

    /// <summary>True from the very moment of the deadline (or of a plan's target) on: such a row is never announced as current.</summary>
    public bool EndedAt(DateTimeOffset now) => Until <= now || (Stage == NoticeStage.Planned && At <= now);

    internal string Fingerprint => string.Join('\u001E',
        ((int)Kind).ToString(CultureInfo.InvariantCulture), ((int)Stage).ToString(CultureInfo.InvariantCulture), Seconds(At), Seconds(Until) + (UntilDay ? "d" : ""),
        string.Join(',', Audience.Select(a => ((int)a).ToString(CultureInfo.InvariantCulture))), string.Join(',', Models) + (OtherModels ? "+" : ""),
        string.Join(',', Conditions.Select(c => ((int)c.Term).ToString(CultureInfo.InvariantCulture) + "@" + Seconds(c.At))), Factor + (FactorUpTo ? "<" : ""));

    private static string Seconds(DateTimeOffset? at) => at?.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture) ?? "";
}

/// <summary>
/// What a post says when it is not a list of changes but an offer with a state and a deadline. A game whose definition has a
/// <see cref="GameUpdateDefinition.NoticeCard"/> gets this instead of <see cref="UpdateHighlights"/>. It is stored with the
/// post, because what may still be announced depends on the moment of delivery: a row that ended while a card waited is
/// left out, and a card without a current row is not sent.
/// </summary>
public sealed record UpdateNotice([property: JsonPropertyName("o")] IReadOnlyList<NoticeOffer> Offers)
{
    [JsonPropertyName("s")] public NoticeState State { get; init; }

    /// <summary>The source states that the weekly schedule keeps its day.</summary>
    [JsonPropertyName("w")] public bool WeeklyUnchanged { get; init; }

    /// <summary>The services the notice was read from — not the original author, whom the card links to.</summary>
    [JsonPropertyName("v")] public IReadOnlyList<string> Via { get; init; } = [];

    /// <summary>
    /// The newest proven moment of the event: its post, or a completion the source dates later than its post. Decides whether
    /// the event is recent enough to be announced; a card shows the post's own time.
    /// </summary>
    [JsonPropertyName("e")] public DateTimeOffset? EvidenceAt { get; init; }

    /// <summary>
    /// A reset that was measured at this time by a third party on accounts of its own, while no announcement says that it
    /// happened. The card says exactly that; it is gone once an announcement does.
    /// </summary>
    [JsonPropertyName("m")] public DateTimeOffset? MeasuredAt { get; init; }

    /// <summary>What the source needs to recognize the same event again. Opaque to the module, never shown.</summary>
    [JsonIgnore] public string? Memo { get; init; }

    /// <summary>Only planned rows: nothing has happened yet.</summary>
    [JsonIgnore] public bool IsPlan => Offers.Count > 0 && Offers.All(o => o.Stage == NoticeStage.Planned);

    /// <summary>At least one row is proven to be under way or done (more than announced).</summary>
    [JsonIgnore] public bool HasHappened => Offers.Any(o => o.Stage > NoticeStage.Announced);

    /// <summary>Everything a card shows of this notice: two notices with the same fingerprint render the same card.</summary>
    [JsonIgnore]
    public string Fingerprint => string.Join('\u001D', ((int)State).ToString(CultureInfo.InvariantCulture), WeeklyUnchanged ? "w" : "", string.Join(',', Via),
        string.Join('\u001C', Offers.Select(o => o.Fingerprint))) +
        (MeasuredAt is { } measured ? "\u001Dm" + measured.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture) : "");
}

/// <summary>How a game's notices read: which words its card uses. Presence of one makes a game's posts notices.</summary>
/// <param name="Color">The embed colour.</param>
/// <param name="Mark">The mark before the title of a renewal.</param>
/// <param name="LimitsAreQuotas">The service calls its limits quotas.</param>
/// <param name="Sample">What the admin preview shows while nothing real is stored: made up, without a link.</param>
public sealed record NoticeCardStyle(uint Color, string Mark, bool LimitsAreQuotas, Func<DateTimeOffset, UpdateNotice> Sample)
{
    /// <summary>Localization key of how a <see cref="NoticeOfferKind.Grant"/> is applied, when that is documented.</summary>
    public string? GrantHowToKey { get; init; }
}

/// <summary>One stored post as the source gets it back, to recognize the same event under another row or link.</summary>
/// <param name="IsUpdate">It is classified as an update (posted, or history).</param>
/// <param name="HasCard">At least one guild has (or is about to get) its card.</param>
public sealed record KnownUpdate(string ExternalId, DateTimeOffset FirstSeenAt, bool IsUpdate, bool HasCard, string? Memo);
