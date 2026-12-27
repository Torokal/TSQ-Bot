using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ToroSquad.Modules.Updates.Domain;
using ToroSquad.Modules.Updates.Domain.Resets;

namespace ToroSquad.Modules.Updates.Providers;

/// <summary>Section "Updates:AiResets": which optional kinds of notices are wanted, and how often the sources are read.</summary>
public sealed class AiResetOptions
{
    public const string Section = "Updates:AiResets";

    /// <summary>Also announce a reset that is only scheduled (one more request per round). The confirmation edits the same card.</summary>
    public bool Announcements { get; set; }

    /// <summary>Also announce temporarily higher limits. They are never described as a reset.</summary>
    public bool Boosts { get; set; }

    public int PollIntervalMinutes { get; set; } = 5;

    public IReadOnlyList<string> Validate() =>
        PollIntervalMinutes is < 5 or > 240 ? [Section + ":PollIntervalMinutes must be between 5 and 240"] : [];
}

/// <summary>
/// Limit resets of AI services, read from two independent compilers of the services' own public announcements
/// (<see cref="AiResetSources"/>), and for one product also from a monitor that measures its resets. One provider serves every
/// product (<see cref="GameUpdateDefinition.ProviderGameId"/> is the product), and the answers are shared: a round of all
/// products is one GET per address — three, or four with <see cref="AiResetOptions.Announcements"/> — whatever the number of
/// products and guilds.
/// <list type="bullet">
/// <item>One healthy source is enough. A source that fails, says its data is old or lacks the product contributes nothing and
/// is reported as such; what it said earlier stays with the stored events. Only when no source can speak for a product does the
/// round fail — it is never read as "no news".</item>
/// <item>Each address is asked at most once per round and left alone as long as its source asks for (429, Retry-After) or
/// its own failures suggest. The waiting time is stored with the source state, so a restart does not shorten it.</item>
/// <item>An unchanged answer comes as 304 when the source gives an entity tag; an answer the source declares fresh for longer
/// than a round is not asked for again before; one marked <c>no-store</c> is used for the products of the same round and then
/// dropped.</item>
/// </list>
/// What belongs together and what may be announced is decided by <see cref="ResetAssembler"/>, <see cref="ResetSightings"/> and
/// <see cref="ResetNotices"/>.
/// </summary>
public sealed class AiResetUpdateProvider(ProviderHttp http, IOptions<AiResetOptions> options, TimeProvider clock, ILogger<AiResetUpdateProvider> logger) : IGameUpdateProvider, IDisposable
{
    public const string ProviderId = "ai-resets";
    public const string HttpClientName = "updates-ai-resets";

    /// <summary>The newest rows of a product that are looked at per source.</summary>
    public const int RowsPerProduct = 40;

    /// <summary>So many more are read, because some of the newest may turn out to be unusable. What is older is not even looked at.</summary>
    public const int SpareRows = 20;

    /// <summary>The first source syncs every five minutes: an answer whose last sync is older than this is not current.</summary>
    public static readonly TimeSpan TrackerFreshFor = TimeSpan.FromMinutes(60);

    public static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(60);

    /// <summary>A declared cache lifetime is kept to up to this: the first source's data must not grow older than <see cref="TrackerFreshFor"/> meanwhile.</summary>
    public static readonly TimeSpan LongestCache = TimeSpan.FromMinutes(30);

    /// <summary>Products that are due within this time of each other belong to one round.</summary>
    private static readonly TimeSpan SameRound = TimeSpan.FromSeconds(45);

    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Endpoint<AiResetTrackerAnswer> _tracker = new("a", AiResetSources.TrackerName, AiResetSources.TrackerResets, AiResetParser.Tracker);
    private readonly Endpoint<AiResetCatalogAnswer> _catalog = new("b", AiResetSources.CatalogName, AiResetSources.CatalogResets, AiResetParser.Catalog);
    private readonly Endpoint<AiResetStatusAnswer> _status = new("s", AiResetSources.TrackerName + " (status)", AiResetSources.TrackerStatus, AiResetParser.Status);
    private readonly Endpoint<AiResetMonitorAnswer> _monitor = new("m", AiResetSources.MonitorName, AiResetSources.MonitorTimeline, AiResetParser.Monitor);
    private DateTimeOffset? _roundAt;
    private bool _restored;

    public string Provider => ProviderId;

    public string DisplayName => AiResetSources.TrackerName + " + " + AiResetSources.CatalogName;

    public string ReadLinkKey => "updates.notice.read";

    public TimeSpan? MinimumPollInterval => TimeSpan.FromMinutes(options.Value.PollIntervalMinutes);

    /// <summary>The addresses wait on their own; the module only has to come back and see.</summary>
    public TimeSpan? MaximumBackoff => LongestWait;

    public bool Announces(NoticeOffer offer) => offer switch
    {
        { Stage: NoticeStage.Planned } => options.Value.Announcements,
        { Kind: NoticeOfferKind.Boost } => options.Value.Boosts,
        _ => true,
    };

    /// <summary>An announcement, or the monitor's own page for a reset it measured and knows no announcement of.</summary>
    public bool IsCanonicalUrl(string url) => url == AiResetSources.MonitorHome || XPost.IsCanonical(url, ResetProducts.All.SelectMany(p => p.Accounts));

    public string? CreditLink(string via) => via == AiResetSources.MonitorName ? AiResetSources.MonitorHome : null;

    public Task<UpdateFetchResult> FetchAsync(GameUpdateDefinition game, CancellationToken cancellationToken) => FetchAsync(game, UpdateFetchContext.None, cancellationToken);

    public async Task<UpdateFetchResult> FetchAsync(GameUpdateDefinition game, UpdateFetchContext context, CancellationToken cancellationToken)
    {
        if (ResetProducts.Find(game.ProviderGameId) is not { } product)
            return UpdateFetchResult.Fail(UpdateFetchOutcome.UnexpectedSchema, null, "not a known product");
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var o = options.Value;
            var states = context.ProviderStates.Select(StoredState.Parse).ToList();
            Restore(states);
            var now = clock.GetUtcNow();
            // Products that become due at slightly different moments share one round, and are due together from then on.
            if (_roundAt is not { } started || now < started || now - started >= TimeSpan.FromMinutes(o.PollIntervalMinutes) - SameRound)
                _roundAt = now;
            var round = _roundAt.Value;
            await AskAsync(_tracker, round, cancellationToken);
            await AskAsync(_catalog, round, cancellationToken);
            if (o.Announcements)
                await AskAsync(_status, round, cancellationToken);
            if (product.Monitored)
                await AskAsync(_monitor, round, cancellationToken);
            return Answer(game, product, context, states.FirstOrDefault() ?? new StoredState(), round, clock.GetUtcNow(), cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public IReadOnlyList<UpdateSourceReport> Describe(string? providerState) =>
        StoredState.Parse(providerState).Sources.Select(s => new UpdateSourceReport(NameOf(s.Key), s.Problem is null, s.GoodAt, s.Problem, s.NewestAt, s.Rows, s.Skipped)
        {
            CacheLifetime = s.CacheSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : null,
        }).ToList();

    public void Dispose() => _gate.Dispose();

    /// <summary>Asks one address, unless it was asked in this round already or still has to be left alone.</summary>
    private async Task AskAsync<T>(Endpoint<T> endpoint, DateTimeOffset round, CancellationToken cancellationToken)
        where T : class
    {
        var now = clock.GetUtcNow();
        if (endpoint.AskedAt is { } asked && asked >= round && asked <= now && (!endpoint.NoStore || now - asked < SameRound))
            return;
        // Still fresh by the source's own word. The slack keeps a lifetime of exactly one round from costing the next one.
        if (endpoint.Current is not null && endpoint.AskedAt is { } last && last <= now && endpoint.CacheLifetime is { } lifetime &&
            now < last + (lifetime < LongestCache ? lifetime : LongestCache) - SameRound)
            return;
        if (endpoint.NotBefore is { } until && now < until)
        {
            endpoint.Waiting();
            return;
        }

        var before = endpoint.Problem;
        ProviderHttpAnswer answer;
        AiResetParse<T>? parsed = null;
        try
        {
            answer = await http.GetJsonAsync(HttpClientName, endpoint.Address, endpoint.ETag, cancellationToken);
            if (answer is { Succeeded: true, NotModified: false })
                parsed = endpoint.Parse(answer.Body);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Whatever went wrong here is this address's failure; the other source still answers.
            answer = new ProviderHttpAnswer(UpdateFetchOutcome.TransportError, null, ReadOnlyMemory<byte>.Empty, null, null, ex.GetType().Name);
        }

        endpoint.AskedAt = now;
        endpoint.HttpStatus = answer.HttpStatus;
        if (answer.NotModified && endpoint.Value is not null)
        {
            endpoint.Succeeded(endpoint.Value, answer.ETag, noStore: false, answer.CacheLifetime);
        }
        else if (parsed?.Value is { } value)
        {
            endpoint.Succeeded(value, answer.ETag, answer.NoStore, answer.CacheLifetime);
        }
        else
        {
            var outcome = parsed?.Outcome ?? (answer.Succeeded ? UpdateFetchOutcome.UnexpectedSchema : answer.Outcome);
            endpoint.Failed(outcome, parsed?.Problem ?? answer.Detail ?? outcome.ToString());
            endpoint.NotBefore = clock.GetUtcNow() + Wait(endpoint.Failures, answer.RetryAfter);
            // "Leave me alone" is said by the server, not by one of its addresses.
            if (answer.RetryAfter is { } asksFor)
            {
                foreach (var other in Endpoints.Where(e => e != endpoint && e.Address.Host == endpoint.Address.Host))
                    other.NotBefore = Later(other.NotBefore, clock.GetUtcNow() + asksFor);
            }
        }

        if (before is null && endpoint.Problem is { } problem)
            logger.LogWarning("AI reset source {Source} cannot be used: {Problem}; next try {Next:u}", endpoint.Name, problem, endpoint.NotBefore);
        else if (before is not null && endpoint.Problem is null)
            logger.LogInformation("AI reset source {Source} answers again", endpoint.Name);
    }

    private TimeSpan Wait(int failures, TimeSpan? asked)
    {
        // A little less than whole rounds, so the round that is due then is not missed by a second.
        var own = TimeSpan.FromMinutes(Math.Min(LongestWait.TotalMinutes, options.Value.PollIntervalMinutes * Math.Pow(2, Math.Clamp(failures - 1, 0, 8)))) - SameRound;
        return asked is { } wait && wait > own ? wait : own;
    }

    private UpdateFetchResult Answer(GameUpdateDefinition game, ResetProduct product, UpdateFetchContext context, StoredState before, DateTimeOffset round, DateTimeOffset now, CancellationToken ct)
    {
        var o = options.Value;
        var announcementsSince = o.Announcements ? before.AnnouncementsSince ?? now : (DateTimeOffset?)null;
        var boostsSince = o.Boosts ? before.BoostsSince ?? now : (DateTimeOffset?)null;

        var tracker = ReadTracker(product, now, ct);
        var catalog = ReadCatalog(product, now, ct);
        var (plan, status) = o.Announcements ? ReadSchedule(product, now) : (null, null);
        var (sightings, monitor) = product.Monitored ? ReadMonitor(product, now) : ([], null);
        var reports = new[]
        {
            tracker.Report(before, _tracker.CacheLifetime), catalog.Report(before, _catalog.CacheLifetime), status?.Report(before, _status.CacheLifetime), monitor?.Report(before, _monitor.CacheLifetime),
        }.OfType<StoredSource>().ToList();
        var state = new StoredState
        {
            AnnouncementsSince = announcementsSince,
            BoostsSince = boostsSince,
            NotBefore = Endpoints.Where(e => e.NotBefore > now).ToDictionary(e => e.Key, e => e.NotBefore!.Value, StringComparer.Ordinal),
            Sources = reports,
        }.Write();
        var http = _tracker.HttpStatus ?? _catalog.HttpStatus;
        var detail = string.Join("; ", reports.Select(r => NameOf(r.Key) + ": " + (r.Problem ?? string.Create(CultureInfo.InvariantCulture, $"{r.Rows} rows"))));
        if (tracker.Claims.Count == 0 && catalog.Claims.Count == 0 && (monitor is not { Problem: null } || context.Known.Count == 0))
        {
            // Nobody can speak for this product now. That is a failure, not silence. (Measurements alone are no history: the
            // first round, which decides what is old, waits for the announcements.)
            var failed = tracker.Problem is not null && _tracker.Problem is not null ? _tracker.Outcome : _catalog.Problem is not null ? _catalog.Outcome : UpdateFetchOutcome.UnexpectedSchema;
            var waits = new[] { _tracker.NotBefore, _catalog.NotBefore };
            var again = waits.All(w => w > now) ? waits.Min() - round : null;
            return UpdateFetchResult.Fail(failed, _tracker.Problem is not null ? _tracker.HttpStatus : _catalog.HttpStatus, detail, again) with { ProviderState = state, AnsweredAt = round };
        }

        var stored = context.Known.Select(k => new StoredReset(k.ExternalId, k.FirstSeenAt, k.IsUpdate, k.HasCard, ReadMemo(k.Memo))).ToList();
        var events = ResetSightings.Assemble(product, new ResetRound(tracker.Claims, catalog.Claims, plan, sightings), stored, now);
        var items = events.Select(e => Candidate(game, product, e, stored, announcementsSince, boostsSince, now)).ToList();
        var partial = reports.Any(r => r.Problem is not null);
        return new UpdateFetchResult(UpdateFetchOutcome.Ok, http, items, tracker.Skipped + catalog.Skipped + (status?.Skipped ?? 0) + (monitor?.Skipped ?? 0), null, null,
            (partial ? UpdateFetchResult.PartialDetailPrefix : "") + detail)
        { ProviderState = state, AnsweredAt = round };
    }

    private static GameUpdateCandidate Candidate(GameUpdateDefinition game, ResetProduct product, ResetEvent reset, List<StoredReset> stored, DateTimeOffset? announcementsSince,
        DateTimeOffset? boostsSince, DateTimeOffset now)
    {
        var reading = ResetNotices.Read(product, reset, AiResetSources.TrackerName, AiResetSources.CatalogName, now, AiResetSources.MonitorName);
        var memo = reset.Memo;
        var (account, post) = memo.HasHappened ? (memo.LinkAccount, memo.LinkPost) : memo.Plan is { } plan ? (plan.Account, plan.Post) : ("", "");
        var since = reading.Notice.IsPlan ? announcementsSince : memo.IsBoost ? boostsSince : null;
        var labels = new List<string>();
        if (reading.Excluded is { } excluded)
            labels.Add(ResetLabels.Excluded + excluded);
        else if (reading.Hold is { } hold)
            labels.Add(ResetLabels.Hold + hold);
        // The post a measurement belongs to promised the reset, often a day before: the card is dated by the measurement.
        var measured = memo.HasRows ? null : memo.Sighting?.At;
        var url = post.Length > 0 ? XPost.Url(account, post) : measured is not null ? AiResetSources.MonitorHome : "";
        return new GameUpdateCandidate(ProviderId, game.Key, reset.Id, reading.Title, url, measured ?? (post.Length > 0 ? XPost.TimeOf(post) : null), labels, "")
        {
            Notice = reading.Notice with { Memo = JsonSerializer.Serialize(memo, Json) },
            IsHistory = since is { } from && reading.Notice.EvidenceAt < from && stored.All(s => s.Id != reset.Id),
        };
    }

    private SourceReading ReadTracker(ResetProduct product, DateTimeOffset now, CancellationToken ct)
    {
        if (_tracker.Current is not { } answer)
            return SourceReading.Unusable(_tracker.Key, _tracker.Problem ?? "not read yet");
        if (answer.CheckedAt is not { } checkedAt || now - checkedAt > TrackerFreshFor || checkedAt > now + ResetRows.ClockTolerance)
            return SourceReading.Unusable(_tracker.Key, "its last sync is not current", answer.CheckedAt);
        if (!answer.Products.TryGetValue(product.Id, out var rows))
            return SourceReading.Unusable(_tracker.Key, "the product is missing");
        var newest = Newest(rows, r => r.Posts.Select(TimeOf).Max());
        return SourceReading.Of(_tracker.Key, checkedAt, ReadRows(newest, r => (ResetRows.FromTracker(r, product, now, out var issue), issue), ct), answer.Unreadable);
    }

    private SourceReading ReadCatalog(ResetProduct product, DateTimeOffset now, CancellationToken ct)
    {
        if (_catalog.Current is not { } answer)
            return SourceReading.Unusable(_catalog.Key, _catalog.Problem ?? "not read yet");
        if (!answer.Products.TryGetValue(product.CatalogId, out var branch))
            return SourceReading.Unusable(_catalog.Key, "the product is missing");
        if (!branch.Fresh)
            return SourceReading.Unusable(_catalog.Key, "it says its data is not current");
        var settled = branch.Rows.Where(r => r.Id is null || !answer.Provisional.Contains(r.Id)).ToList();
        // Rows about something else must not take the places of resets.
        var boosts = options.Value.Boosts;
        var newest = Newest(settled.Where(r => r.Kind == "reset" || boosts), r => TimeOf(r.Url) ?? (ResetRows.TryTime(r.Date, out var date) ? date : null));
        return SourceReading.Of(_catalog.Key, _catalog.AskedAt!.Value,
            ReadRows(newest, r => (ResetRows.FromCatalog(r, product, boosts, now, out var issue), issue), ct), branch.Unreadable + branch.Rows.Count - settled.Count);
    }

    private static DateTimeOffset? TimeOf(string? url) => XPost.TryParse(url, out _, out var post) ? XPost.TimeOf(post) : null;

    /// <summary>The rows worth reading, chosen before any of their text is looked at, so the size of an answer does not decide how long a round takes.</summary>
    private static List<T> Newest<T>(IEnumerable<T> rows, Func<T, DateTimeOffset?> at) =>
        rows.Select(r => (Row: r, At: at(r))).OrderByDescending(r => r.At ?? DateTimeOffset.MinValue).Take(RowsPerProduct + SpareRows).Select(r => r.Row).ToList();

    /// <summary>Row by row: a text the phrase rules cannot read in time, or that is no valid text, is that row's problem alone.</summary>
    private static List<(ResetClaim? Claim, ResetRowIssue Issue)> ReadRows<T>(List<T> rows, Func<T, (ResetClaim?, ResetRowIssue)> read, CancellationToken ct)
    {
        var result = new List<(ResetClaim?, ResetRowIssue)>(rows.Count);
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                result.Add(read(row));
            }
            catch (Exception ex) when (ex is RegexMatchTimeoutException or ArgumentException)
            {
                result.Add((null, ResetRowIssue.Malformed));
            }
        }

        return result;
    }

    private (ResetPlan? Plan, SourceReading Reading) ReadSchedule(ResetProduct product, DateTimeOffset now)
    {
        if (_status.Current is not { } answer)
            return (null, SourceReading.Unusable(_status.Key, _status.Problem ?? "not read yet"));
        if (answer.CheckedAt is not { } checkedAt || now - checkedAt > TrackerFreshFor || checkedAt > now + ResetRows.ClockTolerance)
            return (null, SourceReading.Unusable(_status.Key, "its last sync is not current", answer.CheckedAt));
        if (!answer.Products.TryGetValue(product.Id, out var row))
            return (null, SourceReading.Unusable(_status.Key, "the product is missing"));
        var issue = ResetRowIssue.None;
        ResetPlan? plan = null;
        try
        {
            plan = row is null ? null : ResetRows.FromSchedule(row, product, now, out issue);
        }
        catch (Exception ex) when (ex is RegexMatchTimeoutException or ArgumentException)
        {
            issue = ResetRowIssue.Malformed;
        }

        return (plan, new SourceReading(_status.Key, [], null, checkedAt, plan is null ? null : XPost.TimeOf(plan.Post), plan is null ? 0 : 1, issue == ResetRowIssue.None ? 0 : 1));
    }

    private (IReadOnlyList<ResetSighting> Sightings, SourceReading Reading) ReadMonitor(ResetProduct product, DateTimeOffset now)
    {
        if (_monitor.Current is not { } answer)
            return ([], SourceReading.Unusable(_monitor.Key, _monitor.Problem ?? "not read yet"));
        if (answer.UpdatedAt is not { } updatedAt || now - updatedAt > TrackerFreshFor || updatedAt > now + ResetRows.ClockTolerance)
            return ([], SourceReading.Unusable(_monitor.Key, "its last sync is not current", answer.UpdatedAt));
        var sightings = new List<ResetSighting>();
        var skipped = answer.Unreadable;
        foreach (var row in answer.Rows)
        {
            if (ResetRows.FromMonitor(row, product, now, out var issue) is { } sighting)
                sightings.Add(sighting);
            else if (issue != ResetRowIssue.NotAReset)
                skipped++;
        }

        // It has listed measurements since it exists: none at all means that they are marked in another way now.
        return sightings.Count == 0
            ? ([], new SourceReading(_monitor.Key, [], "no measured reset among its rows", null, null, 0, skipped))
            : (sightings, new SourceReading(_monitor.Key, [], null, updatedAt, sightings.Max(s => s.At), sightings.Count, skipped));
    }

    /// <summary>After a restart: how long each address still has to be left alone.</summary>
    private void Restore(List<StoredState> states)
    {
        if (_restored)
            return;
        _restored = true;
        foreach (var endpoint in Endpoints)
        {
            foreach (var state in states)
            {
                if (state.NotBefore.TryGetValue(endpoint.Key, out var until) && until <= clock.GetUtcNow() + TimeSpan.FromHours(6))
                    endpoint.NotBefore = Later(endpoint.NotBefore, until);
            }
        }
    }

    private IEndpoint[] Endpoints => [_tracker, _catalog, _status, _monitor];

    private string NameOf(string key) => Endpoints.FirstOrDefault(e => e.Key == key)?.Name ?? key;

    private static ResetMemo ReadMemo(string? memo)
    {
        try
        {
            return memo is null ? new ResetMemo() : JsonSerializer.Deserialize<ResetMemo>(memo, Json) ?? new ResetMemo();
        }
        catch (JsonException)
        {
            return new ResetMemo();
        }
    }

    private static DateTimeOffset? Later(DateTimeOffset? a, DateTimeOffset b) => a is { } known && known > b ? known : b;

    private interface IEndpoint
    {
        string Key { get; }
        string Name { get; }
        Uri Address { get; }
        DateTimeOffset? NotBefore { get; set; }
    }

    /// <summary>One address: what it answered last, whether that can be used, and until when it is left alone.</summary>
    private sealed class Endpoint<T>(string key, string name, Uri address, Func<ReadOnlyMemory<byte>, AiResetParse<T>> parse) : IEndpoint
        where T : class
    {
        public string Key => key;
        public string Name => name;
        public Uri Address => address;
        public Func<ReadOnlyMemory<byte>, AiResetParse<T>> Parse => parse;
        public DateTimeOffset? NotBefore { get; set; }
        public DateTimeOffset? AskedAt { get; set; }
        public int? HttpStatus { get; set; }
        public int Failures { get; private set; }
        public UpdateFetchOutcome Outcome { get; private set; }
        public string? Problem { get; private set; }

        /// <summary>The last answer in rows, with the entity tag it can be confirmed by; kept together or not at all.</summary>
        public T? Value { get; private set; }

        public string? ETag { get; private set; }
        public bool NoStore { get; private set; }

        /// <summary>How long the source says its last answer stays fresh; null when it says nothing or forbids storing it.</summary>
        public TimeSpan? CacheLifetime { get; private set; }

        /// <summary>The answer of this round. An older one is never passed off as current.</summary>
        public T? Current => Problem is null ? Value : null;

        public void Succeeded(T value, string? tag, bool noStore, TimeSpan? cacheLifetime)
        {
            (Value, ETag, NoStore, CacheLifetime) = (value, tag, noStore, noStore ? null : cacheLifetime);
            (Problem, Failures, NotBefore, Outcome) = (null, 0, null, UpdateFetchOutcome.Ok);
        }

        public void Failed(UpdateFetchOutcome outcome, string problem)
        {
            (Outcome, Problem) = (outcome, problem);
            Failures++;
            if (NoStore)
                (Value, ETag, NoStore) = (null, null, false);
        }

        /// <summary>It is not asked now. What it said before was for an earlier round.</summary>
        public void Waiting()
        {
            if (Problem is null)
                (Outcome, Problem) = (UpdateFetchOutcome.RateLimited, "waiting, as the source asked");
        }
    }

    /// <summary>What one source contributes to one product in this round.</summary>
    private sealed record SourceReading(string Key, IReadOnlyList<ResetClaim> Claims, string? Problem, DateTimeOffset? GoodAt, DateTimeOffset? NewestAt, int Rows, int Skipped)
    {
        /// <summary>Four sources with a problem each still have to fit into <see cref="UpdateFetchResult.ProviderStateMax"/>.</summary>
        public const int MaxProblem = 60;

        public static SourceReading Unusable(string key, string problem, DateTimeOffset? goodAt = null) => new(key, [], problem, goodAt, null, 0, 0);

        public static SourceReading Of(string key, DateTimeOffset goodAt, IEnumerable<(ResetClaim? Claim, ResetRowIssue Issue)> rows, int unreadable)
        {
            var read = rows.ToList();
            // A permanent limit change is another subject, not a row that could not be used.
            var skipped = unreadable + read.Count(r => r.Issue is ResetRowIssue.Malformed or ResetRowIssue.UnknownAccount);
            var claims = read.Select(r => r.Claim).OfType<ResetClaim>().OrderByDescending(c => c.At).ThenByDescending(c => c.Row, StringComparer.Ordinal).ToList();
            return claims.Count == 0
                ? new SourceReading(key, [], "no usable row for the product", null, null, 0, skipped)
                : new SourceReading(key, claims.Take(RowsPerProduct).ToList(), null, goodAt, claims[0].At, claims.Count, skipped);
        }

        /// <summary>For status and the CLI; a source that cannot be used keeps the time it last could.</summary>
        public StoredSource Report(StoredState before, TimeSpan? cacheLifetime)
        {
            var earlier = before.Sources.FirstOrDefault(s => s.Key == Key);
            return new StoredSource
            {
                Key = Key,
                Problem = Problem is { Length: > MaxProblem } ? Problem[..MaxProblem] : Problem,
                GoodAt = Problem is null ? GoodAt : GoodAt ?? earlier?.GoodAt,
                NewestAt = Problem is null ? NewestAt : earlier?.NewestAt,
                Rows = Rows,
                Skipped = Skipped,
                CacheSeconds = cacheLifetime is { } lifetime ? (int)Math.Min(lifetime.TotalSeconds, int.MaxValue) : null,
            };
        }
    }

    private sealed record StoredSource
    {
        [JsonPropertyName("k")] public string Key { get; init; } = "";
        [JsonPropertyName("p")] public string? Problem { get; init; }
        [JsonPropertyName("g")] public DateTimeOffset? GoodAt { get; init; }
        [JsonPropertyName("n")] public DateTimeOffset? NewestAt { get; init; }
        [JsonPropertyName("r")] public int Rows { get; init; }
        [JsonPropertyName("s")] public int Skipped { get; init; }
        [JsonPropertyName("c")] public int? CacheSeconds { get; init; }
    }

    /// <summary>What has to survive a restart (<see cref="UpdateFetchResult.ProviderState"/>).</summary>
    private sealed record StoredState
    {
        /// <summary>Since when scheduled resets are wanted: one announced before is history.</summary>
        [JsonPropertyName("a")] public DateTimeOffset? AnnouncementsSince { get; init; }

        [JsonPropertyName("b")] public DateTimeOffset? BoostsSince { get; init; }
        [JsonPropertyName("w")] public Dictionary<string, DateTimeOffset> NotBefore { get; init; } = [];
        [JsonPropertyName("s")] public IReadOnlyList<StoredSource> Sources { get; init; } = [];

        public string Write() => JsonSerializer.Serialize(this, Json);

        public static StoredState Parse(string? value)
        {
            try
            {
                return value is null ? new StoredState() : JsonSerializer.Deserialize<StoredState>(value, Json) ?? new StoredState();
            }
            catch (JsonException)
            {
                return new StoredState();
            }
        }
    }
}
