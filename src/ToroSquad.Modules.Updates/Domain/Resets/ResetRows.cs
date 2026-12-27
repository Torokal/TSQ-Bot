using System.Globalization;

namespace ToroSquad.Modules.Updates.Domain.Resets;

/// <summary>One event row of the first source (reset-tracker), as read. Times that were given but unreadable are flagged, not dropped silently.</summary>
/// <param name="Precision">How exact its times are; anything but "timestamp" (or nothing) names a day only.</param>
public sealed record TrackerRow(string? Type, string? Source, IReadOnlyList<string> Posts, string? CompletedAt, string? Scope, bool BankedGrant, string? Precision = null);

/// <summary>One plan-specific deadline of a <see cref="CatalogRow"/>.</summary>
public sealed record CatalogDeadline(string? Scope, string? UsableUntil, IReadOnlyList<string> Conditions);

/// <summary>One event row of the second source (Claude Resets), as read. <paramref name="Note"/> is used in memory only.</summary>
public sealed record CatalogRow(
    string? Id,
    string? Date,
    string? Kind,
    string? ResetType,
    string? Note,
    string? Url,
    string? Verification,
    string? Scope,
    string? Coverage,
    string? UsableUntil,
    IReadOnlyList<string> Conditions,
    IReadOnlyList<CatalogDeadline> Deadlines);

/// <summary>One reset row of the third source (codex-reset), as read: what it lists as measured, next to what it only read somewhere.</summary>
public sealed record MonitorRow(string? Type, string? Group, string? Url, string? State, string? Observation, string? ObservedAt, string? Scope, bool Confirmed, bool Preview, bool BankedGrant);

/// <summary>The scheduled reset the first source lists for a product. <paramref name="Text"/> is used in memory only.</summary>
public sealed record ScheduledRow(string? Kind, string? ScheduledAt, string? Url, string? Text);

/// <summary>Why a row was not used.</summary>
public enum ResetRowIssue
{
    None = 0,

    /// <summary>A missing or unreadable field.</summary>
    Malformed = 1,

    /// <summary>The post is of an account that is not accepted for the product.</summary>
    UnknownAccount = 2,

    /// <summary>Another kind of row (a personal or permanent limit change, an unknown type).</summary>
    NotAReset = 3,
}

/// <summary>Turns source rows into <see cref="ResetClaim"/>s. Pure: one unusable row is an issue of that row alone.</summary>
public static class ResetRows
{
    /// <summary>A row that dates its event later than its post by more than this saw it happen without a newer post.</summary>
    public static readonly TimeSpan LateAfter = TimeSpan.FromMinutes(10);

    /// <summary>A post or date this far ahead of the clock is still believed (clocks differ).</summary>
    public static readonly TimeSpan ClockTolerance = TimeSpan.FromMinutes(5);

    /// <summary>A scheduled reset further away than this is not believed.</summary>
    public static readonly TimeSpan MaxPlanAhead = TimeSpan.FromDays(30);

    public const int MaxPostsPerRow = 12;
    public const int MaxGrantsPerRow = 4;

    private static readonly (string Phrase, NoticeAudience Audience)[] Audiences =
    [
        // Longer names first: each match is taken out of the text before the next is looked for.
        ("premium seats on team", NoticeAudience.TeamPremium),
        ("premium team seats", NoticeAudience.TeamPremium),
        ("standard team seats", NoticeAudience.TeamStandard),
        ("legacy seat-based enterprise", NoticeAudience.EnterpriseSeats),
        ("seat-based enterprise", NoticeAudience.EnterpriseSeats),
        ("chatgpt business teams", NoticeAudience.Business),
        ("eligible existing paid plans", NoticeAudience.Eligible),
        ("eligible", NoticeAudience.Eligible),
        ("affected", NoticeAudience.Affected),
        ("all users", NoticeAudience.Everyone),
        ("everyone", NoticeAudience.Everyone),
        ("paid plans", NoticeAudience.Paid),
        ("paid users", NoticeAudience.Paid),
        ("enterprise", NoticeAudience.Enterprise),
        ("business", NoticeAudience.Business),
        ("ultra", NoticeAudience.Ultra),
        ("free", NoticeAudience.Free),
        ("plus", NoticeAudience.Plus),
        ("team", NoticeAudience.Team),
        ("max", NoticeAudience.Max),
        ("pro", NoticeAudience.Pro),
        ("edu", NoticeAudience.Edu),
        ("all", NoticeAudience.Everyone),
    ];

    private static readonly string[] AudienceFillers = ["and", "users", "user", "subscribers", "plans", "plan", "seats", "accounts", "existing", "paid", "chatgpt", "claude", "fable", "the", "on", "of"];

    /// <summary>Scopes that say nothing about who is covered.</summary>
    private static readonly string[] NoScope = ["not stated in the available post", "see original announcement", "most accounts"];

    /// <summary>What follows is left out of the offer: naming it would say the opposite.</summary>
    private static readonly string[] Exceptions = ["except", "excluding", "without", "not", "other than"];

    /// <summary>Coverages that limit nothing.</summary>
    private static readonly string[] FullCoverage = ["all", "all models", "all limits", "full"];

    private static readonly TimeZoneInfo Pacific = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles");

    public static ResetClaim? FromTracker(TrackerRow row, ResetProduct product, DateTimeOffset now, out ResetRowIssue issue)
    {
        issue = ResetRowIssue.Malformed;
        if (!Post(row.Source, product, now, out var account, out var post, ref issue))
            return null;
        if (row.Type is not ("reset" or "banked"))
        {
            issue = ResetRowIssue.NotAReset;
            return null;
        }

        var posted = XPost.TimeOf(post);
        DateTimeOffset? completed = null;
        if (row.CompletedAt is not null)
        {
            if (!TryTime(row.CompletedAt, out var at))
                return null;
            completed = at;
        }

        issue = ResetRowIssue.None;
        var scope = Lower(row.Scope);
        var dayOnly = row.Precision is not (null or "timestamp");
        // A day without a time says "later than the post" only when it is another day.
        var late = completed is { } done && done > posted + (dayOnly ? TimeSpan.FromDays(1) : LateAfter);
        var ahead = completed > now + ClockTolerance;
        return new ResetClaim
        {
            Row = post + (late && !ahead ? "+" : ""),
            Post = post,
            Account = account,
            Posts = Related(post, row.Posts, product, now),
            At = late && !ahead ? completed!.Value : posted,
            Late = late && !ahead,
            // "Most accounts" is the weaker statement and wins over a completion time.
            Wording = scope == "most accounts" ? ResetWording.Mostly : completed is not null && !ahead ? ResetWording.Completed : ResetWording.Unclear,
            Reset = row.Type == "reset",
            Grant = row.Type == "banked" || row.BankedGrant,
            KindStated = true,
            NamesProduct = true,
            Audience = Audience(row.Scope),
            DayOnly = dayOnly && late && !ahead,
            // A completion in the future is a target, not a completion.
            Ahead = ahead ? completed : null,
            Problem = ahead ? CompletionInFuture : null,
        };
    }

    /// <summary>The first source dates a completion that has not come yet.</summary>
    public const string CompletionInFuture = "completion_in_future";

    /// <summary>
    /// The claim as it was understood when its completion was still ahead: the same row, read again after that time, has said
    /// nothing new. Only another value, a newer post or the other source confirms it.
    /// </summary>
    public static ResetClaim StillAhead(ResetClaim claim) => claim with
    {
        Row = claim.Post,
        Ahead = claim.At,
        At = XPost.TimeOf(claim.Post),
        Late = false,
        DayOnly = false,
        Wording = claim.Wording == ResetWording.Mostly ? ResetWording.Mostly : ResetWording.Unclear,
        Problem = CompletionInFuture,
    };

    /// <param name="boosts">Temporary increases are wanted; without it a policy row is not a reset and is not used.</param>
    public static ResetClaim? FromCatalog(CatalogRow row, ResetProduct product, bool boosts, DateTimeOffset now, out ResetRowIssue issue)
    {
        issue = ResetRowIssue.Malformed;
        if (row.Id is not { Length: > 0 and <= 64 } || row.Id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')) || !TryTime(row.Date, out var date) || date > now + ClockTolerance)
            return null;
        if (!Post(row.Url, product, now, out var account, out var post, ref issue))
            return null;
        if (row.Verification is not ("curated" or "upstream"))
        {
            issue = ResetRowIssue.Malformed;
            return null;
        }

        var posted = XPost.TimeOf(post);
        var note = ResetText.Normalize(row.Note);
        var claim = new ResetClaim
        {
            Row = row.Id,
            Post = post,
            Account = account,
            // "observed-<post id>" names the post the event was first seen through: a relation, not the row's own post.
            Posts = Related(post, [], product, now, row.Id.StartsWith("observed-", StringComparison.Ordinal) ? row.Id["observed-".Length..] : null),
            At = date > posted + LateAfter ? date : posted,
            Late = date > posted + LateAfter,
            KindStated = row.ResetType is not null,
            NamesProduct = !product.NeedsContext || ResetText.NamesAntigravity(note),
            Unreviewed = row.Verification == "upstream",
            // Where the source has no scope, a group its text names is narrower than the other source's default.
            Audience = Audience(Lower(row.Scope).Length > 0 ? row.Scope : ResetText.Recipients(note)),
        };

        if (row.Kind == "policy")
        {
            // Only a temporary increase with an end can be a notice; permanent limit changes are not followed at all.
            if (!boosts || ResetText.Boost(note, posted) is not { } boost)
            {
                issue = ResetRowIssue.NotAReset;
                return null;
            }

            issue = ResetRowIssue.None;
            var limits = Conditions(row.Conditions, posted).ToList();
            if (boost.Limited && limits.Count == 0)
                limits.Add(new NoticeCondition(NoticeTerm.Other));
            return claim with
            {
                Wording = ResetWording.Completed,
                Late = false,
                At = posted,
                Factor = boost.Factor,
                FactorUpTo = boost.UpTo,
                FactorUntil = boost.Until,
                FactorConditions = limits,
                Problem = boost.Until is null ? "unclear_deadline" : null,
            };
        }

        if (row.Kind != "reset" || row.ResetType is not (null or "regular" or "banked"))
        {
            issue = ResetRowIssue.NotAReset;
            return null;
        }

        issue = ResetRowIssue.None;
        var wording = ResetText.Read(note);
        // The source leaves the kind out of some rows: then a text that hands out a banked reset is not an automatic one.
        var banked = row.ResetType == "banked" || (row.ResetType is null && ResetText.GivesBankedReset(note) && !ResetText.AlsoResets(note));
        var coverage = Lower(row.Coverage);
        var models = coverage == "fable" ? ["Fable"] : ResetText.Models(note);
        var toBank = !banked && ResetText.GrantsToBank(note);
        var grants = banked ? Grants(row, posted, out var unclear) : Nothing(out unclear);
        return claim with
        {
            Wording = claim.Late && wording is not (ResetWording.Withdrawn or ResetWording.Mostly) ? ResetWording.Completed : wording,
            GrantWording = toBank ? ResetText.ReadBank(note) : ResetWording.Unclear,
            LaterDay = wording == ResetWording.Pending && ResetText.NamesLaterDay(note),
            Considered = !claim.Late && ResetText.OnlyConsiders(note),
            Reset = !banked,
            Grant = banked || toBank,
            WeeklyUnchanged = ResetText.KeepsWeeklySchedule(note),
            Models = models,
            OtherModels = coverage.Length > 0 ? coverage != "fable" && !FullCoverage.Contains(coverage) : ResetText.LimitsToOtherModels(note),
            Grants = grants,
            Problem = unclear ? "unclear_deadline" : null,
        };
    }

    /// <summary>
    /// A reset the third source saw on accounts of its own and lists as confirmed. Everything else it lists (posts it read,
    /// promises, banked resets) is another subject here: the other two sources report announcements.
    /// </summary>
    public static ResetSighting? FromMonitor(MonitorRow row, ResetProduct product, DateTimeOffset now, out ResetRowIssue issue)
    {
        issue = ResetRowIssue.NotAReset;
        if (row is not { Type: "reset", Group: "reset", State: "announced", Observation: "reset_observed", Confirmed: true, Preview: false, BankedGrant: false })
            return null;
        issue = ResetRowIssue.Malformed;
        // A measurement that is not about everybody's limits cannot be told apart from an ordinary renewal.
        if (row.Scope is not (null or "global") || !TryTime(row.ObservedAt, out var at) || at > now + ClockTolerance)
            return null;
        var (account, post) = ("", "");
        if (row.Url is not null && !Post(row.Url, product, now, out account, out post, ref issue))
            return null;
        issue = ResetRowIssue.None;
        return new ResetSighting { At = at, Post = post, Account = account };
    }

    public static ResetPlan? FromSchedule(ScheduledRow row, ResetProduct product, DateTimeOffset now, out ResetRowIssue issue)
    {
        issue = ResetRowIssue.Malformed;
        if (!Post(row.Url, product, now, out var account, out var post, ref issue))
            return null;
        if (row.Kind is not ("reset" or "banked"))
        {
            issue = ResetRowIssue.NotAReset;
            return null;
        }

        var text = ResetText.Normalize(row.Text);
        var postpones = ResetText.Postpones(text);
        var timed = TryTime(row.ScheduledAt, out var target) && target > XPost.TimeOf(post) && target <= now + MaxPlanAhead;
        // "No reset today" next to a new time moves it; without one there is nothing left to wait for.
        var callsOff = ResetText.CallsOff(text) || (postpones && !timed);
        if (!callsOff && !timed)
        {
            issue = ResetRowIssue.Malformed;
            return null;
        }

        issue = ResetRowIssue.None;
        return new ResetPlan { Post = post, Account = account, Posts = [post], Target = callsOff ? default : target, Grant = row.Kind == "banked", CallsOff = callsOff, Moves = !callsOff && postpones };
    }

    /// <summary>
    /// The plans a scope names, in fixed words. A scope that names anything else besides also gets
    /// <see cref="NoticeAudience.Other"/>, so a card never sounds complete when it is not.
    /// </summary>
    public static IReadOnlyList<NoticeAudience> Audience(string? scope)
    {
        var text = Lower(scope);
        if (text.Length == 0 || NoScope.Contains(text))
            return [];
        var found = new List<NoticeAudience>();
        // "All paid plans except Enterprise", "non-Free plans": what is left out is not named as if it were in.
        var cut = Exceptions.Select(e => text.IndexOf(" " + e + " ", StringComparison.Ordinal)).Append(text.IndexOf("non-", StringComparison.Ordinal)).Where(i => i >= 0).DefaultIfEmpty(-1).Min();
        if (cut >= 0)
        {
            text = text[..cut];
            found.Add(NoticeAudience.Other);
        }

        foreach (var (phrase, audience) in Audiences)
        {
            if (!UpdateText.ContainsWord(text, phrase))
                continue;
            text = Remove(text, phrase);
            if (!found.Contains(audience))
                found.Add(audience);
        }

        if (!found.Contains(NoticeAudience.Other) && text.Split([' ', ',', '+', '&', '/', '.'], StringSplitOptions.RemoveEmptyEntries).Any(w => !AudienceFillers.Contains(w)))
            found.Add(NoticeAudience.Other);
        // "Everyone" next to a narrower word is not everyone.
        if (found.Count > 1)
            found.Remove(NoticeAudience.Everyone);
        return found.Order().ToList();
    }

    /// <summary>Conditions in fixed words; one that these words cannot say becomes <see cref="NoticeTerm.Other"/>.</summary>
    public static IReadOnlyList<NoticeCondition> Conditions(IEnumerable<string> conditions, DateTimeOffset announced)
    {
        var found = new List<NoticeCondition>();
        foreach (var condition in conditions.Take(8))
        {
            var text = ResetText.Normalize(condition);
            if (text.Length == 0 || text.StartsWith("apply it in settings", StringComparison.Ordinal))
                continue; // how it is applied is the card's own, documented line
            var known = false;
            if (text.StartsWith("one reset", StringComparison.Ordinal))
            {
                Add(new(NoticeTerm.OneUse));
                known = text.TrimEnd('.') == "one reset";
            }

            if (text.Contains("across all models and limits", StringComparison.Ordinal))
                Add(new(NoticeTerm.AllLimits));
            else if (text.Contains("paid tenure", StringComparison.Ordinal) && text.Contains("one reset under 6 months, two at 6", StringComparison.Ordinal) && text.Contains("three over 12", StringComparison.Ordinal))
                Add(new(NoticeTerm.ByTenure));
            else if (text.Contains("hipaa", StringComparison.Ordinal))
                Add(new(NoticeTerm.HipaaExcluded));
            else if (text.Contains("before ", StringComparison.Ordinal) && (text.Contains("started", StringComparison.Ordinal) || text.Contains("subscribed", StringComparison.Ordinal)) &&
                     ResetText.PacificTime(text[text.IndexOf("before ", StringComparison.Ordinal)..], announced) is { } before)
                Add(new(NoticeTerm.SubscribedBefore, before));
            else if (!known)
                Add(new(NoticeTerm.Other));
        }

        return found.OrderBy(c => c.Term).ToList();

        void Add(NoticeCondition condition)
        {
            if (!found.Contains(condition))
                found.Add(condition);
        }
    }

    /// <summary>An ISO 8601 time with an offset (or Z); anything else is unreadable rather than guessed.</summary>
    public static bool TryTime(string? value, out DateTimeOffset at)
    {
        at = default;
        string[] formats = ["yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", "yyyy-MM-dd'T'HH:mmK"];
        if (value is not { Length: >= 17 and <= 40 } || (value[^1] != 'Z' && value[^6] is not ('+' or '-')) ||
            !DateTimeOffset.TryParseExact(value, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out at) || at.Year is < 2020 or > 2100)
            return false;
        at = at.ToUniversalTime();
        return true;
    }

    private static List<ResetGrant> Grants(CatalogRow row, DateTimeOffset announced, out bool unclear)
    {
        unclear = false;
        var grants = new List<ResetGrant>();
        foreach (var deadline in row.Deadlines.Take(MaxGrantsPerRow))
        {
            if (!TryDeadline(deadline.UsableUntil, out var until, out var day))
            {
                unclear = true;
                continue;
            }

            grants.Add(new ResetGrant { Audience = Audience(deadline.Scope), Until = until, UntilDay = day, Conditions = Conditions(deadline.Conditions, announced) });
        }

        if (row.Deadlines.Count > MaxGrantsPerRow)
            unclear = true;
        if (grants.Count > 0 || unclear)
            return grants;
        DateTimeOffset? single = null;
        var singleDay = false;
        if (row.UsableUntil is not null)
        {
            if (TryDeadline(row.UsableUntil, out var until, out singleDay))
                single = until;
            else
                unclear = true;
        }

        return [new ResetGrant { Audience = Audience(row.Scope), Until = single, UntilDay = singleDay, Conditions = Conditions(row.Conditions, announced) }];
    }

    /// <summary>
    /// A deadline. The second source stores one that was announced as a day as 23:59:59 UTC of that day: such a time was never
    /// announced, so it is read as the day, which ends in California.
    /// </summary>
    private static bool TryDeadline(string? value, out DateTimeOffset until, out bool day)
    {
        day = false;
        if (!TryTime(value, out until))
            return false;
        day = until.TimeOfDay is { Hours: 23, Minutes: 59, Seconds: 59 };
        if (day)
        {
            var end = DateTime.SpecifyKind(until.UtcDateTime.Date.AddDays(1).AddSeconds(-1), DateTimeKind.Unspecified);
            until = new DateTimeOffset(end, Pacific.GetUtcOffset(end)).ToUniversalTime();
        }

        return true;
    }

    private static List<ResetGrant> Nothing(out bool unclear)
    {
        unclear = false;
        return [];
    }

    private static bool Post(string? url, ResetProduct product, DateTimeOffset now, out string account, out string post, ref ResetRowIssue issue)
    {
        account = "";
        if (!XPost.TryParse(url, out var given, out post) || XPost.TimeOf(post) > now + ClockTolerance)
            return false;
        if (product.Accept(given) is not { } accepted)
        {
            issue = ResetRowIssue.UnknownAccount;
            return false;
        }

        account = accepted;
        return true;
    }

    /// <summary>The row's own post and the accepted, readable posts it lists (a broken or foreign one is left out alone), oldest first.</summary>
    private static List<string> Related(string post, IReadOnlyList<string> urls, ResetProduct product, DateTimeOffset now, string? id = null)
    {
        var posts = new List<string> { post };
        if (XPost.IsId(id) && XPost.TimeOf(id!) <= now + ClockTolerance)
            posts.Add(id!);
        foreach (var url in urls.Take(MaxPostsPerRow))
        {
            if (XPost.TryParse(url, out var account, out var listed) && product.Accept(account) is not null && XPost.TimeOf(listed) <= now + ClockTolerance)
                posts.Add(listed);
        }

        return posts.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
    }

    private static string Lower(string? value)
    {
        if (value is not { Length: > 300 })
            return UpdateText.Normalize(value);
        // Never between the two halves of one character.
        return UpdateText.Normalize(value[..(char.IsHighSurrogate(value[299]) ? 299 : 300)]);
    }

    private static string Remove(string text, string phrase)
    {
        for (var at = text.IndexOf(phrase, StringComparison.Ordinal); at >= 0; at = text.IndexOf(phrase, at + 1, StringComparison.Ordinal))
        {
            var end = at + phrase.Length;
            if ((at == 0 || !char.IsLetterOrDigit(text[at - 1])) && (end == text.Length || !char.IsLetterOrDigit(text[end])))
                return text[..at] + " " + text[end..];
        }

        return text;
    }
}
